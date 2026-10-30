namespace KasapPOS.Core;

public class PurchaseInvoiceItem : BaseEntity
{
    public string? LotNumber { get; set; }
    public DateTime? ProductionDate { get; set; }
    public DateTime? ExpiresOn { get; set; }

    public int PurchaseInvoiceId { get; set; }
    public virtual PurchaseInvoice PurchaseInvoice { get; set; } = null!;
    public int ProductId { get; set; }
    public virtual Product Product { get; set; } = null!;
    public string ProductNameSnapshot { get; set; } = string.Empty;
    public string Unit { get; set; } = "kg";
    public decimal Quantity { get; set; }
    /// <summary>KDV hariç birim maliyet.</summary>
    public decimal UnitCost { get; set; }
    public decimal VatRate { get; set; }
    public decimal NetAmount { get; set; }
    public decimal VatAmount { get; set; }
    public decimal TotalAmount { get; set; }
    /// <summary>Fatura öncesi stok; iptalde geri yükleme için saklanır.</summary>
    public decimal PreviousStock { get; set; }
    /// <summary>Fatura öncesi alış fiyatı; iptalde geri yükleme için saklanır.</summary>
    public decimal PreviousPurchasePrice { get; set; }
}
