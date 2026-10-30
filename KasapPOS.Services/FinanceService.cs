using KasapPOS.Core;

namespace KasapPOS.Services;

public class FinanceService : IFinanceService
{
    private readonly IUnitOfWork _uow;

    public FinanceService(IUnitOfWork uow)
    {
        _uow = uow;
    }

    public async Task<IEnumerable<FinanceTransaction>> GetTransactionsAsync(DateTime? startDate, DateTime? endDate)
    {
        var transactions = await _uow.FinanceTransactions.GetAllAsync();
        return FilterTransactions(transactions, startDate, endDate)
            .OrderByDescending(t => t.TransactionDate)
            .ThenByDescending(t => t.Id)
            .ToList();
    }

    public async Task<FinanceTransaction?> GetTransactionByIdAsync(int id)
    {
        return await _uow.FinanceTransactions.GetByIdAsync(id);
    }

    public async Task<FinanceTransaction> AddTransactionAsync(FinanceTransaction transaction)
    {
        AccessControl.RequireAdmin("Muhasebe kaydı ekleme");
        NormalizeAndValidate(transaction);

        var added = await _uow.FinanceTransactions.AddAsync(transaction);
        await _uow.SaveChangesAsync();
        return added;
    }

    public async Task<FinanceTransaction> UpdateTransactionAsync(FinanceTransaction transaction)
    {
        AccessControl.RequireAdmin("Muhasebe kaydı düzenleme");
        NormalizeAndValidate(transaction);

        var existing = await _uow.FinanceTransactions.GetByIdAsync(transaction.Id);
        if (existing == null)
        {
            throw new KeyNotFoundException("Muhasebe kaydı bulunamadı.");
        }
        await EnsureEditableAsync(existing, transaction.AccountType == FinanceAccountType.Kasa);

        existing.Type = transaction.Type;
        existing.AccountType = transaction.AccountType;
        existing.Category = transaction.Category;
        existing.Amount = transaction.Amount;
        existing.TransactionDate = transaction.TransactionDate;
        existing.Description = transaction.Description;
        existing.DocumentNumber = transaction.DocumentNumber;
        existing.IncludeInProfit = transaction.IncludeInProfit;

        var updated = await _uow.FinanceTransactions.UpdateAsync(existing);
        await _uow.SaveChangesAsync();
        return updated;
    }

    public async Task DeleteTransactionAsync(int id)
    {
        AccessControl.RequireAdmin("Muhasebe kaydı silme");
        var existing = await _uow.FinanceTransactions.GetByIdAsync(id);
        if (existing == null)
        {
            throw new KeyNotFoundException("Muhasebe kaydı bulunamadı.");
        }
        await EnsureEditableAsync(existing);

        await _uow.FinanceTransactions.DeleteAsync(id);
        await _uow.SaveChangesAsync();
    }

    public async Task<FinanceSummary> GetSummaryAsync(DateTime? startDate, DateTime? endDate)
    {
        var payments = (await _uow.Payments.GetAllAsync()).ToList();
        var sales = (await _uow.Sales.GetAllAsync(s => s.Items, s => s.Refunds)).ToList();
        var manualTransactions = (await _uow.FinanceTransactions.GetAllAsync()).ToList();
        var supplierTransactions = (await _uow.SupplierTransactions.GetAllAsync()).ToList();

        var cashBalance = payments
            .Where(p => p.Method is PaymentMethod.Nakit or PaymentMethod.Karma)
            .Sum(p => p.Amount)
            + manualTransactions
                .Where(t => t.AccountType == FinanceAccountType.Kasa)
                .Sum(NetAmount)
            + supplierTransactions
                .Where(t => t.PaymentMethod is PaymentMethod.Nakit or PaymentMethod.Karma)
                .Sum(t => t.Amount);

        var bankBalance = payments
            .Where(p => p.Method == PaymentMethod.Kart)
            .Sum(p => p.Amount)
            + manualTransactions
                .Where(t => t.AccountType == FinanceAccountType.Banka)
                .Sum(NetAmount)
            + supplierTransactions
                .Where(t => t.PaymentMethod == PaymentMethod.Kart)
                .Sum(t => t.Amount);

        var period = new SalePeriodReport(sales, startDate, endDate);
        var periodManual = FilterTransactions(manualTransactions, startDate, endDate).ToList();

        var netSales = period.Revenue - period.Tax;
        var salesTax = period.Tax;
        var costOfGoods = period.Cost;

        var otherIncome = periodManual
            .Where(t => t.Type == FinanceTransactionType.Gelir && t.IncludeInProfit)
            .Sum(t => t.Amount);
        var expenses = periodManual
            .Where(t => t.Type == FinanceTransactionType.Gider && t.IncludeInProfit)
            .Sum(t => t.Amount);

        return new FinanceSummary
        {
            CashBalance = Round(cashBalance),
            BankBalance = Round(bankBalance),
            PeriodSalesCount = period.SalesCount,
            PeriodRefundCount = period.RefundCount,
            HistoryWarning = period.HistoryWarning,
            PeriodNetSales = Round(netSales),
            PeriodSalesTax = Round(salesTax),
            PeriodCostOfGoods = Round(costOfGoods),
            PeriodOtherIncome = Round(otherIncome),
            PeriodExpenses = Round(expenses),
            PeriodNetProfit = Round(netSales - costOfGoods + otherIncome - expenses),
            PeriodTransactionCount = period.Movements.Count + periodManual.Count
        };
    }

