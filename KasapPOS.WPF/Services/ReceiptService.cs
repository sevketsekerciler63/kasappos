using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using KasapPOS.Core;

namespace KasapPOS.WPF.Services;

public class ReceiptService : IReceiptService
{
    private readonly IUnitOfWork _uow;

    public ReceiptService(IUnitOfWork uow)
    {
        _uow = uow;
    }

    public async Task PrintSaleReceiptAsync(int saleId, bool showPrintDialog = true)
    {
        var sale = await _uow.Sales.GetByIdAsync(saleId, s => s.Customer, s => s.Items, s => s.Payments);
        if (sale == null)
        {
            throw new KeyNotFoundException("Satış kaydı bulunamadı.");
        }

        await PrintSaleReceiptAsync(sale, showPrintDialog);
    }

    public async Task PrintSaleReceiptAsync(Sale sale, bool showPrintDialog = true)
    {
        var settings = (await _uow.AppSettings.GetAllAsync())
            .ToDictionary(s => s.Key, s => s.Value, StringComparer.OrdinalIgnoreCase);

        var document = BuildReceipt(sale, settings);
        var printDialog = new PrintDialog();
        var printerName = Get(settings, "ReceiptPrinterName");

        if (!string.IsNullOrWhiteSpace(printerName))
        {
            try
            {
                using var server = new LocalPrintServer();
                printDialog.PrintQueue = server.GetPrintQueue(printerName);
            }
            catch
            {
                // Tanımlı yazıcı bulunamazsa varsayılan yazıcı kullanılır.
            }
        }

        if (showPrintDialog && printDialog.ShowDialog() != true)
        {
            return;
        }

        printDialog.PrintDocument(
            ((IDocumentPaginatorSource)document).DocumentPaginator,
            $"KasapPOS Fiş {sale.SaleNumber}");
    }

    private static FlowDocument BuildReceipt(Sale sale, IReadOnlyDictionary<string, string?> settings)
    {
        var document = new FlowDocument
        {
            PageWidth = 302,
            PagePadding = new Thickness(8),
            ColumnWidth = double.PositiveInfinity,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 10.5,
            Foreground = Brushes.Black
        };

        var companyName = Get(settings, "CompanyName") ?? "KasapPOS";
        var address = Get(settings, "CompanyAddress");
        var phone = Get(settings, "CompanyPhone");
        var footer = Get(settings, "ReceiptFooter") ?? "Bizi tercih ettiğiniz için teşekkürler.";

        AddLine(document, companyName, 14, FontWeights.Bold, TextAlignment.Center);
        if (!string.IsNullOrWhiteSpace(address))
        {
            AddLine(document, address, 9.5, FontWeights.Normal, TextAlignment.Center);
        }

        if (!string.IsNullOrWhiteSpace(phone))
        {
            AddLine(document, $"Tel: {phone}", 9.5, FontWeights.Normal, TextAlignment.Center);
        }

        AddSeparator(document);
        AddLine(document, $"Fiş No : {sale.SaleNumber}");
        AddLine(document, $"Tarih  : {sale.SaleDate:dd.MM.yyyy HH:mm}");
        AddLine(document, $"Müşteri: {sale.Customer?.Name ?? "Müşterisiz"}");
        AddLine(document, $"Ödeme  : {PaymentMethodText(sale.PaymentMethod)}");
        AddSeparator(document);

        var items = sale.Items.OrderBy(i => i.Id).ToList();
        foreach (var item in items)
        {
            AddLine(document, item.ProductNameSnapshot, 10.5, FontWeights.SemiBold);
            var detail = $"{item.Quantity:N3} {item.Unit} x {item.UnitPrice:N2}";
            AddDockLine(document, detail, $"{item.TotalPrice:N2} ₺");
        }

        AddSeparator(document);
        var subtotal = items.Sum(i => i.TotalPrice);
        AddDockLine(document, "Ara Toplam", $"{subtotal:N2} ₺");
        if (sale.DiscountAmount > 0)
        {
            AddDockLine(document, "İndirim", $"-{sale.DiscountAmount:N2} ₺");
        }

        AddDockLine(document, "KDV (dahil)", $"{sale.TaxAmount:N2} ₺");
        AddLine(document, $"TOPLAM: {sale.TotalAmount:N2} ₺", 13, FontWeights.Bold, TextAlignment.Right);

        if (sale.PaymentMethod == PaymentMethod.Nakit)
        {
            AddDockLine(document, "Alınan", $"{sale.PaidAmount:N2} ₺");
            AddDockLine(document, "Para Üstü", $"{sale.ChangeAmount:N2} ₺");
        }

        if (sale.Status != SaleStatus.Tamamlandi)
        {
            AddSeparator(document);
            AddLine(document, sale.Status switch
            {
                SaleStatus.IptalEdildi => "*** İPTAL EDİLDİ ***",
                SaleStatus.KismiIade => "*** KISMİ İADE ***",
                _ => "*** İADE EDİLDİ ***"
            },
                12, FontWeights.Bold, TextAlignment.Center);
        }

        AddSeparator(document);
        AddLine(document, footer, 9.5, FontWeights.Normal, TextAlignment.Center);
        AddLine(document, "KasapPOS ile oluşturulmuştur.", 8.5, FontWeights.Normal, TextAlignment.Center);

        return document;
    }

    private static void AddLine(
        FlowDocument document,
        string text,
        double fontSize = 10.5,
        FontWeight? weight = null,
        TextAlignment alignment = TextAlignment.Left)
    {
        var paragraph = new Paragraph
        {
            Margin = new Thickness(0, 0, 0, 1),
            FontSize = fontSize,
            FontWeight = weight ?? FontWeights.Normal,
            TextAlignment = alignment
        };
        paragraph.Inlines.Add(new Run(text));
        document.Blocks.Add(paragraph);
    }

    private static void AddDockLine(FlowDocument document, string left, string right)
    {
        var paragraph = new Paragraph
        {
            Margin = new Thickness(0, 0, 0, 1),
            FontSize = 10.5
        };
        paragraph.Inlines.Add(new Run(left));
        paragraph.Inlines.Add(new Run($"  {right}") { FontWeight = FontWeights.SemiBold });
        document.Blocks.Add(paragraph);
    }

    private static void AddSeparator(FlowDocument document)
    {
        AddLine(document, new string('-', 40), 9);
    }

    private static string? Get(IReadOnlyDictionary<string, string?> settings, string key)
    {
        return settings.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : null;
    }

    private static string PaymentMethodText(PaymentMethod method) => method switch
    {
        PaymentMethod.Nakit => "Nakit",
        PaymentMethod.Kart => "Kart",
        PaymentMethod.Veresiye => "Veresiye",
        PaymentMethod.Karma => "Karma",
        _ => method.ToString()
    };
}
