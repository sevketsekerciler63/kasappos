using KasapPOS.Core;

namespace KasapPOS.Services;

internal static class OperationGuard
{
    // The lookup, business validation, write and receipt share one SQLite transaction.
    public static async Task<T> RunAsync<T>(IUnitOfWork uow, string? requestId, string scope,
        Func<string> fingerprint, Func<Task<T>> apply, Func<int, Task<T?>> find) where T : BaseEntity
    {
        var key = OperationRequest.Normalize(requestId);
        var original = fingerprint();
        T? result = null;
        await uow.ExecuteInTransactionAsync(async () =>
        {
            if (key != null)
            {
                var previous = await uow.OperationReceipts.FindAsync(r => r.RequestId == key);
                if (previous != null)
                {
                    if (previous.Scope != scope || (previous.Fingerprint != original && previous.AppliedFingerprint != original))
                        throw new OperationConflictException(previous.ResultId);
                    result = await find(previous.ResultId) ?? throw new InvalidOperationException("Kaydedilmiş işlemin belgesi bulunamadı; geçmişi kontrol edin.");
                    return;
                }
            }
            result = await apply();
            if (key != null)
            {
                await uow.OperationReceipts.AddAsync(new OperationReceipt
                {
                    RequestId = key, Scope = scope, Fingerprint = original,
                    AppliedFingerprint = fingerprint(), ResultId = result.Id
                });
                await uow.SaveChangesAsync();
            }
        });
        return result!;
    }
}
