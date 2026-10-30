namespace KasapPOS.Core;

public class FinanceTransaction : BaseEntity
{
    public FinanceTransactionType Type { get; set; } = FinanceTransactionType.Gider;
    public FinanceAccountType AccountType { get; set; } = FinanceAccountType.Kasa;
    public string Category { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTime TransactionDate { get; set; } = DateTime.Now;
    public string? Description { get; set; }
    public string? DocumentNumber { get; set; }
    public bool IncludeInProfit { get; set; } = true;
    public int? UserId { get; set; }
    public virtual User? User { get; set; }
}
