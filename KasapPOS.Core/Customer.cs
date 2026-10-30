namespace KasapPOS.Core;

public class Customer : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    /// <summary>
    /// Pozitif değer müşterinin borcunu, negatif değer işletmenin müşteriye
    /// ödemesi gereken alacağı gösterir.
    /// </summary>
    public decimal TotalDebt { get; set; } = 0;
    public virtual ICollection<Sale> Sales { get; set; } = new List<Sale>();
    public virtual ICollection<Payment> Payments { get; set; } = new List<Payment>();
    public virtual ICollection<CustomerTransaction> Transactions { get; set; } = new List<CustomerTransaction>();
}
