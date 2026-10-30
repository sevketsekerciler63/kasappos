using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KasapPOS.Core;

public sealed class SaleRequestConflictException(int existingSaleId, string existingSaleNumber) : InvalidOperationException(
    "Bu işlem kimliğiyle farklı bir satış zaten kaydedilmiş. Değiştirilen sepet kaydedilmedi; satış geçmişini kontrol edin.")
{
    public int ExistingSaleId { get; } = existingSaleId;
    public string ExistingSaleNumber { get; } = existingSaleNumber;
}

public static class SaleRequest
{
    public static string Fingerprint(Sale sale)
    {
        static string Number(decimal value) => value.ToString("G29", CultureInfo.InvariantCulture);
        var payload = new
        {
            sale.CustomerId,
            sale.PaymentMethod,
            Discount = Number(sale.DiscountAmount),
            Paid = Number(sale.PaymentMethod is PaymentMethod.Nakit or PaymentMethod.Veresiye ? sale.PaidAmount : 0m),
            Change = Number(sale.PaymentMethod == PaymentMethod.Karma ? sale.ChangeAmount : 0m),
            Items = sale.Items.Select(item => new { item.ProductId, Quantity = Number(item.Quantity), Price = Number(item.UnitPrice) }),
            Payments = sale.PaymentMethod == PaymentMethod.Karma
                ? sale.Payments.Where(p => !p.IsRefund).OrderBy(p => p.Method).ThenBy(p => p.Amount)
                    .Select(p => new { p.Method, Amount = Number(p.Amount) }).ToArray() : []
        };
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload))));
    }
}
