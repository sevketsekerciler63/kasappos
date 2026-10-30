using KasapPOS.Core;

namespace KasapPOS.Services;

public class AuditService : IAuditService
{
    private readonly IUnitOfWork _uow;

    public AuditService(IUnitOfWork uow)
    {
        _uow = uow;
    }

    public Task LogAsync(
        string actionName,
        string entityType,
        int? entityId,
        string description,
        decimal? amount = null)
    {
        return LogForUserAsync(
            UserContext.Username,
            UserContext.RoleName,
            actionName,
            entityType,
            entityId,
            description,
            amount);
    }

    public async Task LogForUserAsync(
        string username,
        string userRole,
        string actionName,
        string entityType,
        int? entityId,
        string description,
        decimal? amount = null)
    {
        var log = new AuditLog
        {
            Username = string.IsNullOrWhiteSpace(username) ? "sistem" : username.Trim(),
            UserRole = string.IsNullOrWhiteSpace(userRole) ? "Sistem" : userRole.Trim(),
            ActionName = actionName.Trim(),
            EntityType = entityType.Trim(),
            EntityId = entityId,
            Description = description.Trim(),
            Amount = amount,
            MachineName = Environment.MachineName
        };

        await _uow.AuditLogs.AddAsync(log);
        await _uow.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<AuditLog>> GetLogsAsync(
        DateTime? startDate = null,
        DateTime? endDate = null,
        string? searchTerm = null)
    {
        AccessControl.RequireAdmin("İşlem geçmişini görüntüleme");

        var logs = await _uow.AuditLogs.GetAllAsync();
        IEnumerable<AuditLog> query = logs;

        if (startDate.HasValue)
        {
            var start = startDate.Value.Date;
            query = query.Where(l => l.CreatedAt >= start);
        }

        if (endDate.HasValue)
        {
            var endExclusive = endDate.Value.Date.AddDays(1);
            query = query.Where(l => l.CreatedAt < endExclusive);
        }

        if (!string.IsNullOrWhiteSpace(searchTerm))
        {
            var term = searchTerm.Trim();
            query = query.Where(l =>
                Contains(l.Username, term) ||
                Contains(l.UserRole, term) ||
                Contains(l.ActionName, term) ||
                Contains(l.EntityType, term) ||
                Contains(l.Description, term));
        }

        return query
            .OrderByDescending(l => l.CreatedAt)
            .ThenByDescending(l => l.Id)
            .Take(5000)
            .ToList();
    }

    private static bool Contains(string? value, string term)
    {
        return value != null && value.Contains(term, StringComparison.OrdinalIgnoreCase);
    }
}
