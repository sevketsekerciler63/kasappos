namespace KasapPOS.Core;

public interface ISaleService
{
    Task<IEnumerable<Sale>> GetAllSalesAsync();
    Task<Sale?> GetSaleByIdAsync(int id);
    Task<Sale> CreateSaleAsync(Sale sale);
    Task CancelSaleAsync(int saleId);
    Task RefundSaleAsync(int saleId, string? reason = null);
    Task<SaleRefundResult> RefundItemsAsync(
        int saleId,
        IReadOnlyList<SaleRefundLineInput> lines,
        string? reason = null);
    Task<IEnumerable<Sale>> GetSalesByDateRangeAsync(DateTime startDate, DateTime endDate);
    Task<IEnumerable<Sale>> GetSalesFilteredAsync(DateTime? startDate, DateTime? endDate, SaleStatus? status, string? searchTerm);
    Task<decimal> GetTotalSalesAsync(DateTime date);
}
