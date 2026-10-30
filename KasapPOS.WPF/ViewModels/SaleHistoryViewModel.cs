using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using KasapPOS.Core;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.ViewModels;

public class SaleHistoryViewModel : ViewModelBase
{
    public SaleHistoryViewModel()
    {
        RefreshCommand = new RelayCommand(async _ => await LoadSalesAsync());
        ApplyFilterCommand = new RelayCommand(async _ => await LoadSalesAsync());
        DetailCommand = new RelayCommand(async parameter => await LoadDetailAsync(parameter));
        CancelSaleCommand = new RelayCommand(async _ => await ReverseSaleAsync(false));
        RefundSaleCommand = new RelayCommand(async _ => await ReverseSaleAsync(true));
        PartialRefundCommand = new RelayCommand(async _ => await PartialRefundAsync());
        PrintReceiptCommand = new RelayCommand(async _ => await PrintReceiptAsync());
        TodayCommand = new RelayCommand(async _ =>
        {
            StartDate = DateTime.Today;
            EndDate = DateTime.Today;
            await LoadSalesAsync();
        });

        StatusOptions = new ObservableCollection<StatusFilterOption>
        {
            new() { Value = null, Name = "Tümü" },
            new() { Value = SaleStatus.Tamamlandi, Name = "Tamamlandı" },
            new() { Value = SaleStatus.KismiIade, Name = "Kısmi İade" },
            new() { Value = SaleStatus.IptalEdildi, Name = "İptal Edildi" },
            new() { Value = SaleStatus.IadeEdildi, Name = "İade Edildi" }
        };
        SelectedStatusOption = StatusOptions[0];

        StartDate = DateTime.Today.AddDays(-30);
        EndDate = DateTime.Today;

        _ = LoadSalesAsync();
    }

    public ObservableCollection<SaleHistoryRow> Sales { get; } = new();
    public ObservableCollection<SaleHistoryItemRow> SaleItems { get; } = new();
    public ObservableCollection<SaleHistoryPaymentRow> SalePayments { get; } = new();
    public ObservableCollection<StatusFilterOption> StatusOptions { get; }

    private DateTime? _startDate;
    public DateTime? StartDate
    {
        get => _startDate;
        set => SetProperty(ref _startDate, value);
    }

    private DateTime? _endDate;
    public DateTime? EndDate
    {
        get => _endDate;
        set => SetProperty(ref _endDate, value);
    }

    private string _searchText = string.Empty;
    public string SearchText
    {
        get => _searchText;
        set => SetProperty(ref _searchText, value);
    }

    private StatusFilterOption? _selectedStatusOption;
    public StatusFilterOption? SelectedStatusOption
    {
        get => _selectedStatusOption;
        set => SetProperty(ref _selectedStatusOption, value);
    }

    private SaleHistoryRow? _selectedSale;
    public SaleHistoryRow? SelectedSale
    {
        get => _selectedSale;
        set
        {
            if (SetProperty(ref _selectedSale, value))
            {
                OnPropertyChanged(nameof(HasSelectedSale));
                OnPropertyChanged(nameof(CanReverse));
                OnPropertyChanged(nameof(CanPartialRefund));
                LoadDetail(value);
            }
        }
    }

    private string _reasonText = string.Empty;
    public string ReasonText
    {
        get => _reasonText;
        set => SetProperty(ref _reasonText, value);
    }

    public bool IsAdmin => AppSession.IsAdmin;
    public bool HasSelectedSale => SelectedSale != null;
    public bool HasSales => Sales.Count > 0;
    public bool HasItems => SaleItems.Count > 0;
    public bool HasPayments => SalePayments.Count > 0;
    public bool CanReverse => IsAdmin && SelectedSale?.Status == SaleStatus.Tamamlandi;
    public bool CanPartialRefund => IsAdmin &&
        SelectedSale is { Status: SaleStatus.Tamamlandi or SaleStatus.KismiIade } &&
        SelectedSale.RefundedAmount < SelectedSale.Total;

    private string _summaryText = "Satış kaydı bulunmuyor.";
    public string SummaryText
    {
        get => _summaryText;
        set => SetProperty(ref _summaryText, value);
    }

    public ICommand RefreshCommand { get; }
    public ICommand ApplyFilterCommand { get; }
    public ICommand DetailCommand { get; }
    public ICommand CancelSaleCommand { get; }
    public ICommand RefundSaleCommand { get; }
    public ICommand PartialRefundCommand { get; }
    public ICommand PrintReceiptCommand { get; }
    public ICommand TodayCommand { get; }

