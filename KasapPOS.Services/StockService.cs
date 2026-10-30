using KasapPOS.Core;

namespace KasapPOS.Services;

public class StockService : IStockService
{
    private readonly IUnitOfWork _uow;

    public StockService(IUnitOfWork uow)
    {
        _uow = uow;
    }

    public async Task<StockEntryResult> ReceiveStockAsync(
        IEnumerable<StockEntryLine> lines,
        string? invoiceNumber,
        string? notes,
        int? userId = null, string? requestId = null)
    {
        AccessControl.RequireAdmin("Stok girişi");
        var lineList = lines?.ToList() ?? new List<StockEntryLine>();
        var batch = await OperationGuard.RunAsync(_uow, requestId, "StockReceipt",
            () => OperationRequest.Fingerprint(System.Text.Json.JsonSerializer.Serialize(new { invoiceNumber, notes, userId, Lines = lineList })),
            () => ReceiveCoreAsync(lineList, invoiceNumber, notes), id => _uow.StockReceiptBatches.GetByIdAsync(id));
        return new StockEntryResult { ReferenceNumber = batch.ReferenceNumber, TotalCost = batch.TotalCost, TotalQuantity = batch.TotalQuantity, LineCount = batch.LineCount };
    }

    private async Task<StockReceiptBatch> ReceiveCoreAsync(List<StockEntryLine> lineList, string? invoiceNumber, string? notes)
    {
        if (lineList.Count == 0)
        {
            throw new ArgumentException("Stok girişi için en az bir satır girilmelidir.");
        }

        if (lineList.Any(l => l.Quantity <= 0))
        {
            throw new ArgumentException("Stok giriş miktarı sıfırdan büyük olmalıdır.");
        }

        if (lineList.Any(l => l.UnitCost < 0))
        {
            throw new ArgumentException("Birim maliyet negatif olamaz.");
        }

        if (lineList.Any(l => l.UnitCost != Math.Round(l.UnitCost, 4)))
            throw new ArgumentException("Birim maliyet en fazla dört ondalık içermelidir.");
        var reference = string.IsNullOrWhiteSpace(invoiceNumber)
            ? $"AF{DateTime.Now:yyyyMMddHHmmss}{Random.Shared.Next(10, 99)}"
            : invoiceNumber.Trim();

        var result = new StockReceiptBatch { ReferenceNumber = reference };
        await _uow.StockReceiptBatches.AddAsync(result);
        await _uow.SaveChangesAsync();
        var grouped = lineList.GroupBy(l => l.ProductId).ToList();

        foreach (var group in grouped)
        {
            var product = await _uow.Products.GetFreshByIdAsync(group.Key);
            if (product == null || !product.IsActive)
            {
                throw new InvalidOperationException($"Ürün bulunamadı veya pasif: #{group.Key}");
            }

            var totalQuantity = group.Sum(l => l.Quantity);
            foreach (var line in group) ValueRules.Quantity(product.Unit, line.Quantity);
            var totalCost = group.Sum(l => l.Quantity * l.UnitCost);
            var unitCost = totalQuantity > 0 ? totalCost / totalQuantity : 0m;
            var stockBefore = product.StockQuantity;
            var newStock = stockBefore + totalQuantity;

            product.PurchasePrice = stockBefore > 0
                ? Math.Round(((stockBefore * product.PurchasePrice) + totalCost) / newStock, 4)
                : Math.Round(unitCost, 4);

            product.StockQuantity = newStock;
            await _uow.Products.UpdateAsync(product);

            var cursor = stockBefore;
            foreach (var line in group)
            {
                await _uow.StockMovements.AddAsync(new StockMovement
                {
                    ProductId = product.Id,
                    MovementType = StockMovementType.Giris,
                    Quantity = line.Quantity,
                    StockBefore = cursor,
                    StockAfter = cursor + line.Quantity,
                    LotInfo = new LotReceiptInfo { LotNumber = line.LotNumber, ProductionDate = line.ProductionDate, ExpiresOn = line.ExpiresOn },
                    ReferenceType = "StockReceipt",
                    ReferenceId = result.Id,
                    Notes = $"Hızlı stok girişi: {reference} - {notes}",
                    MovementDate = DateTime.Now
                });
                cursor += line.Quantity;
            }

            result.TotalCost += totalCost;
            result.TotalQuantity += totalQuantity;
            result.LineCount++;
        }

        await _uow.SaveChangesAsync();

        await new AuditService(_uow).LogAsync(
            "Stok Girişi",
            "Stok",
            result.Id,
            $"{result.LineCount} kalem | {result.TotalQuantity:N3} miktar | Fatura: {reference}" +
            (string.IsNullOrWhiteSpace(notes) ? string.Empty : $" | {notes.Trim()}"),
            result.TotalCost);

        return result;
    }
}
