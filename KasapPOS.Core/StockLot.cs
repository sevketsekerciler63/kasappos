namespace KasapPOS.Core;

public class LotReceiptInfo
{
    public string? LotNumber { get; set; }
    public DateTime? ProductionDate { get; set; }
    public DateTime? ExpiresOn { get; set; }
    public void Validate()
    {
        if (LotNumber?.Trim().Length > 80) throw new ArgumentException("Parti numarası en fazla 80 karakter olabilir.");
        if (ProductionDate.HasValue && ExpiresOn.HasValue && ProductionDate.Value.Date > ExpiresOn.Value.Date)
            throw new ArgumentException("Son tüketim tarihi üretim tarihinden önce olamaz.");
    }
}

public class StockLot : BaseEntity
{
    public int ProductId { get; set; }
    public virtual Product Product { get; set; } = null!;
    public string LotNumber { get; set; } = string.Empty;
    public DateTime? ProductionDate { get; set; }
    public DateTime? ExpiresOn { get; set; }
    public decimal ReceivedQuantity { get; set; }
    public decimal RemainingQuantity { get; set; }
    public bool IsOnHold { get; set; }
    public string? HoldReason { get; set; }
    public string SourceType { get; set; } = string.Empty;
    public int? SourceId { get; set; }
    public int? SourceLineId { get; set; }
    public int? ParentLotId { get; set; }
    public virtual StockLot? ParentLot { get; set; }
}

public class StockLotEntry : BaseEntity
{
    public int StockLotId { get; set; }
    public virtual StockLot StockLot { get; set; } = null!;
    public decimal Quantity { get; set; }
    public string Kind { get; set; } = string.Empty;
    public int? StockMovementId { get; set; }
    public virtual StockMovement? StockMovement { get; set; }
    public int? SaleItemId { get; set; }
    public int? ReturnOfEntryId { get; set; }
    public DateTime OccurredAt { get; set; }
}

public sealed record ProductLotAvailability(decimal Quantity, decimal UnknownExpiryQuantity);

public static class StockLotRules
{
    public static bool IsSellable(StockLot lot, DateTime day) => !lot.IsOnHold && lot.RemainingQuantity > 0 &&
        (!lot.ExpiresOn.HasValue || lot.ExpiresOn.Value.Date >= day.Date);

    public static IReadOnlyList<StockLot> ForSource(IReadOnlyList<StockLot> lots, string sourceType, int? sourceId, int? lineId = null)
    {
        var roots = lots.Where(l => l.SourceType == sourceType && (lineId.HasValue ? l.SourceLineId == lineId : l.SourceId == sourceId)).ToList();
        if (roots.Count == 0) roots = lots.Where(l => l.SourceType is "LegacyOpening" or "Opening" or "LegacyRecovery").ToList();
        var selected = roots.ToHashSet(); var ids = roots.Where(l => l.Id > 0).Select(l => l.Id).ToHashSet();
        bool changed;
        do
        {
            changed = false;
            foreach (var lot in lots.Where(l => (l.ParentLotId.HasValue && l.ParentLotId > 0 && ids.Contains(l.ParentLotId.Value)) ||
                (l.ParentLot != null && selected.Contains(l.ParentLot))))
            {
                changed |= selected.Add(lot); if (lot.Id > 0) ids.Add(lot.Id);
            }
        } while (changed);
        return lots.Where(selected.Contains).ToList();
    }
}

public static class LabelStockRules
{
    public static DateTime Validate(Product product, StockLot? lot, decimal quantity, int copies, DateTime today)
    {
        ValueRules.Quantity(product.Unit, quantity);
        if (lot == null || lot.Id <= 0 || lot.ProductId != product.Id) throw new ArgumentException("Etiket için bir stok partisi seçin.");
        if (!StockLotRules.IsSellable(lot, today)) throw new ArgumentException("Kontrol bekleyen veya süresi geçmiş partiden etiket basılamaz.");
        if (!lot.ExpiresOn.HasValue) throw new ArgumentException("Partinin STT'si bilinmiyor. Raf ömründen tarih tahmin edilmez.");
        if (copies < 1 || copies > 200 || quantity * copies > lot.RemainingQuantity)
            throw new ArgumentException("Toplam etiket miktarı seçilen partinin kalan miktarını aşamaz.");
        return lot.ExpiresOn.Value.Date;
    }
}
