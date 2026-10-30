using KasapPOS.Core;

namespace KasapPOS.Services;

/// <summary>
/// Tek kasalı işletme için kasa açılış/kapanış oturumlarını yönetir.
/// Beklenen nakit; satış nakitleri, iadeler, cari tahsilatları, tedarikçi
/// nakit hareketleri ve manuel kasa hareketlerinden hesaplanır.
/// </summary>
public class CashRegisterService : ICashRegisterService
{
    private readonly IUnitOfWork _uow;

    public CashRegisterService(IUnitOfWork uow)
    {
        _uow = uow;
    }

    public async Task<CashRegisterSession?> GetOpenSessionAsync()
    {
        var sessions = await _uow.CashRegisterSessions.GetAllAsync();
        return sessions
            .Where(s => !s.IsDeleted && s.ClosedAt == null)
            .OrderByDescending(s => s.OpenedAt)
            .FirstOrDefault();
    }

    public async Task<CashRegisterSummary> GetSummaryAsync()
    {
        var session = await GetOpenSessionAsync();
        return await BuildSummaryAsync(session, DateTime.Now);
    }

    public async Task<CashRegisterSession> OpenAsync(decimal openingBalance, string? notes = null)
    {
        if (openingBalance < 0)
        {
            throw new ArgumentException("Açılış nakdi negatif olamaz.");
        }

        CashRegisterSession? opened = null;

        await _uow.ExecuteInTransactionAsync(async () =>
        {
            var existing = await GetOpenSessionAsync();
            if (existing != null)
            {
                throw new InvalidOperationException(
                    $"Kasa zaten açık. Açılış: {existing.OpenedAt:dd.MM.yyyy HH:mm} " +
                    $"({existing.OpenedBy}). Önce mevcut kasayı kapatın.");
            }

            var session = new CashRegisterSession
            {
                OpenedAt = DateTime.Now,
                OpenedBy = UserContext.Username,
                OpeningBalance = Round(openingBalance),
                Notes = Normalize(notes)
            };

            opened = await _uow.CashRegisterSessions.AddAsync(session);
            await _uow.SaveChangesAsync();

            await new AuditService(_uow).LogAsync(
                "Kasa Açılışı",
                "Kasa",
                opened.Id,
                $"Açılış nakdi: {opened.OpeningBalance:N2} ₺" +
                (string.IsNullOrWhiteSpace(opened.Notes) ? string.Empty : $" | Not: {opened.Notes}"),
                opened.OpeningBalance);
        });

        return opened ?? throw new InvalidOperationException("Kasa açılamadı.");
    }

    public async Task<CashRegisterSession> CloseAsync(decimal countedCash, string? notes = null)
    {
        if (countedCash < 0)
        {
            throw new ArgumentException("Sayılan nakit negatif olamaz.");
        }

        CashRegisterSession? closed = null;

        await _uow.ExecuteInTransactionAsync(async () =>
        {
            var session = await GetOpenSessionAsync();
            if (session == null)
            {
                throw new InvalidOperationException("Kapatılacak açık kasa bulunmuyor.");
            }

            var summary = await BuildSummaryAsync(session, DateTime.Now);
            session.ClosedAt = DateTime.Now;
            session.ClosedBy = UserContext.Username;
            session.ExpectedCash = summary.ExpectedCash;
            session.CountedCash = Round(countedCash);
            session.Difference = Round(session.CountedCash.Value - summary.ExpectedCash);

            var closingNote = Normalize(notes);
            if (!string.IsNullOrWhiteSpace(closingNote))
            {
                session.Notes = string.IsNullOrWhiteSpace(session.Notes)
                    ? $"Kapanış: {closingNote}"
                    : $"{session.Notes} | Kapanış: {closingNote}";
            }

            closed = await _uow.CashRegisterSessions.UpdateAsync(session);
            await _uow.SaveChangesAsync();

            await new AuditService(_uow).LogAsync(
                "Kasa Kapanışı",
                "Kasa",
                closed.Id,
                $"Açılış: {summary.OpeningBalance:N2} ₺ | " +
                $"Beklenen: {summary.ExpectedCash:N2} ₺ | " +
                $"Sayılan: {session.CountedCash.Value:N2} ₺ | " +
                $"Fark: {session.Difference.Value:N2} ₺" +
                (string.IsNullOrWhiteSpace(closingNote) ? string.Empty : $" | Not: {closingNote}"),
                session.CountedCash);
        });

        return closed ?? throw new InvalidOperationException("Kasa kapatılamadı.");
    }

