using KasapPOS.Core;
using KasapPOS.Data;
using Microsoft.EntityFrameworkCore;

namespace KasapPOS.WPF.Services;

public sealed class DraftConflictException() : InvalidOperationException("Bu taslak başka pencerede değişti. Eski pencere kaydın üzerine yazamaz; taslağı yeniden yükleyin.");
public record CommittedDraft(int ResultId, string Reference);

// The database and account are captured when the form opens, never from later ambient state.
public class FormDraftStore
{
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly string _owner;
    public FormDraftStore()
    {
        using var db = new AppDbContext();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(db.Database.GetConnectionString()).Options;
        _owner = UserContext.CurrentUser is { Id: > 0 } user ? "user/" + user.Id : "user/" + UserContext.Username.ToUpperInvariant();
    }
    public string Key(string kind) => _owner + "/" + kind;
    public virtual FormDraft? Load(string kind)
    {
        using var db = new AppDbContext(_options);
        var key = Key(kind); return db.FormDrafts.AsNoTracking().SingleOrDefault(d => d.ScopeKey == key);
    }
    public virtual long Save(string kind, long revision, string? requestId, string? payload,
        string? submittedIdentity, string? submittedScope, bool archive = false)
    {
        if (payload?.Length > 1_000_000) throw new InvalidOperationException("Taslak çok büyük; kayıt yapılmadı.");
        using var db = new AppDbContext(_options);
        using var tx = db.Database.BeginTransaction();
        var key = Key(kind); var row = db.FormDrafts.AsNoTracking().SingleOrDefault(d => d.ScopeKey == key);
        if ((row?.Revision ?? 0) != revision) throw new DraftConflictException();
        var now = DateTime.Now;
        if (archive && row?.PayloadJson != null)
            db.Database.ExecuteSqlInterpolated($"INSERT INTO FormDraftArchives (ScopeKey, Revision, PayloadJson, RequestId, Reason, CreatedAt, IsActive, IsDeleted) VALUES ({key}, {revision}, {row.PayloadJson}, {row.RequestId}, {"Kullanıcı formu temizledi"}, {now}, 1, 0)");
        if (row == null)
            db.Database.ExecuteSqlInterpolated($"INSERT INTO FormDrafts (ScopeKey, Revision, SchemaVersion, RequestId, PayloadJson, SubmittedIdentity, SubmittedScope, CreatedAt, IsActive, IsDeleted) VALUES ({key}, {revision + 1}, 1, {requestId}, {payload}, {submittedIdentity}, {submittedScope}, {now}, 1, 0)");
        else
        {
            var changed = db.Database.ExecuteSqlInterpolated($"UPDATE FormDrafts SET Revision = {revision + 1}, RequestId = {requestId}, PayloadJson = {payload}, SchemaVersion = 1, SubmittedIdentity = {submittedIdentity}, SubmittedScope = {submittedScope}, UpdatedAt = {now} WHERE ScopeKey = {key} AND Revision = {revision}");
            if (changed != 1) throw new DraftConflictException();
        }
        tx.Commit(); return revision + 1;
    }
    public virtual CommittedDraft? FindCommitted(string requestId, string scope)
    {
        using var db = new AppDbContext(_options);
        if (scope == "Sale")
        {
            var sale = db.Sales.AsNoTracking().SingleOrDefault(s => s.ClientRequestId == requestId);
            return sale == null ? null : new(sale.Id, sale.SaleNumber);
        }
        var receipt = db.OperationReceipts.AsNoTracking().SingleOrDefault(r => r.RequestId == requestId && r.Scope == scope);
        return receipt == null ? null : new(receipt.ResultId, $"{scope} #{receipt.ResultId}");
    }
}
