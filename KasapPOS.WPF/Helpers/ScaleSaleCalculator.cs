namespace KasapPOS.WPF.Helpers;

/// <summary>
/// Terazi barkodundan gelen ağırlık/fiyat bilgisini satış satırına dönüştürür.
/// Etiketin gerçek ağırlığı bulunmadan güncel fiyattan stok miktarı türetilmez.
/// </summary>
public static class ScaleSaleCalculator
{
    public static ScaleSaleResolution Resolve(
        decimal? weightKg,
        decimal? price,
        decimal productSalesPrice,
        decimal fallbackQuantity)
    {
        if (weightKg is > 0)
        {
            var quantity = weightKg.Value;
            var unitPrice = price is > 0
                ? Math.Round(price.Value / quantity, 4)
                : (decimal?)null;

            return new ScaleSaleResolution(quantity, unitPrice, null);
        }

        if (price is > 0)
        {
            return new ScaleSaleResolution(0m, null,
                "Etiket yalnızca tutar içeriyor. Etiket basıldıktan sonra fiyat değişmiş olabilir; gerçek ağırlık doğrulanmadan satışa eklenemez. Ağırlık içeren terazi biçimini kullanın.");
        }

        return new ScaleSaleResolution(0m, null, "Barkodda geçerli bir ağırlık bulunamadı.");
    }
}

public sealed record ScaleSaleResolution(decimal Quantity, decimal? UnitPrice, string? Error);
