using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace KasapPOS.WPF.Views;

public partial class ProductView : UserControl
{
    public ProductView()
    {
        InitializeComponent();

        // Kasiyer alış fiyatını (maliyet) göremez; sütun yalnızca yöneticide görünür.
        PurchasePriceColumn.Visibility = AppSession.IsAdmin
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void ProductsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is ViewModels.ProductListViewModel viewModel && ProductsGrid.SelectedItem != null)
        {
            viewModel.EditCommand.Execute(ProductsGrid.SelectedItem);
        }
    }
}
