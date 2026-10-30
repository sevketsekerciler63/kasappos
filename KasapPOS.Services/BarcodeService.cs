using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using KasapPOS.Core;

namespace KasapPOS.Services;

public class BarcodeService : IBarcodeService
{
    private static readonly Regex TokenRegex = new(
        @"\{(?<name>PLU|WEIGHT|PRICE|FILLER):(?<length>\d+)\}",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly string _scalePrefix;
    private readonly string _scaleFormat;
    private readonly string _weightUnit;
    private readonly bool _includeFallbackFormats;

    public BarcodeService(string scalePrefix = "2", string scaleFormat = "{PLU:6}{WEIGHT:5}", string weightUnit = "g", bool includeFallbackFormats = true)
    {
        _scalePrefix = string.IsNullOrWhiteSpace(scalePrefix) ? "2" : scalePrefix.Trim();
        _scaleFormat = string.IsNullOrWhiteSpace(scaleFormat) ? "{PLU:6}{WEIGHT:5}" : scaleFormat.Trim();
        _weightUnit = string.IsNullOrWhiteSpace(weightUnit) ? "g" : weightUnit.Trim();
        _includeFallbackFormats = includeFallbackFormats;
    }

    public string GenerateEan13(string prefix = "869")
    {
        var body = Random.Shared.Next(0, 1000000000).ToString("D9");
        var first12 = prefix + body;
        var checkDigit = CalculateCheckDigit(first12);
        return first12 + checkDigit;
    }

    /// <summary>
    /// Ayarlardaki terazi formatına göre PLU, ağırlık ve/veya fiyat taşıyan
    /// 13 haneli barkod üretir. Etiketlerde sabit ürün barkodu yerine kullanılır.
    /// </summary>
    public string GenerateVariableWeightBarcode(string plu, decimal weightKg, decimal? price = null)
    {
        if (string.IsNullOrWhiteSpace(plu))
        {
            throw new ArgumentException("PLU kodu gerekli.", nameof(plu));
        }

        if (weightKg <= 0)
        {
            throw new ArgumentException("Ağırlık sıfırdan büyük olmalıdır.", nameof(weightKg));
        }

        if (_scalePrefix.Length == 0 || !_scalePrefix.All(char.IsDigit))
        {
            throw new ArgumentException("Terazi barkodu öneki yalnızca rakamlardan oluşmalıdır.");
        }

        var tokens = TokenRegex.Matches(_scaleFormat);
        if (tokens.Count == 0)
        {
            throw new ArgumentException("Terazi barkodu formatı geçersiz.");
        }

        var dataLength = tokens.Sum(t => int.Parse(t.Groups["length"].Value));
        if (_scalePrefix.Length + dataLength + 1 != 13)
        {
            throw new ArgumentException("Terazi barkodu formatı 13 haneye sığmıyor.");
        }

        var builder = new StringBuilder(_scalePrefix);
        foreach (Match token in tokens)
        {
            var length = int.Parse(token.Groups["length"].Value);
            var name = token.Groups["name"].Value.ToUpperInvariant();
            string value;

            switch (name)
            {
                case "PLU":
                    var pluDigits = plu.Trim();
                    if (pluDigits.Length == 0 || !pluDigits.All(char.IsDigit))
                    {
                        throw new ArgumentException("PLU kodu yalnızca rakamlardan oluşmalıdır.");
                    }

                    value = pluDigits.PadLeft(length, '0');
                    break;

                case "WEIGHT":
                    var grams = string.Equals(_weightUnit, "kg", StringComparison.OrdinalIgnoreCase)
                        ? weightKg
                        : weightKg * 1000m;
                    // The format stores an integer, without a decimal-scale field.
                    // Reject an unrepresentable weight instead of changing the sale.
                    if (grams != decimal.Truncate(grams))
                    {
                        throw new ArgumentException(
                            "Bu barkod formatı ağırlığı kayıpsız taşıyamıyor. " +
                            "Kesirli kilogram için gram (g) birimini ve en fazla üç ondalık kullanın.");
                    }
                    value = grams.ToString("0", CultureInfo.InvariantCulture).PadLeft(length, '0');
                    break;

                case "PRICE":
                    var cents = (long)Math.Round((price ?? 0m) * 100m, 0, MidpointRounding.AwayFromZero);
                    value = cents.ToString(CultureInfo.InvariantCulture).PadLeft(length, '0');
                    break;

                case "FILLER":
                    value = new string('0', length);
                    break;

                default:
                    throw new ArgumentException($"Bilinmeyen terazi barkodu alanı: {name}");
            }

            if (value.Length != length)
            {
                throw new ArgumentException(
                    $"{name} değeri {length} haneye sığmıyor. Etiket miktarını veya terazi formatını kontrol edin.");
            }

            builder.Append(value);
        }

        var first12 = builder.ToString();
        if (first12.Length != 12)
        {
            throw new ArgumentException("Terazi barkodu 12 hane olmalıdır.");
        }

        return first12 + CalculateCheckDigit(first12);
    }

    public string CalculateCheckDigit(string first12Digits)
    {
        if (first12Digits.Length != 12)
        {
            throw new ArgumentException("İlk 12 hane gerekli.");
        }

        var sum = 0;
        for (var i = 0; i < 12; i++)
        {
            var digit = int.Parse(first12Digits[i].ToString());
            sum += (i % 2 == 0) ? digit : digit * 3;
        }
        return ((10 - (sum % 10)) % 10).ToString();
    }

    public string FormatBarcode(string barcode13)
    {
        if (barcode13.Length != 13)
        {
            return barcode13;
        }

        return $"{barcode13.Substring(0, 3)} {barcode13.Substring(3, 5)} {barcode13.Substring(8, 5)}";
    }

    public (string ProductCode, decimal? Weight, decimal? Price) ParseVariableWeightBarcode(string barcode)
    {
        var candidate = ParseVariableWeightBarcodes(barcode).FirstOrDefault();
        return candidate == null
            ? (barcode, null, null)
            : (candidate.ProductCode, candidate.Weight, candidate.Price);
    }

    public IReadOnlyList<VariableWeightBarcode> ParseVariableWeightBarcodes(string barcode)
    {
        var result = new List<VariableWeightBarcode>();
        if (string.IsNullOrWhiteSpace(barcode))
        {
            return result;
        }

        var normalized = barcode.Trim();
        if (normalized.Length != 13 || normalized.Any(c => !char.IsDigit(c)))
        {
            return result;
        }

        if (!IsValidEan13(normalized))
        {
            return result;
        }

        AddCandidate(result, normalized, _scalePrefix, _scaleFormat, _weightUnit, "Ayarlı terazi formatı");
        if (!_includeFallbackFormats) return result;

        // Yaygın terazi üreticileri için ek formatlar.
        AddCandidate(result, normalized, "2", "{PLU:6}{WEIGHT:5}", "g", "Terazi 2 + PLU6 + Ağırlık5");
        AddCandidate(result, normalized, "2", "{PLU:5}{WEIGHT:5}{FILLER:1}", "g", "Terazi 2 + PLU5 + Ağırlık5");
        AddCandidate(result, normalized, "20", "{PLU:5}{WEIGHT:5}", "g", "Terazi 20 + PLU5 + Ağırlık5");
        AddCandidate(result, normalized, "22", "{PLU:5}{WEIGHT:5}", "g", "Terazi 22 + PLU5 + Ağırlık5");
        AddCandidate(result, normalized, "2", "{PLU:5}{PRICE:6}", "g", "Terazi 2 + PLU5 + Fiyat6");

        return result;
    }

    public bool IsValidEan13(string barcode)
    {
        if (string.IsNullOrWhiteSpace(barcode) || barcode.Length != 13)
        {
            return false;
        }

        if (!long.TryParse(barcode, out _))
        {
            return false;
        }

        var first12 = barcode.Substring(0, 12);
        var checkDigit = int.Parse(barcode[12].ToString());
        var calculated = int.Parse(CalculateCheckDigit(first12));
        return checkDigit == calculated;
    }

    private static void AddCandidate(
        List<VariableWeightBarcode> result,
        string barcode,
        string prefix,
        string format,
        string weightUnit,
        string formatName)
    {
        if (!barcode.StartsWith(prefix, StringComparison.Ordinal))
        {
            return;
        }

        var tokens = TokenRegex.Matches(format);
        if (tokens.Count == 0)
        {
            return;
        }

        var dataLength = tokens.Sum(t => int.Parse(t.Groups["length"].Value));
        if (barcode.Length != prefix.Length + dataLength + 1)
        {
            return;
        }

        var position = prefix.Length;
        string? plu = null;
        decimal? weight = null;
        decimal? price = null;

        foreach (Match token in tokens)
        {
            var length = int.Parse(token.Groups["length"].Value);
            var value = barcode.Substring(position, length);
            position += length;

            switch (token.Groups["name"].Value.ToUpperInvariant())
            {
                case "PLU":
                    plu = value;
                    break;
                case "WEIGHT":
                    if (decimal.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var rawWeight))
                    {
                        weight = string.Equals(weightUnit, "kg", StringComparison.OrdinalIgnoreCase)
                            ? rawWeight
                            : rawWeight / 1000m;
                    }
                    break;
                case "PRICE":
                    if (decimal.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var rawPrice))
                    {
                        price = rawPrice / 100m;
                    }
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(plu))
        {
            return;
        }

        result.Add(new VariableWeightBarcode
        {
            ProductCode = plu,
            Weight = weight,
            Price = price,
            FormatName = formatName
        });
    }
}
