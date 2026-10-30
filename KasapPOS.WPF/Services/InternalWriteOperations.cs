using KasapPOS.Core;

namespace KasapPOS.WPF.Services;

// Keep persistence separate from form cleanup so lost acknowledgements can be exercised.
public class InternalWriteOperations
{
    public virtual Task<StockEntryResult> ReceiveStockAsync(IEnumerable<StockEntryLine> lines, string? invoice, string? notes, int? userId, string key) =>
        ServiceLocator.RunAsync(uow => ServiceLocator.CreateStockService(uow).ReceiveStockAsync(lines, invoice, notes, userId, key));
    public virtual Task DisposeLotAsync(int lotId, decimal quantity, string reason, string requestId) =>
        ServiceLocator.RunAsync(uow => new KasapPOS.Services.StockLotService(uow).DisposeAsync(lotId, quantity, reason, requestId));
    public virtual Task CollectAsync(int id, decimal amount, PaymentMethod method, string key) =>
        ServiceLocator.RunAsync(async uow => await ServiceLocator.CreateCustomerService(uow)
            .RecordPaymentAsync(id, amount, method, "Cari hesap tahsilatı", key));
    public virtual Task PayCreditAsync(int id, decimal amount, PaymentMethod method, string key) =>
        ServiceLocator.RunAsync(async uow => await ServiceLocator.CreateCustomerService(uow)
            .PayCustomerCreditAsync(id, amount, method, "Cari alacak ödemesi", key));
    public virtual Task PaySupplierAsync(int id, decimal amount, PaymentMethod method, string key) =>
        ServiceLocator.RunAsync(async uow => await ServiceLocator.CreateSupplierService(uow)
            .RecordPaymentAsync(id, amount, method, "Tedarikçi ödemesi", key));
    public virtual Task<PurchaseInvoice> SaveInvoiceAsync(PurchaseInvoice invoice, IEnumerable<PurchaseInvoiceLineInput> lines, int? userId, string key) =>
        ServiceLocator.RunAsync(async uow => await ServiceLocator.CreateSupplierService(uow)
            .CreatePurchaseInvoiceAsync(invoice, lines, userId, key));
    public virtual Task<CarcassBatch> SaveBatchAsync(CarcassBatch batch, IEnumerable<CarcassCutInput> cuts, string key) =>
        ServiceLocator.RunAsync(async uow => await ServiceLocator.CreateCarcassService(uow).CreateBatchAsync(batch, cuts, key));
}
