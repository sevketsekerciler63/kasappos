using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using KasapPOS.Core;
using KasapPOS.WPF.Helpers;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.ViewModels;

public class SaleRefundViewModel : ViewModelBase
{
    private readonly Sale _sale;
    private string _reasonText = string.Empty;
    private SaleRefundResult? _result;

    public SaleRefundViewModel(Sale sale)
    {
        _sale = sale;

        foreach (var (item, discounted) in SaleReportLines.Discounted(sale))
        {
            var row = new SaleRefundLineRow(item, discounted);
            row.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName is nameof(SaleRefundLineRow.RefundQuantityText)
                    or nameof(SaleRefundLineRow.RefundAmount))
                {
                    RaiseTotals();
                }
            };
            Lines.Add(row);
        }

        ConfirmCommand = new RelayCommand(async _ => await ConfirmAsync());
    }

    public event EventHandler? Completed;

    public ObservableCollection<SaleRefundLineRow> Lines { get; } = new();

    public string SaleNumber => _sale.SaleNumber;
    public DateTime SaleDate => _sale.SaleDate;
    public decimal TotalAmount => _sale.TotalAmount;
    public decimal PreviouslyRefunded => _sale.RefundedAmount;
    public decimal RemainingAmount => Math.Max(0, Math.Round(_sale.TotalAmount - _sale.RefundedAmount, 2));
    public string SaleInfoText =>
        $"{_sale.SaleNumber} • {_sale.SaleDate:dd.MM.yyyy HH:mm} • " +
        $"{PaymentMethodText(_sale.PaymentMethod)} • {_sale.Items.Count} kalem";

    public string ReasonText
    {
        get => _reasonText;
        set => SetProperty(ref _reasonText, value);
    }

    public decimal RefundAmount
    {
        get
        {
            if (Lines.Count == 0 || Lines.All(l => l.RefundQuantity <= 0))
            {
                return 0m;
            }

            // Kalan tüm satırlar tamamen iade ediliyorsa yuvarlama artığı yerine
            // satışta kalan net tutarın tamamı iade edilir (servis ile aynı kural).
            var allRemainingRefunded = Lines
                .Where(l => l.CanRefund)
                .All(l => l.RefundQuantity >= l.RemainingQuantity);
            if (allRemainingRefunded && Lines.Any(l => l.CanRefund))
            {
                return RemainingAmount;
            }

            return Math.Min(Math.Round(Lines.Sum(l => l.RefundAmount), 2), RemainingAmount);
        }
    }

    public string RefundAmountText => $"{RefundAmount:N2} ₺";
    public string RemainingAfterRefundText => $"{Math.Max(0, Math.Round(RemainingAmount - RefundAmount, 2)):N2} ₺";
    public bool HasLines => Lines.Count > 0;

    public SaleRefundResult? Result => _result;

    public ICommand ConfirmCommand { get; }

    private void RaiseTotals()
    {
        OnPropertyChanged(nameof(RefundAmount));
        OnPropertyChanged(nameof(RefundAmountText));
        OnPropertyChanged(nameof(RemainingAfterRefundText));
    }

    private async Task ConfirmAsync()
    {
        var invalid = Lines.FirstOrDefault(l => !l.IsValid);
        if (invalid != null)
        {
            NotificationService.Show(
                $"'{invalid.ProductName}' için iade miktarı geçersiz. " +
                $"Kalan miktar: {invalid.RemainingQuantity:N3} {invalid.Unit}.",
                "Geçersiz Miktar",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var selected = Lines
            .Where(l => l.RefundQuantity > 0)
            .Select(l => new SaleRefundLineInput
            {
                SaleItemId = l.SaleItemId,
                Quantity = l.RefundQuantity
            })
            .ToList();

        if (selected.Count == 0)
        {
            NotificationService.Show("İade etmek için en az bir ürün miktarı girin.", "İade Miktarı Yok",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var reason = string.IsNullOrWhiteSpace(ReasonText) ? null : ReasonText.Trim();
            _result = await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateSaleService(uow)
                    .RefundItemsAsync(_sale.Id, selected, reason));
            Completed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            NotificationService.Show($"İade tamamlanamadı:\n{ex.Message}", "İade Hatası",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string PaymentMethodText(PaymentMethod method) => method switch
    {
        PaymentMethod.Nakit => "Nakit",
        PaymentMethod.Kart => "Kart",
        PaymentMethod.Veresiye => "Veresiye",
        PaymentMethod.Karma => "Karma",
        _ => method.ToString()
    };
}

public class SaleRefundLineRow : ViewModelBase
{
    private readonly decimal _discountedTotal;
    private string _refundQuantityText = string.Empty;

    public SaleRefundLineRow(SaleItem item, decimal discountedTotal)
    {
        _discountedTotal = discountedTotal;
        SaleItemId = item.Id;
        ProductName = item.ProductNameSnapshot;
        Quantity = item.Quantity;
        RefundedQuantity = item.RefundedQuantity;
        Unit = item.Unit ?? string.Empty;
        UnitPrice = item.UnitPrice;
        TotalPrice = item.TotalPrice;
        RefundedAmount = item.RefundedAmount;
    }

    public int SaleItemId { get; }
    public string ProductName { get; }
    public decimal Quantity { get; }
    public decimal RefundedQuantity { get; }
    public string Unit { get; }
    public decimal UnitPrice { get; }
    public decimal TotalPrice { get; }
    public decimal RefundedAmount { get; }
    public decimal RemainingQuantity => Math.Max(0, Math.Round(Quantity - RefundedQuantity, 4));
    public bool CanRefund => RemainingQuantity > 0m;

    public string RefundQuantityText
    {
        get => _refundQuantityText;
        set
        {
            if (SetProperty(ref _refundQuantityText, value))
            {
                OnPropertyChanged(nameof(RefundQuantity));
                OnPropertyChanged(nameof(RefundAmount));
                OnPropertyChanged(nameof(IsValid));
            }
        }
    }

    public decimal RefundQuantity
    {
        get
        {
            if (string.IsNullOrWhiteSpace(RefundQuantityText))
            {
                return 0m;
            }

            var value = InputParser.ParseDecimal(RefundQuantityText);
            return Math.Clamp(value, 0m, RemainingQuantity);
        }
    }

    public bool IsValid
    {
        get
        {
            if (string.IsNullOrWhiteSpace(RefundQuantityText))
            {
                return true;
            }

            var text = RefundQuantityText.Trim();
            if (!text.All(c => char.IsDigit(c) || c is ',' or '.' or '-'))
            {
                return false;
            }

            var value = InputParser.ParseDecimal(text);
            return value >= 0m && value <= RemainingQuantity &&
                (Unit != "adet" || value == decimal.Truncate(value));
        }
    }

    public decimal RefundAmount
    {
        get
        {
            if (Quantity <= 0 || RefundQuantity <= 0)
            {
                return 0m;
            }

            return RefundQuantity == RemainingQuantity
                ? Math.Max(0m, _discountedTotal - RefundedAmount)
                : Math.Round(_discountedTotal * RefundQuantity / Quantity, 2);
        }
    }
}
