namespace KasapPOS.Core;

public class Sale : BaseEntity
{
    public string SaleNumber { get; set; } = string.Empty;
    public string? ClientRequestId { get; set; }
    public string? RequestFingerprint { get; set; }
    public DateTime SaleDate { get; set; } = DateTime.Now;
    public int? CustomerId { get; set; }
    public virtual Customer? Customer { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal DiscountAmount { get; set; } = 0;
    public decimal TaxAmount { get; set; } = 0;
    public decimal PaidAmount { get; set; } = 0;
    public decimal ChangeAmount { get; set; } = 0;
    public decimal RefundedAmount { get; set; } = 0;
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Nakit;
    public SaleStatus Status { get; set; } = SaleStatus.Tamamlandi;
    public string? Notes { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
    public virtual ICollection<SaleItem> Items { get; set; } = new List<SaleItem>();
    public virtual ICollection<Payment> Payments { get; set; } = new List<Payment>();
    public virtual ICollection<SaleRefund> Refunds { get; set; } = new List<SaleRefund>();
}
