namespace KasapPOS.Core;

public class SaleItem : BaseEntity
{
    public int SaleId { get; set; }
    public virtual Sale Sale { get; set; } = null!;
    public int ProductId { get; set; }
    public virtual Product Product { get; set; } = null!;
    public string ProductNameSnapshot { get; set; } = string.Empty;
    public decimal UnitPrice { get; set; }
    public decimal Quantity { get; set; } // Kilogram veya adet
    public decimal TotalPrice { get; set; }
    public string? Unit { get; set; } // "kg" veya "adet"
    public decimal VatRate { get; set; }
    public decimal VatAmount { get; set; }
    public decimal CostPrice { get; set; } // Satış anındaki alış fiyatı
    public decimal CostAmount { get; set; } // Satılan malın toplam maliyeti
    public decimal RefundedQuantity { get; set; } = 0; // İade edilen miktar
    public decimal RefundedAmount { get; set; } = 0; // İade edilen net tutar
}
