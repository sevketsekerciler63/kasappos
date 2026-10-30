using KasapPOS.Core;

namespace KasapPOS.Services;

public class SaleService : ISaleService
{
    private readonly IUnitOfWork _uow;
    private readonly TimeProvider _clock;

    public SaleService(IUnitOfWork uow, TimeProvider? clock = null)
    {
        _uow = uow;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<IEnumerable<Sale>> GetAllSalesAsync()
    {
        var sales = await _uow.Sales.GetAllAsync(s => s.Customer, s => s.Items, s => s.Payments, s => s.Refunds);
        return sales.OrderByDescending(s => s.SaleDate).ToList();
    }

    public async Task<Sale?> GetSaleByIdAsync(int id)
    {
        return await _uow.Sales.GetByIdAsync(id, s => s.Customer, s => s.Items, s => s.Payments, s => s.Refunds);
    }

    public async Task<Sale> CreateSaleAsync(Sale sale)
    {
        if (!string.IsNullOrWhiteSpace(sale.ClientRequestId))
        {
            if (!Guid.TryParse(sale.ClientRequestId, out var key)) throw new ArgumentException("Satış işlem kimliği geçersiz.");
            sale.ClientRequestId = key.ToString("N");
        }
        else sale.ClientRequestId = null;
        ValueRules.Money(sale.DiscountAmount, "İndirim", allowZero: true);
        ValueRules.Money(sale.PaidAmount, "Alınan tutar", allowZero: true);
        if (sale.Items == null || !sale.Items.Any())
        {
            throw new ArgumentException("Sepet boş olamaz.");
        }
        var fingerprint = SaleRequest.Fingerprint(sale);
        if (sale.Refunds.Any() || sale.Items.Any(i => i.RefundedQuantity != 0 || i.RefundedAmount != 0))
            throw new ArgumentException("Yeni satışa geçmiş iade hareketi veya iade toplamı eklenemez.");

        if (sale.Items.Any(i => i.Quantity <= 0))
        {
            throw new ArgumentException("Ürün miktarı sıfırdan büyük olmalıdır.");
        }

        if (sale.Items.Any(i => i.UnitPrice < 0))
        {
            throw new ArgumentException("Birim fiyat negatif olamaz.");
        }

        if (sale.DiscountAmount < 0)
        {
            throw new ArgumentException("İndirim tutarı negatif olamaz.");
        }

        Sale? createdSale = null;

        await _uow.ExecuteInTransactionAsync(async () =>
        {
            if (sale.ClientRequestId != null)
            {
                var previous = await _uow.Sales.FindAsync(s => s.ClientRequestId == sale.ClientRequestId,
                    s => s.Items, s => s.Payments, s => s.Customer);
                if (previous != null)
                {
                    if (fingerprint != previous.RequestFingerprint && fingerprint != SaleRequest.Fingerprint(previous))
                        throw new SaleRequestConflictException(previous.Id, previous.SaleNumber);
                    createdSale = previous;
                    return;
                }
            }
            sale.RequestFingerprint = sale.ClientRequestId == null ? null : fingerprint;
            var occurredAt = _clock.GetLocalNow().DateTime;
            var requestedQuantities = sale.Items
                .GroupBy(i => i.ProductId)
                .ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));

            var products = new Dictionary<int, Product>();
            foreach (var entry in requestedQuantities)
            {
                var product = await _uow.Products.GetFreshByIdAsync(entry.Key);
                if (product == null)
                {
                    throw new KeyNotFoundException("Sepetteki bir ürün veritabanında bulunamadı.");
                }

                if (!product.IsActive)
                {
                    throw new InvalidOperationException($"'{product.Name}' ürünü satışta değil.");
                }

                if (product.StockQuantity < entry.Value)
                {
                    throw new InvalidOperationException(
                        $"Yetersiz stok: {product.Name}. Mevcut: {product.StockQuantity:N3}, istenen: {entry.Value:N3}.");
                }

                products[entry.Key] = product;
            }

            foreach (var item in sale.Items)
            {
                var product = products[item.ProductId];
                if (product.Unit == ProductUnit.Adet && item.Quantity != decimal.Truncate(item.Quantity))
                {
                    throw new ArgumentException($"'{product.Name}' için adet miktarı tam sayı olmalıdır.");
                }
                item.ProductNameSnapshot = string.IsNullOrWhiteSpace(item.ProductNameSnapshot)
                    ? product.Name
                    : item.ProductNameSnapshot;
                item.UnitPrice = item.UnitPrice <= 0 ? product.SalesPrice : item.UnitPrice;
                item.TotalPrice = Math.Round(item.UnitPrice * item.Quantity, 2);
                item.Unit = product.Unit == ProductUnit.Kilogram ? "kg" : "adet";
                item.VatRate = product.VatRate;
                item.CostPrice = product.PurchasePrice;
                item.CostAmount = Math.Round(product.PurchasePrice * item.Quantity, 2);
            }

            // Fiyatı sıfır bırakılan satırlar ürün fiyatıyla doldurulduktan sonra ara toplam,
            // indirim, KDV ve ödeme tek seferde nihai tutar üzerinden hesaplanır.
            var subtotal = Math.Round(sale.Items.Sum(i => i.TotalPrice), 2);

            if (sale.DiscountAmount > subtotal)
            {
                throw new ArgumentException("İndirim tutarı ara toplamdan büyük olamaz.");
            }

            await EnforceCashierDiscountLimitAsync(subtotal, sale.DiscountAmount);

            sale.TotalAmount = Math.Round(subtotal - sale.DiscountAmount, 2);
            if (sale.TotalAmount <= 0)
            {
                throw new ArgumentException("Toplam tutar sıfırdan büyük olmalıdır.");
            }

            if (sale.PaymentMethod == PaymentMethod.Veresiye && !sale.CustomerId.HasValue)
            {
                throw new ArgumentException("Veresiye satış için müşteri seçilmelidir.");
            }

            ValidatePayment(sale);

            // Karma ödeme satırları satış kaydedilirken ayrı ayrı yazılır.
            var mixedAllocations = sale.PaymentMethod == PaymentMethod.Karma
                ? sale.Payments
                    .Where(p => !p.IsRefund && p.Amount > 0)
                    .Select(p => (p.Method, p.Amount))
                    .ToList()
                : null;
            if (mixedAllocations != null)
            {
                sale.Payments.Clear();
            }

            ApplyTaxes(sale, subtotal);

            sale.SaleNumber = GenerateSaleNumber();
            sale.SaleDate = occurredAt;
            sale.Status = SaleStatus.Tamamlandi;
            sale.RefundedAmount = 0;
            sale.CancelledAt = null;
            sale.CancelReason = null;

            var addedSale = await _uow.Sales.AddAsync(sale);
            await _uow.SaveChangesAsync();

            foreach (var item in sale.Items)
            {
                var product = products[item.ProductId];
                var stockBefore = product.StockQuantity;

                product.StockQuantity -= item.Quantity;
                await _uow.Products.UpdateAsync(product);

                await _uow.StockMovements.AddAsync(new StockMovement
                {
                    ProductId = product.Id,
                    MovementType = StockMovementType.Cikis,
                    Quantity = item.Quantity,
                    StockBefore = stockBefore,
                    StockAfter = product.StockQuantity,
                    SaleItemIdHint = item.Id,
                    ReferenceType = "Sale",
                    ReferenceId = addedSale.Id,
                    Notes = $"Satış: {addedSale.SaleNumber}",
                    MovementDate = occurredAt
                });
            }

            Payment? prepayment = null;
            if (sale.PaymentMethod == PaymentMethod.Veresiye)
            {
                if (sale.PaidAmount > 0)
                {
                    prepayment = await _uow.Payments.AddAsync(new Payment
                    {
                        SaleId = addedSale.Id,
                        CustomerId = sale.CustomerId,
                        Amount = sale.PaidAmount,
                        Method = PaymentMethod.Nakit,
                        PaymentDate = occurredAt,
                        IsRefund = false,
                        Notes = $"Veresiye peşinatı: {addedSale.SaleNumber}"
                    });

                    // Ödeme kimliği cari harekete yazılacağı için önce kaydedilir.
                    await _uow.SaveChangesAsync();
                }
            }
            else if (sale.PaymentMethod == PaymentMethod.Karma)
            {
                foreach (var allocation in mixedAllocations ?? new List<(PaymentMethod Method, decimal Amount)>())
                {
                    await _uow.Payments.AddAsync(new Payment
                    {
                        SaleId = addedSale.Id,
                        CustomerId = sale.CustomerId,
                        Amount = allocation.Amount,
                        Method = allocation.Method,
                        PaymentDate = occurredAt,
                        IsRefund = false,
                        Notes = $"Karma ödeme ({allocation.Method}): {addedSale.SaleNumber}"
                    });
                }
            }
            else
            {
                await _uow.Payments.AddAsync(new Payment
                {
                    SaleId = addedSale.Id,
                    CustomerId = sale.CustomerId,
                    Amount = sale.TotalAmount,
                    Method = sale.PaymentMethod,
                    PaymentDate = occurredAt,
                    IsRefund = false,
                    Notes = $"Satış ödemesi: {addedSale.SaleNumber}"
                });
            }

            if (sale.PaymentMethod == PaymentMethod.Veresiye && sale.CustomerId.HasValue)
            {
                var customer = await _uow.Customers.GetByIdAsync(sale.CustomerId.Value);
                if (customer == null)
                {
                    throw new KeyNotFoundException("Veresiye satış için seçilen müşteri bulunamadı.");
                }
                if (!customer.IsActive)
                {
                    throw new InvalidOperationException("Pasif müşteriye yeni veresiye satış yapılamaz.");
                }

                await _uow.CustomerTransactions.AddAsync(new CustomerTransaction
                {
                    CustomerId = customer.Id,
                    SaleId = addedSale.Id,
                    Type = CustomerTransactionType.Borc,
                    Amount = sale.TotalAmount,
                    TransactionDate = occurredAt,
                    Description = $"Veresiye satış: {addedSale.SaleNumber}"
                });

                if (prepayment != null)
                {
                    await _uow.CustomerTransactions.AddAsync(new CustomerTransaction
                    {
                        CustomerId = customer.Id,
                        SaleId = addedSale.Id,
                        PaymentId = prepayment.Id,
                        Type = CustomerTransactionType.Tahsilat,
                        Amount = -sale.PaidAmount,
                        TransactionDate = occurredAt,
                        Description = $"Veresiye peşinatı: {addedSale.SaleNumber}"
                    });
                }

                var debtAmount = Math.Round(sale.TotalAmount - sale.PaidAmount, 2);
                customer.TotalDebt = Math.Round(customer.TotalDebt + debtAmount, 2);
                await _uow.Customers.UpdateAsync(customer);
            }

            await _uow.SaveChangesAsync();

            await new AuditService(_uow).LogAsync(
                "Satış",
                "Satış",
                addedSale.Id,
                $"{addedSale.SaleNumber} | {sale.Items.Count} kalem | {sale.PaymentMethod}" +
                (sale.DiscountAmount > 0 ? $" | İndirim: {sale.DiscountAmount:N2} ₺" : string.Empty),
                addedSale.TotalAmount);

            addedSale.Customer = sale.Customer;
            createdSale = addedSale;
        });