    public async Task<IReadOnlyList<CashRegisterSession>> GetSessionsAsync(int take = 50)
    {
        var sessions = await _uow.CashRegisterSessions.GetAllAsync();
        return sessions
            .Where(s => !s.IsDeleted)
            .OrderByDescending(s => s.OpenedAt)
            .ThenByDescending(s => s.Id)
            .Take(Math.Clamp(take, 1, 500))
            .ToList();
    }

    private async Task<CashRegisterSummary> BuildSummaryAsync(
        CashRegisterSession? session,
        DateTime until)
    {
        if (session == null)
        {
            return new CashRegisterSummary { CalculatedAt = until };
        }

        var start = session.OpenedAt;
        var payments = await _uow.Payments.GetAllAsync();
        var supplierTransactions = await _uow.SupplierTransactions.GetAllAsync();
        var manualTransactions = await _uow.FinanceTransactions.GetAllAsync();

        var cashSales = payments
            .Where(p => p.SaleId.HasValue && !p.IsRefund &&
                        IsCashMethod(p.Method) && InRange(p.PaymentDate, start, until))
            .Sum(p => p.Amount);

        var saleRefunds = payments
            .Where(p => p.SaleId.HasValue && p.IsRefund &&
                        IsCashMethod(p.Method) && InRange(p.PaymentDate, start, until))
            .Sum(p => p.Amount);

        var customerCollections = payments
            .Where(p => !p.SaleId.HasValue && p.CustomerId.HasValue && !p.IsRefund &&
                        IsCashMethod(p.Method) && InRange(p.PaymentDate, start, until))
            .Sum(p => p.Amount);

        var customerRefunds = payments
            .Where(p => !p.SaleId.HasValue && p.CustomerId.HasValue && p.IsRefund &&
                        IsCashMethod(p.Method) && InRange(p.PaymentDate, start, until))
            .Sum(p => p.Amount);

        // Tedarikçi ve manuel muhasebe hareketlerinde nakit, kaydın girildiği
        // anda kasadan çıkar/girer; ileri-geri tarihli belge tarihi kullanılmaz.
        var supplierCash = supplierTransactions
            .Where(t => IsCashMethod(t.PaymentMethod) && InRange(t.CreatedAt, start, until))
            .Sum(t => t.Amount);

        var manualCash = manualTransactions
            .Where(t => t.AccountType == FinanceAccountType.Kasa &&
                        InRange(t.CreatedAt, start, until))
            .Sum(t => t.Type == FinanceTransactionType.Gelir ? t.Amount : -t.Amount);

        var expected = Round(
            session.OpeningBalance +
            cashSales + saleRefunds + customerCollections + customerRefunds +
            supplierCash + manualCash);

        return new CashRegisterSummary
        {
            Session = session,
            OpeningBalance = Round(session.OpeningBalance),
            CashSales = Round(cashSales),
            SaleRefunds = Round(saleRefunds),
            CustomerCollections = Round(customerCollections),
            CustomerRefunds = Round(customerRefunds),
            SupplierCash = Round(supplierCash),
            ManualCash = Round(manualCash),
            ExpectedCash = expected,
            CalculatedAt = until
        };
    }

    private static bool IsCashMethod(PaymentMethod? method) =>
        method is PaymentMethod.Nakit or PaymentMethod.Karma;

    private static bool InRange(DateTime value, DateTime start, DateTime end) =>
        value >= start && value <= end;

    private static decimal Round(decimal value) => Math.Round(value, 2);

    private static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
