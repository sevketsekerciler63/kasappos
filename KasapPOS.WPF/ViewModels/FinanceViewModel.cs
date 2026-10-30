using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using KasapPOS.Core;
using KasapPOS.WPF.Helpers;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.ViewModels;

public class FinanceViewModel : ViewModelBase
{
    private int? _editingId;
    private FinanceSummary _summary = new();
    private int _loadVersion;

    public FinanceViewModel()
    {
        SaveCommand = new RelayCommand(async _ => await SaveAsync());
        DeleteCommand = new RelayCommand(async _ => await DeleteAsync());
        EditCommand = new RelayCommand(_ => BeginEdit());
        ClearCommand = new RelayCommand(_ => ClearForm());
        RefreshCommand = new RelayCommand(async _ => await LoadAsync());
        ApplyFilterCommand = new RelayCommand(async _ => await LoadAsync());
        TodayCommand = new RelayCommand(async _ =>
        {
            StartDate = DateTime.Today;
            EndDate = DateTime.Today;
            await LoadAsync();
        });
        ThisMonthCommand = new RelayCommand(async _ =>
        {
            StartDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            EndDate = DateTime.Today;
            await LoadAsync();
        });
        AllTimeCommand = new RelayCommand(async _ => { StartDate = null; EndDate = null; await LoadAsync(); });

        StartDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        EndDate = DateTime.Today;
        TransactionDate = DateTime.Today;

        _ = LoadAsync();
    }

    public ObservableCollection<FinanceTransactionListItem> Transactions { get; } = new();
    public IReadOnlyList<FinanceTransactionType> TransactionTypes { get; } = Enum.GetValues<FinanceTransactionType>();
    public IReadOnlyList<FinanceAccountType> AccountTypes { get; } = Enum.GetValues<FinanceAccountType>();

    public ICommand SaveCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand EditCommand { get; }
    public ICommand ClearCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand ApplyFilterCommand { get; }
    public ICommand TodayCommand { get; }
    public ICommand ThisMonthCommand { get; }
    public ICommand AllTimeCommand { get; }
    public string HistoryWarning => _summary.HistoryWarning;
    public bool HasHistoryWarning => HistoryWarning.Length > 0;

    private DateTime? _startDate;
    public DateTime? StartDate
    {
        get => _startDate;
        set
        {
            if (SetProperty(ref _startDate, value))
            {
                OnPropertyChanged(nameof(DateRangeText));
            }
        }
    }

    private DateTime? _endDate;
    public DateTime? EndDate
    {
        get => _endDate;
        set
        {
            if (SetProperty(ref _endDate, value))
            {
                OnPropertyChanged(nameof(DateRangeText));
            }
        }
    }

    private DateTime? _transactionDate = DateTime.Today;
    public DateTime? TransactionDate
    {
        get => _transactionDate;
        set => SetProperty(ref _transactionDate, value);
    }

    private FinanceTransactionType _selectedType = FinanceTransactionType.Gider;
    public FinanceTransactionType SelectedType
    {
        get => _selectedType;
        set => SetProperty(ref _selectedType, value);
    }

    private FinanceAccountType _selectedAccount = FinanceAccountType.Kasa;
    public FinanceAccountType SelectedAccount
    {
        get => _selectedAccount;
        set => SetProperty(ref _selectedAccount, value);
    }

    private string _categoryText = string.Empty;
    public string CategoryText
    {
        get => _categoryText;
        set => SetProperty(ref _categoryText, value);
    }

    private string _amountText = string.Empty;
    public string AmountText
    {
        get => _amountText;
        set => SetProperty(ref _amountText, value);
    }

    private string _descriptionText = string.Empty;
    public string DescriptionText
    {
        get => _descriptionText;
        set => SetProperty(ref _descriptionText, value);
    }

    private string _documentNumberText = string.Empty;
    public string DocumentNumberText
    {
        get => _documentNumberText;
        set => SetProperty(ref _documentNumberText, value);
    }

    private bool _includeInProfit = true;
    public bool IncludeInProfit
    {
        get => _includeInProfit;
        set => SetProperty(ref _includeInProfit, value);
    }

    private FinanceTransactionListItem? _selectedTransaction;
    public FinanceTransactionListItem? SelectedTransaction
    {
        get => _selectedTransaction;
        set
        {
            if (SetProperty(ref _selectedTransaction, value))
            {
                OnPropertyChanged(nameof(HasSelection));
            }
        }
    }

    public bool HasSelection => SelectedTransaction != null;
    public bool HasTransactions => Transactions.Count > 0;
    public bool IsEditing => _editingId.HasValue;

