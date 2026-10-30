using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using KasapPOS.Core;
using KasapPOS.WPF.Helpers;

namespace KasapPOS.WPF.ViewModels;

public class MainViewModel : ViewModelBase
{
    private ViewModelBase _currentView = null!;
    private string _title = "KasapPOS V1 - Satış Ekranı";

    public MainViewModel(User user)
    {
        CurrentUser = user;

        NavigationItems.Add(new NavigationItem("Satış", "views/sale", () => new SaleViewModel()));
        NavigationItems.Add(new NavigationItem("Satış Geçmişi", "views/sales", () => new SaleHistoryViewModel()));
        NavigationItems.Add(new NavigationItem("Kasa", "views/cash", () => new CashRegisterViewModel()));
        NavigationItems.Add(new NavigationItem("Ürünler", "views/products", () => new ProductListViewModel()));
        NavigationItems.Add(new NavigationItem("Müşteriler", "views/customers", () => new CustomerListViewModel()));

        if (user.Role == UserRole.Admin)
        {
            NavigationItems.Add(new NavigationItem("Kategoriler", "views/categories", () => new CategoryViewModel()));
            NavigationItems.Add(new NavigationItem("Parti / Son Tüketim", "views/stock-lots", () => new StockLotViewModel()));
            NavigationItems.Add(new NavigationItem("Stok Girişi", "views/stock-entry", () => new StockEntryViewModel()));
            NavigationItems.Add(new NavigationItem("Tedarikçiler", "views/suppliers", () => new SupplierListViewModel()));
            NavigationItems.Add(new NavigationItem("Alış Faturası", "views/purchase-invoices", () => new PurchaseInvoiceViewModel()));
            NavigationItems.Add(new NavigationItem("Karkas Parçalama", "views/carcass", () => new CarcassViewModel()));
            NavigationItems.Add(new NavigationItem("Ön Muhasebe", "views/finance", () => new FinanceViewModel()));
            NavigationItems.Add(new NavigationItem("Raporlar", "views/reports", () => new DashboardViewModel()));
            NavigationItems.Add(new NavigationItem("Kullanıcılar", "views/users", () => new UserManagementViewModel()));
            NavigationItems.Add(new NavigationItem("Ayarlar", "views/settings", () => new SettingsViewModel()));
            NavigationItems.Add(new NavigationItem("Yedekleme", "views/backup", () => new BackupViewModel()));
            NavigationItems.Add(new NavigationItem("İşlem Geçmişi", "views/audit", () => new AuditLogViewModel()));
        }

        NavigateCommand = new RelayCommand<string>(Navigate);
        LogoutCommand = new RelayCommand(_ => LogoutRequested?.Invoke(this, EventArgs.Empty));
        ChangePasswordCommand = new RelayCommand(_ => ChangePasswordRequested?.Invoke(this, EventArgs.Empty));

        Navigate("views/sale");
    }

    public User CurrentUser { get; }

    public ViewModelBase CurrentView
    {
        get => _currentView;
        set => SetProperty(ref _currentView, value);
    }

    public string Title
    {
        get => _title;
        set => SetProperty(ref _title, value);
    }

    public string TodayText => DateTime.Now.ToString("dd.MM.yyyy dddd", CultureInfo.GetCultureInfo("tr-TR"));

    public string AppVersionText => AppInfo.VersionDisplay;

    public string CurrentUserDisplay => CurrentUser.FullName;

    public string CurrentUserRoleText => CurrentUser.Role == UserRole.Admin ? "Yönetici" : "Kasiyer";

    public string CurrentUserInitials
    {
        get
        {
            var parts = CurrentUser.FullName
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Take(2)
                .Select(p => char.ToUpperInvariant(p[0]))
                .ToArray();
            return parts.Length == 0 ? "K" : new string(parts);
        }
    }

    public ObservableCollection<NavigationItem> NavigationItems { get; } = new();

    public ICommand NavigateCommand { get; }
    public ICommand LogoutCommand { get; }
    public ICommand ChangePasswordCommand { get; }

    public event EventHandler? LogoutRequested;
    public event EventHandler? ChangePasswordRequested;

    private void Navigate(string? viewKey)
    {
        if (string.IsNullOrWhiteSpace(viewKey))
        {
            return;
        }

        var item = NavigationItems.FirstOrDefault(n => n.Key == viewKey);
        if (item == null)
        {
            return;
        }

        foreach (var navigationItem in NavigationItems)
        {
            navigationItem.IsActive = navigationItem == item;
        }

        var viewModel = item.ViewModel ??= item.ViewModelFactory();
        CurrentView = viewModel;
        Title = item.Name;

        if (viewModel is SaleViewModel saleViewModel)
        {
            saleViewModel.RefreshCashRegisterStatus();
        }

        if (viewModel is CashRegisterViewModel cashRegisterViewModel)
        {
            cashRegisterViewModel.Refresh();
        }
    }
}

public class NavigationItem : ViewModelBase
{
    private bool _isActive;
    private ViewModelBase? _viewModel;

    public string Name { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public Func<ViewModelBase> ViewModelFactory { get; }

    public string GroupHeading => Key switch
    {
        "views/sale" => "GÜNLÜK İŞLEMLER",
        "views/categories" => "STOK VE TEDARİK",
        "views/finance" => "İŞLETME",
        _ => string.Empty
    };

    public string Icon => Key switch
    {
        "views/sale" => "\uE719",
        "views/sales" => "\uE81C",
        "views/cash" => "\uE8C7",
        "views/products" => "\uE7B8",
        "views/customers" => "\uE77B",
        "views/categories" => "\uE8FD",
        "views/stock-entry" => "\uE896",
        "views/suppliers" => "\uE7F4",
        "views/purchase-invoices" => "\uE8A5",
        "views/carcass" => "\uE8C6",
        "views/finance" => "\uE8D4",
        "views/reports" => "\uE9D9",
        "views/users" => "\uE716",
        "views/settings" => "\uE713",
        "views/backup" => "\uE74E",
        _ => "\uE9D5"
    };

    public ViewModelBase? ViewModel
    {
        get => _viewModel;
        set => SetProperty(ref _viewModel, value);
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    public NavigationItem(string name, string key, Func<ViewModelBase> viewModelFactory)
    {
        Name = name;
        Key = key;
        ViewModelFactory = viewModelFactory;
    }
}
