using System.Windows;
using KasapPOS.Core;
using KasapPOS.WPF.ViewModels;

namespace KasapPOS.WPF.Views;

public partial class SaleRefundWindow : Window
{
    public SaleRefundWindow(Sale sale)
    {
        InitializeComponent();

        ViewModel = new SaleRefundViewModel(sale);
        DataContext = ViewModel;
        ViewModel.Completed += (_, _) => DialogResult = true;
    }

    public SaleRefundViewModel ViewModel { get; }
}
