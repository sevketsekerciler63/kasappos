namespace KasapPOS.Core;

public class PurchaseInvoice : BaseEntity
{
    public string InvoiceNumber { get; set; } = string.Empty;
    public int SupplierId { get; set; }
    public virtual Supplier Supplier { get; set; } = null!;
    public DateTime InvoiceDate { get; set; } = DateTime.Now;
    /// <summary>KDV hariç ara toplam.</summary>
    public decimal Subtotal { get; set; }
    public decimal VatAmount { get; set; }
    public decimal TotalAmount { get; set; }
    /// <summary>Fatura kaydı sırasında yapılan peşin ödeme.</summary>
    public decimal PaidAmount { get; set; }
    public PaymentMethod? PaymentMethod { get; set; }
    public PurchaseInvoiceStatus Status { get; set; } = PurchaseInvoiceStatus.Tamamlandi;
    public string? Notes { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
    public int? UserId { get; set; }
    public virtual User? User { get; set; }
    public virtual ICollection<PurchaseInvoiceItem> Items { get; set; } = new List<PurchaseInvoiceItem>();
}
