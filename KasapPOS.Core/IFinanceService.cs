namespace KasapPOS.Core;

public interface IFinanceService
{
    Task<IEnumerable<FinanceTransaction>> GetTransactionsAsync(DateTime? startDate, DateTime? endDate);
    Task<FinanceTransaction?> GetTransactionByIdAsync(int id);
    Task<FinanceTransaction> AddTransactionAsync(FinanceTransaction transaction);
    Task<FinanceTransaction> UpdateTransactionAsync(FinanceTransaction transaction);
    Task DeleteTransactionAsync(int id);
    Task<FinanceSummary> GetSummaryAsync(DateTime? startDate, DateTime? endDate);
}

public class FinanceSummary
{
    public decimal CashBalance { get; set; }
    public decimal BankBalance { get; set; }

    public int PeriodSalesCount { get; set; }
    public int PeriodRefundCount { get; set; }
    public string HistoryWarning { get; set; } = string.Empty;
    public decimal PeriodNetSales { get; set; }
    public decimal PeriodSalesTax { get; set; }
    public decimal PeriodCostOfGoods { get; set; }
    public decimal PeriodOtherIncome { get; set; }
    public decimal PeriodExpenses { get; set; }
    public decimal PeriodNetProfit { get; set; }
    public int PeriodTransactionCount { get; set; }

    public decimal PeriodGrossProfit => PeriodNetSales - PeriodCostOfGoods;
}