    public string FormTitle => IsEditing ? "Kaydı Düzenle" : "Yeni Gelir / Gider";
    public string SaveButtonText => IsEditing ? "Güncelle" : "Kaydet";
    public string DateRangeText =>
        !StartDate.HasValue && !EndDate.HasValue ? "Tüm zamanlar" :
        $"{StartDate?.ToString("dd.MM.yyyy") ?? "Başlangıç"} - {EndDate?.ToString("dd.MM.yyyy") ?? "Son kayıt"}";

    public decimal CashBalance => _summary.CashBalance;
    public decimal BankBalance => _summary.BankBalance;
    public decimal PeriodNetSales => _summary.PeriodNetSales;
    public decimal PeriodSalesTax => _summary.PeriodSalesTax;
    public decimal PeriodCostOfGoods => _summary.PeriodCostOfGoods;
    public decimal PeriodOtherIncome => _summary.PeriodOtherIncome;
    public decimal PeriodExpenses => _summary.PeriodExpenses;
    public decimal PeriodNetProfit => _summary.PeriodNetProfit;
    public bool IsLoss => PeriodNetProfit < 0;
    public decimal PeriodGrossProfit => _summary.PeriodGrossProfit;
    public int PeriodSalesCount => _summary.PeriodSalesCount;
    public int PeriodTransactionCount => _summary.PeriodTransactionCount;

    public string PeriodSummaryText =>
        $"{_summary.PeriodSalesCount} satış / {_summary.PeriodRefundCount} iade-iptal • Net satış {PeriodNetSales:N2} ₺ • SMM {PeriodCostOfGoods:N2} ₺ • " +
        $"Diğer gelir {PeriodOtherIncome:N2} ₺ • Gider {PeriodExpenses:N2} ₺";

    public string TransactionCountText => $"{Transactions.Count} kayıt";

