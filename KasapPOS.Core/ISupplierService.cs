namespace KasapPOS.Core;

public interface ISupplierService
{
    Task<IEnumerable<Supplier>> GetAllSuppliersAsync();
    Task<Supplier?> GetSupplierByIdAsync(int id);
    Task<Supplier> CreateSupplierAsync(Supplier supplier);
    Task<Supplier> UpdateSupplierAsync(Supplier supplier);
    Task DeleteSupplierAsync(int id);
    Task<IEnumerable<SupplierTransaction>> GetSupplierTransactionsAsync(int supplierId);
    Task<IEnumerable<PurchaseInvoice>> GetSupplierInvoicesAsync(int supplierId);
    Task RecordPaymentAsync(int supplierId, decimal amount, PaymentMethod method, string? notes = null, string? requestId = null);

    Task<PurchaseInvoice> CreatePurchaseInvoiceAsync(
        PurchaseInvoice invoice,
        IEnumerable<PurchaseInvoiceLineInput> lines,
        int? userId = null, string? requestId = null);
    Task<PurchaseInvoice?> GetPurchaseInvoiceByIdAsync(int id);
    Task<IEnumerable<PurchaseInvoice>> GetPurchaseInvoicesAsync(
        DateTime? startDate,
        DateTime? endDate,
        int? supplierId = null,
        PurchaseInvoiceStatus? status = null);
    Task CancelPurchaseInvoiceAsync(int invoiceId, string? reason = null);
}

public class PurchaseInvoiceLineInput
{
    public string? LotNumber { get; set; }
    public DateTime? ProductionDate { get; set; }
    public DateTime? ExpiresOn { get; set; }
    public int ProductId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal VatRate { get; set; }
}
