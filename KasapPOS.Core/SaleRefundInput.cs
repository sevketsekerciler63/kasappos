namespace KasapPOS.Core;

/// <summary>
/// Kısmi iade için satış satırı ve iade edilecek miktar.
/// </summary>
public class SaleRefundLineInput
{
    public int SaleItemId { get; set; }
    public decimal Quantity { get; set; }
}

/// <summary>
/// Kısmi iade sonucu.
/// </summary>
public class SaleRefundResult
{
    public int SaleId { get; set; }
    public decimal RefundedAmount { get; set; }
    public decimal TotalRefundedAmount { get; set; }
    public decimal RemainingAmount { get; set; }
    public SaleStatus Status { get; set; }
    public bool IsFullyRefunded => Status == SaleStatus.IadeEdildi;
}
