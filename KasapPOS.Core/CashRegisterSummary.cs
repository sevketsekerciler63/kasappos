namespace KasapPOS.Core;

/// <summary>
/// Kasa dönemindeki nakit hareketlerinin dökümü ve beklenen nakit.
/// Satış iadeleri ve ödemeler işaretli tutarlar olarak taşınır.
/// </summary>
public class CashRegisterSummary
{
    public CashRegisterSession? Session { get; set; }
    public bool IsOpen => Session is { IsClosed: false };
    public DateTime? OpenedAt => Session?.OpenedAt;
    public string OpenedBy => Session?.OpenedBy ?? string.Empty;
    public decimal OpeningBalance { get; set; }
    public decimal CashSales { get; set; }
    public decimal SaleRefunds { get; set; }
    public decimal CustomerCollections { get; set; }
    public decimal CustomerRefunds { get; set; }
    public decimal SupplierCash { get; set; }
    public decimal ManualCash { get; set; }
    public decimal ExpectedCash { get; set; }
    public decimal CountedCash { get; set; }
    public decimal Difference => Math.Round(CountedCash - ExpectedCash, 2);
    public DateTime CalculatedAt { get; set; } = DateTime.Now;
}