    private static IEnumerable<FinanceTransaction> FilterTransactions(
        IEnumerable<FinanceTransaction> transactions,
        DateTime? startDate,
        DateTime? endDate)
    {
        var query = transactions;
        if (startDate.HasValue)
        {
            var start = startDate.Value.Date;
            query = query.Where(t => t.TransactionDate >= start);
        }

        if (endDate.HasValue)
        {
            var endExclusive = endDate.Value.Date.AddDays(1);
            query = query.Where(t => t.TransactionDate < endExclusive);
        }

        return query;
    }

    private static decimal NetAmount(FinanceTransaction transaction)
    {
        return transaction.Type == FinanceTransactionType.Gelir
            ? transaction.Amount
            : -transaction.Amount;
    }

    private static void NormalizeAndValidate(FinanceTransaction transaction)
    {
        ValueRules.Money(transaction.Amount, "İşlem tutarı");
        if (!Enum.IsDefined(transaction.Type))
        {
            throw new ArgumentException("Geçersiz muhasebe işlem türü.");
        }

        if (!Enum.IsDefined(transaction.AccountType))
        {
            throw new ArgumentException("Geçersiz hesap türü.");
        }

        if (transaction.Amount <= 0)
        {
            throw new ArgumentException("Tutar sıfırdan büyük olmalıdır.");
        }

        var category = transaction.Category?.Trim();
        if (string.IsNullOrWhiteSpace(category))
        {
            throw new ArgumentException("Kategori boş olamaz.");
        }

        if (category.Length > 100)
        {
            throw new ArgumentException("Kategori 100 karakterden uzun olamaz.");
        }

        var description = string.IsNullOrWhiteSpace(transaction.Description)
            ? null
            : transaction.Description.Trim();
        if (description is { Length: > 500 })
        {
            throw new ArgumentException("Açıklama 500 karakterden uzun olamaz.");
        }

        var documentNumber = string.IsNullOrWhiteSpace(transaction.DocumentNumber)
            ? null
            : transaction.DocumentNumber.Trim();
        if (documentNumber is { Length: > 100 })
        {
            throw new ArgumentException("Belge numarası 100 karakterden uzun olamaz.");
        }

        if (transaction.TransactionDate == default)
        {
            throw new ArgumentException("İşlem tarihi seçilmelidir.");
        }

        transaction.Category = category;
        transaction.Description = description;
        transaction.DocumentNumber = documentNumber;
        transaction.Amount = Round(transaction.Amount);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2);

    private async Task EnsureEditableAsync(FinanceTransaction transaction, bool becomesCash = false)
    {
        var sessions = await _uow.CashRegisterSessions.GetAllAsync();
        if ((transaction.AccountType == FinanceAccountType.Kasa || becomesCash) && sessions.Any(s =>
            s.ClosedAt.HasValue && transaction.CreatedAt >= s.OpenedAt && transaction.CreatedAt <= s.ClosedAt.Value))
            throw new InvalidOperationException("Kapanmış kasaya ait hareket değiştirilemez. Gerekçeli yeni bir düzeltme kaydı ekleyin.");
    }
}
