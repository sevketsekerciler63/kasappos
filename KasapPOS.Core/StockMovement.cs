namespace KasapPOS.Core;

public class StockMovement : BaseEntity
{
    private static long _sequence;
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public long PendingOrder { get; } = Interlocked.Increment(ref _sequence);
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public LotReceiptInfo? LotInfo { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public int? SaleItemIdHint { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public int? SourceLineIdHint { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public int? TargetLotIdHint { get; set; }
    public int ProductId { get; set; }
    public virtual Product Product { get; set; } = null!;
    public StockMovementType MovementType { get; set; }
    public decimal Quantity { get; set; }
    public decimal StockBefore { get; set; }
    public decimal StockAfter { get; set; }
    public string? ReferenceType { get; set; } // "Sale", "Manual", "Return"
    public int? ReferenceId { get; set; }
    public string? Notes { get; set; }
    public DateTime MovementDate { get; set; } = DateTime.Now;
}
