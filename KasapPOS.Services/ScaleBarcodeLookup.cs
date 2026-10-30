using KasapPOS.Core;

namespace KasapPOS.Services;

public sealed record ScaleProductMatch(Product Product, VariableWeightBarcode Barcode);

/// <summary>Several barcode profiles may be plausible; order is never a tie breaker.</summary>
public static class ScaleBarcodeLookup
{
    public static async Task<ScaleProductMatch?> FindAsync(
        IProductService products, IEnumerable<VariableWeightBarcode> candidates)
    {
        var matches = new Dictionary<(int, decimal?, decimal?), ScaleProductMatch>();
        var catalog = (await products.GetAllProductsAsync()).ToList();
        foreach (var candidate in candidates)
        {
            // A scale token is a PLU. A different card's generic SKU or fixed
            // barcode must not take precedence over the intended scale PLU.
            foreach (var product in catalog.Where(p => !string.IsNullOrWhiteSpace(p.PLUCode) &&
                Normalize(p.PLUCode!) == Normalize(candidate.ProductCode)))
                matches.TryAdd((product.Id, candidate.Weight, candidate.Price), new(product, candidate));
        }
        if (matches.Count > 1)
            throw new FormatException("Barkod birden fazla ürün veya miktarla eşleşiyor. Ayarlar'da otomatik biçim seçimini kapatıp terazinin doğrulanmış biçimini seçin.");
        var match = matches.Values.SingleOrDefault();
        if (match != null && !match.Product.IsActive)
            throw new FormatException("Etiketteki ürün pasif. Ürün kartını kontrol edin.");
        return match;
    }

    private static string Normalize(string value) => value.Trim().TrimStart('0');
}
