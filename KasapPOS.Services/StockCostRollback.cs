using KasapPOS.Core;

namespace KasapPOS.Services;

internal static class StockCostRollback
{
    public static async Task<decimal> CalculateAsync(IUnitOfWork uow, Product product,
        decimal stockBefore, decimal quantity, decimal removedCost, decimal previousStock,
        decimal previousPrice, string referenceType, int referenceId)
    {
        var remaining = Math.Round(stockBefore - quantity, 4);
        var receipt = await uow.StockMovements.FindAsync(m => m.ProductId == product.Id &&
            m.ReferenceType == referenceType && m.ReferenceId == referenceId);
        var later = receipt == null ? null : await uow.StockMovements.FindAsync(m =>
            m.ProductId == product.Id && m.Id > receipt.Id);
        var originalStock = previousStock + quantity;
        var originalPrice = originalStock > 0
            ? Math.Round((previousStock * previousPrice + removedCost) / originalStock, 4) : 0;
        // Only a receipt with no subsequent movement can restore its exact snapshot.
        if (receipt != null && later == null && remaining == previousStock && product.PurchasePrice == originalPrice)
            return Math.Round(previousPrice, 4);
        var value = Math.Max(0m, Math.Round(stockBefore * product.PurchasePrice - removedCost, 4));
        return remaining > 0 ? Math.Round(value / remaining, 4) : 0m;
    }
}
