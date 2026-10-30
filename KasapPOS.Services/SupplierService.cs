using KasapPOS.Core;

namespace KasapPOS.Services;

public class SupplierService : ISupplierService
{
    private readonly IUnitOfWork _uow;

    public SupplierService(IUnitOfWork uow)
    {
        _uow = uow;
    }

    public async Task<IEnumerable<Supplier>> GetAllSuppliersAsync()
    {
        var suppliers = await _uow.Suppliers.GetAllAsync();
        return suppliers.OrderBy(s => s.Name).ToList();
    }

    public async Task<Supplier?> GetSupplierByIdAsync(int id)
    {
        return await _uow.Suppliers.GetByIdAsync(id);
    }

    public async Task<Supplier> CreateSupplierAsync(Supplier supplier)
    {
        AccessControl.RequireAdmin("Tedarikçi ekleme");
        NormalizeSupplier(supplier);
        supplier.TotalDebt = 0;

        var added = await _uow.Suppliers.AddAsync(supplier);
        await _uow.SaveChangesAsync();
        return added;
    }

    public async Task<Supplier> UpdateSupplierAsync(Supplier supplier)
    {
        AccessControl.RequireAdmin("Tedarikçi düzenleme");
        NormalizeSupplier(supplier);

        var existing = await _uow.Suppliers.GetByIdAsync(supplier.Id);
        if (existing == null)
        {
            throw new KeyNotFoundException("Tedarikçi bulunamadı.");
        }

        existing.Name = supplier.Name;
        existing.ContactName = supplier.ContactName;
        existing.Phone = supplier.Phone;
        existing.Email = supplier.Email;
        existing.Address = supplier.Address;
        existing.TaxNumber = supplier.TaxNumber;
        existing.TaxOffice = supplier.TaxOffice;
        existing.Notes = supplier.Notes;
        existing.IsActive = supplier.IsActive;

        var updated = await _uow.Suppliers.UpdateAsync(existing);
        await _uow.SaveChangesAsync();
        return updated;
    }

    public async Task DeleteSupplierAsync(int id)
    {
        AccessControl.RequireAdmin("Tedarikçi silme");
        var supplier = await _uow.Suppliers.GetByIdAsync(id);
        if (supplier == null)
        {
            throw new KeyNotFoundException("Tedarikçi bulunamadı.");
        }

        if (supplier.TotalDebt > 0)
        {
            throw new InvalidOperationException(
                $"Tedarikçiye borç bulunduğu için silinemez. Borç: {supplier.TotalDebt:N2} ₺.");
        }

        if (supplier.TotalDebt < 0)
        {
            throw new InvalidOperationException(
                $"Tedarikçiden alacak bulunduğu için silinemez. Alacak: {Math.Abs(supplier.TotalDebt):N2} ₺.");
        }

        await _uow.Suppliers.DeleteAsync(id);
        await _uow.SaveChangesAsync();
        await new AuditService(_uow).LogAsync(
            "Tedarikçi Silme", "Tedarikçi", supplier.Id, supplier.Name);
    }

    public async Task<IEnumerable<SupplierTransaction>> GetSupplierTransactionsAsync(int supplierId)
    {
        var transactions = await _uow.SupplierTransactions.GetAllAsync(t => t.PurchaseInvoice);
        return transactions
            .Where(t => t.SupplierId == supplierId)
            .OrderByDescending(t => t.TransactionDate)
            .ThenByDescending(t => t.Id)
            .ToList();
    }

    public async Task<IEnumerable<PurchaseInvoice>> GetSupplierInvoicesAsync(int supplierId)
    {
        var invoices = await _uow.PurchaseInvoices.GetAllAsync(i => i.Supplier, i => i.Items);
        return invoices
            .Where(i => i.SupplierId == supplierId)
            .OrderByDescending(i => i.InvoiceDate)
            .ThenByDescending(i => i.Id)
            .ToList();
    }

