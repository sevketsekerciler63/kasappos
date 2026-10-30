using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Input;
using KasapPOS.Core;
using Microsoft.Win32;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.ViewModels;

public class DashboardViewModel : ViewModelBase
{
    private int _loadVersion;
    public DashboardViewModel()
    {
        RefreshCommand = new RelayCommand(async _ => await LoadDataAsync());
        ApplyFilterCommand = new RelayCommand(async _ => await LoadDataAsync());
        TodayCommand = new RelayCommand(async _ =>
        {
            StartDate = DateTime.Today;
            EndDate = DateTime.Today;
            await LoadDataAsync();
        });
        ThisMonthCommand = new RelayCommand(async _ =>
        {
            StartDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            EndDate = DateTime.Today;
            await LoadDataAsync();
        });
        AllTimeCommand = new RelayCommand(async _ => { StartDate = null; EndDate = null; await LoadDataAsync(); });
        ExportCommand = new RelayCommand(async _ => await ExportCsvAsync());

        StartDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        EndDate = DateTime.Today;

        _ = LoadDataAsync();
    }

    public ICommand RefreshCommand { get; }
    public ICommand ApplyFilterCommand { get; }
    public ICommand TodayCommand { get; }
    public ICommand ThisMonthCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand AllTimeCommand { get; }
    public string HistoryWarning { get; private set; } = string.Empty;
    public bool HasHistoryWarning => HistoryWarning.Length > 0;

    public ObservableCollection<SaleSummary> RecentSales { get; } = new();
    public ObservableCollection<PaymentSummary> PaymentSummaries { get; } = new();
    public ObservableCollection<TopProductSummary> TopProducts { get; } = new();
    public ObservableCollection<LowStockSummary> LowStockProducts { get; } = new();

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

    private int _totalProducts;
    public int TotalProducts
    {
        get => _totalProducts;
        set => SetProperty(ref _totalProducts, value);
    }

    private int _totalSales;
    public int TotalSales
    {
        get => _totalSales;
        set => SetProperty(ref _totalSales, value);
    }

    private decimal _totalRevenue;
    public decimal TotalRevenue
    {
        get => _totalRevenue;
        set => SetProperty(ref _totalRevenue, value);
    }

    private int _lowStockCount;
    public int LowStockCount
    {
        get => _lowStockCount;
        set => SetProperty(ref _lowStockCount, value);
    }

    private int _todaySalesCount;
    public int TodaySalesCount
    {
        get => _todaySalesCount;
        set => SetProperty(ref _todaySalesCount, value);
    }

    private decimal _todayRevenue;
    public decimal TodayRevenue
    {
        get => _todayRevenue;
        set => SetProperty(ref _todayRevenue, value);
    }

    private decimal _averageSale;
    public decimal AverageSale
    {
        get => _averageSale;
        set => SetProperty(ref _averageSale, value);
    }

    private int _periodSalesCount;
    public int PeriodSalesCount
    {
        get => _periodSalesCount;
        set => SetProperty(ref _periodSalesCount, value);
    }

    private decimal _periodRevenue;
    public decimal PeriodRevenue
    {
        get => _periodRevenue;
        set => SetProperty(ref _periodRevenue, value);
    }

    private decimal _periodTax;
    public decimal PeriodTax
    {
        get => _periodTax;
        set => SetProperty(ref _periodTax, value);
    }

    private decimal _periodDiscount;
    public decimal PeriodDiscount
    {
        get => _periodDiscount;
        set => SetProperty(ref _periodDiscount, value);
    }

    public string TodaySummary =>
        $"Bugün {TodaySalesCount} satış • {TodayRevenue:N2} ₺ net hareket • Yeni fiş ortalaması {AverageSale:N2} ₺";

    public string PeriodSummary =>
        $"{DateRangeText} • {PeriodSalesCount} satış / {PeriodRefundCount} iade-iptal • {PeriodRevenue:N2} ₺ net tutar • {PeriodTax:N2} ₺ KDV • {PeriodDiscount:N2} ₺ satış indirimi";
    public int PeriodRefundCount { get; private set; }