    private async Task LoadSalesAsync()
    {
        var status = SelectedStatusOption?.Value;
        var search = SearchText;

        var sales = await ServiceLocator.RunAsync(async uow =>
            (await ServiceLocator.CreateSaleService(uow)
                .GetSalesFilteredAsync(StartDate, EndDate, status, search)).ToList());

        var selectedId = SelectedSale?.Id;
        Sales.Clear();
        foreach (var sale in sales)
        {
            Sales.Add(MapRow(sale));
        }

        var total = sales
            .Where(s => s.Status is SaleStatus.Tamamlandi or SaleStatus.KismiIade)
            .Sum(s => s.TotalAmount - s.RefundedAmount);
        var tax = sales
            .Where(s => s.Status is SaleStatus.Tamamlandi or SaleStatus.KismiIade)
            .Sum(NetTax);
        SummaryText = $"{sales.Count} fişin güncel kalanı: {total:N2} ₺ • {tax:N2} ₺ KDV. Günlük hareketler Raporlar ekranındadır.";

        SelectedSale = Sales.FirstOrDefault(s => s.Id == selectedId) ?? Sales.FirstOrDefault();
        OnPropertyChanged(nameof(HasSales));
    }

    private async Task LoadDetailAsync(object? parameter)
    {
        var id = parameter is SaleHistoryRow row ? row.Id : SelectedSale?.Id;
        if (!id.HasValue)
        {
            return;
        }

        if (Sales.FirstOrDefault(s => s.Id == id.Value) is { } selected)
        {
            SelectedSale = selected;
        }
        else
        {
            await LoadSalesAsync();
        }
    }

