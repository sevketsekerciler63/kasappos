namespace KasapPOS.Core;

public class Product : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int CategoryId { get; set; }
    public virtual Category Category { get; set; } = null!;
    public string ProductCode { get; set; } = string.Empty; // Ürün kodu (PLU vb.)
    public string? PLUCode { get; set; } // Terazi ürün kodu
    public string Barcode { get; set; } = string.Empty; // 13 haneli barkod
    public ProductUnit Unit { get; set; } = ProductUnit.Kilogram;
    public decimal PurchasePrice { get; set; } // Alış fiyatı
    public decimal SalesPrice { get; set; } // Satış fiyatı
    public decimal VatRate { get; set; } = 1m; // Satış fiyatına dahil KDV oranı (%)
    public decimal StockQuantity { get; set; } // Stok miktarı
    public decimal MinStockLevel { get; set; } = 0; // Kritik stok uyarı eşiği
    public int? ShelfLifeDays { get; set; } // Ürün bilgisi; parti STT tarihi yerine otomatik kullanılamaz
    public string? Ingredients { get; set; } // Etikette görünecek içerik bilgisi
    public virtual ICollection<SaleItem> SaleItems { get; set; } = new List<SaleItem>();
    public virtual ICollection<StockMovement> StockMovements { get; set; } = new List<StockMovement>();
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public bool IsLowStock => StockQuantity <= MinStockLevel;
}
