using System.Globalization;

namespace KasapPOS.WPF.Helpers;

public static class InputParser
{
    public static bool IsValidOptionalDate(string? text, DateTime? selectedDate) =>
        string.IsNullOrWhiteSpace(text) || (selectedDate.HasValue && DateTime.TryParse(text,
            CultureInfo.GetCultureInfo("tr-TR"), DateTimeStyles.AllowWhiteSpaces, out var parsed) && parsed.Date == selectedDate.Value.Date);

    /// <summary>
    /// Kullanıcı girişindeki ondalık sayıyı güvenli biçimde çözer.
    /// Tek başına nokta veya virgül ondalık ayırıcıdır: "0.5" = 0,5 ve "12.345" = 12,345.
    /// Binlik ayırıcı yalnızca birden fazla ayırıcı varsa veya iki ayırıcı birlikte
    /// kullanıldığında çözülür: "1.234,56" = 1234,56 ve "1.000.000" = 1000000.
    /// </summary>
    public static decimal ParseDecimal(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0m;
        }

        var cleaned = text
            .Trim()
            .Replace("₺", string.Empty)
            .Replace(" ", string.Empty);

        return TryParseFlexible(cleaned, out var value) ? value : 0m;
    }

    private static bool TryParseFlexible(string text, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var lastComma = text.LastIndexOf(',');
        var lastDot = text.LastIndexOf('.');
        string normalized;

        if (lastComma >= 0 && lastDot >= 0)
        {
            // Son görülen ayırıcı ondalıktır; diğeri binlik ayırıcıdır.
            normalized = lastComma > lastDot
                ? text.Replace(".", string.Empty).Replace(',', '.')
                : text.Replace(",", string.Empty);
        }
        else if (lastComma >= 0)
        {
            normalized = text.Count(c => c == ',') > 1
                ? text.Replace(",", string.Empty)
                : text.Replace(',', '.');
        }
        else if (lastDot >= 0)
        {
            normalized = text.Count(c => c == '.') > 1
                ? RemoveThousandsDots(text)
                : text;
        }
        else
        {
            normalized = text;
        }

        return decimal.TryParse(
            normalized,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out value);
    }

    private static string RemoveThousandsDots(string text)
    {
        // "1.000.000" binliktir; "1.2.3" gibi bozuk giriş olduğu gibi bırakılır.
        var parts = text.Split('.');
        if (parts[0].Length is 0 or > 3 || !parts[0].All(char.IsDigit))
        {
            return text;
        }

        for (var i = 1; i < parts.Length; i++)
        {
            if (parts[i].Length != 3 || !parts[i].All(char.IsDigit))
            {
                return text;
            }
        }

        return text.Replace(".", string.Empty);
    }

    public static string ToInputText(decimal value, string format = "0.###")
    {
        return value.ToString(format, CultureInfo.GetCultureInfo("tr-TR"));
    }

    /// <summary>
    /// Para/miktar alanlarına yalnızca sayı, ondalık/binlik ayırıcı ve eksi işareti
    /// girmesine izin verir. Harf veya sembol girişi sessizce 0 hesaplanmasına yol açmaz.
    /// </summary>
    public static string KeepNumeric(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new System.Text.StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (char.IsDigit(character) || character is '.' or ',' or '-')
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }
}
