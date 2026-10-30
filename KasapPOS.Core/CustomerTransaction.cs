namespace KasapPOS.Core;

public class CustomerTransaction : BaseEntity
{
    public int CustomerId { get; set; }
    public virtual Customer Customer { get; set; } = null!;
    public int? SaleId { get; set; }
    public virtual Sale? Sale { get; set; }
    public int? PaymentId { get; set; }
    public virtual Payment? Payment { get; set; }
    public CustomerTransactionType Type { get; set; }
    /// <summary>
    /// Pozitif değer borcu artırır, negatif değer borcu azaltır.
    /// </summary>
    public decimal Amount { get; set; }
    public DateTime TransactionDate { get; set; } = DateTime.Now;
    public string? Description { get; set; }
}
