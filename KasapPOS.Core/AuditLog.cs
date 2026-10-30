namespace KasapPOS.Core;

/// <summary>
/// Fiyat değişikliği, stok girişi, satış iptali gibi kritik işlemlerin
/// kullanıcı, zaman ve içerik bilgisini saklar.
/// </summary>
public class AuditLog : BaseEntity
{
    public string Username { get; set; } = string.Empty;
    public string UserRole { get; set; } = string.Empty;
    public string ActionName { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public int? EntityId { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal? Amount { get; set; }
    public string? MachineName { get; set; }
}
