using System.Windows;
using KasapPOS.Core;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.Views;

public partial class CustomerEditWindow : Window
{
    public CustomerEditWindow(Customer? customer = null)
    {
        InitializeComponent();

        IsNewCustomer = customer == null;
        Customer = customer == null
            ? new Customer { IsActive = true }
            : new Customer
            {
                Id = customer.Id,
                Name = customer.Name,
                Phone = customer.Phone,
                Email = customer.Email,
                Address = customer.Address,
                TotalDebt = customer.TotalDebt,
                IsActive = customer.IsActive
            };

        if (!IsNewCustomer)
        {
            TitleText.Text = "Müşteri Bilgilerini Düzenle";
            Title = $"Müşteri Düzenle - {customer!.Name}";
        }

        DataContext = this;
    }

    public Customer Customer { get; }
    public Customer? Result { get; private set; }
    public bool IsNewCustomer { get; }
    public bool IsExistingCustomer => !IsNewCustomer;

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        SaveButton.Focus();

        if (string.IsNullOrWhiteSpace(Customer.Name))
        {
            NotificationService.Show("Müşteri adı zorunludur.", "Eksik Bilgi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtName.Focus();
            return;
        }

        Customer.Name = Customer.Name.Trim();
        Customer.Phone = string.IsNullOrWhiteSpace(Customer.Phone) ? null : Customer.Phone.Trim();
        Customer.Email = string.IsNullOrWhiteSpace(Customer.Email) ? null : Customer.Email.Trim();
        Customer.Address = string.IsNullOrWhiteSpace(Customer.Address) ? null : Customer.Address.Trim();

        Result = Customer;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
