using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using KasapPOS.Core;
using KasapPOS.WPF.Helpers;
using KasapPOS.WPF.Views;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.ViewModels;

public class CustomerListViewModel : ViewModelBase
{
    private FormDraftSession? _draft;
    public Task Initialization { get; }

    private string _requestId = Guid.NewGuid().ToString("N");
    private bool _saving;
    public bool CanEdit => !_saving && CanUseDraft;

    private async Task GuardWriteAsync(Func<Task> action)
    {
        if (_saving) return;
        _saving = true;
        OnPropertyChanged(nameof(CanEdit));
        try { await action(); }
        finally { _saving = false; OnPropertyChanged(nameof(CanEdit)); }
    }

    public ICommand NewPaymentCommand { get; }
    private readonly InternalWriteOperations _operations;
    public CustomerListViewModel() : this(new InternalWriteOperations()) { }
    public CustomerListViewModel(InternalWriteOperations operations, FormDraftStore? draftStore = null)
    {
        _operations = operations;
        NewPaymentCommand = new RelayCommand(_ =>
        {
            if (_saving) return;
            using var draftPause = _draft?.Pause();
            if (_draft != null && !_draft.TryReset()) return;
            PaymentAmountText = string.Empty;
            _requestId = Guid.NewGuid().ToString("N");
        });
        AddCommand = new RelayCommand(async _ => await AddCustomerAsync());
        EditCommand = new RelayCommand(async parameter => await EditCustomerAsync(parameter));
        DeleteCommand = new RelayCommand(async parameter => await DeleteCustomerAsync(parameter));
        RefreshCommand = new RelayCommand(async _ => await LoadCustomersAsync());
        CollectPaymentCommand = new RelayCommand(async _ => await CollectPaymentAsync());
        PayCreditCommand = new RelayCommand(async _ => await PayCreditAsync());

        PaymentMethods = new ObservableCollection<PaymentMethodOption>
        {
            new() { Value = PaymentMethod.Nakit, Name = "Nakit" },
            new() { Value = PaymentMethod.Kart, Name = "Kart" }
        };
        SelectedPaymentMethod = PaymentMethod.Nakit;

        _draft = new FormDraftSession(this, DraftForms.Spec("customer"), () => _requestId, value => _requestId = value, () => _saving, draftStore);
        Initialization = InitializeDraftAsync();
    }

    private async Task InitializeDraftAsync()
    {
        await LoadCustomersAsync();
        _draft?.Start();
    }

    public ObservableCollection<CustomerListItem> Customers { get; } = new();
    public ObservableCollection<CustomerSaleRow> CustomerSales { get; } = new();
    public ObservableCollection<CustomerTransactionRow> CustomerTransactions { get; } = new();
    public ObservableCollection<PaymentMethodOption> PaymentMethods { get; }

    private CustomerListItem? _selectedCustomer;
    public CustomerListItem? SelectedCustomer
    {
        get => _selectedCustomer;
        set
        {
            if (SetProperty(ref _selectedCustomer, value))
            {
                OnPropertyChanged(nameof(HasSelectedCustomer));
                OnPropertyChanged(nameof(HasDebt));
                OnPropertyChanged(nameof(HasCredit));
                OnPropertyChanged(nameof(HasNoBalance));
                OnPropertyChanged(nameof(DebtCaption));
                OnPropertyChanged(nameof(DebtDisplay));
                _ = LoadCustomerDetailsAsync();
            }
        }
    }

    private string _paymentAmountText = string.Empty;
    public string PaymentAmountText
    {
        get => _paymentAmountText;
        set => SetProperty(ref _paymentAmountText, value);
    }

    private PaymentMethod _selectedPaymentMethod;
    public PaymentMethod SelectedPaymentMethod
    {
        get => _selectedPaymentMethod;
        set => SetProperty(ref _selectedPaymentMethod, value);
    }

