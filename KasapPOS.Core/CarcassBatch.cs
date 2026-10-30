using System.ComponentModel.DataAnnotations.Schema;

namespace KasapPOS.Core;

/// <summary>
/// Karkas alımını ve parçalama işlemini temsil eder.
/// Brüt ağırlık ile parçalara ayrılan ağırlık arasındaki fark fire olarak kabul edilir.
/// </summary>
public class CarcassBatch : BaseEntity
{
    public string? LotNumber { get; set; }
    public DateTime? ProductionDate { get; set; }
    public DateTime? ExpiresOn { get; set; }

    // Null for historical/direct receipts. Never infer a link from names or amounts.
    public int? PurchaseInvoiceItemId { get; set; }
    public virtual PurchaseInvoiceItem? SourceInvoiceItem { get; set; }
    public int? SourceProductId { get; set; }
    public virtual Product? SourceProduct { get; set; }
    public string? SourceProductName { get; set; }
    public string? SourceInvoiceNumber { get; set; }

    public string BatchNumber { get; set; } = string.Empty;
    public DateTime EntryDate { get; set; } = DateTime.Now;
    public string CarcassType { get; set; } = string.Empty;
    public string? SupplierName { get; set; }
    public decimal GrossWeight { get; set; }
    public decimal PurchasePricePerKg { get; set; }
    public decimal TotalCost { get; set; }
    public string? Notes { get; set; }
    public bool IsCancelled { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancelReason { get; set; }

    public virtual ICollection<CarcassCut> Cuts { get; set; } = new List<CarcassCut>();

    [NotMapped]
    public decimal CutWeight => Cuts.Sum(c => c.Weight);

    [NotMapped]
    public decimal WasteWeight => Math.Max(0, GrossWeight - CutWeight);

    [NotMapped]
    public decimal YieldPercent => GrossWeight > 0
        ? Math.Round(CutWeight / GrossWeight * 100m, 2)
        : 0m;

    [NotMapped]
    public decimal CostPerKg => CutWeight > 0
        ? Math.Round(TotalCost / CutWeight, 4)
        : 0m;
}
