using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using KasapPOS.Core;

namespace KasapPOS.WPF.Services;

public class LabelData
{
    public string CompanyName { get; set; } = "KasapPOS";
    public string ProductName { get; set; } = string.Empty;
    public string? Ingredients { get; set; }
    public string Barcode { get; set; } = string.Empty;
    public string? PluCode { get; set; }
    public bool IsScaleBarcode { get; set; }
    public bool IsWeighed { get; set; }
    public decimal Quantity { get; set; } = 1m;
    public decimal UnitPrice { get; set; }
    public decimal TotalPrice { get; set; }
    public int? StockLotId { get; set; }
    public DateTime? ExpiryDate { get; set; }
}

/// <summary>
/// 50x30 mm referans ölçüsünde tasarlanmış etiket görselini üretir.
/// Yazdırma sayfası ölçeklendiği için aynı görsel tüm etiket boyutlarında kullanılır.
/// </summary>
public static class LabelVisualBuilder
{
    private const double BaseWidth = 189;  // 50 mm @ 96 dpi
    private const double BaseHeight = 113; // 30 mm @ 96 dpi
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69));
    private static readonly Brush Black = Brushes.Black;

    public static FrameworkElement Build(LabelData data)
    {
        var canvas = new Canvas
        {
            Width = BaseWidth,
            Height = BaseHeight,
            Background = Brushes.White,
            ClipToBounds = true
        };

        const double left = 5;
        const double contentWidth = BaseWidth - (left * 2);

        AddText(canvas, data.CompanyName, left, 2, contentWidth, 7, Muted, FontWeights.SemiBold);
        AddText(canvas, data.ProductName, left, 10, contentWidth, 10.5, Black, FontWeights.Bold,
            maxHeight: 22, wrap: true);
        AddText(canvas, $"Son Tüketim: {(data.ExpiryDate.HasValue ? data.ExpiryDate.Value.ToString("dd.MM.yyyy") : "Bilinmiyor")}", left, 32, contentWidth, 6.4,
            Muted, FontWeights.SemiBold);

        if (!string.IsNullOrWhiteSpace(data.Ingredients))
        {
            AddText(canvas, $"İçerik: {data.Ingredients}", left, 40, contentWidth, 5.4, Muted,
                FontWeights.Normal, maxHeight: 8, trim: true);
        }

        var quantityText = data.IsWeighed
            ? $"{data.Quantity.ToString("N3", Tr)} kg × {data.UnitPrice.ToString("N2", Tr)} ₺/kg"
            : $"{data.Quantity.ToString("N0", Tr)} adet × {data.UnitPrice.ToString("N2", Tr)} ₺";
        AddText(canvas, quantityText, left, 49, 110, 6.3, Muted, FontWeights.Normal);

        var total = new TextBlock
        {
            Text = $"{data.TotalPrice.ToString("N2", Tr)} ₺",
            FontSize = 12,
            FontWeight = FontWeights.Bold,
            Foreground = Black,
            Width = 68,
            TextAlignment = TextAlignment.Right
        };
        Canvas.SetLeft(total, BaseWidth - left - 68);
        Canvas.SetTop(total, 45);
        canvas.Children.Add(total);

        var barcodeWidth = contentWidth;
        const double barcodeHeight = 30;
        var barcodeImage = BarcodeDrawing.CreateEan13(data.Barcode, barcodeWidth, barcodeHeight);
        if (barcodeImage != null)
        {
            var image = new Image
            {
                Source = barcodeImage,
                Width = barcodeWidth,
                Height = barcodeHeight,
                Stretch = Stretch.Fill
            };
            Canvas.SetLeft(image, left);
            Canvas.SetTop(image, 62);
            canvas.Children.Add(image);
        }
        else
        {
            AddText(canvas, "BARKOD OKUNAMADI", left, 70, contentWidth, 7, Brushes.Red, FontWeights.Bold);
        }

        var digits = new TextBlock
        {
            Text = data.Barcode,
            FontSize = 6,
            Foreground = Black,
            Width = contentWidth,
            TextAlignment = TextAlignment.Center
        };
        Canvas.SetLeft(digits, left);
        Canvas.SetTop(digits, 93);
        canvas.Children.Add(digits);

        var footerParts = new List<string> { data.StockLotId.HasValue ? $"Parti: #{data.StockLotId}" : "Parti seçilmedi" };
        if (!string.IsNullOrWhiteSpace(data.PluCode)) footerParts.Add($"PLU: {data.PluCode}");
        var footer = new TextBlock
        {
            Text = string.Join(" • ", footerParts),
            FontSize = 5.2,
            Foreground = Muted,
            Width = contentWidth,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Canvas.SetLeft(footer, left);
        Canvas.SetTop(footer, 102);
        canvas.Children.Add(footer);

        var viewbox = new Viewbox
        {
            Child = canvas,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };

        return viewbox;
    }

    private static void AddText(
        Canvas canvas,
        string text,
        double left,
        double top,
        double width,
        double fontSize,
        Brush brush,
        FontWeight weight,
        double? maxHeight = null,
        bool wrap = false,
        bool trim = false)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            Foreground = brush,
            FontWeight = weight,
            Width = width,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = trim ? TextTrimming.CharacterEllipsis : TextTrimming.None
        };

        if (maxHeight.HasValue)
        {
            block.MaxHeight = maxHeight.Value;
        }

        Canvas.SetLeft(block, left);
        Canvas.SetTop(block, top);
        canvas.Children.Add(block);
    }
}
