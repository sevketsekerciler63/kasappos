namespace KasapPOS.Core;

public sealed record SalePeriodMovement(Sale Sale, DateTime? Date, string Kind, string OperationId,
    decimal Amount, decimal Tax, decimal Cost, IReadOnlyList<SaleReportLine> Lines);

public sealed class SalePeriodReport
{
    public IReadOnlyList<SalePeriodMovement> Movements { get; }
    public int SalesCount => Movements.Count(m => m.Kind == "Satış");
    public int RefundCount => Movements.Count(m => m.Kind != "Satış" && m.Date.HasValue);
    public decimal Revenue => Movements.Sum(m => m.Amount);
    public decimal Tax => Movements.Sum(m => m.Tax);
    public decimal Cost => Movements.Sum(m => m.Cost);
    public decimal Discount => Movements.Where(m => m.Kind == "Satış").Sum(m => m.Sale.DiscountAmount);
    public decimal UndatedRefundAmount { get; }
    public int UndatedRefundCount { get; }
    public decimal UnallocatedRefundAmount { get; }
    public int InconsistentRefundCount { get; }
    public IEnumerable<SaleReportLine> Lines => Movements.SelectMany(m => m.Lines);
    public string HistoryWarning => (UndatedRefundCount == 0 ? "" :
        $"{UndatedRefundCount} eski satışın {UndatedRefundAmount:N2} ₺ iadesinin tarihi bilinmiyor. " +
        "Bu iadeler tarihli dönemlere dağıtılmadı; yalnız tüm zamanlar toplamına dahildir.") +
        (UnallocatedRefundAmount == 0 ? "" :
        $" {UnallocatedRefundAmount:N2} ₺ eski iadenin ürün/KDV/maliyet dağılımı bilinmiyor; tüm zamanlar kırılımları eksik olabilir. Mutabakat gerekir.") +
        (InconsistentRefundCount == 0 ? "" :
        $" {InconsistentRefundCount} fişte iade kayıtları ve fiş sayaçları uyuşmuyor. Kayıtlar silinmedi; veri mutabakatı gerekir.");

    public SalePeriodReport(IEnumerable<Sale> sales, DateTime? start, DateTime? end)
    {
        if (start.HasValue && end.HasValue && start.Value.Date > end.Value.Date)
            throw new ArgumentException("Başlangıç tarihi bitiş tarihinden sonra olamaz.");
        var all = sales.Where(s => !s.IsDeleted).ToList();
        var movements = new List<SalePeriodMovement>();
        var undated = new List<SaleRefund>();
        var inconsistent = 0;
        foreach (var sale in all)
        {
            if (InPeriod(sale.SaleDate, start, end))
            {
                var original = SaleReportLines.Original(sale);
                movements.Add(new(sale, sale.SaleDate, "Satış", $"sale-{sale.Id}", sale.TotalAmount,
                    sale.TaxAmount, original.Sum(line => line.Cost), original));
            }
            // Read-time fallback also makes a restored legacy file explicit before its next initialization.
            var refunds = sale.Refunds.Where(r => !r.IsDeleted).Concat(SaleRefundHistory.LegacyBaseline(sale)).ToList();
            var expectedAmount = sale.Status is SaleStatus.IadeEdildi or SaleStatus.IptalEdildi ? sale.TotalAmount : sale.RefundedAmount;
            if (refunds.Sum(r => r.Amount) != expectedAmount || sale.Items.Any(item =>
                refunds.Where(r => r.SaleItemId == item.Id).Sum(r => r.Quantity) >
                (sale.Status is SaleStatus.IadeEdildi or SaleStatus.IptalEdildi ? item.Quantity : item.RefundedQuantity))) inconsistent++;
            undated.AddRange(refunds.Where(r => !r.OccurredAt.HasValue));
            foreach (var group in refunds.Where(r => InPeriod(r.OccurredAt, start, end))
                         .GroupBy(r => r.OperationId))
            {
                var lines = group.Select(r => new SaleReportLine(r.ProductId ?? 0, r.ProductName, r.Unit,
                    -r.Quantity, -r.Amount, -r.TaxAmount, -r.CostAmount, r.SaleItemId ?? 0)).ToList();
                movements.Add(new(sale, group.First().OccurredAt,
                    !group.First().OccurredAt.HasValue ? "Eski iade toplamı" :
                    group.First().Kind == SaleStatus.IptalEdildi ? "İptal" : "İade", group.Key,
                    lines.Sum(l => l.Revenue), lines.Sum(l => l.Tax), lines.Sum(l => l.Cost), lines));
            }
        }
        UndatedRefundAmount = undated.Sum(r => r.Amount);
        UndatedRefundCount = undated.Select(r => r.SaleId).Distinct().Count();
        UnallocatedRefundAmount = undated.Where(r => !r.SaleItemId.HasValue).Sum(r => r.Amount);
        InconsistentRefundCount = inconsistent;
        Movements = movements.OrderByDescending(m => m.Date).ThenBy(m => m.OperationId).ToList();
    }

    private static bool InPeriod(DateTime? date, DateTime? start, DateTime? end) =>
        date.HasValue ? (!start.HasValue || date.Value >= start.Value.Date) &&
                        (!end.HasValue || date.Value < end.Value.Date.AddDays(1))
            : !start.HasValue && !end.HasValue;
}