    public bool HasSelectedCustomer => SelectedCustomer != null;
    public bool HasDebt => SelectedCustomer?.TotalDebt > 0;
    public bool HasCredit => SelectedCustomer?.TotalDebt < 0;
    public bool HasNoBalance => SelectedCustomer != null && SelectedCustomer.TotalDebt == 0;
    public bool HasCustomers => Customers.Count > 0;
    public bool HasCustomerSales => CustomerSales.Count > 0;
    public bool HasCustomerTransactions => CustomerTransactions.Count > 0;

    public string DebtCaption => HasCredit ? "Müşteri Alacağı" : "Toplam Borç";
    public string DebtDisplay => $"{Math.Abs(SelectedCustomer?.TotalDebt ?? 0):N2} ₺";

    public ICommand AddCommand { get; }
    public ICommand EditCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand CollectPaymentCommand { get; }
    public ICommand PayCreditCommand { get; }

    private async Task LoadCustomersAsync(int? selectCustomerId = null)
    {
        using var draftPause = _draft?.Pause();
        var idToSelect = selectCustomerId ?? SelectedCustomer?.Id;
        var customers = await ServiceLocator.RunAsync(async uow =>
            (await ServiceLocator.CreateCustomerService(uow).GetAllCustomersAsync()).ToList());

        Customers.Clear();
        foreach (var customer in customers)
        {
            Customers.Add(new CustomerListItem
            {
                Id = customer.Id,
                Name = customer.Name,
                Phone = customer.Phone ?? "-",
                Email = customer.Email ?? "-",
                Address = customer.Address ?? "-",
                TotalDebt = customer.TotalDebt,
                IsActive = customer.IsActive
            });
        }

        OnPropertyChanged(nameof(HasCustomers));
        SelectedCustomer = Customers.FirstOrDefault(c => c.Id == idToSelect) ?? Customers.FirstOrDefault();
    }

    private async Task LoadCustomerDetailsAsync()
    {
        var customer = SelectedCustomer;
        if (customer == null)
        {
            CustomerSales.Clear();
            CustomerTransactions.Clear();
            OnPropertyChanged(nameof(HasCustomerSales));
            OnPropertyChanged(nameof(HasCustomerTransactions));
            return;
        }

        var (sales, transactions) = await ServiceLocator.RunAsync(async uow =>
        {
            var service = ServiceLocator.CreateCustomerService(uow);
            var salesTask = service.GetCustomerSalesAsync(customer.Id);
            var transactionsTask = service.GetCustomerTransactionsAsync(customer.Id);
            await Task.WhenAll(salesTask, transactionsTask);
            return (await salesTask, await transactionsTask);
        });

        if (SelectedCustomer?.Id != customer.Id)
        {
            return;
        }

        CustomerSales.Clear();
        foreach (var sale in sales)
        {
            CustomerSales.Add(new CustomerSaleRow
            {
                SaleNumber = sale.SaleNumber,
                Date = sale.SaleDate,
                Total = sale.TotalAmount,
                PaymentMethodText = PaymentMethodText(sale.PaymentMethod),
                StatusText = StatusText(sale.Status),
                ItemCount = sale.Items.Count
            });
        }

        CustomerTransactions.Clear();
        foreach (var transaction in transactions)
        {
            CustomerTransactions.Add(new CustomerTransactionRow
            {
                Date = transaction.TransactionDate,
                TypeText = TransactionTypeText(transaction.Type),
                Amount = transaction.Amount,
                AmountText = transaction.Amount >= 0
                    ? $"+{transaction.Amount:N2} ₺"
                    : $"{transaction.Amount:N2} ₺",
                IsDebit = transaction.Amount >= 0,
                Description = transaction.Description ?? string.Empty
            });
        }

        OnPropertyChanged(nameof(HasCustomerSales));
        OnPropertyChanged(nameof(HasCustomerTransactions));
    }

