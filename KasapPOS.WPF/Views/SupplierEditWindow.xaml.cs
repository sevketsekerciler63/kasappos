using System.Windows;
using KasapPOS.Core;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.Views;

public partial class SupplierEditWindow : Window
{
    public SupplierEditWindow(Supplier? supplier = null)
    {
        InitializeComponent();

        IsNewSupplier = supplier == null;
        Supplier = supplier == null
            ? new Supplier { IsActive = true }
            : new Supplier
            {
                Id = supplier.Id,
                Name = supplier.Name,
                ContactName = supplier.ContactName,
                Phone = supplier.Phone,
                Email = supplier.Email,
                Address = supplier.Address,
                TaxNumber = supplier.TaxNumber,
                TaxOffice = supplier.TaxOffice,
                Notes = supplier.Notes,
                TotalDebt = supplier.TotalDebt,
                IsActive = supplier.IsActive
            };

        if (!IsNewSupplier)
        {
            TitleText.Text = "Tedarikçi Bilgilerini Düzenle";
            Title = $"Tedarikçi Düzenle - {supplier!.Name}";
        }

        DataContext = this;
    }

    public Supplier Supplier { get; }
    public Supplier? Result { get; private set; }
    public bool IsNewSupplier { get; }
    public bool IsExistingSupplier => !IsNewSupplier;

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        SaveButton.Focus();

        if (string.IsNullOrWhiteSpace(Supplier.Name))
        {
            NotificationService.Show("Tedarikçi adı zorunludur.", "Eksik Bilgi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtName.Focus();
            return;
        }

        Supplier.Name = Supplier.Name.Trim();
        Supplier.ContactName = Normalize(Supplier.ContactName);
        Supplier.Phone = Normalize(Supplier.Phone);
        Supplier.Email = Normalize(Supplier.Email);
        Supplier.Address = Normalize(Supplier.Address);
        Supplier.TaxNumber = Normalize(Supplier.TaxNumber);
        Supplier.TaxOffice = Normalize(Supplier.TaxOffice);
        Supplier.Notes = Normalize(Supplier.Notes);

        Result = Supplier;
        DialogResult = true;
    }

    private static string? Normalize(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
