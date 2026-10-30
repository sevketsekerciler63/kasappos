using KasapPOS.Core;

namespace KasapPOS.Services;

public class ProductService : IProductService
{
    private readonly IUnitOfWork _uow;

    public ProductService(IUnitOfWork uow)
    {
        _uow = uow;
    }

    public async Task<IEnumerable<Product>> GetAllProductsAsync()
    {
        var products = await _uow.Products.GetAllAsync(p => p.Category);
        return products.OrderBy(p => p.Name).ToList();
    }

    public async Task<IEnumerable<Category>> GetCategoriesAsync()
    {
        var categories = await _uow.Categories.GetAllAsync();
        return categories.OrderBy(c => c.Name).ToList();
    }

    public async Task<Product?> GetProductByIdAsync(int id)
    {
        return await _uow.Products.GetByIdAsync(id, p => p.Category);
    }

    public async Task<Product?> GetProductByBarcodeAsync(string barcode)
    {
        if (string.IsNullOrWhiteSpace(barcode))
        {
            return null;
        }

        var normalized = barcode.Trim();
        var products = (await _uow.Products.GetAllAsync(p => p.Category)).ToList();

        // Barkod ve ürün kodu her zaman birebir eşleşir.
        var exact = products.FirstOrDefault(p =>
            string.Equals(p.Barcode, normalized, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.ProductCode, normalized, StringComparison.OrdinalIgnoreCase));
        if (exact != null)
        {
            return exact;
        }

        var pluExact = products.FirstOrDefault(p =>
            string.Equals(p.PLUCode, normalized, StringComparison.OrdinalIgnoreCase));
        if (pluExact != null)
        {
            return pluExact;
        }

        // Terazi barkodları PLU'yu sabit uzunlukta gönderir (ör. 000031).
        // Baştaki sıfırlar yok sayılır; birden fazla ürün eşleşirse yanlış ürün
        // satmamak için sonuç bulunamadı kabul edilir.
        if (normalized.Length <= 8 && normalized.All(char.IsDigit))
        {
            var target = NormalizePlu(normalized);
            var matches = products
                .Where(p => !string.IsNullOrWhiteSpace(p.PLUCode) &&
                            string.Equals(NormalizePlu(p.PLUCode!), target, StringComparison.OrdinalIgnoreCase))
                .Take(2)
                .ToList();

            if (matches.Count == 1)
            {
                return matches[0];
            }
        }

        return null;
    }

