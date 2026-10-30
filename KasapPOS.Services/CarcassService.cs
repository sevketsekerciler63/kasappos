using KasapPOS.Core;

namespace KasapPOS.Services;

public class CarcassService : ICarcassService
{
    private readonly IUnitOfWork _uow;

    public CarcassService(IUnitOfWork uow)
    {
        _uow = uow;
    }

    public async Task<CarcassBatch> CreateBatchAsync(CarcassBatch batch, IEnumerable<CarcassCutInput> cuts, string? requestId = null)
    {
        AccessControl.RequireAdmin("Karkas girişi");
        ArgumentNullException.ThrowIfNull(batch);
        var inputs = cuts?.ToList() ?? [];
        // Keep the legacy direct-receipt hash stable across this schema upgrade.
        string BaseFingerprint() => batch.PurchaseInvoiceItemId.HasValue
            ? OperationRequest.Fingerprint(batch.BatchNumber, batch.EntryDate, batch.CarcassType,
                batch.PurchaseInvoiceItemId, batch.GrossWeight, batch.Notes,
                inputs.Select(c => new object?[] { c.ProductId, c.Weight, c.Notes }).ToArray())
            : OperationRequest.Fingerprint(batch.BatchNumber, batch.EntryDate,
                batch.CarcassType, batch.SupplierName, batch.GrossWeight, batch.PurchasePricePerKg,
                batch.Notes, inputs.Select(c => new object?[] { c.ProductId, c.Weight, c.Notes }).ToArray());
        string Fingerprint() => !string.IsNullOrWhiteSpace(batch.LotNumber) || batch.ProductionDate.HasValue || batch.ExpiresOn.HasValue
            ? OperationRequest.Fingerprint(BaseFingerprint(), batch.LotNumber, batch.ProductionDate?.Date, batch.ExpiresOn?.Date)
            : BaseFingerprint();
        new LotReceiptInfo { LotNumber = batch.LotNumber, ProductionDate = batch.ProductionDate, ExpiresOn = batch.ExpiresOn }.Validate();
        return await OperationGuard.RunAsync(_uow, requestId, "CarcassBatch", Fingerprint,
            () => CreateBatchCoreAsync(batch, inputs), id => _uow.CarcassBatches.GetByIdAsync(id, b => b.Cuts));
    }

