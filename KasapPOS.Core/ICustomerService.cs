namespace KasapPOS.Core;

public interface ICustomerService
{
    Task<IEnumerable<Customer>> GetAllCustomersAsync();
    Task<Customer?> GetCustomerByIdAsync(int id);
    Task<Customer> CreateCustomerAsync(Customer customer);
    Task<Customer> UpdateCustomerAsync(Customer customer);
    Task DeleteCustomerAsync(int id);
    Task<IEnumerable<Sale>> GetCustomerSalesAsync(int customerId);
    Task<IEnumerable<CustomerTransaction>> GetCustomerTransactionsAsync(int customerId);
    Task AddDebtAsync(int customerId, decimal amount, string? requestId = null);
    Task RecordPaymentAsync(int customerId, decimal amount);
    Task RecordPaymentAsync(int customerId, decimal amount, PaymentMethod method, string? notes = null, string? requestId = null);
    Task PayCustomerCreditAsync(int customerId, decimal amount, PaymentMethod method, string? notes = null, string? requestId = null);
}
