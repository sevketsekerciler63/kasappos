namespace KasapPOS.Core;

public interface ICarcassService
{
    Task<CarcassBatch> CreateBatchAsync(CarcassBatch batch, IEnumerable<CarcassCutInput> cuts, string? requestId = null);
    Task<IReadOnlyList<CarcassSourceOption>> GetSourceOptionsAsync();
    Task<IEnumerable<CarcassBatch>> GetBatchesAsync(DateTime? from = null, DateTime? to = null, string? search = null);
    Task<CarcassBatch?> GetBatchAsync(int id);
    Task<CarcassBatch> CancelBatchAsync(int id, string? reason = null);
}

public class CarcassCutInput
{
    public int ProductId { get; set; }
    public decimal Weight { get; set; }
    public string? Notes { get; set; }
}

public class CarcassSourceOption
{
    public int PurchaseInvoiceItemId { get; set; }
    public int ProductId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public string SupplierName { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public decimal RemainingInvoiceQuantity { get; set; }
    public decimal AvailableStock { get; set; }
    public DateTime? ExpiresOn { get; set; }
    public decimal CostPerKg { get; set; }
    public decimal AvailableQuantity => Math.Min(RemainingInvoiceQuantity, AvailableStock);
    public string DisplayText => $"{InvoiceNumber} · {SupplierName} · {ProductName}";
    public string Summary => $"Faturada işlenmemiş: {RemainingInvoiceQuantity:N3} kg • Uygun kaynak stok: {AvailableStock:N3} kg • Kullanılabilir: {AvailableQuantity:N3} kg • STT: {(ExpiresOn.HasValue ? ExpiresOn.Value.ToString("dd.MM.yyyy") : "Bilinmiyor")}";
}
