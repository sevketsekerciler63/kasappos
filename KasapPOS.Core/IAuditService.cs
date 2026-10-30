namespace KasapPOS.Core;

public interface IAuditService
{
    /// <summary>Oturumdaki kullanıcı adına denetim kaydı ekler.</summary>
    Task LogAsync(
        string actionName,
        string entityType,
        int? entityId,
        string description,
        decimal? amount = null);

    /// <summary>Giriş denemesi gibi oturum öncesi olaylar için açık kullanıcı bilgisiyle kayıt ekler.</summary>
    Task LogForUserAsync(
        string username,
        string userRole,
        string actionName,
        string entityType,
        int? entityId,
        string description,
        decimal? amount = null);

    Task<IReadOnlyList<AuditLog>> GetLogsAsync(
        DateTime? startDate = null,
        DateTime? endDate = null,
        string? searchTerm = null);
}
