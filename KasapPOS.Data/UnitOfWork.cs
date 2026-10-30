using KasapPOS.Core;
using Microsoft.EntityFrameworkCore;

namespace KasapPOS.Data;

public class UnitOfWork : IUnitOfWork
{
    private readonly AppDbContext _context;
    public IRepository<StockReceiptBatch> StockReceiptBatches { get; }
    public IRepository<StockLot> StockLots { get; }
    public IRepository<StockLotEntry> StockLotEntries { get; }
    public IRepository<OperationReceipt> OperationReceipts { get; }
    public IRepository<Product> Products { get; }
    public IRepository<Category> Categories { get; }
    public IRepository<Customer> Customers { get; }
    public IRepository<Sale> Sales { get; }
    public IRepository<SaleItem> SaleItems { get; }
    public IRepository<SaleRefund> SaleRefunds { get; }
    public IRepository<Payment> Payments { get; }
    public IRepository<StockMovement> StockMovements { get; }
    public IRepository<User> Users { get; }
    public IRepository<CustomerTransaction> CustomerTransactions { get; }
    public IRepository<AppSetting> AppSettings { get; }
    public IRepository<CarcassBatch> CarcassBatches { get; }
    public IRepository<CarcassCut> CarcassCuts { get; }
    public IRepository<FinanceTransaction> FinanceTransactions { get; }
    public IRepository<Supplier> Suppliers { get; }
    public IRepository<PurchaseInvoice> PurchaseInvoices { get; }
    public IRepository<PurchaseInvoiceItem> PurchaseInvoiceItems { get; }
    public IRepository<SupplierTransaction> SupplierTransactions { get; }
    public IRepository<AuditLog> AuditLogs { get; }
    public IRepository<CashRegisterSession> CashRegisterSessions { get; }

    public UnitOfWork(AppDbContext context)
    {
        _context = context;
        StockReceiptBatches = new Repository<StockReceiptBatch>(context);
        StockLots = new Repository<StockLot>(context);
        StockLotEntries = new Repository<StockLotEntry>(context);
        OperationReceipts = new Repository<OperationReceipt>(context);
        Products = new Repository<Product>(context);
        Categories = new Repository<Category>(context);
        Customers = new Repository<Customer>(context);
        Sales = new Repository<Sale>(context);
        SaleItems = new Repository<SaleItem>(context);
        SaleRefunds = new Repository<SaleRefund>(context);
        Payments = new Repository<Payment>(context);
        StockMovements = new Repository<StockMovement>(context);
        Users = new Repository<User>(context);
        CustomerTransactions = new Repository<CustomerTransaction>(context);
        AppSettings = new Repository<AppSetting>(context);
        CarcassBatches = new Repository<CarcassBatch>(context);
        CarcassCuts = new Repository<CarcassCut>(context);
        FinanceTransactions = new Repository<FinanceTransaction>(context);
        Suppliers = new Repository<Supplier>(context);
        PurchaseInvoices = new Repository<PurchaseInvoice>(context);
        PurchaseInvoiceItems = new Repository<PurchaseInvoiceItem>(context);
        SupplierTransactions = new Repository<SupplierTransaction>(context);
        AuditLogs = new Repository<AuditLog>(context);
        CashRegisterSessions = new Repository<CashRegisterSession>(context);
    }

    public async Task<int> SaveChangesAsync()
    {
        return await _context.SaveChangesAsync();
    }

    public async Task ExecuteInTransactionAsync(Func<Task> operation)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            await operation();
            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            _context.ChangeTracker.Clear();
            throw;
        }
    }

    public void Dispose()
    {
        _context.Dispose();
    }
}