    private async Task LoadAsync()
    {
        var version = ++_loadVersion;
        var start = StartDate;
        var end = EndDate;
        try
        {
            var (transactions, summary) = await ServiceLocator.RunAsync(async uow =>
            {
                var service = ServiceLocator.CreateFinanceService(uow);
                var transactionList = (await service.GetTransactionsAsync(start, end)).ToList();
                var summaryResult = await service.GetSummaryAsync(start, end);
                return (transactionList, summaryResult);
            });

            if (version != _loadVersion) return;
            Transactions.Clear();
            foreach (var transaction in transactions)
            {
                Transactions.Add(FinanceTransactionListItem.FromEntity(transaction));
            }

            _summary = summary;
            SelectedTransaction = null;
            NotifySummaryChanged();
            OnPropertyChanged(nameof(HasTransactions));
            OnPropertyChanged(nameof(TransactionCountText));
        }
        catch (Exception ex)
        {
            if (version != _loadVersion) return;
            NotificationService.Show($"Muhasebe verileri yüklenemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task SaveAsync()
    {
        if (!TransactionDate.HasValue)
        {
            NotificationService.Show("İşlem tarihi seçilmelidir.", "Eksik Bilgi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var amount = InputParser.ParseDecimal(AmountText);
        if (amount <= 0)
        {
            NotificationService.Show("Tutar sıfırdan büyük olmalıdır.", "Eksik Bilgi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(CategoryText))
        {
            NotificationService.Show("Kategori boş olamaz. Örn. Kira, Elektrik, Personel.",
                "Eksik Bilgi", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var transaction = new FinanceTransaction
        {
            Id = _editingId ?? 0,
            Type = SelectedType,
            AccountType = SelectedAccount,
            Category = CategoryText,
            Amount = amount,
            TransactionDate = TransactionDate.Value,
            Description = DescriptionText,
            DocumentNumber = DocumentNumberText,
            IncludeInProfit = IncludeInProfit,
            UserId = AppSession.CurrentUser?.Id
        };

        try
        {
            await ServiceLocator.RunAsync(async uow =>
            {
                var service = ServiceLocator.CreateFinanceService(uow);
                if (IsEditing)
                {
                    await service.UpdateTransactionAsync(transaction);
                }
                else
                {
                    await service.AddTransactionAsync(transaction);
                }
            });

            var successMessage = IsEditing ? "Muhasebe kaydı güncellendi." : "Muhasebe kaydı eklendi.";
            NotificationService.Show(successMessage, "İşlem Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);

            var wasEditing = IsEditing;
            ClearForm();
            if (wasEditing)
            {
                _editingId = null;
                OnPropertyChanged(nameof(IsEditing));
                OnPropertyChanged(nameof(FormTitle));
                OnPropertyChanged(nameof(SaveButtonText));
            }

            await LoadAsync();
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Muhasebe kaydı kaydedilemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task DeleteAsync()
    {
        if (SelectedTransaction == null)
        {
            NotificationService.Show("Silmek için listeden bir kayıt seçin.", "Kayıt Seçilmedi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!NotificationService.Confirm(
                "Kaydı Sil",
                $"{SelectedTransaction.DateText} tarihli '{SelectedTransaction.Category}' kaydı silinsin mi?",
                "Kaydı Sil",
                "Vazgeç",
                ConfirmTone.Danger))
        {
            return;
        }

        try
        {
            await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateFinanceService(uow).DeleteTransactionAsync(SelectedTransaction.Id));

            NotificationService.Show("Muhasebe kaydı silindi.", "İşlem Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Muhasebe kaydı silinemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BeginEdit()
    {
        if (SelectedTransaction == null)
        {
            NotificationService.Show("Düzenlemek için listeden bir kayıt seçin.", "Kayıt Seçilmedi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _editingId = SelectedTransaction.Id;
        SelectedType = SelectedTransaction.Type;
        SelectedAccount = SelectedTransaction.AccountType;
        TransactionDate = SelectedTransaction.TransactionDate;
        CategoryText = SelectedTransaction.Category;
        AmountText = SelectedTransaction.Amount.ToString("N2");
        DescriptionText = SelectedTransaction.Description ?? string.Empty;
        DocumentNumberText = SelectedTransaction.DocumentNumber ?? string.Empty;
        IncludeInProfit = SelectedTransaction.IncludeInProfit;

        OnPropertyChanged(nameof(IsEditing));
        OnPropertyChanged(nameof(FormTitle));
        OnPropertyChanged(nameof(SaveButtonText));
    }

    private void ClearForm()
    {
        _editingId = null;
        SelectedType = FinanceTransactionType.Gider;
        SelectedAccount = FinanceAccountType.Kasa;
        TransactionDate = DateTime.Today;
        CategoryText = string.Empty;
        AmountText = string.Empty;
        DescriptionText = string.Empty;
        DocumentNumberText = string.Empty;
        IncludeInProfit = true;
        OnPropertyChanged(nameof(IsEditing));
        OnPropertyChanged(nameof(FormTitle));
        OnPropertyChanged(nameof(SaveButtonText));
    }

    private void NotifySummaryChanged()
    {
        OnPropertyChanged(nameof(CashBalance));
        OnPropertyChanged(nameof(BankBalance));
        OnPropertyChanged(nameof(PeriodNetSales));
        OnPropertyChanged(nameof(PeriodSalesTax));
        OnPropertyChanged(nameof(PeriodCostOfGoods));
        OnPropertyChanged(nameof(PeriodOtherIncome));
        OnPropertyChanged(nameof(PeriodExpenses));
        OnPropertyChanged(nameof(PeriodNetProfit));
        OnPropertyChanged(nameof(IsLoss));
        OnPropertyChanged(nameof(PeriodGrossProfit));
        OnPropertyChanged(nameof(PeriodSalesCount));
        OnPropertyChanged(nameof(PeriodTransactionCount));
        OnPropertyChanged(nameof(PeriodSummaryText));
        OnPropertyChanged(nameof(HistoryWarning));
        OnPropertyChanged(nameof(HasHistoryWarning));
        OnPropertyChanged(nameof(DateRangeText));
    }
}

public class FinanceTransactionListItem
{
    public int Id { get; init; }
    public DateTime TransactionDate { get; init; }
    public FinanceTransactionType Type { get; init; }
    public FinanceAccountType AccountType { get; init; }
    public string Category { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public string? Description { get; init; }
    public string? DocumentNumber { get; init; }
    public bool IncludeInProfit { get; init; }

    public string DateText => TransactionDate.ToString("dd.MM.yyyy");
    public string TypeText => Type == FinanceTransactionType.Gelir ? "Gelir" : "Gider";
    public string AccountText => AccountType == FinanceAccountType.Kasa ? "Kasa" : "Banka";
    public string AmountText => $"{(Type == FinanceTransactionType.Gelir ? "+" : "-")}{Amount:N2} ₺";
    public string DescriptionText => string.IsNullOrWhiteSpace(Description) ? "-" : Description;
    public string DocumentText => string.IsNullOrWhiteSpace(DocumentNumber) ? "-" : DocumentNumber;
    public string ProfitText => IncludeInProfit ? "Dahil" : "Hariç";
    public bool IsIncome => Type == FinanceTransactionType.Gelir;

    public static FinanceTransactionListItem FromEntity(FinanceTransaction transaction) => new()
    {
        Id = transaction.Id,
        TransactionDate = transaction.TransactionDate,
        Type = transaction.Type,
        AccountType = transaction.AccountType,
        Category = transaction.Category,
        Amount = transaction.Amount,
        Description = transaction.Description,
        DocumentNumber = transaction.DocumentNumber,
        IncludeInProfit = transaction.IncludeInProfit
    };
}
