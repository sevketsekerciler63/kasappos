using KasapPOS.Core;

namespace KasapPOS.Services;

public class CustomerService : ICustomerService
{
    private readonly IUnitOfWork _uow;

    public CustomerService(IUnitOfWork uow)
    {
        _uow = uow;
    }

    public async Task<IEnumerable<Customer>> GetAllCustomersAsync()
    {
        var customers = await _uow.Customers.GetAllAsync();
        return customers.OrderBy(c => c.Name).ToList();
    }

    public async Task<Customer?> GetCustomerByIdAsync(int id)
    {
        return await _uow.Customers.GetByIdAsync(id);
    }

    public async Task<Customer> CreateCustomerAsync(Customer customer)
    {
        ValidateCustomer(customer);

        customer.Name = customer.Name.Trim();
        customer.Phone = NormalizeOptional(customer.Phone);
        customer.Email = NormalizeOptional(customer.Email);
        customer.Address = NormalizeOptional(customer.Address);
        customer.TotalDebt = 0;

        var added = await _uow.Customers.AddAsync(customer);
        await _uow.SaveChangesAsync();
        return added;
    }

    public async Task<Customer> UpdateCustomerAsync(Customer customer)
    {
        ValidateCustomer(customer);

        var existing = await _uow.Customers.GetByIdAsync(customer.Id);
        if (existing == null)
        {
            throw new KeyNotFoundException("Müşteri bulunamadı.");
        }

        existing.Name = customer.Name.Trim();
        existing.Phone = NormalizeOptional(customer.Phone);
        existing.Email = NormalizeOptional(customer.Email);
        existing.Address = NormalizeOptional(customer.Address);
        existing.IsActive = customer.IsActive;

        var updated = await _uow.Customers.UpdateAsync(existing);
        await _uow.SaveChangesAsync();
        return updated;
    }

    public async Task DeleteCustomerAsync(int id)
    {
        var customer = await _uow.Customers.GetByIdAsync(id);
        if (customer == null)
        {
            throw new KeyNotFoundException("Müşteri bulunamadı.");
        }

        if (customer.TotalDebt > 0)
        {
            throw new InvalidOperationException(
                $"Borcu bulunan müşteri silinemez. Mevcut borç: {customer.TotalDebt:N2} ₺.");
        }

        if (customer.TotalDebt < 0)
        {
            throw new InvalidOperationException(
                $"Müşteriye ödenecek alacak bulunuyor. Mevcut alacak: {Math.Abs(customer.TotalDebt):N2} ₺.");
        }

        await _uow.Customers.DeleteAsync(id);
        await _uow.SaveChangesAsync();
    }

    public async Task<IEnumerable<Sale>> GetCustomerSalesAsync(int customerId)
    {
        var sales = await _uow.Sales.GetAllAsync(s => s.Customer, s => s.Items, s => s.Payments);
        return sales
            .Where(s => s.CustomerId == customerId)
            .OrderByDescending(s => s.SaleDate)
            .ToList();
    }

    public async Task<IEnumerable<CustomerTransaction>> GetCustomerTransactionsAsync(int customerId)
    {
        var transactions = await _uow.CustomerTransactions.GetAllAsync(t => t.Sale, t => t.Payment);
        return transactions
            .Where(t => t.CustomerId == customerId)
            .OrderByDescending(t => t.TransactionDate)
            .ThenByDescending(t => t.Id)
            .ToList();
    }

    public Task AddDebtAsync(int customerId, decimal amount, string? requestId = null) =>
        ApplyMoneyAsync(customerId, amount, PaymentMethod.Nakit, null, CustomerTransactionType.Borc, requestId);

    public Task RecordPaymentAsync(int customerId, decimal amount) =>
        RecordPaymentAsync(customerId, amount, PaymentMethod.Nakit);

    public Task RecordPaymentAsync(int customerId, decimal amount, PaymentMethod method,
        string? notes = null, string? requestId = null) =>
        ApplyMoneyAsync(customerId, amount, method, notes, CustomerTransactionType.Tahsilat, requestId);

    public Task PayCustomerCreditAsync(int customerId, decimal amount, PaymentMethod method,
        string? notes = null, string? requestId = null) =>
        ApplyMoneyAsync(customerId, amount, method, notes, CustomerTransactionType.AlacakOdeme, requestId);

    private async Task ApplyMoneyAsync(int customerId, decimal amount, PaymentMethod method,
        string? notes, CustomerTransactionType type, string? requestId)
    {
        ValueRules.Money(amount, "Cari işlem tutarı");
        if (method is not (PaymentMethod.Nakit or PaymentMethod.Kart))
            throw new ArgumentException("Cari işlem yalnızca nakit veya kart ile yapılabilir.");
        var description = NormalizeOptional(notes) ?? (type switch
        {
            CustomerTransactionType.Borc => "Manuel borç kaydı",
            CustomerTransactionType.Tahsilat => "Cari hesap tahsilatı",
            _ => "Cari alacak ödemesi"
        });
        await OperationGuard.RunAsync(_uow, requestId, "Customer." + type,
            () => OperationRequest.Fingerprint(customerId, amount, method, description), async () =>
        {
            var customer = await _uow.Customers.GetFreshByIdAsync(customerId)
                ?? throw new KeyNotFoundException("Müşteri bulunamadı.");
            if (type == CustomerTransactionType.Tahsilat && (customer.TotalDebt <= 0 || amount > customer.TotalDebt))
                throw new InvalidOperationException($"Tahsilat mevcut borcu aşamaz. Borç: {customer.TotalDebt:N2} ₺.");
            if (type == CustomerTransactionType.AlacakOdeme && (customer.TotalDebt >= 0 || amount > -customer.TotalDebt))
                throw new InvalidOperationException($"Ödeme müşteri alacağını aşamaz. Alacak: {Math.Max(0, -customer.TotalDebt):N2} ₺.");

            Payment? payment = null;
            if (type != CustomerTransactionType.Borc)
            {
                payment = await _uow.Payments.AddAsync(new Payment
                {
                    CustomerId = customerId, Amount = type == CustomerTransactionType.Tahsilat ? amount : -amount,
                    Method = method, PaymentDate = DateTime.Now,
                    IsRefund = type == CustomerTransactionType.AlacakOdeme, Notes = description
                });
                await _uow.SaveChangesAsync();
            }
            var delta = type == CustomerTransactionType.Tahsilat ? -amount : amount;
            customer.TotalDebt = Math.Round(customer.TotalDebt + delta, 2);
            await _uow.Customers.UpdateAsync(customer);
            var entry = await _uow.CustomerTransactions.AddAsync(new CustomerTransaction
            {
                CustomerId = customerId, PaymentId = payment?.Id, Type = type, Amount = delta,
                TransactionDate = DateTime.Now, Description = description
            });
            await _uow.SaveChangesAsync();
            await new AuditService(_uow).LogAsync("Cari " + type, "Müşteri", customerId, description, amount);
            return entry;
        }, id => _uow.CustomerTransactions.GetHistoricalByIdAsync(id));
    }

    private static void ValidateCustomer(Customer customer)
    {
        if (string.IsNullOrWhiteSpace(customer.Name))
        {
            throw new ArgumentException("Müşteri adı boş olamaz.");
        }

        if (customer.Name.Trim().Length > 150)
        {
            throw new ArgumentException("Müşteri adı 150 karakterden uzun olamaz.");
        }
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
