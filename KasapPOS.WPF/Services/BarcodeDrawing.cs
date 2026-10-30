using System.Windows;
using System.Windows.Media;

namespace KasapPOS.WPF.Services;

/// <summary>
/// Etiketlerde kullanılan EAN-13 barkodunu vektörel olarak çizer.
/// Harici barkod kütüphanesi gerektirmez; çıktı yazıcı çözünürlüğünden bağımsızdır.
/// </summary>
public static class BarcodeDrawing
{
    private static readonly string[] LeftOdd =
    {
        "0001101", "0011001", "0010011", "0111101", "0100011",
        "0110001", "0101111", "0111011", "0110111", "0001011"
    };

    private static readonly string[] LeftEven =
    {
        "0100111", "0110011", "0011011", "0100001", "0011101",
        "0111001", "0000101", "0010001", "0001001", "0010111"
    };

    private static readonly string[] Right =
    {
        "1110010", "1100110", "1101100", "1000010", "1011100",
        "1001110", "1010000", "1000100", "1001000", "1110100"
    };

    private static readonly string[] Parity =
    {
        "LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG",
        "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL"
    };

    public static DrawingImage? CreateEan13(string? barcode, double width, double height)
    {
        if (!IsValidEan13(barcode) || width <= 0 || height <= 0)
        {
            return null;
        }

        var modules = BuildModules(barcode!);
        const double quietZoneModules = 7;
        var totalModules = modules.Length + (quietZoneModules * 2);
        var moduleWidth = width / totalModules;

        var group = new DrawingGroup();
        using (var context = group.Open())
        {
            context.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));

            var x = quietZoneModules * moduleWidth;
            foreach (var module in modules)
            {
                if (module == '1')
                {
                    context.DrawRectangle(
                        Brushes.Black,
                        null,
                        new Rect(x, 0, moduleWidth + 0.03, height));
                }

                x += moduleWidth;
            }
        }

        group.Freeze();
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    public static bool IsValidEan13(string? barcode)
    {
        if (string.IsNullOrWhiteSpace(barcode) || barcode.Length != 13 || !barcode.All(char.IsDigit))
        {
            return false;
        }

        return CalculateCheckDigit(barcode[..12]) == barcode[12] - '0';
    }

    public static int CalculateCheckDigit(string first12)
    {
        if (first12.Length != 12 || !first12.All(char.IsDigit))
        {
            throw new ArgumentException("Kontrol hanesi için 12 haneli sayı gereklidir.", nameof(first12));
        }

        var sum = 0;
        for (var i = 0; i < 12; i++)
        {
            var digit = first12[i] - '0';
            sum += (i % 2 == 0) ? digit : digit * 3;
        }

        return (10 - (sum % 10)) % 10;
    }

    private static string BuildModules(string barcode)
    {
        var firstDigit = barcode[0] - '0';
        var parity = Parity[firstDigit];
        var modules = "101";

        for (var i = 1; i <= 6; i++)
        {
            var digit = barcode[i] - '0';
            modules += parity[i - 1] == 'L' ? LeftOdd[digit] : LeftEven[digit];
        }

        modules += "01010";

        for (var i = 7; i <= 12; i++)
        {
            modules += Right[barcode[i] - '0'];
        }

        modules += "101";
        return modules;
    }
}
