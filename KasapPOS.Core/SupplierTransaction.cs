namespace KasapPOS.Core;

public class SupplierTransaction : BaseEntity
{
    public int SupplierId { get; set; }
    public virtual Supplier Supplier { get; set; } = null!;
    public int? PurchaseInvoiceId { get; set; }
    public virtual PurchaseInvoice? PurchaseInvoice { get; set; }
    public SupplierTransactionType Type { get; set; }
    /// <summary>
    /// Pozitif değer tedarikçiye borcu artırır, negatif değer azaltır.
    /// Ödeme ve iadelerde mutlak değer kasa/banka hareketi olarak kullanılır.
    /// </summary>
    public decimal Amount { get; set; }
    public DateTime TransactionDate { get; set; } = DateTime.Now;
    public PaymentMethod? PaymentMethod { get; set; }
    public string? Description { get; set; }
    public int? UserId { get; set; }
    public virtual User? User { get; set; }
}