    private void LoadDetail(SaleHistoryRow? row)
    {
        SaleItems.Clear();
        SalePayments.Clear();

        if (row == null)
        {
            OnPropertyChanged(nameof(HasItems));
            OnPropertyChanged(nameof(HasPayments));
            return;
        }

        foreach (var item in row.Items)
        {
            SaleItems.Add(item);
        }

        foreach (var payment in row.Payments)
        {
            SalePayments.Add(payment);
        }

        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasPayments));
    }

    private async Task ReverseSaleAsync(bool isRefund)
    {
        if (SelectedSale == null)
        {
            NotificationService.Show("İşlem için bir satış seçin.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!IsAdmin)
        {
            NotificationService.Show("Satış iptali ve iadesi yalnızca yönetici tarafından yapılabilir.", "Yetkisiz İşlem",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (SelectedSale.Status != SaleStatus.Tamamlandi)
        {
            NotificationService.Show("Yalnızca tamamlanmış satışlar iptal edilebilir veya iade alınabilir.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var actionText = isRefund ? "iade almak" : "iptal etmek";
        if (!NotificationService.Confirm(
                isRefund ? "Satış İadesi" : "Satış İptali",
                $"{SelectedSale.SaleNumber} numaralı satışı {actionText} istediğinize emin misiniz?\n\n" +
                "Stoklar geri eklenecek, ödeme iadesi kaydedilecek ve cari hesap düzeltilecek.",
                isRefund ? "İadeyi Onayla" : "Satışı İptal Et",
                "Vazgeç",
                ConfirmTone.Danger))
        {
            return;
        }

        try
        {
            var id = SelectedSale.Id;
            var reason = string.IsNullOrWhiteSpace(ReasonText) ? null : ReasonText.Trim();
            await ServiceLocator.RunAsync(async uow =>
            {
                var service = ServiceLocator.CreateSaleService(uow);
                if (isRefund)
                {
                    await service.RefundSaleAsync(id, reason);
                }
                else
                {
                    await service.CancelSaleAsync(id);
                }
            });

            ReasonText = string.Empty;
            NotificationService.Show(
                isRefund ? "Satış iadesi kaydedildi." : "Satış iptal edildi.",
                "İşlem Başarılı",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            await LoadSalesAsync();
        }
        catch (Exception ex)
        {
            NotificationService.Show($"İşlem tamamlanamadı:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task PartialRefundAsync()
    {
        if (SelectedSale == null)
        {
            NotificationService.Show("İşlem için bir satış seçin.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!IsAdmin)
        {
            NotificationService.Show("Kısmi iade yalnızca yönetici tarafından yapılabilir.", "Yetkisiz İşlem",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!CanPartialRefund)
        {
            NotificationService.Show("Bu satışta iade edilecek kalan tutar bulunmuyor.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var id = SelectedSale.Id;
            var sale = await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateSaleService(uow).GetSaleByIdAsync(id));
            if (sale == null)
            {
                throw new InvalidOperationException("Satış kaydı bulunamadı.");
            }

            var window = new Views.SaleRefundWindow(sale)
            {
                Owner = Application.Current.MainWindow
            };

            if (window.ShowDialog() == true && window.ViewModel.Result is { } result)
            {
                NotificationService.Show(
                    $"Kısmi iade kaydedildi.\n\n" +
                    $"İade tutarı: {result.RefundedAmount:N2} ₺\n" +
                    $"Kalan tutar: {result.RemainingAmount:N2} ₺",
                    "İşlem Başarılı",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                await LoadSalesAsync();
            }
        }
        catch (Exception ex)
        {
            NotificationService.Show($"İade ekranı açılamadı:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static decimal NetTax(Sale sale)
    {
        return SaleReportLines.NetTax(sale);
    }

    private async Task PrintReceiptAsync()
    {
        if (SelectedSale == null)
        {
            NotificationService.Show("Fiş yazdırmak için bir satış seçin.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var id = SelectedSale.Id;
            await ServiceLocator.RunAsync(async uow =>
            {
                var sale = await ServiceLocator.CreateSaleService(uow).GetSaleByIdAsync(id);
                if (sale == null)
                {
                    throw new InvalidOperationException("Satış kaydı bulunamadı.");
                }

                await ServiceLocator.CreateReceiptService(uow).PrintSaleReceiptAsync(sale, true);
            });
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Fiş yazdırılamadı:\n{ex.Message}", "Fiş Yazdırma Hatası",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static SaleHistoryRow MapRow(Sale sale)
    {
        var row = new SaleHistoryRow
        {
            Id = sale.Id,
            SaleNumber = sale.SaleNumber,
            Date = sale.SaleDate,
            CustomerName = sale.Customer?.Name ?? "Müşterisiz",
            PaymentMethodText = PaymentMethodText(sale.PaymentMethod),
            Status = sale.Status,
            StatusText = StatusText(sale.Status),
            ItemCount = sale.Items.Count,
            Subtotal = sale.Items.Sum(i => i.TotalPrice),
            Discount = sale.DiscountAmount,
            Tax = sale.TaxAmount,
            Total = sale.TotalAmount,
            RefundedAmount = sale.RefundedAmount,
            CancelReason = sale.CancelReason ?? string.Empty,
            CancelledAt = sale.CancelledAt
        };

        foreach (var item in sale.Items.OrderBy(i => i.Id))
        {
            row.Items.Add(new SaleHistoryItemRow
            {
                ProductName = item.ProductNameSnapshot,
                Quantity = item.Quantity,
                Unit = item.Unit ?? string.Empty,
                UnitPrice = item.UnitPrice,
                TotalPrice = item.TotalPrice,
                VatRate = item.VatRate,
                VatAmount = item.VatAmount,
                RefundedQuantity = item.RefundedQuantity,
                RefundedAmount = item.RefundedAmount
            });
        }

        foreach (var payment in sale.Payments.OrderBy(p => p.PaymentDate))
        {
            row.Payments.Add(new SaleHistoryPaymentRow
            {
                Date = payment.PaymentDate,
                MethodText = PaymentMethodText(payment.Method),
                Amount = payment.Amount,
                IsRefund = payment.IsRefund,
                Notes = payment.Notes ?? string.Empty
            });
        }

        return row;
    }

    private static string PaymentMethodText(PaymentMethod method) => method switch
    {
        PaymentMethod.Nakit => "Nakit",
        PaymentMethod.Kart => "Kart",
        PaymentMethod.Veresiye => "Veresiye",
        PaymentMethod.Karma => "Karma",
        _ => method.ToString()
    };

    private static string StatusText(SaleStatus status) => status switch
    {
        SaleStatus.Tamamlandi => "Tamamlandı",
        SaleStatus.IptalEdildi => "İptal Edildi",
        SaleStatus.IadeEdildi => "İade Edildi",
        SaleStatus.KismiIade => "Kısmi İade",
        _ => status.ToString()
    };
}

public class StatusFilterOption
{
    public SaleStatus? Value { get; set; }
    public string Name { get; set; } = string.Empty;
}

public class SaleHistoryRow
{
    public int Id { get; set; }
    public string SaleNumber { get; set; } = string.Empty;
    public DateTime Date { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string PaymentMethodText { get; set; } = string.Empty;
    public SaleStatus Status { get; set; }
    public string StatusText { get; set; } = string.Empty;
    public int ItemCount { get; set; }
    public decimal Subtotal { get; set; }
    public decimal Discount { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
    public decimal RefundedAmount { get; set; }
    public string CancelReason { get; set; } = string.Empty;
    public bool HasCancelReason => !string.IsNullOrWhiteSpace(CancelReason);
    public DateTime? CancelledAt { get; set; }
    public ObservableCollection<SaleHistoryItemRow> Items { get; } = new();
    public ObservableCollection<SaleHistoryPaymentRow> Payments { get; } = new();
}

public class SaleHistoryItemRow
{
    public string ProductName { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public string Unit { get; set; } = string.Empty;
    public decimal UnitPrice { get; set; }
    public decimal TotalPrice { get; set; }
    public decimal VatRate { get; set; }
    public decimal VatAmount { get; set; }
    public decimal RefundedQuantity { get; set; }
    public decimal RefundedAmount { get; set; }
}

public class SaleHistoryPaymentRow
{
    public DateTime Date { get; set; }
    public string MethodText { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public bool IsRefund { get; set; }
    public string Notes { get; set; } = string.Empty;
}
