namespace KasapPOS.Core;

public static class SaleRefundHistory
{
    public static IReadOnlyList<SaleRefund> LegacyBaseline(Sale sale)
    {
        var recorded = sale.Refunds.Where(r => !r.IsDeleted).ToList();
        var full = sale.Status is SaleStatus.IadeEdildi or SaleStatus.IptalEdildi;
        if (!full && sale.RefundedAmount == 0 && sale.Items.All(i => i.RefundedQuantity == 0 && i.RefundedAmount == 0))
            return Array.Empty<SaleRefund>();

        var lines = new List<SaleRefund>();
        var operation = "legacy-" + Guid.NewGuid().ToString("N");
        foreach (var original in SaleReportLines.Original(sale))
        {
            var item = sale.Items.Single(i => i.Id == original.SaleItemId);
            var itemRecorded = recorded.Where(r => r.SaleItemId == item.Id).ToList();
            var expectedQuantity = full ? item.Quantity : item.RefundedQuantity;
            var expectedAmount = full ? original.Revenue : item.RefundedAmount;
            var quantity = Math.Max(0m, expectedQuantity - itemRecorded.Sum(r => r.Quantity));
            var amount = Math.Max(0m, expectedAmount - itemRecorded.Sum(r => r.Amount));
            if (quantity == 0 && amount == 0) continue;
            var row = NewLegacy(sale);
            row.OperationId = operation;
            row.SaleItemId = item.Id;
            row.ProductId = item.ProductId;
            row.ProductName = original.Name;
            row.Unit = original.Unit;
            row.Quantity = quantity;
            row.Amount = amount;
            row.TaxAmount = Math.Max(0m, original.Tax - (original.Revenue > 0
                ? Math.Round(original.Tax * Math.Clamp((original.Revenue - expectedAmount) / original.Revenue, 0m, 1m), 2) : 0m) - itemRecorded.Sum(r => r.TaxAmount));
            row.CostAmount = Math.Max(0m, original.Cost - (original.Quantity > 0
                ? Math.Round(original.Cost * Math.Clamp((original.Quantity - expectedQuantity) / original.Quantity, 0m, 1m), 2) : 0m) - itemRecorded.Sum(r => r.CostAmount));
            lines.Add(row);
        }
        var total = full ? sale.TotalAmount : sale.RefundedAmount;
        if (total > recorded.Sum(row => row.Amount) + lines.Sum(line => line.Amount))
        {
            var unallocated = NewLegacy(sale);
            unallocated.OperationId = operation;
            unallocated.ProductName = "Dağıtılamayan eski iade";
            unallocated.Amount = total - recorded.Sum(row => row.Amount) - lines.Sum(line => line.Amount);
            lines.Add(unallocated);
        }
        return lines;
    }

    private static SaleRefund NewLegacy(Sale sale) => new()
    {
        SaleId = sale.Id,
        OperationId = $"legacy-{sale.Id}",
        OccurredAt = null,
        IsLegacy = true,
        Kind = sale.Status,
        Username = "Bilinmiyor",
        Reason = "Eski sürüm iade toplamı; işlem tarihi bilinmiyor."
    };
}
