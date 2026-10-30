using KasapPOS.Core;
using Microsoft.EntityFrameworkCore;

namespace KasapPOS.Data;

// Runs before EF flushes stock, in the same transaction. No stock writer can omit the lot ledger.
internal sealed class InventoryLots(AppDbContext db, CancellationToken ct)
{
    public static async Task ApplyAsync(AppDbContext db, CancellationToken ct)
    {
        var engine = new InventoryLots(db, ct);
        var moves = db.ChangeTracker.Entries<StockMovement>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList();
        foreach (var card in db.ChangeTracker.Entries<Product>().ToList())
        {
            if (card.State == EntityState.Added && card.Entity.StockQuantity > 0)
                engine.Receive(card.Entity, card.Entity.StockQuantity, "Opening", null, null, null);
            if (card.State == EntityState.Modified && card.Property(p => p.StockQuantity).IsModified &&
                card.Property(p => p.StockQuantity).OriginalValue != card.Entity.StockQuantity && moves.All(m => m.ProductId != card.Entity.Id))
            {
                var before = card.Property(p => p.StockQuantity).OriginalValue;
                var move = new StockMovement
                {
                    ProductId = card.Entity.Id,
                    Product = card.Entity,
                    StockBefore = before,
                    StockAfter = card.Entity.StockQuantity,
                    Quantity = Math.Abs(card.Entity.StockQuantity - before),
                    MovementType = StockMovementType.Duzeltme,
                    ReferenceType = "DirectAdjustment",
                    Notes = "Kart stok mutabakatı",
                    MovementDate = DateTime.Now
                };
                db.StockMovements.Add(move); moves.Add(move);
            }
        }
        foreach (var move in moves.OrderBy(m => m.PendingOrder)) await engine.ApplyMovement(move).ConfigureAwait(false);
        foreach (var id in moves.Select(m => m.ProductId).Distinct())
        {
            var product = await db.Products.FindAsync([id], ct).ConfigureAwait(false) ?? throw new InvalidOperationException("Parti ürünü bulunamadı.");
            var lots = await engine.Lots(product).ConfigureAwait(false);
            if (lots.Sum(l => l.RemainingQuantity) != product.StockQuantity)
                throw new InvalidOperationException($"{product.Name}: parti toplamı ile stok mutabık değil. İşlem geri alındı.");
        }
    }

    private async Task<List<StockLot>> Lots(Product product)
    {
        var stored = product.Id == 0 ? [] : await db.StockLots.Where(l => l.ProductId == product.Id).ToListAsync(ct).ConfigureAwait(false);
        foreach (var local in db.StockLots.Local.Where(l => product.Id == 0 ? ReferenceEquals(l.Product, product) : l.ProductId == product.Id))
            if (!stored.Contains(local)) stored.Add(local);
        return stored;
    }

    private StockLot Receive(Product product, decimal quantity, string kind, int? sourceId,
        int? lineId, StockMovement? move, LotReceiptInfo? info = null, StockLot? parent = null, bool hold = false, int? returnOf = null)
    {
        ValueRules.Quantity(product.Unit, quantity); info?.Validate();
        if (info?.ProductionDate?.Date > move?.MovementDate.Date) throw new ArgumentException("Üretim tarihi stok giriş tarihinden sonra olamaz.");
        var prefix = kind is "Opening" or "LegacyOpening" ? "AC" : kind == "LegacyRecovery" ? "IADE-ESKI" : "IC";
        var lot = new StockLot
        {
            Product = product,
            ProductId = product.Id,
            LotNumber = string.IsNullOrWhiteSpace(info?.LotNumber) ? $"{prefix}-{Guid.NewGuid().ToString("N")[..12]}" : info.LotNumber.Trim(),
            ProductionDate = info?.ProductionDate?.Date,
            ExpiresOn = info?.ExpiresOn?.Date,
            ReceivedQuantity = quantity,
            RemainingQuantity = quantity,
            SourceType = kind,
            SourceId = sourceId,
            SourceLineId = lineId,
            ParentLot = parent,
            ParentLotId = parent?.Id,
            IsOnHold = hold,
            HoldReason = hold ? "İade / kaynak kontrolü bekliyor" : null
        };
        db.StockLots.Add(lot);
        Entry(lot, quantity, kind, move, returnOf);
        return lot;
    }

    private void Entry(StockLot lot, decimal quantity, string kind, StockMovement? move, int? returnOf = null) =>
        db.StockLotEntries.Add(new StockLotEntry
        {
            StockLot = lot,
            StockLotId = lot.Id,
            Quantity = quantity,
            Kind = kind,
            StockMovement = move,
            SaleItemId = move?.SaleItemIdHint,
            ReturnOfEntryId = returnOf,
            OccurredAt = move?.MovementDate ?? DateTime.Now
        });