        return createdSale ?? throw new InvalidOperationException("Satış oluşturulamadı.");
    }

    public async Task CancelSaleAsync(int saleId)
    {
        AccessControl.RequireAdmin("Satış iptali");
        await ReverseSaleAsync(saleId, SaleStatus.IptalEdildi, null);
    }

    public async Task RefundSaleAsync(int saleId, string? reason = null)
    {
        AccessControl.RequireAdmin("Satış iadesi");
        await ReverseSaleAsync(saleId, SaleStatus.IadeEdildi, reason);
    }

    public async Task<SaleRefundResult> RefundItemsAsync(
        int saleId,
        IReadOnlyList<SaleRefundLineInput> lines,
        string? reason = null)
    {
        AccessControl.RequireAdmin("Kısmi satış iadesi");

        if (lines == null || lines.Count == 0)
        {
            throw new ArgumentException("İade edilecek en az bir satır seçilmelidir.");
        }

        if (lines.Any(l => l == null || l.Quantity <= 0))
        {
            throw new ArgumentException("İade miktarı sıfırdan büyük olmalıdır.");
        }

        if (lines.Select(l => l.SaleItemId).Distinct().Count() != lines.Count)
        {
            throw new ArgumentException("Aynı satış satırı için birden fazla iade girişi yapılamaz.");
        }

        SaleRefundResult? result = null;

        await _uow.ExecuteInTransactionAsync(async () =>
        {
            var occurredAt = _clock.GetLocalNow().DateTime;
            var sale = await _uow.Sales.GetByIdAsync(saleId, s => s.Items, s => s.Payments, s => s.Refunds);
            if (sale == null)
            {
                throw new KeyNotFoundException("Satış bulunamadı.");
            }

            if (sale.Status is SaleStatus.IptalEdildi or SaleStatus.IadeEdildi)
            {
                throw new InvalidOperationException("İptal edilmiş veya tamamen iade edilmiş satışta işlem yapılamaz.");
            }

            if (sale.Items.Count == 0)
            {
                throw new InvalidOperationException("Satışta iade edilecek satır bulunmuyor.");
            }

            await PreserveLegacyRefundsAsync(sale);
            if (sale.Refunds.Any(r => r.IsLegacy && !r.SaleItemId.HasValue) ||
                sale.RefundedAmount != sale.Items.Sum(i => i.RefundedAmount))
                throw new InvalidOperationException("Eski iadenin satır dağılımı satış toplamıyla uyuşmuyor. Yeni iade öncesi veri mutabakatı gerekir.");
            var before = SaleReportLines.Net(sale).ToDictionary(line => line.SaleItemId);
            var remainingAmount = Math.Max(0m, Math.Round(sale.TotalAmount - sale.RefundedAmount, 2));
            if (sale.Items.All(item => item.RefundedQuantity >= item.Quantity))
            {
                throw new InvalidOperationException("Satışta iade edilecek tutar kalmadı.");
            }

            var plans = new List<(SaleItem Item, decimal Quantity, decimal Amount)>();
            var discountedLines = SaleReportLines.Discounted(sale).ToDictionary(line => line.Item.Id, line => line.Amount);
            foreach (var line in lines)
            {
                var item = sale.Items.FirstOrDefault(i => i.Id == line.SaleItemId);
                if (item == null)
                {
                    throw new InvalidOperationException("İade satırı bu satışa ait değil.");
                }

                var remainingQuantity = Math.Round(item.Quantity - item.RefundedQuantity, 4);
                ValueRules.Quantity(item.Unit == "adet" ? ProductUnit.Adet : ProductUnit.Kilogram, line.Quantity);
                if (line.Quantity > remainingQuantity)
                {
                    throw new InvalidOperationException(
                        $"'{item.ProductNameSnapshot}' için iade miktarı kalan miktardan fazla. " +
                        $"Kalan: {remainingQuantity:N3} {item.Unit}.");
                }

                var discountedLine = discountedLines[item.Id];
                var net = line.Quantity == remainingQuantity
                    ? Math.Max(0m, discountedLine - item.RefundedAmount)
                    : Math.Round(discountedLine * line.Quantity / item.Quantity, 2);
                plans.Add((item, line.Quantity, net));
            }

            var refundAmount = Math.Round(plans.Sum(p => p.Amount), 2);
            var completesSale = sale.Items.All(item =>
            {
                var refundQuantity = plans.FirstOrDefault(p => p.Item.Id == item.Id).Quantity;
                return item.RefundedQuantity + refundQuantity >= item.Quantity;
            });

            // Satır bazlı yuvarlama artığı kalmasın: tüm satırlar iade ediliyorsa
            // kalan net tutarın tamamı iade edilir.
            if (completesSale)
            {
                refundAmount = remainingAmount;
            }

            refundAmount = Math.Min(refundAmount, remainingAmount);
            if (refundAmount < 0)
            {
                throw new InvalidOperationException("İade tutarı negatif olamaz.");
            }

            var roundingDifference = Math.Round(refundAmount - plans.Sum(p => p.Amount), 2);
            if (roundingDifference != 0 && plans.Count > 0)
            {
                var last = plans[^1];
                plans[^1] = (last.Item, last.Quantity, Math.Max(0m, last.Amount + roundingDifference));
            }

            foreach (var plan in plans)
            {
                var item = plan.Item;
                var product = await _uow.Products.GetHistoricalByIdAsync(item.ProductId);
                if (product == null)
                {
                    throw new InvalidOperationException(
                        $"Satıştaki '{item.ProductNameSnapshot}' ürünü bulunamadı. Stok iadesi yapılamadı.");
                }

                var stockBefore = product.StockQuantity;
                await RetainHistoricalProductAsync(product);
                product.StockQuantity += plan.Quantity;
                await _uow.Products.UpdateAsync(product);

                await _uow.StockMovements.AddAsync(new StockMovement
                {
                    ProductId = product.Id,
                    MovementType = StockMovementType.Iade,
                    Quantity = plan.Quantity,
                    StockBefore = stockBefore,
                    StockAfter = product.StockQuantity,
                    SaleItemIdHint = item.Id,
                    ReferenceType = "SalePartialRefund",
                    ReferenceId = sale.Id,
                    Notes = $"Kısmi satış iadesi: {sale.SaleNumber}",
                    MovementDate = occurredAt
                });

                item.RefundedQuantity = Math.Round(item.RefundedQuantity + plan.Quantity, 4);
                item.RefundedAmount = Math.Round(item.RefundedAmount + plan.Amount, 2);
                await _uow.SaleItems.UpdateAsync(item);
            }

            var originalPayments = sale.Payments
                .Where(p => !p.IsRefund && p.Amount > 0)
                .ToList();
            var originalPaid = Math.Round(originalPayments.Sum(p => p.Amount), 2);
            var previousRefundPaid = Math.Round(
                -sale.Payments.Where(p => p.IsRefund && p.Amount < 0).Sum(p => p.Amount), 2);
            var paidRatio = sale.TotalAmount > 0
                ? Math.Clamp(originalPaid / sale.TotalAmount, 0m, 1m)
                : 0m;
            var paymentRefund = Math.Min(
                Math.Round(refundAmount * paidRatio, 2),
                Math.Max(0m, originalPaid - previousRefundPaid));

            if (paymentRefund > 0 && originalPaid > 0)
            {
                var remainingPaymentRefund = paymentRefund;
                for (var index = 0; index < originalPayments.Count; index++)
                {
                    var payment = originalPayments[index];
                    var share = index == originalPayments.Count - 1
                        ? remainingPaymentRefund
                        : Math.Round(paymentRefund * (payment.Amount / originalPaid), 2);
                    share = Math.Min(share, remainingPaymentRefund);
                    if (share <= 0)
                    {
                        continue;
                    }

                    remainingPaymentRefund = Math.Round(remainingPaymentRefund - share, 2);
                    await _uow.Payments.AddAsync(new Payment
                    {
                        SaleId = sale.Id,
                        CustomerId = payment.CustomerId ?? sale.CustomerId,
                        Amount = -share,
                        Method = payment.Method,
                        PaymentDate = occurredAt,
                        IsRefund = true,
                        Notes = $"Kısmi iade: {sale.SaleNumber}"
                    });
                }
            }

            var debtAdjustment = Math.Round(refundAmount - paymentRefund, 2);
            if (debtAdjustment > 0 && sale.CustomerId.HasValue)
            {
                var customer = await _uow.Customers.GetHistoricalByIdAsync(sale.CustomerId.Value);
                if (customer != null)
                {
                    await RetainHistoricalCustomerAsync(customer);
                    await _uow.CustomerTransactions.AddAsync(new CustomerTransaction
                    {
                        CustomerId = customer.Id,
                        SaleId = sale.Id,
                        Type = CustomerTransactionType.Iade,
                        Amount = -debtAdjustment,
                        TransactionDate = occurredAt,
                        Description = $"Kısmi iade: {sale.SaleNumber}"
                    });

                    // Tam iptalde olduğu gibi sıfırda kırpılmaz; müşteri sonradan
                    // ödeme yaptıysa alacağı negatif bakiyede korunur.
                    customer.TotalDebt = Math.Round(customer.TotalDebt - debtAdjustment, 2);
                    await _uow.Customers.UpdateAsync(customer);
                }
            }

            sale.RefundedAmount = Math.Round(sale.RefundedAmount + refundAmount, 2);
            var fullyRefunded = sale.Items.All(i => i.RefundedQuantity >= i.Quantity);
            sale.Status = fullyRefunded ? SaleStatus.IadeEdildi : SaleStatus.KismiIade;
            sale.CancelledAt = occurredAt;
            await RecordRefundAsync(sale, before, plans, occurredAt, sale.Status, reason);
            if (!string.IsNullOrWhiteSpace(reason))
            {
                sale.CancelReason = reason.Trim();
            }

            await _uow.Sales.UpdateAsync(sale);
            await _uow.SaveChangesAsync();

            await new AuditService(_uow).LogAsync(
                fullyRefunded ? "Satış İadesi" : "Kısmi Satış İadesi",
                "Satış",
                sale.Id,
                $"{sale.SaleNumber} | {plans.Count} kalem | İade: {refundAmount:N2} ₺" +
                (paymentRefund > 0 ? $" | Ödeme: {paymentRefund:N2} ₺" : string.Empty) +
                (debtAdjustment > 0 ? $" | Cari: {debtAdjustment:N2} ₺" : string.Empty) +
                (string.IsNullOrWhiteSpace(reason) ? string.Empty : $" | Sebep: {reason.Trim()}"),
                refundAmount);

            result = new SaleRefundResult
            {
                SaleId = sale.Id,
                RefundedAmount = refundAmount,
                TotalRefundedAmount = sale.RefundedAmount,
                RemainingAmount = Math.Round(sale.TotalAmount - sale.RefundedAmount, 2),
                Status = sale.Status
            };
        });

        return result ?? throw new InvalidOperationException("İade işlemi tamamlanamadı.");
    }

    private async Task ReverseSaleAsync(int saleId, SaleStatus targetStatus, string? reason)
    {
        await _uow.ExecuteInTransactionAsync(async () =>
        {
            var occurredAt = _clock.GetLocalNow().DateTime;
            var sale = await _uow.Sales.GetByIdAsync(saleId, s => s.Items, s => s.Payments, s => s.Refunds);
            if (sale == null)
            {
                throw new KeyNotFoundException("Satış bulunamadı.");
            }

            if (sale.Status == SaleStatus.IptalEdildi || sale.Status == SaleStatus.IadeEdildi)
            {
                throw new InvalidOperationException("Bu satış zaten iptal edilmiş veya iade edilmiş.");
            }

            if (sale.Status != SaleStatus.Tamamlandi)
            {
                throw new InvalidOperationException("Yalnızca tamamlanmış satışlar iptal edilebilir.");
            }
            if (sale.RefundedAmount != 0 || sale.Items.Any(i => i.RefundedQuantity != 0 || i.RefundedAmount != 0))
                throw new InvalidOperationException("Bu fişte önceki iade var. Kalan satırlar için kısmi iade işlemini kullanın.");

            await PreserveLegacyRefundsAsync(sale);
            var before = SaleReportLines.Net(sale).ToDictionary(line => line.SaleItemId);
            var plans = sale.Items.Select(item => (Item: item, Quantity: item.Quantity,
                Amount: SaleReportLines.Discounted(sale).Single(line => line.Item.Id == item.Id).Amount)).ToList();
            foreach (var item in sale.Items)
            {
                var product = await _uow.Products.GetHistoricalByIdAsync(item.ProductId);
                if (product == null)
                {
                    throw new InvalidOperationException(
                        $"Satıştaki '{item.ProductNameSnapshot}' ürünü bulunamadı. Stok iadesi yapılamadı.");
                }

                var stockBefore = product.StockQuantity;
                await RetainHistoricalProductAsync(product);
                product.StockQuantity += item.Quantity;
                await _uow.Products.UpdateAsync(product);

                item.RefundedQuantity = item.Quantity;
                item.RefundedAmount = SaleReportLines.Discounted(sale).Single(line => line.Item.Id == item.Id).Amount;
                await _uow.SaleItems.UpdateAsync(item);

                await _uow.StockMovements.AddAsync(new StockMovement
                {
                    ProductId = product.Id,
                    MovementType = StockMovementType.Iade,
                    Quantity = item.Quantity,
                    StockBefore = stockBefore,
                    StockAfter = product.StockQuantity,
                    SaleItemIdHint = item.Id,
                    ReferenceType = targetStatus == SaleStatus.IptalEdildi ? "SaleCancel" : "SaleRefund",
                    ReferenceId = sale.Id,
                    Notes = targetStatus == SaleStatus.IptalEdildi
                        ? $"Satış iptali: {sale.SaleNumber}"
                        : $"Satış iadesi: {sale.SaleNumber}",
                    MovementDate = occurredAt
                });
            }

            var originalPayments = sale.Payments
                .Where(p => !p.IsRefund && p.Amount > 0)
                .ToList();

            foreach (var payment in originalPayments)
            {
                await _uow.Payments.AddAsync(new Payment
                {
                    SaleId = sale.Id,
                    CustomerId = payment.CustomerId ?? sale.CustomerId,
                    Amount = -payment.Amount,
                    Method = payment.Method,
                    PaymentDate = occurredAt,
                    IsRefund = true,
                    Notes = targetStatus == SaleStatus.IptalEdildi
                        ? $"Satış iptali iadesi: {sale.SaleNumber}"
                        : $"Satış iadesi: {sale.SaleNumber}"
                });
            }

            sale.RefundedAmount = sale.TotalAmount;

            if (sale.PaymentMethod == PaymentMethod.Veresiye && sale.CustomerId.HasValue)
            {
                var customer = await _uow.Customers.GetHistoricalByIdAsync(sale.CustomerId.Value);
                if (customer != null)
                {
                    var debtAmount = Math.Round(sale.TotalAmount - sale.PaidAmount, 2);
                    if (debtAmount != 0)
                    {
                        await RetainHistoricalCustomerAsync(customer);
                        await _uow.CustomerTransactions.AddAsync(new CustomerTransaction
                        {
                            CustomerId = customer.Id,
                            SaleId = sale.Id,
                            Type = CustomerTransactionType.Iade,
                            Amount = -debtAmount,
                            TransactionDate = occurredAt,
                            Description = targetStatus == SaleStatus.IptalEdildi
                                ? $"Satış iptali: {sale.SaleNumber}"
                                : $"Satış iadesi: {sale.SaleNumber}"
                        });

                        // Bilinçli olarak sıfırda kırpılmaz: müşteri sonradan ödeme yaptıysa
                        // bakiye negatife düşer ve müşterinin alacağı korunur.
                        customer.TotalDebt = Math.Round(customer.TotalDebt - debtAmount, 2);
                        await _uow.Customers.UpdateAsync(customer);
                    }
                }
            }

            sale.Status = targetStatus;
            sale.CancelledAt = occurredAt;
            sale.CancelReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
            await RecordRefundAsync(sale, before, plans, occurredAt, targetStatus, reason);
            await _uow.Sales.UpdateAsync(sale);
            await _uow.SaveChangesAsync();

            await new AuditService(_uow).LogAsync(
                targetStatus == SaleStatus.IptalEdildi ? "Satış İptali" : "Satış İadesi",
                "Satış",
                sale.Id,
                $"{sale.SaleNumber} | {sale.TotalAmount:N2} ₺" +
                (string.IsNullOrWhiteSpace(reason) ? string.Empty : $" | Sebep: {reason.Trim()}"),
                sale.TotalAmount);
        });
    }

    private async Task PreserveLegacyRefundsAsync(Sale sale)
    {
        foreach (var row in SaleRefundHistory.LegacyBaseline(sale))
            await _uow.SaleRefunds.AddAsync(row);
        if (new SalePeriodReport(new[] { sale }, null, null).InconsistentRefundCount > 0)
            throw new InvalidOperationException("İade hareketleri ile fiş sayaçları uyuşmuyor. Yeni iade öncesi veri mutabakatı gerekir.");
    }

    private async Task RecordRefundAsync(Sale sale, IReadOnlyDictionary<int, SaleReportLine> before,
        IReadOnlyList<(SaleItem Item, decimal Quantity, decimal Amount)> plans,
        DateTime occurredAt, SaleStatus kind, string? reason)
    {
        var after = SaleReportLines.Net(sale).ToDictionary(line => line.SaleItemId);
        var operation = Guid.NewGuid().ToString("N");
        foreach (var plan in plans)
            await _uow.SaleRefunds.AddAsync(new SaleRefund
            {
                SaleId = sale.Id,
                SaleItemId = plan.Item.Id,
                OperationId = operation,
                OccurredAt = occurredAt,
                Kind = kind,
                ProductId = plan.Item.ProductId,
                ProductName = plan.Item.ProductNameSnapshot,
                Unit = plan.Item.Unit ?? "",
                Quantity = plan.Quantity,
                Amount = plan.Amount,
                TaxAmount = before[plan.Item.Id].Tax - after[plan.Item.Id].Tax,
                CostAmount = before[plan.Item.Id].Cost - after[plan.Item.Id].Cost,
                Username = UserContext.Username,
                Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim()
            });
    }

    private async Task RetainHistoricalCustomerAsync(Customer customer)
    {
        if (!customer.IsDeleted) return;
        // An old refund may create a credit. Keep that balance visible in the
        // customer ledger without allowing new credit sales to this card.
        customer.IsDeleted = false;
        customer.IsActive = false;
        await new AuditService(_uow).LogAsync("İade Cari Kartı", "Müşteri", customer.Id,
            "Geçmiş satış iadesi nedeniyle cari kart pasif olarak geri getirildi.");
    }

    private async Task RetainHistoricalProductAsync(Product product)
    {
        if (!product.IsDeleted) return;
        product.IsDeleted = false;
        product.IsActive = false;
        await new AuditService(_uow).LogAsync("İade Ürün Kartı", "Ürün", product.Id,
            "İade stoğunun görünür kalması için ürün kartı pasif olarak geri getirildi.");
    }

    public async Task<IEnumerable<Sale>> GetSalesByDateRangeAsync(DateTime startDate, DateTime endDate)
    {
        return await GetSalesFilteredAsync(startDate, endDate, null, null);
    }

    public async Task<IEnumerable<Sale>> GetSalesFilteredAsync(
        DateTime? startDate,
        DateTime? endDate,
        SaleStatus? status,
        string? searchTerm)
    {
        var sales = await _uow.Sales.GetAllAsync(s => s.Customer, s => s.Items, s => s.Payments, s => s.Refunds);
        IEnumerable<Sale> query = sales;

        if (startDate.HasValue)
        {
            var start = startDate.Value.Date;
            query = query.Where(s => s.SaleDate >= start);
        }

        if (endDate.HasValue)
        {
            var endExclusive = endDate.Value.Date.AddDays(1);
            query = query.Where(s => s.SaleDate < endExclusive);
        }

        if (status.HasValue)
        {
            query = query.Where(s => s.Status == status.Value);
        }

        if (!string.IsNullOrWhiteSpace(searchTerm))
        {
            var term = searchTerm.Trim();
            query = query.Where(s =>
                s.SaleNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (s.Customer != null && s.Customer.Name.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                s.Items.Any(i => i.ProductNameSnapshot.Contains(term, StringComparison.OrdinalIgnoreCase)));
        }

        return query.OrderByDescending(s => s.SaleDate).ToList();
    }

    public async Task<decimal> GetTotalSalesAsync(DateTime date)
    {
        var sales = await GetAllSalesAsync();
        return new SalePeriodReport(sales, date, date).Revenue;
    }

    private static void ApplyTaxes(Sale sale, decimal subtotal)
    {
        if (subtotal <= 0)
        {
            sale.TaxAmount = 0;
            return;
        }

        var netRatio = (sale.TotalAmount) / subtotal;
        decimal totalTax = 0;

        foreach (var item in sale.Items)
        {
            var discountedLine = item.TotalPrice * netRatio;
            var rate = item.VatRate;
            var vat = rate > 0
                ? Math.Round(discountedLine * rate / (100m + rate), 2)
                : 0m;

            item.VatAmount = vat;
            totalTax += vat;
        }

        sale.TaxAmount = Math.Round(totalTax, 2);
    }

    private static void ValidatePayment(Sale sale)
    {
        switch (sale.PaymentMethod)
        {
            case PaymentMethod.Nakit:
                if (sale.PaidAmount < sale.TotalAmount)
                {
                    throw new InvalidOperationException("Alınan para toplam tutardan az olamaz.");
                }

                sale.ChangeAmount = Math.Round(sale.PaidAmount - sale.TotalAmount, 2);
                break;

            case PaymentMethod.Karma:
                ValidateMixedPayment(sale);
                break;

            case PaymentMethod.Kart:
                sale.PaidAmount = sale.TotalAmount;
                sale.ChangeAmount = 0;
                break;

            case PaymentMethod.Veresiye:
                if (sale.PaidAmount < 0 || sale.PaidAmount > sale.TotalAmount)
                {
                    throw new InvalidOperationException("Veresiye peşinat tutarı geçersiz.");
                }

                sale.ChangeAmount = 0;
                break;

            default:
                throw new InvalidOperationException("Geçersiz ödeme yöntemi.");
        }
    }

    private static void ValidateMixedPayment(Sale sale)
    {
        if (sale.Payments.Any(p => p.IsRefund || p.Amount <= 0 || p.Amount != Math.Round(p.Amount, 2)))
        {
            throw new InvalidOperationException("Karma ödeme kalemleri pozitif ve en fazla iki ondalıklı olmalıdır.");
        }
        var allocations = sale.Payments
            .Where(p => !p.IsRefund && p.Amount > 0)
            .ToList();

        if (allocations.Any(p => p.Method is not (PaymentMethod.Nakit or PaymentMethod.Kart)))
        {
            throw new InvalidOperationException("Karma ödemede yalnızca nakit ve kart kullanılabilir.");
        }

        var cash = Math.Round(allocations.Where(p => p.Method == PaymentMethod.Nakit).Sum(p => p.Amount), 2);
        var card = Math.Round(allocations.Where(p => p.Method == PaymentMethod.Kart).Sum(p => p.Amount), 2);

        if (cash <= 0 || card <= 0)
        {
            throw new InvalidOperationException(
                "Karma ödemede hem nakit hem kart tutarı sıfırdan büyük olmalıdır.");
        }

        if (cash + card != sale.TotalAmount)
        {
            throw new InvalidOperationException(
                $"Karma ödeme toplamı satış tutarına eşit olmalıdır. " +
                $"Nakit: {cash:N2} ₺, Kart: {card:N2} ₺, Toplam: {sale.TotalAmount:N2} ₺.");
        }

        if (sale.ChangeAmount < 0)
        {
            throw new InvalidOperationException("Para üstü negatif olamaz.");
        }

        sale.ChangeAmount = Math.Round(sale.ChangeAmount, 2);
        sale.PaidAmount = Math.Round(sale.TotalAmount + sale.ChangeAmount, 2);
    }

    private static string GenerateSaleNumber()
    {
        return $"S{DateTime.Now:yyyyMMddHHmmssfff}{Random.Shared.Next(100, 999)}";
    }

    /// <summary>
    /// Kasiyer oturumunda indirim, ayarlarda tanımlı yüzde sınırını aşamaz.
    /// Yönetici ve oturumsuz (test/bakım) kullanım sınırsızdır.
    /// </summary>
    private async Task EnforceCashierDiscountLimitAsync(decimal subtotal, decimal discountAmount)
    {
        if (!UserContext.IsAuthenticated || UserContext.IsAdmin || discountAmount <= 0)
        {
            return;
        }

        var settings = await _uow.AppSettings.GetAllAsync();
        var rawLimit = settings.FirstOrDefault(s =>
            string.Equals(s.Key, "CashierDiscountLimitPercent", StringComparison.OrdinalIgnoreCase))?.Value;
        var limitPercent = decimal.TryParse(
            rawLimit,
            System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture,
            out var parsed)
            ? parsed
            : 10m;

        if (limitPercent < 0)
        {
            limitPercent = 0;
        }

        var maxDiscount = Math.Round(subtotal * limitPercent / 100m, 2);
        if (discountAmount > maxDiscount)
        {
            throw new UnauthorizedAccessException(
                $"Kasiyer indirimi en fazla %{limitPercent:N0} olabilir. " +
                $"Bu satışta en fazla {maxDiscount:N2} ₺ indirim yapılabilir.");
        }
    }
}