    public string DateRangeText
    {
        get
        {
            if (!StartDate.HasValue && !EndDate.HasValue) return "Tüm zamanlar";
            var start = StartDate?.ToString("dd.MM.yyyy") ?? "Başlangıç";
            var end = EndDate?.ToString("dd.MM.yyyy") ?? "Son kayıt";
            return $"{start} - {end}";
        }
    }

    public bool HasSales => RecentSales.Count > 0;
    public bool HasPaymentSummaries => PaymentSummaries.Count > 0;
    public bool HasTopProducts => TopProducts.Count > 0;
    public bool HasLowStock => LowStockProducts.Count > 0;

    private async Task LoadDataAsync()
    {
        var version = ++_loadVersion;
        var start = StartDate;
        var end = EndDate;
        var (products, sales) = await ServiceLocator.RunAsync(async uow =>
        {
            var productService = ServiceLocator.CreateProductService(uow);
            var saleService = ServiceLocator.CreateSaleService(uow);
            var loadedProducts = (await productService.GetAllProductsAsync()).ToList();
            var loadedSales = (await saleService.GetAllSalesAsync()).ToList();
            return (loadedProducts, loadedSales);
        });

        if (version != _loadVersion) return;
        var today = DateTime.Today;
        var lifetime = new SalePeriodReport(sales, null, null);
        var todayReport = new SalePeriodReport(sales, today, today);
        var period = new SalePeriodReport(sales, start, end);

        TotalProducts = products.Count;
        TotalSales = lifetime.SalesCount;
        TotalRevenue = lifetime.Revenue;
        TodaySalesCount = todayReport.SalesCount;
        TodayRevenue = todayReport.Revenue;
        AverageSale = TodaySalesCount > 0 ? todayReport.Movements.Where(m => m.Kind == "Satış").Sum(m => m.Amount) / TodaySalesCount : 0m;
        LowStockCount = products.Count(p => p.IsActive && p.IsLowStock);

        PeriodSalesCount = period.SalesCount;
        PeriodRefundCount = period.RefundCount;
        PeriodRevenue = period.Revenue;
        PeriodTax = period.Tax;
        PeriodDiscount = period.Discount;
        HistoryWarning = period.HistoryWarning;

        RecentSales.Clear();
        foreach (var movement in period.Movements.Take(15))
        {
            var sale = movement.Sale;
            RecentSales.Add(new SaleSummary
            {
                SaleNumber = sale.SaleNumber,
                Date = movement.Date,
                Total = movement.Amount,
                Tax = movement.Tax,
                CustomerName = sale.Customer?.Name ?? "Müşterisiz",
                PaymentMethodText = GetPaymentMethodText(sale.PaymentMethod),
                StatusText = movement.Kind
            });
        }

        PaymentSummaries.Clear();
        var periodTotal = period.Revenue;
        var showPercent = periodTotal > 0 && period.Movements.GroupBy(m => m.Sale.PaymentMethod).All(g => g.Sum(m => m.Amount) >= 0);
        foreach (var method in new[] { PaymentMethod.Nakit, PaymentMethod.Kart, PaymentMethod.Veresiye, PaymentMethod.Karma })
        {
            var methodSales = period.Movements.Where(m => m.Sale.PaymentMethod == method).ToList();
            if (methodSales.Count == 0)
            {
                continue;
            }

            var total = methodSales.Sum(m => m.Amount);
            PaymentSummaries.Add(new PaymentSummary
            {
                MethodName = GetPaymentMethodText(method),
                Total = total,
                Count = methodSales.Count,
                ShowPercent = showPercent,
                Percent = showPercent ? (double)(total / periodTotal * 100m) : 0
            });
        }

        TopProducts.Clear();
        var topProducts = period.Lines
            .GroupBy(i => (i.ProductId, i.Name, i.Unit))
            .Select(g => new TopProductSummary
            {
                Name = g.Key.Name,
                Quantity = g.Sum(i => i.Quantity),
                Revenue = g.Sum(i => i.Revenue),
                Tax = g.Sum(i => i.Tax),
                Unit = g.Key.Unit
            })
            .OrderByDescending(p => p.Revenue)
            .Take(8)
            .ToList();

        foreach (var product in topProducts)
        {
            TopProducts.Add(product);
        }

        LowStockProducts.Clear();
        foreach (var product in products
                     .Where(p => p.IsActive && p.IsLowStock)
                     .OrderBy(p => p.StockQuantity)
                     .Take(8))
        {
            LowStockProducts.Add(new LowStockSummary
            {
                Name = product.Name,
                StockQuantity = product.StockQuantity,
                MinStockLevel = product.MinStockLevel,
                Unit = product.Unit == ProductUnit.Kilogram ? "kg" : "adet"
            });
        }

        OnPropertyChanged(nameof(TodaySummary));
        OnPropertyChanged(nameof(PeriodSummary));
        OnPropertyChanged(nameof(DateRangeText));
        OnPropertyChanged(nameof(HasSales));
        OnPropertyChanged(nameof(HasPaymentSummaries));
        OnPropertyChanged(nameof(HasTopProducts));
        OnPropertyChanged(nameof(HasLowStock));
        OnPropertyChanged(nameof(HistoryWarning));
        OnPropertyChanged(nameof(HasHistoryWarning));
        OnPropertyChanged(nameof(PeriodRefundCount));
    }

