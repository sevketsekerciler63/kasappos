namespace KasapPOS.Core;

// Append-only line snapshots. OperationId groups the lines of one refund.
// CreatedAt is an import/audit timestamp; never substitute it for OccurredAt.
public class SaleRefund : BaseEntity
{
    public int SaleId { get; set; }
    public virtual Sale Sale { get; set; } = null!;
    public int? SaleItemId { get; set; }
    public string OperationId { get; set; } = string.Empty;
    public DateTime? OccurredAt { get; set; }
    public bool IsLegacy { get; set; }
    public SaleStatus Kind { get; set; }
    public int? ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public decimal Amount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal CostAmount { get; set; }
    public string Username { get; set; } = string.Empty;
    public string? Reason { get; set; }
}