    public async Task RecordPaymentAsync(int supplierId, decimal amount, PaymentMethod method,
        string? notes = null, string? requestId = null)
    {
        AccessControl.RequireAdmin("Tedarikçi ödemesi");
        ValueRules.Money(amount, "Tedarikçi ödeme tutarı");
        if (method is not (PaymentMethod.Nakit or PaymentMethod.Kart))
            throw new ArgumentException("Tedarikçi ödemesi yalnızca nakit veya kart ile yapılabilir.");
        var description = NormalizeOptional(notes) ?? "Tedarikçi ödemesi";
        await OperationGuard.RunAsync(_uow, requestId, "Supplier.Payment",
            () => OperationRequest.Fingerprint(supplierId, amount, method, description), async () =>
        {
            var supplier = await _uow.Suppliers.GetFreshByIdAsync(supplierId)
                ?? throw new KeyNotFoundException("Tedarikçi bulunamadı.");
            if (supplier.TotalDebt <= 0 || amount > supplier.TotalDebt)
                throw new InvalidOperationException($"Ödeme mevcut tedarikçi borcunu aşamaz. Borç: {supplier.TotalDebt:N2} ₺.");
            var entry = await _uow.SupplierTransactions.AddAsync(new SupplierTransaction
            {
                SupplierId = supplierId,
                Type = SupplierTransactionType.Odeme,
                Amount = -amount,
                TransactionDate = DateTime.Now,
                PaymentMethod = method,
                Description = description
            });
            supplier.TotalDebt = Round(supplier.TotalDebt - amount);
            await _uow.Suppliers.UpdateAsync(supplier);
            await _uow.SaveChangesAsync();
            await new AuditService(_uow).LogAsync("Tedarikçi Ödemesi", "Tedarikçi", supplierId,
                $"{supplier.Name} | {method} | {description}", amount);
            return entry;
        }, id => _uow.SupplierTransactions.GetHistoricalByIdAsync(id));
    }

    public async Task<PurchaseInvoice> CreatePurchaseInvoiceAsync(
        PurchaseInvoice invoice,
        IEnumerable<PurchaseInvoiceLineInput> lines,
        int? userId = null, string? requestId = null)
    {
        AccessControl.RequireAdmin("Alış faturası kaydetme");
        ArgumentNullException.ThrowIfNull(invoice);
        var inputs = lines?.ToList() ?? [];
        string BaseFingerprint() => OperationRequest.Fingerprint(invoice.SupplierId, invoice.InvoiceNumber,
            invoice.InvoiceDate, invoice.PaidAmount, invoice.PaidAmount > 0 ? invoice.PaymentMethod : null,
            invoice.Notes, userId, inputs.Select(l => new object[] { l.ProductId, l.Quantity, l.UnitCost, l.VatRate }).ToArray());
        string Fingerprint() => inputs.Any(l => !string.IsNullOrWhiteSpace(l.LotNumber) || l.ProductionDate.HasValue || l.ExpiresOn.HasValue)
            ? OperationRequest.Fingerprint(BaseFingerprint(), inputs.Select(l => new object?[] { l.LotNumber, l.ProductionDate?.Date, l.ExpiresOn?.Date }).ToArray())
            : BaseFingerprint();
        return await OperationGuard.RunAsync(_uow, requestId, "PurchaseInvoice", Fingerprint,
            () => CreatePurchaseInvoiceCoreAsync(invoice, inputs, userId),
            id => _uow.PurchaseInvoices.GetByIdAsync(id, i => i.Supplier, i => i.Items));
    }