    private async Task AddCustomerAsync()
    {
        var dialog = new CustomerEditWindow
        {
            Owner = Application.Current.MainWindow
        };

        if (dialog.ShowDialog() != true || dialog.Result == null)
        {
            return;
        }

        try
        {
            var created = await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateCustomerService(uow).CreateCustomerAsync(dialog.Result));

            NotificationService.Show("Müşteri başarıyla eklendi.", "İşlem Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);
            await LoadCustomersAsync(created.Id);
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Müşteri eklenemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task EditCustomerAsync(object? parameter)
    {
        var item = parameter as CustomerListItem ?? SelectedCustomer;
        if (item == null)
        {
            NotificationService.Show("Düzenlemek için bir müşteri seçin.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var customer = await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateCustomerService(uow).GetCustomerByIdAsync(item.Id));

            if (customer == null)
            {
                NotificationService.Show("Müşteri bulunamadı.", "Hata",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var dialog = new CustomerEditWindow(customer)
            {
                Owner = Application.Current.MainWindow
            };

            if (dialog.ShowDialog() != true || dialog.Result == null)
            {
                return;
            }

            await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateCustomerService(uow).UpdateCustomerAsync(dialog.Result));

            NotificationService.Show("Müşteri bilgileri güncellendi.", "İşlem Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);
            await LoadCustomersAsync(customer.Id);
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Müşteri güncellenemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task DeleteCustomerAsync(object? parameter)
    {
        var item = parameter as CustomerListItem ?? SelectedCustomer;
        if (item == null)
        {
            NotificationService.Show("Silmek için bir müşteri seçin.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (item.TotalDebt > 0)
        {
            NotificationService.Show("Borcu bulunan müşteri silinemez. Önce tahsilat yapın.", "Silinemez",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (item.TotalDebt < 0)
        {
            NotificationService.Show("Müşteriye ödenecek alacak bulunduğu için müşteri silinemez.", "Silinemez",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!NotificationService.Confirm(
                "Müşteriyi Sil",
                $"'{item.Name}' müşterisini silmek istediğinize emin misiniz?",
                "Müşteriyi Sil",
                "Vazgeç",
                ConfirmTone.Danger))
        {
            return;
        }

        try
        {
            await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateCustomerService(uow).DeleteCustomerAsync(item.Id));

            NotificationService.Show("Müşteri silindi.", "İşlem Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);
            await LoadCustomersAsync();
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Müşteri silinemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private Task CollectPaymentAsync() => GuardWriteAsync(CollectPaymentAsyncCore);

    private async Task CollectPaymentAsyncCore()
    {
        await Initialization;
        if (SelectedCustomer == null)
        {
            NotificationService.Show("Tahsilat için bir müşteri seçin.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var amount = InputParser.ParseDecimal(PaymentAmountText);
        if (amount <= 0)
        {
            NotificationService.Show("Geçerli bir tahsilat tutarı girin.", "Geçersiz Tutar",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_draft?.HasAttempt != true && amount > SelectedCustomer.TotalDebt)
        {
            NotificationService.Show(
                $"Tahsilat tutarı mevcut borçtan fazla olamaz.\nMevcut borç: {SelectedCustomer.TotalDebt:N2} ₺",
                "Geçersiz Tutar",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var customerId = SelectedCustomer.Id;
        var method = SelectedPaymentMethod;
        var recorded = false;
        try
        {
            _draft?.BeforeSubmit("Customer.Tahsilat");
            await _operations.CollectAsync(customerId, amount, method, _requestId);

            recorded = true;
            _draft?.Complete();
            _requestId = Guid.NewGuid().ToString("N");
            PaymentAmountText = string.Empty;
            NotificationService.Show($"{amount:N2} ₺ tahsilat kaydedildi.", "Tahsilat Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);
            await LoadCustomersAsync(customerId);
        }
        catch (Exception ex)
        {
            _draft?.RejectConflict(ex);
            NotificationService.Show(recorded
                ? $"Kayıt tamamlandı; ekran yenilenemedi. İşlemi tekrar girmeyin.\n{ex.Message}"
                : $"İşlem tamamlanamadı veya sonucu doğrulanamadı. Form korunuyor; aynı bilgilerle yeniden deneyebilirsiniz.\n{ex.Message}",
                recorded ? "Kayıt Tamamlandı" : "İşlem Kontrolü", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private Task PayCreditAsync() => GuardWriteAsync(PayCreditAsyncCore);

    private async Task PayCreditAsyncCore()
    {
        await Initialization;
        if (SelectedCustomer == null)
        {
            NotificationService.Show("Alacak ödemesi için bir müşteri seçin.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_draft?.HasAttempt != true && SelectedCustomer.TotalDebt >= 0)
        {
            NotificationService.Show("Müşterinin ödenecek alacağı bulunmuyor.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var amount = InputParser.ParseDecimal(PaymentAmountText);
        var credit = Math.Abs(SelectedCustomer.TotalDebt);
        if (amount <= 0)
        {
            NotificationService.Show("Geçerli bir ödeme tutarı girin.", "Geçersiz Tutar",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_draft?.HasAttempt != true && amount > credit)
        {
            NotificationService.Show(
                $"Ödeme tutarı müşteri alacağından fazla olamaz.\nAlacak: {credit:N2} ₺",
                "Geçersiz Tutar",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var customerId = SelectedCustomer.Id;
        var method = SelectedPaymentMethod;
        var recorded = false;
        try
        {
            _draft?.BeforeSubmit("Customer.AlacakOdeme");
            await _operations.PayCreditAsync(customerId, amount, method, _requestId);

            recorded = true;
            _draft?.Complete();
            _requestId = Guid.NewGuid().ToString("N");
            PaymentAmountText = string.Empty;
            NotificationService.Show($"{amount:N2} ₺ alacak ödemesi kaydedildi.", "Ödeme Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);
            await LoadCustomersAsync(customerId);
        }
        catch (Exception ex)
        {
            _draft?.RejectConflict(ex);
            NotificationService.Show(recorded
                ? $"Kayıt tamamlandı; ekran yenilenemedi. İşlemi tekrar girmeyin.\n{ex.Message}"
                : $"İşlem tamamlanamadı veya sonucu doğrulanamadı. Form korunuyor; aynı bilgilerle yeniden deneyebilirsiniz.\n{ex.Message}",
                recorded ? "Kayıt Tamamlandı" : "İşlem Kontrolü", MessageBoxButton.OK, MessageBoxImage.Warning);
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

    private static string StatusText(SaleStatus status) => status switch
    {
        SaleStatus.Tamamlandi => "Tamamlandı",
        SaleStatus.IptalEdildi => "İptal Edildi",
        SaleStatus.IadeEdildi => "İade Edildi",
        _ => status.ToString()
    };

    private static string TransactionTypeText(CustomerTransactionType type) => type switch
    {
        CustomerTransactionType.Borc => "Borç",
        CustomerTransactionType.Tahsilat => "Tahsilat",
        CustomerTransactionType.Iade => "İade",
        CustomerTransactionType.AlacakOdeme => "Alacak Ödemesi",
        CustomerTransactionType.Duzeltme => "Düzeltme",
        _ => type.ToString()
    };
}

public class CustomerListItem
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public decimal TotalDebt { get; set; }
    public bool IsActive { get; set; }
}

public class CustomerSaleRow
{
    public string SaleNumber { get; set; } = string.Empty;
    public DateTime Date { get; set; }
    public decimal Total { get; set; }
    public string PaymentMethodText { get; set; } = string.Empty;
    public string StatusText { get; set; } = string.Empty;
    public int ItemCount { get; set; }
}

public class CustomerTransactionRow
{
    public DateTime Date { get; set; }
    public string TypeText { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string AmountText { get; set; } = string.Empty;
    public bool IsDebit { get; set; }
    public string Description { get; set; } = string.Empty;
}

public class PaymentMethodOption
{
    public PaymentMethod Value { get; set; }
    public string Name { get; set; } = string.Empty;
    public override string ToString() => Name;
}