    private async Task ExportCsvAsync()
    {
        try
        {
            var sales = await ServiceLocator.RunAsync(async uow =>
                (await ServiceLocator.CreateSaleService(uow)
                    .GetAllSalesAsync()).ToList());

            var period = new SalePeriodReport(sales, StartDate, EndDate);
            if (period.Movements.Count == 0 && period.HistoryWarning.Length == 0)
            {
                NotificationService.Show("Seçili dönemde dışa aktarılacak satış bulunmuyor.", "Dışa Aktar",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dialog = new SaveFileDialog
            {
                Title = "Satış Raporunu Dışa Aktar",
                Filter = "CSV dosyası (*.csv)|*.csv",
                FileName = $"KasapPOS_Satis_{DateTime.Now:yyyyMMdd_HHmm}.csv",
                AddExtension = true,
                DefaultExt = ".csv"
            };

            if (dialog.ShowDialog() != true)
            {
                return;
            }

            await File.WriteAllTextAsync(dialog.FileName, SaleReportExport.ToCsv(period), new UTF8Encoding(true));
            NotificationService.Show($"Rapor kaydedildi:\n{dialog.FileName}", "Dışa Aktarma Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Rapor dışa aktarılamadı:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string GetPaymentMethodText(PaymentMethod method) => method switch
    {
        PaymentMethod.Nakit => "Nakit",
        PaymentMethod.Kart => "Kart",
        PaymentMethod.Veresiye => "Veresiye",
        PaymentMethod.Karma => "Karma",
        _ => method.ToString()
    };

}

public class SaleSummary
{
    public string SaleNumber { get; set; } = string.Empty;
    public DateTime? Date { get; set; }
    public string DateText => Date?.ToString("dd.MM.yyyy HH:mm") ?? "Tarihi bilinmiyor";
    public decimal Total { get; set; }
    public decimal Tax { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string PaymentMethodText { get; set; } = string.Empty;
    public string StatusText { get; set; } = string.Empty;
}

public class PaymentSummary
{
    public string MethodName { get; set; } = string.Empty;
    public decimal Total { get; set; }
    public int Count { get; set; }
    public double Percent { get; set; }
    public bool ShowPercent { get; set; }
    public string CountText => $"{Count} hareket";
}

public class TopProductSummary
{
    public string Name { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public decimal Revenue { get; set; }
    public decimal Tax { get; set; }
    public string Unit { get; set; } = string.Empty;
    public string QuantityText => $"{Quantity:N2} {Unit}";
}

public class LowStockSummary
{
    public string Name { get; set; } = string.Empty;
    public decimal StockQuantity { get; set; }
    public decimal MinStockLevel { get; set; }
    public string Unit { get; set; } = string.Empty;
}
