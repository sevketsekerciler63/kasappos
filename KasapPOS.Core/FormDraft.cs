namespace KasapPOS.Core;

public class FormDraft : BaseEntity
{
    public string ScopeKey { get; set; } = string.Empty;
    public long Revision { get; set; }
    public int SchemaVersion { get; set; } = 1;
    public string? RequestId { get; set; }
    public string? PayloadJson { get; set; }
    public string? SubmittedIdentity { get; set; }
    public string? SubmittedScope { get; set; }
}
public class FormDraftArchive : BaseEntity
{
    public string ScopeKey { get; set; } = string.Empty;
    public long Revision { get; set; }
    public string PayloadJson { get; set; } = string.Empty;
    public string? RequestId { get; set; }
    public string Reason { get; set; } = string.Empty;
}
public class StockReceiptBatch : BaseEntity
{
    public string ReferenceNumber { get; set; } = string.Empty;
    public decimal TotalCost { get; set; }
    public decimal TotalQuantity { get; set; }
    public int LineCount { get; set; }
}
