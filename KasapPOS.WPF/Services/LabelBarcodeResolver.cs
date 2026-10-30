using KasapPOS.Core;
using KasapPOS.Services;

namespace KasapPOS.WPF.Services;

/// <summary>
/// Etikette kullanılacak barkodu seçer. Kilogram ürünlerde PLU varsa ayarlı
/// terazi formatında ağırlık/fiyat taşıyan barkod üretir. Tartılı etikette
/// miktar kaybolacaksa yazdırma durdurulur.
/// </summary>
public static class LabelBarcodeResolver
{
    public static string Resolve(
        Product product,
        decimal quantity,
        decimal totalPrice,
        LabelPrintSettings settings,
        out bool isScaleBarcode)
    {
        isScaleBarcode = false;
        var fixedBarcode = product.Barcode ?? string.Empty;

        if (product.Unit != ProductUnit.Kilogram)
        {
            return fixedBarcode;
        }
        if (string.IsNullOrWhiteSpace(product.PLUCode))
        {
            throw new ArgumentException("Tartılı etiket için önce ürünün PLU kodunu tanımlayın.");
        }

        var barcodeService = new BarcodeService(
            settings.ScalePrefix,
            settings.ScaleFormat,
            settings.ScaleWeightUnit, includeFallbackFormats: false);

        var barcode = barcodeService.GenerateVariableWeightBarcode(
            product.PLUCode, quantity, totalPrice);
        var encoded = barcodeService.ParseVariableWeightBarcodes(barcode).SingleOrDefault();
        if (encoded?.Weight != quantity)
            throw new ArgumentException("Etiket biçimi gerçek ağırlığı taşımıyor. Ağırlık alanı içeren terazi biçimini seçin.");

        if (BarcodeDrawing.IsValidEan13(barcode))
        {
            isScaleBarcode = true;
            return barcode;
        }
        throw new ArgumentException("Tartılı etiket için geçerli bir ağırlık/fiyat barkodu oluşturulamadı.");
    }
}
