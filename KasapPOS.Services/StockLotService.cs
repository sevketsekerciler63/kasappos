using KasapPOS.Core;

namespace KasapPOS.Services;

public class StockLotService(IUnitOfWork uow, TimeProvider? clock = null)
{
    private DateTime Today => (clock ?? TimeProvider.System).GetLocalNow().Date;
    public async Task<Dictionary<int, ProductLotAvailability>> GetAvailabilityAsync() =>
        (await uow.StockLots.ListReadOnlyAsync(l => true))
            .Where(l => StockLotRules.IsSellable(l, Today))
            .GroupBy(l => l.ProductId).ToDictionary(g => g.Key,
                g => new ProductLotAvailability(g.Sum(l => l.RemainingQuantity), g.Where(l => !l.ExpiresOn.HasValue).Sum(l => l.RemainingQuantity)));
    public async Task<Dictionary<int, decimal>> GetSellableStockAsync() =>
        (await GetAvailabilityAsync()).ToDictionary(row => row.Key, row => row.Value.Quantity);

    public async Task<IReadOnlyList<StockLot>> GetLotsAsync()
    {
        AccessControl.RequireAdmin("Parti stoklarını görüntüleme");
        return (await uow.StockLots.ListReadOnlyAsync(l => true, l => l.Product, l => l.ParentLot))
            .OrderBy(l => l.Product.Name).ThenBy(l => l.ExpiresOn ?? DateTime.MaxValue).ThenBy(l => l.Id).ToList();
    }
    public Task<IReadOnlyList<StockLotEntry>> GetEntriesAsync(int lotId)
    {
        AccessControl.RequireAdmin("Parti hareketlerini görüntüleme");
        return uow.StockLotEntries.ListReadOnlyAsync(e => e.StockLotId == lotId, e => e.StockMovement);
    }
    public async Task DisposeAsync(int lotId, decimal quantity, string reason, string? requestId = null)
    {
        AccessControl.RequireAdmin("Parti fire kaydı");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500)
            throw new ArgumentException("Fire / imha için bir açıklama girin (en fazla 500 karakter).");
        await OperationGuard.RunAsync(uow, requestId, "Lot.Disposal",
            () => OperationRequest.Fingerprint(lotId, quantity, reason.Trim()), async () =>
        {
            var lot = await uow.StockLots.GetFreshByIdAsync(lotId) ?? throw new InvalidOperationException("Parti bulunamadı.");
            var product = await uow.Products.GetFreshByIdAsync(lot.ProductId)
                ?? await uow.Products.GetHistoricalByIdAsync(lot.ProductId) ?? throw new InvalidOperationException("Ürün bulunamadı.");
            ValueRules.Quantity(product.Unit, quantity);
            if (quantity > lot.RemainingQuantity || quantity > product.StockQuantity)
                throw new InvalidOperationException("Fire miktarı seçilen partinin kalan miktarını aşamaz.");
            var before = product.StockQuantity;
            product.StockQuantity -= quantity;
            if (product.IsDeleted) { product.IsDeleted = false; product.IsActive = false; }
            await uow.Products.UpdateAsync(product);
            var movement = await uow.StockMovements.AddAsync(new StockMovement
            {
                ProductId = product.Id,
                MovementType = StockMovementType.Cikis,
                Quantity = quantity,
                StockBefore = before,
                StockAfter = product.StockQuantity,
                TargetLotIdHint = lot.Id,
                ReferenceType = "LotDisposal",
                ReferenceId = lot.Id,
                MovementDate = DateTime.Now,
                Notes = $"Parti fire/imha: {lot.LotNumber} | {reason.Trim()}"
            });
            await uow.SaveChangesAsync();
            await new AuditService(uow).LogAsync("Parti Fire/İmha", "Parti", lot.Id, reason.Trim());
            return movement;
        }, id => uow.StockMovements.GetHistoricalByIdAsync(id));
    }

    public async Task SetHoldAsync(int lotId, bool hold, string reason)
    {
        AccessControl.RequireAdmin("Parti kontrol durumu değiştirme");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500)
            throw new ArgumentException("Kontrol için en fazla 500 karakterlik bir açıklama girin.");
        await uow.ExecuteInTransactionAsync(async () =>
        {
            var lot = await uow.StockLots.GetFreshByIdAsync(lotId) ?? throw new InvalidOperationException("Parti bulunamadı.");
            if (!hold && lot.ExpiresOn?.Date < Today)
                throw new InvalidOperationException("Son tüketim tarihi geçmiş parti satışa açılamaz.");
            lot.IsOnHold = hold; lot.HoldReason = reason.Trim();
            await uow.SaveChangesAsync();
            await new AuditService(uow).LogAsync(hold ? "Parti Kontrol Bekliyor" : "Parti Kontrol Onayı", "Parti", lot.Id, reason.Trim());
        });
    }
}
