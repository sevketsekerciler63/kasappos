using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace KasapPOS.WPF.Views;

public partial class SaleView : UserControl
{
    private ViewModels.SaleViewModel? _subscribedViewModel;

    public SaleView()
    {
        InitializeComponent();
    }

    private void SaleView_Loaded(object sender, RoutedEventArgs e)
    {
        TxtBarcode.Focus();

        if (DataContext is ViewModels.SaleViewModel viewModel &&
            !ReferenceEquals(_subscribedViewModel, viewModel))
        {
            if (_subscribedViewModel != null)
            {
                _subscribedViewModel.Cart.CollectionChanged -= Cart_CollectionChanged;
            }

            _subscribedViewModel = viewModel;
            viewModel.Cart.CollectionChanged += Cart_CollectionChanged;
        }
    }

    private void Cart_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Sepet değiştiğinde ödeme bölümünü en üste getir; özellikle satış
        // sonrası temizlenen sepet ve yeni eklenen ürünler görünür kalsın.
        Dispatcher.BeginInvoke(new Action(() => PaymentScroll.ScrollToTop()));
    }

    private void TxtBarcode_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        e.Handled = true;
        if (DataContext is ViewModels.SaleViewModel viewModel)
        {
            viewModel.AddByBarcodeCommand.Execute(null);
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            TxtBarcode.Focus();
            TxtBarcode.SelectAll();
        }));
    }

    private void SaleView_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None ||
            DataContext is not ViewModels.SaleViewModel { CanEditSale: true } viewModel)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.F2:
                TxtBarcode.Focus();
                TxtBarcode.SelectAll();
                break;
            case Key.F3:
                TxtSearch.Focus();
                TxtSearch.SelectAll();
                break;
            case Key.F4:
                if (!viewModel.IsCashRegisterOpen) break;
                if (viewModel.IsCashPayment)
                {
                    TxtCashReceived.BringIntoView();
                    TxtCashReceived.Focus();
                    TxtCashReceived.SelectAll();
                }
                else if (viewModel.IsCreditSale)
                {
                    CreditCustomer.BringIntoView();
                    CreditCustomer.Focus();
                }
                else if (viewModel.IsMixedPayment)
                {
                    TxtMixedCash.BringIntoView();
                    TxtMixedCash.Focus();
                    TxtMixedCash.SelectAll();
                }
                else
                {
                    PaymentOptions.BringIntoView();
                    foreach (var option in PaymentOptions.Children.OfType<RadioButton>())
                    {
                        if (option.IsChecked == true) { option.Focus(); break; }
                    }
                }
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void ProductsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is ViewModels.SaleViewModel viewModel && ProductsGrid.SelectedItem != null)
        {
            viewModel.AddSelectedProductCommand.Execute(null);
        }
    }
}
