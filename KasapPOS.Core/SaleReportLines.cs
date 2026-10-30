namespace KasapPOS.Core;

public sealed record SaleReportLine(int ProductId, string Name, string Unit, decimal Quantity, decimal Revenue, decimal Tax,
    decimal Cost = 0m, int SaleItemId = 0);

public static class SaleReportLines
{
    public static IReadOnlyList<(SaleItem Item, decimal Amount)> Discounted(Sale sale)
    {
        var items = sale.Items.OrderBy(i => i.Id).ToList();
        var subtotal = items.Sum(i => i.TotalPrice);
        if (subtotal <= 0) return items.Select(i => (i, 0m)).ToList();
        var shares = items.Select(i => i.TotalPrice * sale.TotalAmount / subtotal).ToList();
        var amounts = shares.Select(value => decimal.Floor(value * 100m) / 100m).ToArray();
        var cents = (int)Math.Round((sale.TotalAmount - amounts.Sum()) * 100m);
        foreach (var index in Enumerable.Range(0, items.Count)
            .OrderByDescending(i => shares[i] - amounts[i]).ThenBy(i => items[i].Id).Take(cents))
            amounts[index] += 0.01m;
        return items.Select((item, index) => (item, amounts[index])).ToList();
    }

    public static IReadOnlyList<SaleReportLine> Net(Sale sale)
    {
        var result = new List<SaleReportLine>();
        var originals = Original(sale).ToDictionary(line => line.SaleItemId);
        foreach (var item in sale.Items)
        {
            var original = originals[item.Id];
            var remaining = Math.Max(0m, original.Revenue - item.RefundedAmount);
            var ratio = original.Revenue > 0 ? Math.Clamp(remaining / original.Revenue, 0m, 1m) : 0m;
            var quantityRatio = item.Quantity > 0 ? Math.Clamp((item.Quantity - item.RefundedQuantity) / item.Quantity, 0m, 1m) : 0m;
            result.Add(new(item.ProductId, item.ProductNameSnapshot, item.Unit ?? "",
                Math.Max(0m, item.Quantity - item.RefundedQuantity), remaining, Math.Round(original.Tax * ratio, 2),
                Math.Round(original.Cost * quantityRatio, 2), item.Id));
        }
        return result;
    }

    public static decimal NetTax(Sale sale) => Net(sale).Sum(i => i.Tax);

    public static IReadOnlyList<SaleReportLine> Original(Sale sale)
    {
        var discounted = Discounted(sale);
        var taxWeights = discounted.Select(line => Math.Max(0m, line.Item.VatAmount)).ToArray();
        if (taxWeights.Sum() == 0) taxWeights = discounted.Select(line => line.Amount).ToArray();
        var taxes = Allocate(sale.TaxAmount, taxWeights);
        return discounted.Select((line, index) => new SaleReportLine(line.Item.ProductId,
            line.Item.ProductNameSnapshot, line.Item.Unit ?? "", line.Item.Quantity, line.Amount, taxes[index],
            line.Item.CostAmount > 0 ? line.Item.CostAmount : Math.Round(line.Item.CostPrice * line.Item.Quantity, 2),
            line.Item.Id)).ToList();
    }

    private static decimal[] Allocate(decimal total, IReadOnlyList<decimal> weights)
    {
        var sum = weights.Sum();
        if (sum <= 0) return new decimal[weights.Count];
        var shares = weights.Select(w => total * w / sum).ToArray();
        var amounts = shares.Select(value => decimal.Floor(value * 100m) / 100m).ToArray();
        var cents = (int)Math.Round((total - amounts.Sum()) * 100m);
        foreach (var index in Enumerable.Range(0, weights.Count)
            .OrderByDescending(i => shares[i] - amounts[i]).ThenBy(i => i).Take(cents)) amounts[index] += 0.01m;
        return amounts;
    }
}
