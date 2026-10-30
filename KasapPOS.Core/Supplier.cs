namespace KasapPOS.Core;

public class Supplier : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? ContactName { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? TaxNumber { get; set; }
    public string? TaxOffice { get; set; }
    public string? Notes { get; set; }
    /// <summary>
    /// Pozitif değer işletmenin tedarikçiye borcunu, negatif değer tedarikçiden
    /// alacağını gösterir.
    /// </summary>
    public decimal TotalDebt { get; set; }
    public virtual ICollection<PurchaseInvoice> PurchaseInvoices { get; set; } = new List<PurchaseInvoice>();
    public virtual ICollection<SupplierTransaction> Transactions { get; set; } = new List<SupplierTransaction>();
}
