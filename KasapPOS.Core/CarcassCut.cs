namespace KasapPOS.Core;

/// <summary>
/// Bir karkas partisinden elde edilen parça ve bu parçanın stoğa eklenme bilgisi.
/// Önceki stok ve maliyet alanları, parti iptalinde değerleri aynen geri alabilmek için saklanır.
/// </summary>
public class CarcassCut : BaseEntity
{
    public int CarcassBatchId { get; set; }
    public virtual CarcassBatch CarcassBatch { get; set; } = null!;
    public int ProductId { get; set; }
    public virtual Product Product { get; set; } = null!;
    public string ProductName { get; set; } = string.Empty; // İşlem anındaki ürün adı
    public decimal Weight { get; set; }
    public decimal CostPerKg { get; set; }
    public decimal TotalCost { get; set; }
    public decimal PreviousPurchasePrice { get; set; }
    public decimal PreviousStock { get; set; }
    public string? Notes { get; set; }
}