    private async Task<PurchaseInvoice> CreatePurchaseInvoiceCoreAsync(PurchaseInvoice invoice,
        IEnumerable<PurchaseInvoiceLineInput> lines, int? userId)
    {
        ValueRules.Money(invoice.PaidAmount, "Fatura ödemesi", allowZero: true);
        var lineList = lines?.ToList() ?? new List<PurchaseInvoiceLineInput>();
        if (lineList.Count == 0)
        {
            throw new ArgumentException("Alış faturası için en az bir satır girilmelidir.");
        }

        if (lineList.Any(l => l.ProductId <= 0))
        {
            throw new ArgumentException("Tüm satırlarda ürün seçilmelidir.");
        }

        if (lineList.Select(l => l.ProductId).Distinct().Count() != lineList.Count)
        {
            throw new ArgumentException("Aynı ürün bir alış faturasında birden fazla satırda yer alamaz.");
        }

        if (lineList.Any(l => l.Quantity <= 0))
        {
            throw new ArgumentException("Fatura miktarı sıfırdan büyük olmalıdır.");
        }

        if (lineList.Any(l => l.UnitCost < 0))
        {
            throw new ArgumentException("Birim maliyet negatif olamaz.");
        }

        if (lineList.Any(l => l.VatRate < 0 || l.VatRate > 100))
        {
            throw new ArgumentException("KDV oranı 0 ile 100 arasında olmalıdır.");
        }

        if (invoice.SupplierId <= 0)
        {
            throw new ArgumentException("Alış faturası için tedarikçi seçilmelidir.");
        }

        if (invoice.InvoiceDate == default)
        {
            throw new ArgumentException("Fatura tarihi seçilmelidir.");
        }

        var supplier = await _uow.Suppliers.GetFreshByIdAsync(invoice.SupplierId);
        if (supplier == null)
        {
            throw new KeyNotFoundException("Tedarikçi bulunamadı.");
        }

        var invoiceNumber = string.IsNullOrWhiteSpace(invoice.InvoiceNumber)
            ? $"AF{DateTime.Now:yyyyMMddHHmmss}{Random.Shared.Next(100, 999)}"
            : invoice.InvoiceNumber.Trim();
        if (invoiceNumber.Length > 50)
        {
            throw new ArgumentException("Fatura numarası 50 karakterden uzun olamaz.");
        }

        var existingInvoices = await _uow.PurchaseInvoices.GetAllAsync();
        if (existingInvoices.Any(i => i.SupplierId == supplier.Id &&
                                      string.Equals(i.InvoiceNumber, invoiceNumber, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException(
                $"'{invoiceNumber}' numaralı alış faturası bu tedarikçi için zaten kayıtlı.");
        }

        var products = new Dictionary<int, Product>();
        foreach (var line in lineList)
        {
            var product = await _uow.Products.GetFreshByIdAsync(line.ProductId);
            if (product == null)
            {
                throw new KeyNotFoundException($"Ürün bulunamadı: #{line.ProductId}");
            }

            products[product.Id] = product;
            ValueRules.Quantity(product.Unit, line.Quantity);
            if (line.UnitCost != Round(line.UnitCost, 4))
                throw new ArgumentException("Birim maliyet en fazla dört ondalık içermelidir.");
        }

        var items = new List<PurchaseInvoiceItem>();
        foreach (var line in lineList)
        {
            var product = products[line.ProductId];
            var quantity = Round(line.Quantity, 4);
            var unitCost = Round(line.UnitCost, 4);
            var netAmount = Round(quantity * unitCost);
            var vatAmount = Round(netAmount * line.VatRate / 100m);
            items.Add(new PurchaseInvoiceItem
            {
                LotNumber = line.LotNumber?.Trim(), ProductionDate = line.ProductionDate?.Date, ExpiresOn = line.ExpiresOn?.Date,
                ProductId = product.Id,
                ProductNameSnapshot = product.Name,
                Unit = product.Unit == ProductUnit.Kilogram ? "kg" : "adet",
                Quantity = quantity,
                UnitCost = unitCost,
                VatRate = line.VatRate,
                NetAmount = netAmount,
                VatAmount = vatAmount,
                TotalAmount = Round(netAmount + vatAmount),
                PreviousStock = product.StockQuantity,
                PreviousPurchasePrice = product.PurchasePrice
            });
        }

        var subtotal = Round(items.Sum(i => i.NetAmount));
        var vatTotal = Round(items.Sum(i => i.VatAmount));
        var total = Round(items.Sum(i => i.TotalAmount));
        var paidAmount = Round(invoice.PaidAmount);

        if (paidAmount < 0)
        {
            throw new ArgumentException("Ödenen tutar negatif olamaz.");
        }

        if (paidAmount > total)
        {
            throw new ArgumentException("Ödenen tutar fatura toplamından fazla olamaz.");
        }

        PaymentMethod? paymentMethod = paidAmount > 0 ? invoice.PaymentMethod : null;
        if (paidAmount > 0 && paymentMethod is not (PaymentMethod.Nakit or PaymentMethod.Kart))
        {
            throw new ArgumentException("Peşin ödeme için nakit veya kart yöntemi seçilmelidir.");
        }

        invoice.InvoiceNumber = invoiceNumber;
        invoice.Subtotal = subtotal;
        invoice.VatAmount = vatTotal;
        invoice.TotalAmount = total;
        invoice.PaidAmount = paidAmount;
        invoice.PaymentMethod = paymentMethod;
        invoice.Status = PurchaseInvoiceStatus.Tamamlandi;
        invoice.Notes = NormalizeOptional(invoice.Notes);
        invoice.UserId = userId;
        invoice.Items = items;

        var added = await _uow.PurchaseInvoices.AddAsync(invoice);
        await _uow.SaveChangesAsync();

        foreach (var item in items)
        {
            var product = products[item.ProductId];
            var stockBefore = product.StockQuantity;
            var newStock = Round(stockBefore + item.Quantity, 4);
            var totalCost = item.Quantity * item.UnitCost;
            product.PurchasePrice = stockBefore > 0
                ? Round(((stockBefore * product.PurchasePrice) + totalCost) / newStock, 4)
                : Round(item.UnitCost, 4);

            product.StockQuantity = newStock;
            await _uow.Products.UpdateAsync(product);

            await _uow.StockMovements.AddAsync(new StockMovement
            {
                ProductId = product.Id,
                MovementType = StockMovementType.Giris,
                Quantity = item.Quantity,
                StockBefore = stockBefore,
                StockAfter = newStock,
                LotInfo = new LotReceiptInfo { LotNumber = item.LotNumber, ProductionDate = item.ProductionDate, ExpiresOn = item.ExpiresOn },
                SourceLineIdHint = item.Id,
                ReferenceType = "PurchaseInvoice",
                ReferenceId = added.Id,
                Notes = $"Alış faturası: {invoiceNumber}",
                MovementDate = DateTime.Now
            });
        }

        supplier.TotalDebt = Round(supplier.TotalDebt + total - paidAmount);
        await _uow.Suppliers.UpdateAsync(supplier);

        await _uow.SupplierTransactions.AddAsync(new SupplierTransaction
        {
            SupplierId = supplier.Id,
            PurchaseInvoiceId = added.Id,
            Type = SupplierTransactionType.Borc,
            Amount = total,
            TransactionDate = invoice.InvoiceDate,
            Description = $"Alış faturası: {invoiceNumber}",
            UserId = userId
        });

        if (paidAmount > 0 && paymentMethod.HasValue)
        {
            await _uow.SupplierTransactions.AddAsync(new SupplierTransaction
            {
                SupplierId = supplier.Id,
                PurchaseInvoiceId = added.Id,
                Type = SupplierTransactionType.Odeme,
                Amount = -paidAmount,
                TransactionDate = invoice.InvoiceDate,
                PaymentMethod = paymentMethod,
                Description = $"Fatura peşin ödemesi: {invoiceNumber}",
                UserId = userId
            });
        }

        await _uow.SaveChangesAsync();

        await new AuditService(_uow).LogAsync(
            "Alış Faturası",
            "Alış Faturası",
            added.Id,
            $"{invoiceNumber} | {supplier.Name} | {items.Count} kalem | Ödenen: {paidAmount:N2} ₺",
            total);

        invoice.Supplier = supplier;
        return invoice;
    }

    public async Task<PurchaseInvoice?> GetPurchaseInvoiceByIdAsync(int id)
    {
        return await _uow.PurchaseInvoices.GetByIdAsync(id, i => i.Supplier, i => i.Items);
    }

    public async Task<IEnumerable<PurchaseInvoice>> GetPurchaseInvoicesAsync(
        DateTime? startDate,
        DateTime? endDate,
        int? supplierId = null,
        PurchaseInvoiceStatus? status = null)
    {
        var invoices = await _uow.PurchaseInvoices.GetAllAsync(i => i.Supplier, i => i.Items);
        var query = invoices.AsEnumerable();

        if (startDate.HasValue)
        {
            var start = startDate.Value.Date;
            query = query.Where(i => i.InvoiceDate >= start);
        }

        if (endDate.HasValue)
        {
            var endExclusive = endDate.Value.Date.AddDays(1);
            query = query.Where(i => i.InvoiceDate < endExclusive);
        }

        if (supplierId.HasValue)
        {
            query = query.Where(i => i.SupplierId == supplierId.Value);
        }

        if (status.HasValue)
        {
            query = query.Where(i => i.Status == status.Value);
        }

        return query
            .OrderByDescending(i => i.InvoiceDate)
            .ThenByDescending(i => i.Id)
            .ToList();
    }

    public async Task CancelPurchaseInvoiceAsync(int invoiceId, string? reason = null)
    {
        AccessControl.RequireAdmin("Alış faturası iptali");
        await _uow.ExecuteInTransactionAsync(() => CancelPurchaseInvoiceCoreAsync(invoiceId, reason));
    }

    private async Task CancelPurchaseInvoiceCoreAsync(int invoiceId, string? reason)
    {
        await _uow.PurchaseInvoices.GetFreshByIdAsync(invoiceId);
        var invoice = await _uow.PurchaseInvoices.GetByIdAsync(
            invoiceId, i => i.Supplier, i => i.Items);
        if (invoice == null)
        {
            throw new KeyNotFoundException("Alış faturası bulunamadı.");
        }

        if (invoice.Status == PurchaseInvoiceStatus.IptalEdildi)
        {
            throw new InvalidOperationException("Alış faturası zaten iptal edilmiş.");
        }

        if (invoice.Items.Count == 0)
        {
            throw new InvalidOperationException("Alış faturasında iptal edilecek satır bulunmuyor.");
        }

        var itemIds = invoice.Items.Select(i => i.Id).ToList();
        var linked = await _uow.CarcassBatches.FindAsync(b => !b.IsCancelled &&
            b.PurchaseInvoiceItemId.HasValue && itemIds.Contains(b.PurchaseInvoiceItemId.Value));
        if (linked != null)
            throw new InvalidOperationException($"Bu faturaya bağlı '{linked.BatchNumber}' parçalama partisi var. Önce bağlı parçalamaları iptal edin.");

        var products = new Dictionary<int, Product>();
        foreach (var item in invoice.Items)
        {
            var product = await _uow.Products.GetFreshByIdAsync(item.ProductId);
            if (product == null)
            {
                throw new KeyNotFoundException($"Ürün bulunamadı: {item.ProductNameSnapshot}");
            }

            if (product.StockQuantity < item.Quantity)
            {
                throw new InvalidOperationException(
                    $"{item.ProductNameSnapshot} için stok yetersiz. " +
                    $"Fatura iptali için gereken: {item.Quantity:N3}, mevcut: {product.StockQuantity:N3}.");
            }

            products[product.Id] = product;
        }

        foreach (var item in invoice.Items)
        {
            var product = products[item.ProductId];
            var stockBefore = product.StockQuantity;
            var newStock = Round(stockBefore - item.Quantity, 4);
            var invoiceCost = Round(item.Quantity * item.UnitCost, 4);

            product.StockQuantity = newStock;

            product.PurchasePrice = await StockCostRollback.CalculateAsync(_uow, product,
                stockBefore, item.Quantity, invoiceCost, item.PreviousStock,
                item.PreviousPurchasePrice, "PurchaseInvoice", invoice.Id);

            await _uow.Products.UpdateAsync(product);

            await _uow.StockMovements.AddAsync(new StockMovement
            {
                ProductId = product.Id,
                MovementType = StockMovementType.Cikis,
                Quantity = item.Quantity,
                StockBefore = stockBefore,
                StockAfter = newStock,
                ReferenceType = "PurchaseCancel",
                ReferenceId = invoice.Id,
                Notes = $"Alış faturası iptali: {invoice.InvoiceNumber}",
                MovementDate = DateTime.Now
            });
        }

        invoice.Status = PurchaseInvoiceStatus.IptalEdildi;
        invoice.CancelledAt = DateTime.Now;
        invoice.CancelReason = NormalizeOptional(reason);
        await _uow.PurchaseInvoices.UpdateAsync(invoice);

        var supplier = await _uow.Suppliers.GetFreshByIdAsync(invoice.SupplierId)
            ?? throw new KeyNotFoundException("Tedarikçi bulunamadı.");
        supplier.TotalDebt = Round(supplier.TotalDebt - invoice.TotalAmount + invoice.PaidAmount);
        await _uow.Suppliers.UpdateAsync(supplier);

        await _uow.SupplierTransactions.AddAsync(new SupplierTransaction
        {
            SupplierId = supplier.Id,
            PurchaseInvoiceId = invoice.Id,
            Type = SupplierTransactionType.Iade,
            Amount = -invoice.TotalAmount,
            TransactionDate = DateTime.Now,
            Description = $"Alış faturası iptali: {invoice.InvoiceNumber}"
        });

        if (invoice.PaidAmount > 0)
        {
            if (invoice.PaymentMethod is not (PaymentMethod.Nakit or PaymentMethod.Kart))
            {
                throw new InvalidOperationException(
                    "Peşin ödemenin iade yöntemi bilinmediği için fatura iptal edilemedi.");
            }

            await _uow.SupplierTransactions.AddAsync(new SupplierTransaction
            {
                SupplierId = supplier.Id,
                PurchaseInvoiceId = invoice.Id,
                Type = SupplierTransactionType.Duzeltme,
                Amount = invoice.PaidAmount,
                TransactionDate = DateTime.Now,
                PaymentMethod = invoice.PaymentMethod,
                Description = $"Fatura iptali peşin ödeme iadesi: {invoice.InvoiceNumber}"
            });
        }

        await _uow.SaveChangesAsync();

        await new AuditService(_uow).LogAsync(
            "Alış Faturası İptali",
            "Alış Faturası",
            invoice.Id,
            $"{invoice.InvoiceNumber} | {invoice.Supplier.Name} | {invoice.TotalAmount:N2} ₺" +
            (string.IsNullOrWhiteSpace(reason) ? string.Empty : $" | Sebep: {reason.Trim()}"),
            invoice.TotalAmount);
    }

    private static void NormalizeSupplier(Supplier supplier)
    {
        if (string.IsNullOrWhiteSpace(supplier.Name))
        {
            throw new ArgumentException("Tedarikçi adı boş olamaz.");
        }

        var name = supplier.Name.Trim();
        if (name.Length > 150)
        {
            throw new ArgumentException("Tedarikçi adı 150 karakterden uzun olamaz.");
        }

        supplier.Name = name;
        supplier.ContactName = NormalizeOptional(supplier.ContactName);
        supplier.Phone = NormalizeOptional(supplier.Phone);
        supplier.Email = NormalizeOptional(supplier.Email);
        supplier.Address = NormalizeOptional(supplier.Address);
        supplier.TaxNumber = NormalizeOptional(supplier.TaxNumber);
        supplier.TaxOffice = NormalizeOptional(supplier.TaxOffice);
        supplier.Notes = NormalizeOptional(supplier.Notes);
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static decimal Round(decimal value, int decimals = 2) => Math.Round(value, decimals);
}
