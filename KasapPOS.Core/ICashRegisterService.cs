namespace KasapPOS.Core;

public interface ICashRegisterService
{
    Task<CashRegisterSession?> GetOpenSessionAsync();
    Task<CashRegisterSummary> GetSummaryAsync();
    Task<CashRegisterSession> OpenAsync(decimal openingBalance, string? notes = null);
    Task<CashRegisterSession> CloseAsync(decimal countedCash, string? notes = null);
    Task<IReadOnlyList<CashRegisterSession>> GetSessionsAsync(int take = 50);
}
