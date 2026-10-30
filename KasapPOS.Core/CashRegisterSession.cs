namespace KasapPOS.Core;

/// <summary>
/// Tek kasalı işletmede bir açılış-kapanış dönemini temsil eder.
/// Aynı anda yalnızca bir açık oturum bulunabilir.
/// </summary>
public class CashRegisterSession : BaseEntity
{
    public DateTime OpenedAt { get; set; } = DateTime.Now;
    public string OpenedBy { get; set; } = string.Empty;
    public decimal OpeningBalance { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string? ClosedBy { get; set; }
    public decimal? ExpectedCash { get; set; }
    public decimal? CountedCash { get; set; }
    public decimal? Difference { get; set; }
    public string? Notes { get; set; }

    public bool IsClosed => ClosedAt.HasValue;
}
