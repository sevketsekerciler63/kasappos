using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;

namespace KasapPOS.WPF.Services;

public class LabelPrintSettings
{
    public string CompanyName { get; set; } = "KasapPOS";
    public double WidthMm { get; set; } = 50;
    public double HeightMm { get; set; } = 30;
    public string? PrinterName { get; set; }
    public string ScalePrefix { get; set; } = "2";
    public string ScaleFormat { get; set; } = "{PLU:6}{WEIGHT:5}";
    public string ScaleWeightUnit { get; set; } = "g";

    public double WidthDip => Math.Round(WidthMm / 25.4 * 96, 2);
    public double HeightDip => Math.Round(HeightMm / 25.4 * 96, 2);

    public static LabelPrintSettings From(IReadOnlyDictionary<string, string?> settings)
    {
        return new LabelPrintSettings
        {
            CompanyName = Get(settings, "CompanyName") ?? "KasapPOS",
            WidthMm = ParseMillimeters(Get(settings, "LabelWidthMm"), 50, 20, 200),
            HeightMm = ParseMillimeters(Get(settings, "LabelHeightMm"), 30, 10, 200),
            PrinterName = Get(settings, "LabelPrinterName"),
            ScalePrefix = Get(settings, "ScaleBarcodePrefix") ?? "2",
            ScaleFormat = Get(settings, "ScaleBarcodeFormat") ?? "{PLU:6}{WEIGHT:5}",
            ScaleWeightUnit = Get(settings, "ScaleWeightUnit") ?? "g"
        };
    }

    private static double ParseMillimeters(string? text, double fallback, double min, double max)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return fallback;
        }

        var normalized = text.Trim().Replace(',', '.');
        if (!double.TryParse(normalized, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var value))
        {
            return fallback;
        }

        return value < min || value > max ? fallback : value;
    }

    private static string? Get(IReadOnlyDictionary<string, string?> settings, string key)
    {
        return settings.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : null;
    }
}

/// <summary>
/// Etiketleri 50x30 mm referans tasarımından ölçekleyerek yazdırır.
/// Yazıcı seçiliyse doğrudan, seçili değilse Windows yazdırma penceresiyle çalışır.
/// </summary>
public static class LabelPrintService
{
    public static FixedDocument BuildDocument(LabelData data, int copies, LabelPrintSettings settings)
    {
        if (copies < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(copies), "Kopya sayısı en az 1 olmalıdır.");
        }

        if (!data.StockLotId.HasValue || data.StockLotId <= 0 || !data.ExpiryDate.HasValue || data.ExpiryDate.Value.Date < DateTime.Today)
            throw new ArgumentException("Etiket için kayıtlı parti ve geçerli STT gerekir; tarih tahmin edilmez.");
        var width = settings.WidthDip;
        var height = settings.HeightDip;
        var document = new FixedDocument();
        document.DocumentPaginator.PageSize = new Size(width, height);

        for (var i = 0; i < copies; i++)
        {
            var page = new FixedPage
            {
                Width = width,
                Height = height,
                Background = Brushes.White
            };

            var label = LabelVisualBuilder.Build(data);
            label.Width = width;
            label.Height = height;
            FixedPage.SetLeft(label, 0);
            FixedPage.SetTop(label, 0);
            page.Children.Add(label);

            var content = new PageContent();
            ((IAddChild)content).AddChild(page);
            document.Pages.Add(content);
        }

        return document;
    }

    /// <returns>Yazdırma penceresi iptal edildiyse false.</returns>
    public static bool Print(LabelData data, int copies, LabelPrintSettings settings, bool showDialog)
    {
        var document = BuildDocument(data, copies, settings);
        var dialog = new PrintDialog();

        if (!string.IsNullOrWhiteSpace(settings.PrinterName))
        {
            try
            {
                using var server = new LocalPrintServer();
                dialog.PrintQueue = server.GetPrintQueue(settings.PrinterName);
            }
            catch
            {
                // Tanımlı etiket yazıcısı bulunamazsa varsayılan yazıcı kullanılır.
            }
        }

        if (showDialog && dialog.ShowDialog() != true)
        {
            return false;
        }

        try
        {
            var ticket = dialog.PrintTicket;
            ticket.PageMediaSize = new PageMediaSize(settings.WidthDip, settings.HeightDip);
            ticket.PageOrientation = PageOrientation.Portrait;
            dialog.PrintTicket = ticket;
        }
        catch
        {
            // Sürücü özel sayfa boyutunu desteklemiyorsa belgenin kendi ölçüsü kullanılır.
        }

        dialog.PrintDocument(
            ((IDocumentPaginatorSource)document).DocumentPaginator,
            $"KasapPOS Etiket - {data.ProductName}");
        return true;
    }
}