    public async Task<Product> CreateProductAsync(Product product)
    {
        AccessControl.RequireAdmin("Ürün ekleme");
        ValidateProduct(product);
        await EnsureCategoryExistsAsync(product.CategoryId);

        var barcode = product.Barcode.Trim();
        if (string.IsNullOrWhiteSpace(barcode))
        {
            barcode = GenerateBarcode();
        }

        var productCode = product.ProductCode.Trim();
        if (string.IsNullOrWhiteSpace(productCode))
        {
            productCode = await GenerateUniqueProductCodeAsync();
        }

        var existingProducts = (await _uow.Products.GetAllAsync()).ToList();
        if (existingProducts.Any(p => string.Equals(p.Barcode, barcode, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Bu barkod başka bir üründe kullanılıyor.");
        }

        if (existingProducts.Any(p => string.Equals(p.ProductCode, productCode, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Bu ürün kodu başka bir üründe kullanılıyor.");
        }

        product.Name = product.Name.Trim();
        product.Barcode = barcode;
        product.ProductCode = productCode;
        product.PLUCode = NormalizeOptionalPlu(product.PLUCode);

        if (product.PLUCode != null && existingProducts.Any(p =>
                !string.IsNullOrWhiteSpace(p.PLUCode) &&
                string.Equals(NormalizePlu(p.PLUCode!), NormalizePlu(product.PLUCode), StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Bu PLU kodu başka bir üründe kullanılıyor.");
        }

        product.Description = string.IsNullOrWhiteSpace(product.Description) ? null : product.Description.Trim();
        product.Ingredients = string.IsNullOrWhiteSpace(product.Ingredients) ? null : product.Ingredients.Trim();

        try
        {
            var added = await _uow.Products.AddAsync(product);
            await _uow.SaveChangesAsync();
            await new AuditService(_uow).LogAsync(
                "Ürün Ekleme",
                "Ürün",
                added.Id,
                $"{added.Name} | Barkod: {added.Barcode} | Satış: {added.SalesPrice:N2} ₺ | Alış: {added.PurchasePrice:N2} ₺",
                added.SalesPrice);
            return added;
        }
        catch (Exception ex) when (IsUniqueConstraintError(ex))
        {
            throw new InvalidOperationException("Barkod veya ürün kodu başka bir üründe kullanılıyor. Lütfen bilgileri kontrol edin.", ex);
        }
    }

    public async Task<Product> UpdateProductAsync(Product product)
    {
        AccessControl.RequireAdmin("Ürün ve fiyat düzenleme");
        ValidateProduct(product);
        await EnsureCategoryExistsAsync(product.CategoryId);

        var existing = await _uow.Products.GetByIdAsync(product.Id, p => p.Category);
        if (existing == null)
        {
            throw new KeyNotFoundException("Ürün bulunamadı.");
        }

        if (existing.Unit != product.Unit &&
            (existing.StockQuantity != 0 || product.StockQuantity != 0 ||
             (await _uow.StockMovements.GetAllAsync()).Any(m => m.ProductId == product.Id) ||
             (await _uow.SaleItems.GetAllAsync()).Any(i => i.ProductId == product.Id)))
        {
            throw new InvalidOperationException("Stoğu veya hareket geçmişi bulunan ürünün birimi değiştirilemez. Yeni bir ürün kartı açın.");
        }

        var barcode = product.Barcode.Trim();
        if (string.IsNullOrWhiteSpace(barcode))
        {
            barcode = string.IsNullOrWhiteSpace(existing.Barcode) ? GenerateBarcode() : existing.Barcode;
        }

        var productCode = product.ProductCode.Trim();
        if (string.IsNullOrWhiteSpace(productCode))
        {
            productCode = string.IsNullOrWhiteSpace(existing.ProductCode)
                ? await GenerateUniqueProductCodeAsync()
                : existing.ProductCode;
        }

        var allProducts = (await _uow.Products.GetAllAsync()).ToList();
        if (allProducts.Any(p => p.Id != product.Id && string.Equals(p.Barcode, barcode, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Bu barkod başka bir üründe kullanılıyor.");
        }

        if (allProducts.Any(p => p.Id != product.Id && string.Equals(p.ProductCode, productCode, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Bu ürün kodu başka bir üründe kullanılıyor.");
        }

        var plu = NormalizeOptionalPlu(product.PLUCode);
        if (plu != null && allProducts.Any(p =>
                p.Id != product.Id &&
                !string.IsNullOrWhiteSpace(p.PLUCode) &&
                string.Equals(NormalizePlu(p.PLUCode!), NormalizePlu(plu), StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Bu PLU kodu başka bir üründe kullanılıyor.");
        }

        var stockBefore = existing.StockQuantity;
        var previousSalesPrice = existing.SalesPrice;
        var previousPurchasePrice = existing.PurchasePrice;
        var previousName = existing.Name;

        existing.Name = product.Name.Trim();
        existing.Description = string.IsNullOrWhiteSpace(product.Description) ? null : product.Description.Trim();
        existing.CategoryId = product.CategoryId;
        existing.ProductCode = productCode;
        existing.PLUCode = plu;
        existing.Barcode = barcode;
        existing.Unit = product.Unit;
        existing.PurchasePrice = product.PurchasePrice;
        existing.SalesPrice = product.SalesPrice;
        existing.VatRate = product.VatRate;
        existing.StockQuantity = product.StockQuantity;
        existing.MinStockLevel = product.MinStockLevel;
        existing.ShelfLifeDays = product.ShelfLifeDays;
        existing.Ingredients = string.IsNullOrWhiteSpace(product.Ingredients) ? null : product.Ingredients.Trim();
        existing.IsActive = product.IsActive;

        if (existing.StockQuantity != stockBefore)
        {
            var movement = new StockMovement
            {
                ProductId = existing.Id,
                MovementType = StockMovementType.Duzeltme,
                Quantity = Math.Abs(existing.StockQuantity - stockBefore),
                StockBefore = stockBefore,
                StockAfter = existing.StockQuantity,
                ReferenceType = "ProductEdit",
                ReferenceId = existing.Id,
                Notes = "Ürün düzenleme ekranından stok düzeltmesi",
                MovementDate = DateTime.Now
            };
            await _uow.StockMovements.AddAsync(movement);
        }

        try
        {
            var updated = await _uow.Products.UpdateAsync(existing);
            await _uow.SaveChangesAsync();

            var changes = new List<string> { $"{previousName} → {updated.Name}" };
            if (previousSalesPrice != updated.SalesPrice)
            {
                changes.Add($"satış fiyatı {previousSalesPrice:N2} ₺ → {updated.SalesPrice:N2} ₺");
            }

            if (previousPurchasePrice != updated.PurchasePrice)
            {
                changes.Add($"alış fiyatı {previousPurchasePrice:N2} ₺ → {updated.PurchasePrice:N2} ₺");
            }

            if (stockBefore != updated.StockQuantity)
            {
                changes.Add($"stok {stockBefore:N3} → {updated.StockQuantity:N3}");
            }

            await new AuditService(_uow).LogAsync(
                "Ürün Güncelleme",
                "Ürün",
                updated.Id,
                string.Join(" | ", changes),
                updated.SalesPrice);
            return updated;
        }
        catch (Exception ex) when (IsUniqueConstraintError(ex))
        {
            throw new InvalidOperationException("Barkod veya ürün kodu başka bir üründe kullanılıyor. Lütfen bilgileri kontrol edin.", ex);
        }
    }

    public async Task DeleteProductAsync(int id)
    {
        AccessControl.RequireAdmin("Ürün silme");
        var product = await _uow.Products.GetByIdAsync(id);
        if (product == null)
        {
            throw new KeyNotFoundException("Ürün bulunamadı.");
        }

        await _uow.Products.DeleteAsync(id);
        await _uow.SaveChangesAsync();
        await new AuditService(_uow).LogAsync(
            "Ürün Silme",
            "Ürün",
            product.Id,
            $"{product.Name} | Barkod: {product.Barcode}");
    }

    public async Task<IEnumerable<Product>> GetLowStockProductsAsync()
    {
        var products = await _uow.Products.GetAllAsync(p => p.Category);
        return products
            .Where(p => p.IsActive && p.StockQuantity <= p.MinStockLevel)
            .OrderBy(p => p.StockQuantity)
            .ToList();
    }

    public async Task<bool> UpdateStockAsync(int productId, decimal quantityChange, string movementType, string? notes = null)
    {
        AccessControl.RequireAdmin("Stok düzeltme");
        var product = await _uow.Products.GetByIdAsync(productId);
        if (product == null)
        {
            return false;
        }

        var stockBefore = product.StockQuantity;
        var stockAfter = stockBefore + quantityChange;
        ValueRules.Quantity(product.Unit, Math.Abs(quantityChange));
        ValueRules.Quantity(product.Unit, stockAfter, allowZero: true);
        if (stockAfter < 0)
        {
            throw new InvalidOperationException($"Yetersiz stok: {product.Name}. Mevcut stok: {stockBefore:N3}.");
        }

        product.StockQuantity = stockAfter;
        await _uow.Products.UpdateAsync(product);

        var movement = new StockMovement
        {
            ProductId = productId,
            MovementType = movementType switch
            {
                "Giris" => StockMovementType.Giris,
                "Cikis" => StockMovementType.Cikis,
                "Iade" => StockMovementType.Iade,
                _ => StockMovementType.Duzeltme
            },
            Quantity = Math.Abs(quantityChange),
            StockBefore = stockBefore,
            StockAfter = stockAfter,
            ReferenceType = movementType,
            Notes = notes,
            MovementDate = DateTime.Now
        };

        await _uow.StockMovements.AddAsync(movement);
        await _uow.SaveChangesAsync();
        await new AuditService(_uow).LogAsync(
            "Stok Düzeltme",
            "Ürün",
            product.Id,
            $"{product.Name} | {stockBefore:N3} → {stockAfter:N3} ({movementType})" +
            (string.IsNullOrWhiteSpace(notes) ? string.Empty : $" | {notes.Trim()}"));
        return true;
    }

    public async Task<IEnumerable<Product>> SearchProductsAsync(string searchTerm)
    {
        if (string.IsNullOrWhiteSpace(searchTerm))
        {
            return await GetAllProductsAsync();
        }

        var term = searchTerm.Trim();
        var products = await _uow.Products.GetAllAsync(p => p.Category);

        return products
            .Where(p =>
                p.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                p.Barcode.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                p.ProductCode.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(p.PLUCode) && p.PLUCode.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (p.Category != null && p.Category.Name.Contains(term, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(p => p.Name)
            .ToList();
    }

    private static void ValidateProduct(Product product)
    {
        ValueRules.Quantity(product.Unit, product.StockQuantity, allowZero: true);
        ValueRules.Quantity(product.Unit, product.MinStockLevel, allowZero: true);
        if (string.IsNullOrWhiteSpace(product.Name))
        {
            throw new ArgumentException("Ürün adı boş olamaz.");
        }

        if (product.CategoryId <= 0)
        {
            throw new ArgumentException("Kategori seçilmelidir.");
        }

        if (product.PurchasePrice < 0 || product.SalesPrice < 0)
        {
            throw new ArgumentException("Alış ve satış fiyatları negatif olamaz.");
        }

        if (product.SalesPrice < product.PurchasePrice)
        {
            throw new ArgumentException("Satış fiyatı alış fiyatından düşük olamaz.");
        }

        if (product.StockQuantity < 0 || product.MinStockLevel < 0)
        {
            throw new ArgumentException("Stok ve kritik stok değerleri negatif olamaz.");
        }

        if (product.VatRate < 0 || product.VatRate > 100)
        {
            throw new ArgumentException("KDV oranı 0 ile 100 arasında olmalıdır.");
        }

        if (product.ShelfLifeDays is < 0 or > 3650)
        {
            throw new ArgumentException("Raf ömrü 0 ile 3650 gün arasında olmalıdır.");
        }

        if (product.Ingredients?.Trim().Length > 500)
        {
            throw new ArgumentException("İçerik bilgisi 500 karakterden uzun olamaz.");
        }
    }

    private async Task EnsureCategoryExistsAsync(int categoryId)
    {
        var category = await _uow.Categories.GetByIdAsync(categoryId);
        if (category == null)
        {
            throw new ArgumentException("Seçilen kategori bulunamadı.");
        }
    }

    private static string? NormalizeOptionalPlu(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : NormalizePlu(value);
    }

    private static string NormalizePlu(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length > 0 && trimmed.All(char.IsDigit))
        {
            var withoutLeadingZeros = trimmed.TrimStart('0');
            return withoutLeadingZeros.Length == 0 ? "0" : withoutLeadingZeros;
        }

        return trimmed;
    }

    private async Task<string> GenerateUniqueProductCodeAsync()
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var code = $"P{DateTime.Now:yyMMddHHmmss}{Random.Shared.Next(10, 99)}";
            var existing = (await _uow.Products.GetAllAsync()).Any(p =>
                string.Equals(p.ProductCode, code, StringComparison.OrdinalIgnoreCase));

            if (!existing)
            {
                return code;
            }
        }

        throw new InvalidOperationException("Ürün kodu oluşturulamadı. Lütfen elle bir ürün kodu girin.");
    }

    private static string GenerateBarcode()
    {
        var prefix = "869";
        var body = Random.Shared.Next(0, 1000000000).ToString("D9");
        var first12 = prefix + body;
        var checkDigit = CalculateCheckDigit(first12);
        return first12 + checkDigit;
    }

    private static int CalculateCheckDigit(string first12)
    {
        var sum = 0;
        for (var i = 0; i < 12; i++)
        {
            var digit = int.Parse(first12[i].ToString());
            sum += (i % 2 == 0) ? digit : digit * 3;
        }

        return (10 - (sum % 10)) % 10;
    }

    private static bool IsUniqueConstraintError(Exception ex)
    {
        return ex.InnerException?.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) == true ||
               ex.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase);
    }
}