    private async Task<CarcassBatch> CreateBatchCoreAsync(CarcassBatch batch, IEnumerable<CarcassCutInput> cuts)
    {
        AccessControl.RequireAdmin("Karkas girişi");
        if (batch == null)
        {
            throw new ArgumentNullException(nameof(batch));
        }

        var cutList = (cuts ?? Enumerable.Empty<CarcassCutInput>())
            .Where(c => c != null)
            .ToList();

        batch.SourceInvoiceItem = null;
        batch.SourceProduct = null;
        Product? source = null;
        if (batch.PurchaseInvoiceItemId.HasValue)
        {
            var line = (await _uow.PurchaseInvoiceItems.ListReadOnlyAsync(i => i.Id == batch.PurchaseInvoiceItemId.Value)).SingleOrDefault()
                ?? throw new InvalidOperationException("Kaynak fatura satırı bulunamadı.");
            var invoice = await _uow.PurchaseInvoices.GetFreshByIdAsync(line.PurchaseInvoiceId)
                ?? throw new InvalidOperationException("Kaynak alış faturası bulunamadı.");
            if (invoice.Status != PurchaseInvoiceStatus.Tamamlandi || line.Unit != "kg")
                throw new InvalidOperationException("Yalnızca iptal edilmemiş, kilogram birimli fatura satırı parçalanabilir.");
            source = await _uow.Products.GetFreshByIdAsync(line.ProductId)
                ?? throw new InvalidOperationException("Kaynak karkas ürünü bulunamadı.");
            if (!source.IsActive || source.Unit != ProductUnit.Kilogram)
                throw new InvalidOperationException("Kaynak karkas ürünü aktif ve kilogram biriminde olmalıdır.");
            if (cutList.Any(c => c.ProductId == source.Id))
                throw new InvalidOperationException("Kaynak karkas, çıkan parça olarak tekrar seçilemez. Parçalar için ayrı ürün kartı kullanın.");
            var used = (await _uow.CarcassBatches.ListReadOnlyAsync(b =>
                b.PurchaseInvoiceItemId == line.Id && !b.IsCancelled)).Sum(b => b.GrossWeight);
            if (batch.GrossWeight > line.Quantity - used)
                throw new InvalidOperationException($"Fatura satırında kalan miktar yetersiz. İşlenmemiş: {line.Quantity - used:N3} kg.");
            if (batch.GrossWeight > source.StockQuantity)
                throw new InvalidOperationException($"Kaynak karkas stoğu yetersiz. Mevcut: {source.StockQuantity:N3} kg.");
            var supplier = await _uow.Suppliers.GetHistoricalByIdAsync(invoice.SupplierId);
            batch.SupplierName = supplier?.Name;
            batch.SourceProductId = source.Id;
            batch.SourceProductName = line.ProductNameSnapshot;
            batch.SourceInvoiceNumber = invoice.InvoiceNumber;
            // Transfer the current moving-average stock value; the invoice already owns the debt.
            batch.PurchasePricePerKg = source.PurchasePrice;
        }
        else
        {
            batch.SourceProductId = null;
            batch.SourceProductName = null;
            batch.SourceInvoiceNumber = null;
        }

        ValidateBatch(batch, cutList);
        ValueRules.Quantity(ProductUnit.Kilogram, batch.GrossWeight);
        foreach (var cut in cutList) ValueRules.Quantity(ProductUnit.Kilogram, cut.Weight);
        if (batch.PurchasePricePerKg != Math.Round(batch.PurchasePricePerKg, 4))
            throw new ArgumentException("Karkas birim fiyatı en fazla dört ondalık içermelidir.");

        var grossWeight = Math.Round(batch.GrossWeight, 4);
        var pricePerKg = Math.Round(batch.PurchasePricePerKg, 4);
        var totalCost = Math.Round(grossWeight * pricePerKg, 4);
        var cutWeight = cutList.Sum(c => c.Weight);

        if (cutWeight > grossWeight)
        {
            throw new InvalidOperationException(
                $"Parça ağırlıkları brüt karkas ağırlığını aşamaz. " +
                $"Brüt: {grossWeight:N3} kg, parçalar: {cutWeight:N3} kg.");
        }

        var batchNumber = string.IsNullOrWhiteSpace(batch.BatchNumber)
            ? await GenerateBatchNumberAsync()
            : batch.BatchNumber.Trim();

        var existingBatches = await _uow.CarcassBatches.GetAllAsync();
        if (existingBatches.Any(b => string.Equals(b.BatchNumber, batchNumber, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Bu parti numarası zaten kullanılıyor.");
        }

        batch.BatchNumber = batchNumber;
        batch.CarcassType = batch.CarcassType.Trim();
        batch.SupplierName = string.IsNullOrWhiteSpace(batch.SupplierName) ? null : batch.SupplierName.Trim();
        batch.Notes = string.IsNullOrWhiteSpace(batch.Notes) ? null : batch.Notes.Trim();
        batch.EntryDate = batch.EntryDate == default ? DateTime.Now : batch.EntryDate;
        batch.GrossWeight = grossWeight;
        batch.PurchasePricePerKg = pricePerKg;
        batch.TotalCost = totalCost;
        batch.IsCancelled = false;
        batch.IsActive = true;
        batch.Cuts.Clear();

        var costPerKg = cutWeight > 0 ? totalCost / cutWeight : 0m;
        var allocatedCost = 0m;

        var created = await _uow.CarcassBatches.AddAsync(batch);
        await _uow.SaveChangesAsync();

        if (source != null)
        {
            var before = source.StockQuantity;
            source.StockQuantity = Math.Round(before - grossWeight, 4);
            await _uow.Products.UpdateAsync(source);
            await _uow.StockMovements.AddAsync(new StockMovement
            {
                ProductId = source.Id,
                MovementType = StockMovementType.Cikis,
                Quantity = grossWeight,
                StockBefore = before,
                StockAfter = source.StockQuantity,
                ReferenceType = "CarcassSource",
                ReferenceId = created.Id,
                Notes = $"Faturadan parçalama: {batch.SourceInvoiceNumber} / {batch.BatchNumber}",
                MovementDate = DateTime.Now
            });
        }

        for (var index = 0; index < cutList.Count; index++)
        {
            var input = cutList[index];
            var product = await _uow.Products.GetFreshByIdAsync(input.ProductId);
            if (product == null)
            {
                throw new KeyNotFoundException($"Parça ürünü bulunamadı: #{input.ProductId}");
            }

            if (product.Unit != ProductUnit.Kilogram)
            {
                throw new InvalidOperationException(
                    $"'{product.Name}' ürünü kilogram biriminde olmalıdır. Karkas parçaları yalnızca kg ürünlere eklenebilir.");
            }

            var lineCost = index == cutList.Count - 1
                ? Math.Max(0m, totalCost - allocatedCost)
                : Math.Round(input.Weight * costPerKg, 4);
            allocatedCost += lineCost;

            var previousStock = product.StockQuantity;
            var previousPrice = product.PurchasePrice;
            var newStock = Math.Round(previousStock + input.Weight, 4);

            product.StockQuantity = newStock;
            if (lineCost > 0 || newStock > 0)
            {
                product.PurchasePrice = newStock > 0
                    ? Math.Round(((previousStock * previousPrice) + lineCost) / newStock, 4)
                    : Math.Round(costPerKg, 4);
            }

            await _uow.Products.UpdateAsync(product);

            var cut = new CarcassCut
            {
                CarcassBatchId = created.Id,
                ProductId = product.Id,
                ProductName = product.Name,
                Weight = Math.Round(input.Weight, 4),
                CostPerKg = Math.Round(costPerKg, 4),
                TotalCost = lineCost,
                PreviousPurchasePrice = previousPrice,
                PreviousStock = previousStock,
                Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim(),
                IsActive = true
            };

            await _uow.CarcassCuts.AddAsync(cut);
            if (!created.Cuts.Contains(cut))
            {
                created.Cuts.Add(cut);
            }

            await _uow.StockMovements.AddAsync(new StockMovement
            {
                ProductId = product.Id,
                MovementType = StockMovementType.Giris,
                Quantity = cut.Weight,
                StockBefore = previousStock,
                StockAfter = newStock,
                ReferenceType = "CarcassBatch",
                ReferenceId = created.Id,
                Notes = $"Karkas parçalama: {created.BatchNumber} - {created.CarcassType}",
                MovementDate = DateTime.Now
            });
        }

        await _uow.SaveChangesAsync();

        await new AuditService(_uow).LogAsync(
            "Karkas Girişi",
            "Karkas",
            batch.Id,
            $"{batch.BatchNumber} | {batch.CarcassType} | {batch.GrossWeight:N3} kg | " +
            $"{cutList.Count} parça",
            batch.TotalCost);

        return batch;
    }

    public async Task<IReadOnlyList<CarcassSourceOption>> GetSourceOptionsAsync()
    {
        AccessControl.RequireAdmin("Parçalama kaynağı görüntüleme");
        var lines = await _uow.PurchaseInvoiceItems.ListReadOnlyAsync(i =>
            i.Unit == "kg" && !i.PurchaseInvoice.IsDeleted && i.PurchaseInvoice.Status == PurchaseInvoiceStatus.Tamamlandi &&
            !i.Product.IsDeleted && i.Product.IsActive && i.Product.Unit == ProductUnit.Kilogram,
            i => i.Product, i => i.PurchaseInvoice.Supplier);
        var batches = await _uow.CarcassBatches.ListReadOnlyAsync(b => b.PurchaseInvoiceItemId.HasValue && !b.IsCancelled);
        var used = batches.GroupBy(b => b.PurchaseInvoiceItemId!.Value).ToDictionary(g => g.Key, g => g.Sum(b => b.GrossWeight));
        var lotRows = await _uow.StockLots.ListReadOnlyAsync(l => true);
        decimal Available(PurchaseInvoiceItem line)
        {
            var lots = lotRows.Where(l => l.ProductId == line.ProductId).ToList();
            return StockLotRules.ForSource(lots, "PurchaseInvoice", null, line.Id)
                .Where(l => StockLotRules.IsSellable(l, DateTime.Today)).Sum(l => l.RemainingQuantity);
        }
        return lines.Select(line => new CarcassSourceOption
        {
            PurchaseInvoiceItemId = line.Id,
            ProductId = line.ProductId,
            InvoiceNumber = line.PurchaseInvoice.InvoiceNumber,
            SupplierName = line.PurchaseInvoice.Supplier.Name,
            ProductName = line.ProductNameSnapshot,
            RemainingInvoiceQuantity = Math.Max(0, line.Quantity - used.GetValueOrDefault(line.Id)),
            AvailableStock = Math.Min(line.Product.StockQuantity, Available(line)),
            ExpiresOn = line.ExpiresOn,
            CostPerKg = line.Product.PurchasePrice
        }).Where(option => option.RemainingInvoiceQuantity > 0)
          .OrderBy(option => option.InvoiceNumber).ThenBy(option => option.ProductName).ToList();
    }

    public async Task<IEnumerable<CarcassBatch>> GetBatchesAsync(
        DateTime? from = null,
        DateTime? to = null,
        string? search = null)
    {
        var batches = await _uow.CarcassBatches.GetAllAsync(b => b.Cuts);
        var query = batches.AsEnumerable();

        if (from.HasValue)
        {
            query = query.Where(b => b.EntryDate.Date >= from.Value.Date);
        }

        if (to.HasValue)
        {
            query = query.Where(b => b.EntryDate.Date <= to.Value.Date);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(b =>
                b.BatchNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                b.CarcassType.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (b.SupplierName?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        return query
            .OrderByDescending(b => b.EntryDate)
            .ThenByDescending(b => b.Id)
            .ToList();
    }

    public async Task<CarcassBatch?> GetBatchAsync(int id)
    {
        return await _uow.CarcassBatches.GetByIdAsync(id, b => b.Cuts);
    }

    public async Task<CarcassBatch> CancelBatchAsync(int id, string? reason = null)
    {
        AccessControl.RequireAdmin("Karkas parti iptali");
        CarcassBatch? result = null;
        await _uow.ExecuteInTransactionAsync(async () => result = await CancelBatchCoreAsync(id, reason));
        return result!;
    }

    private async Task<CarcassBatch> CancelBatchCoreAsync(int id, string? reason)
    {
        await _uow.CarcassBatches.GetFreshByIdAsync(id);
        var batch = await _uow.CarcassBatches.GetByIdAsync(id, b => b.Cuts);
        if (batch == null)
        {
            throw new KeyNotFoundException("Karkas partisi bulunamadı.");
        }

        if (batch.IsCancelled)
        {
            throw new InvalidOperationException("Bu karkas partisi zaten iptal edilmiş.");
        }

        if (batch.Cuts.Count == 0)
        {
            throw new InvalidOperationException("Parçalama satırı olmayan parti iptal edilemez.");
        }

        var reasonText = string.IsNullOrWhiteSpace(reason) ? "Belirtilmedi" : reason.Trim();

        foreach (var cut in batch.Cuts.OrderByDescending(c => c.Id))
        {
            var product = await GetCancellationProductAsync(cut.ProductId);
            if (product == null)
            {
                throw new InvalidOperationException(
                    $"'{cut.ProductName}' ürünü bulunamadı. Parti iptal edilemedi.");
            }

            if (product.StockQuantity < cut.Weight)
            {
                throw new InvalidOperationException(
                    $"'{product.Name}' ürününün mevcut stoğu ({product.StockQuantity:N3} kg) " +
                    $"partiden gelen miktardan ({cut.Weight:N3} kg) az olduğu için parti iptal edilemez. " +
                    "Önce bu ürünün satışlarını iade edin veya stok fazlasını düzeltin.");
            }

            var stockBefore = product.StockQuantity;
            var newStock = Math.Round(product.StockQuantity - cut.Weight, 4);
            var batchCost = cut.TotalCost > 0m
                ? cut.TotalCost
                : Math.Round(cut.Weight * cut.CostPerKg, 4);

            product.StockQuantity = newStock;

            product.PurchasePrice = await StockCostRollback.CalculateAsync(_uow, product,
                stockBefore, cut.Weight, batchCost, cut.PreviousStock,
                cut.PreviousPurchasePrice, "CarcassBatch", batch.Id);

            await _uow.Products.UpdateAsync(product);

            await _uow.StockMovements.AddAsync(new StockMovement
            {
                ProductId = product.Id,
                MovementType = StockMovementType.Iade,
                Quantity = cut.Weight,
                StockBefore = stockBefore,
                StockAfter = product.StockQuantity,
                ReferenceType = "CarcassCancel",
                ReferenceId = batch.Id,
                Notes = $"Karkas parti iptali: {batch.BatchNumber} - {reasonText}",
                MovementDate = DateTime.Now
            });
        }

        if (batch.PurchaseInvoiceItemId.HasValue)
        {
            if (!batch.SourceProductId.HasValue || batch.Cuts.Any(c => c.ProductId == batch.SourceProductId.Value))
                throw new InvalidOperationException("Kaynak karkas bilgisi tutarsız; iptal için kayıt incelenmelidir.");
            var source = await GetCancellationProductAsync(batch.SourceProductId.Value)
                ?? throw new InvalidOperationException("Kaynak karkas ürünü bulunamadığı için iptal edilemedi.");
            var before = source.StockQuantity;
            var after = Math.Round(before + batch.GrossWeight, 4);
            source.PurchasePrice = Math.Round((before * source.PurchasePrice + batch.TotalCost) / after, 4);
            source.StockQuantity = after;
            await _uow.Products.UpdateAsync(source);
            await _uow.StockMovements.AddAsync(new StockMovement
            {
                ProductId = source.Id,
                MovementType = StockMovementType.Iade,
                Quantity = batch.GrossWeight,
                StockBefore = before,
                StockAfter = after,
                ReferenceType = "CarcassSourceCancel",
                ReferenceId = batch.Id,
                Notes = $"Parçalama iptali, kaynak karkasa dönüş: {batch.BatchNumber}",
                MovementDate = DateTime.Now
            });
        }

        batch.IsCancelled = true;
        batch.CancelledAt = DateTime.Now;
        batch.CancelReason = reasonText;
        await _uow.CarcassBatches.UpdateAsync(batch);
        await _uow.SaveChangesAsync();

        await new AuditService(_uow).LogAsync(
            "Karkas İptali",
            "Karkas",
            batch.Id,
            $"{batch.BatchNumber} | {batch.CarcassType} | Sebep: {reasonText}",
            batch.TotalCost);

        return batch;
    }

    private async Task<Product?> GetCancellationProductAsync(int id)
    {
        var product = await _uow.Products.GetFreshByIdAsync(id);
        if (product == null)
        {
            product = await _uow.Products.GetHistoricalByIdAsync(id);
            if (product != null)
            {
                // Reversing a historical stock transfer must not erase its remaining stock.
                product.IsDeleted = false;
                product.IsActive = false;
            }
        }
        if (product != null && product.Unit != ProductUnit.Kilogram)
            throw new InvalidOperationException("Parçalama ürününün birimi değişmiş; stok geri alınmadan kayıt incelenmelidir.");
        return product;
    }

    private static void ValidateBatch(CarcassBatch batch, IReadOnlyCollection<CarcassCutInput> cuts)
    {
        if (string.IsNullOrWhiteSpace(batch.CarcassType))
        {
            throw new ArgumentException("Karkas türü boş olamaz.");
        }

        if (batch.CarcassType.Trim().Length > 100)
        {
            throw new ArgumentException("Karkas türü 100 karakterden uzun olamaz.");
        }

        if (batch.GrossWeight <= 0)
        {
            throw new ArgumentException("Brüt karkas ağırlığı sıfırdan büyük olmalıdır.");
        }

        if (batch.PurchasePricePerKg < 0)
        {
            throw new ArgumentException("Karkas alış fiyatı negatif olamaz.");
        }

        if (cuts.Count == 0)
        {
            throw new ArgumentException("En az bir parçalama satırı girilmelidir.");
        }

        if (cuts.Any(c => c.Weight <= 0))
        {
            throw new ArgumentException("Parça ağırlığı sıfırdan büyük olmalıdır.");
        }

        if (cuts.Any(c => c.ProductId <= 0))
        {
            throw new ArgumentException("Tüm parçalama satırlarında ürün seçilmelidir.");
        }

        var duplicateProduct = cuts
            .GroupBy(c => c.ProductId)
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicateProduct != null)
        {
            throw new ArgumentException("Aynı ürün birden fazla parçalama satırında yer alamaz.");
        }
    }

    private async Task<string> GenerateBatchNumberAsync()
    {
        var existing = (await _uow.CarcassBatches.GetAllAsync())
            .Select(b => b.BatchNumber)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        for (var attempt = 0; attempt < 20; attempt++)
        {
            var candidate = $"K{DateTime.Now:yyyyMMddHHmmss}{Random.Shared.Next(10, 99)}";
            if (!existing.Contains(candidate))
            {
                return candidate;
            }

            await Task.Delay(5);
        }

        return $"K{DateTime.Now:yyyyMMddHHmmssfff}";
    }
}
