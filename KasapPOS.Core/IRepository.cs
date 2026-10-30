using System.Linq.Expressions;

namespace KasapPOS.Core;

public interface IRepository<T> where T : BaseEntity
{
    Task<T?> GetByIdAsync(int id, params Expression<Func<T, object?>>[] includes);
    Task<T?> FindAsync(Expression<Func<T, bool>> predicate, params Expression<Func<T, object?>>[] includes);
    Task<IReadOnlyList<T>> ListReadOnlyAsync(Expression<Func<T, bool>> predicate, params Expression<Func<T, object?>>[] includes);
    Task<T?> GetFreshByIdAsync(int id);
    Task<T?> GetHistoricalByIdAsync(int id);
    Task<IEnumerable<T>> GetAllAsync(params Expression<Func<T, object?>>[] includes);
    Task<T> AddAsync(T entity);
    Task<T> UpdateAsync(T entity);
    Task DeleteAsync(int id);
    Task<bool> ExistsAsync(int id);
    Task SaveChangesAsync();
}

public interface IUnitOfWork : IDisposable
{
    IRepository<StockReceiptBatch> StockReceiptBatches { get; }
    IRepository<StockLot> StockLots { get; }
    IRepository<StockLotEntry> StockLotEntries { get; }
    IRepository<OperationReceipt> OperationReceipts { get; }
    IRepository<Product> Products { get; }
    IRepository<Category> Categories { get; }
    IRepository<Customer> Customers { get; }
    IRepository<Sale> Sales { get; }
    IRepository<SaleItem> SaleItems { get; }
    IRepository<SaleRefund> SaleRefunds { get; }
    IRepository<Payment> Payments { get; }
    IRepository<StockMovement> StockMovements { get; }
    IRepository<User> Users { get; }
    IRepository<CustomerTransaction> CustomerTransactions { get; }
    IRepository<AppSetting> AppSettings { get; }
    IRepository<CarcassBatch> CarcassBatches { get; }
    IRepository<CarcassCut> CarcassCuts { get; }
    IRepository<FinanceTransaction> FinanceTransactions { get; }
    IRepository<Supplier> Suppliers { get; }
    IRepository<PurchaseInvoice> PurchaseInvoices { get; }
    IRepository<PurchaseInvoiceItem> PurchaseInvoiceItems { get; }
    IRepository<SupplierTransaction> SupplierTransactions { get; }
    IRepository<AuditLog> AuditLogs { get; }
    IRepository<CashRegisterSession> CashRegisterSessions { get; }
    Task<int> SaveChangesAsync();

    /// <summary>
    /// Birden fazla SaveChanges çağrısını tek bir veritabanı işleminde toplar.
    /// Hata durumunda tüm değişiklikler geri alınır.
    /// </summary>
    Task ExecuteInTransactionAsync(Func<Task> operation);
}
