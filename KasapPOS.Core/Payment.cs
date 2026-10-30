namespace KasapPOS.Core;

public class Payment : BaseEntity
{
    public int? SaleId { get; set; }
    public virtual Sale? Sale { get; set; }
    public int? CustomerId { get; set; }
    public virtual Customer? Customer { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod Method { get; set; }
    public DateTime PaymentDate { get; set; } = DateTime.Now;
    public bool IsRefund { get; set; }
    public string? Notes { get; set; }
}