    private async Task ApplyMovement(StockMovement move)
    {
        var product = await db.Products.FindAsync([move.ProductId], ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Stok hareketinin ürünü bulunamadı.");
        if (move.ReferenceType == "Sale" && !move.SaleItemIdHint.HasValue)
            throw new InvalidOperationException("Satış parti hareketinin fiş satırı bağı eksik.");
        if (move.ReferenceType == "PurchaseInvoice" && move.ReferenceId.HasValue && !move.SourceLineIdHint.HasValue)
            throw new InvalidOperationException("Alış parti hareketinin fatura satırı bağı eksik.");
        var lots = await Lots(product).ConfigureAwait(false);
        if (lots.Count == 0 && move.StockBefore > 0)
            lots.Add(Receive(product, move.StockBefore, "LegacyOpening", null, null, null));
        if (lots.Sum(l => l.RemainingQuantity) != move.StockBefore)
            throw new InvalidOperationException($"{product.Name}: parti toplamı ({lots.Sum(l => l.RemainingQuantity)}) ile hareket öncesi stok ({move.StockBefore}) farklı ({move.ReferenceType}). Mutabakat gerekir.");
        var delta = move.StockAfter - move.StockBefore;
        if (delta == 0) throw new InvalidOperationException("Sıfır miktarlı stok hareketi kaydedilemez.");
        ValueRules.Quantity(product.Unit, Math.Abs(delta));
        if (move.Quantity != Math.Abs(delta)) throw new InvalidOperationException("Stok hareketi miktarı stok farkıyla uyuşmuyor.");
        if (delta > 0)
        {
            if (move.ReferenceType is "SalePartialRefund" or "SaleRefund" or "SaleCancel" or "CarcassSourceCancel")
            {
                await Restore(product, lots, move, delta).ConfigureAwait(false); return;
            }
            var info = move.LotInfo;
            if (move.ReferenceType == "CarcassBatch" && move.ReferenceId.HasValue)
            {
                var batch = await db.CarcassBatches.FindAsync([move.ReferenceId.Value], ct).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("Parçalama partisi bulunamadı.");
                var sourceMoves = db.StockLotEntries.Local.Where(e => e.Quantity < 0 && e.Kind == "CarcassSource" &&
                    e.StockMovement?.ReferenceId == batch.Id).ToList();
                var sourceProduction = sourceMoves.Where(e => e.StockLot.ProductionDate.HasValue).Select(e => e.StockLot.ProductionDate!.Value).Cast<DateTime?>().Max();
                if (sourceProduction.HasValue && batch.ProductionDate?.Date < sourceProduction.Value.Date)
                    throw new InvalidOperationException("Parçanın üretim tarihi kaynak üretim tarihinden önce olamaz.");
                var cap = sourceMoves.Where(e => e.StockLot.ExpiresOn.HasValue).Select(e => e.StockLot.ExpiresOn!.Value).Cast<DateTime?>().Min();
                if (cap.HasValue && batch.ExpiresOn?.Date > cap.Value.Date)
                    throw new InvalidOperationException("Parçaların son tüketim tarihi kaynak karkasın tarihini aşamaz.");
                if (!batch.ExpiresOn.HasValue) batch.ExpiresOn = cap;
                info = new LotReceiptInfo
                {
                    LotNumber = batch.LotNumber ?? batch.BatchNumber,
                    ProductionDate = batch.ProductionDate,
                    ExpiresOn = batch.ExpiresOn
                };
            }
            var kind = move.ReferenceType == "PurchaseInvoice" && !move.ReferenceId.HasValue ? "StockReceipt" : move.ReferenceType ?? "ManualReceipt";
            Receive(product, delta, kind, move.ReferenceId, move.SourceLineIdHint, move, info);
            return;
        }
        var sellable = move.ReferenceType is "Sale" or "CarcassSource";
        var eligible = lots.AsEnumerable();
        if (move.ReferenceType is "PurchaseCancel" or "CarcassCancel" or "CarcassSource")
        {
            string kind; int? sourceId = move.ReferenceId, lineId = null;
            if (move.ReferenceType == "CarcassSource")
            {
                var batch = await db.CarcassBatches.FindAsync([move.ReferenceId!.Value], ct).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("Parçalama kaynağı bulunamadı.");
                kind = "PurchaseInvoice"; lineId = batch.PurchaseInvoiceItemId; sourceId = null;
            }
            else kind = move.ReferenceType == "PurchaseCancel" ? "PurchaseInvoice" : "CarcassBatch";
            eligible = StockLotRules.ForSource(lots, kind, sourceId, lineId);
        }
        if (move.ReferenceType == "LotDisposal") eligible = eligible.Where(l => l.Id == move.TargetLotIdHint);
        if (sellable) eligible = eligible.Where(l => StockLotRules.IsSellable(l, move.MovementDate));
        var ordered = eligible.OrderBy(l => l.ExpiresOn ?? DateTime.MaxValue).ThenBy(l => l.CreatedAt).ThenBy(l => l.Id).ToList();
        if (ordered.Sum(l => l.RemainingQuantity) < -delta)
            throw new InvalidOperationException($"{product.Name}: uygun kaynak partide stok yetersiz. Süresi geçmiş, kontrol bekleyen veya başka kaynaktaki stok kullanılamaz.");
        var remaining = -delta;
        foreach (var lot in ordered.Where(l => l.RemainingQuantity > 0))
        {
            var quantity = Math.Min(remaining, lot.RemainingQuantity); if (quantity == 0) break;
            lot.RemainingQuantity -= quantity; remaining -= quantity;
            Entry(lot, -quantity, move.ReferenceType ?? "Adjustment", move);
        }
    }

    private async Task Restore(Product product, List<StockLot> lots, StockMovement move, decimal quantity)
    {
        List<StockLotEntry> originals;
        if (move.ReferenceType == "CarcassSourceCancel")
            originals = await db.StockLotEntries.Include(e => e.StockLot).Include(e => e.StockMovement)
                .Where(e => e.Kind == "CarcassSource" && e.StockMovement != null && e.StockMovement.ReferenceId == move.ReferenceId).ToListAsync(ct).ConfigureAwait(false);
        else if (move.SaleItemIdHint.HasValue)
            originals = await db.StockLotEntries.Include(e => e.StockLot).Where(e => e.Kind == "Sale" && e.SaleItemId == move.SaleItemIdHint).ToListAsync(ct).ConfigureAwait(false);
        else originals = [];
        if (originals.Count == 0)
        {
            Receive(product, quantity, "LegacyRecovery", move.ReferenceId, move.SaleItemIdHint, move, hold: true); return;
        }
        var originalIds = originals.Select(e => e.Id).ToList();
        var returns = await db.StockLotEntries.Where(e => e.ReturnOfEntryId.HasValue && originalIds.Contains(e.ReturnOfEntryId.Value)).ToListAsync(ct).ConfigureAwait(false);
        foreach (var local in db.StockLotEntries.Local.Where(e => e.ReturnOfEntryId.HasValue && originalIds.Contains(e.ReturnOfEntryId.Value)))
            if (!returns.Contains(local)) returns.Add(local);
        var availableTotal = originals.Sum(e => -e.Quantity) - returns.Sum(e => e.Quantity);
        if (move.ReferenceType is "SalePartialRefund" or "SaleRefund" &&
            originals.Select(e => e.StockLotId).Distinct().Count() > 1 && quantity < availableTotal)
        {
            // A quantity-only partial return cannot identify which of several sold lots came back.
            // Keep the sale-line link, but never guess an origin or expiry for physical goods.
            Receive(product, quantity, "UnverifiedReturn", move.ReferenceId, move.SaleItemIdHint, move, hold: true);
            return;
        }
        var left = quantity;
        foreach (var original in originals.OrderBy(e => e.Id))
        {
            var available = -original.Quantity - returns.Where(e => e.ReturnOfEntryId == original.Id).Sum(e => e.Quantity);
            var take = Math.Min(left, available); if (take <= 0) continue;
            if (move.ReferenceType is "SaleCancel" or "CarcassSourceCancel")
            {
                original.StockLot.RemainingQuantity += take;
                Entry(original.StockLot, take, move.ReferenceType, move, original.Id);
            }
            else Receive(product, take, "CustomerReturn", move.ReferenceId, move.SaleItemIdHint, move,
                new LotReceiptInfo
                {
                    LotNumber = "IADE-" + original.StockLot.LotNumber[..Math.Min(50, original.StockLot.LotNumber.Length)] + "-" + Guid.NewGuid().ToString("N")[..8],
                    ProductionDate = original.StockLot.ProductionDate,
                    ExpiresOn = original.StockLot.ExpiresOn
                },
                original.StockLot, true, original.Id);
            left -= take;
        }
        if (left != 0) throw new InvalidOperationException("İadenin kaynak parti dağılımı tutarsız; işlem geri alındı.");
    }
}
