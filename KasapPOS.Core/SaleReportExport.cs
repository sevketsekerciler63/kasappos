using System.Globalization;
using System.Text;

namespace KasapPOS.Core;

public static class SaleReportExport
{
    public static string ToCsv(SalePeriodReport report)
    {
        var culture = CultureInfo.GetCultureInfo("tr-TR");
        var builder = new StringBuilder("Fiş No;İşlem;İşlem Tarihi;Asıl Satış Tarihi;Müşteri;Satış Yöntemi;Tutar;KDV;Maliyet;Açıklama\r\n");
        foreach (var row in report.Movements.OrderBy(m => m.Date))
            builder.AppendLine(string.Join(";", Text(row.Sale.SaleNumber), row.Kind,
                row.Date?.ToString("dd.MM.yyyy HH:mm:ss", culture) ?? "Tarihi bilinmiyor",
                row.Sale.SaleDate.ToString("dd.MM.yyyy HH:mm:ss", culture), Text(row.Sale.Customer?.Name ?? "Müşterisiz"),
                row.Sale.PaymentMethod.ToString(), row.Amount.ToString("N2", culture), row.Tax.ToString("N2", culture),
                row.Cost.ToString("N2", culture), Text(row.Date.HasValue ? "" : "Eski iade; tarihi bilinmiyor")));
        if (report.HistoryWarning.Length > 0)
            builder.AppendLine(string.Join(";", "", "Bilgi", "", "", "", "", "", "", "", Text(report.HistoryWarning)));
        return builder.ToString();
    }

    private static string Text(string text)
    {
        // Text fields can contain user-entered spreadsheet formulas; amounts remain numeric.
        if (text.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@') text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
