using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KasapPOS.Core;

// A committed receipt is kept even if its source document is later cancelled.
public class OperationReceipt : BaseEntity
{
    public string RequestId { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    public string Fingerprint { get; set; } = string.Empty;
    public string AppliedFingerprint { get; set; } = string.Empty;
    public int ResultId { get; set; }
}

public sealed class OperationConflictException(int resultId) : InvalidOperationException(
    "Bu işlem kimliğiyle farklı bilgiler zaten kaydedilmiş. Form korunuyor; işlem geçmişini kontrol edin. Yeni işlem için formu temizleyin.")
{
    public int ResultId { get; } = resultId;
}

public static class OperationRequest
{
    public static string? Normalize(string? requestId) => requestId == null ? null :
        Guid.TryParse(requestId, out var value) && value != Guid.Empty ? value.ToString("N") :
        throw new ArgumentException("İşlem kimliği geçerli bir GUID olmalıdır.");

    public static string Fingerprint(params object?[] values)
    {
        object? Canonical(object? value) => value switch
        {
            decimal number => number.ToString("G29", CultureInfo.InvariantCulture),
            string text => string.IsNullOrWhiteSpace(text) ? null : text.Trim(),
            DateTime date => date.Ticks.ToString(CultureInfo.InvariantCulture),
            System.Collections.IEnumerable sequence => sequence.Cast<object?>().Select(Canonical).ToArray(),
            _ => value
        };
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(Canonical(values)))));
    }
}
