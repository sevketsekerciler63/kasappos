using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using KasapPOS.Core;
using KasapPOS.WPF.Helpers;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.ViewModels;

public class CashRegisterViewModel : ViewModelBase
{
    private CashRegisterSummary _summary = new();
    private string _openingBalanceText = string.Empty;
    private string _openingNotesText = string.Empty;
    private string _countedCashText = string.Empty;
    private string _closingNotesText = string.Empty;
    private bool _isBusy;

    public CashRegisterViewModel()
    {
        OpenCommand = new RelayCommand(async _ => await OpenAsync());
        CloseCommand = new RelayCommand(async _ => await CloseAsync());
        RefreshCommand = new RelayCommand(async _ => await LoadAsync());
        UseExpectedCommand = new RelayCommand(_ => CountedCashText = InputParser.ToInputText(ExpectedCash, "0.00"));
        _ = LoadAsync();
    }

    public ObservableCollection<CashRegisterSessionRow> Sessions { get; } = new();

    public bool IsOpen => _summary.IsOpen;
    public bool IsClosed => !IsOpen;
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsNotBusy));
            }
        }
    }

    public bool IsNotBusy => !IsBusy;

    public string StatusText => IsOpen ? "KASA AÇIK" : "KASA KAPALI";
    public string StatusDetailText => IsOpen
        ? $"{_summary.OpenedAt:dd.MM.yyyy HH:mm} tarihinde {_summary.OpenedBy} tarafından açıldı."
        : "Satışa başlamadan önce kasadaki mevcut nakdi sayıp açılış yapın.";

    public decimal OpeningBalance => _summary.OpeningBalance;
    public decimal CashSales => _summary.CashSales;
    public decimal SaleRefunds => _summary.SaleRefunds;
    public decimal CustomerCollections => _summary.CustomerCollections;
    public decimal CustomerRefunds => _summary.CustomerRefunds;
    public decimal SupplierCash => _summary.SupplierCash;
    public decimal ManualCash => _summary.ManualCash;
    public decimal ExpectedCash => _summary.ExpectedCash;
    public DateTime CalculatedAt => _summary.CalculatedAt;

    public string OpeningBalanceText
    {
        get => _openingBalanceText;
        set
        {
            var filtered = InputParser.KeepNumeric(value);
            if (!SetProperty(ref _openingBalanceText, filtered) &&
                !string.Equals(value, filtered, StringComparison.Ordinal))
            {
                OnPropertyChanged(nameof(OpeningBalanceText));
            }
        }
    }

    public string OpeningNotesText
    {
        get => _openingNotesText;
        set => SetProperty(ref _openingNotesText, value);
    }

    public string CountedCashText
    {
        get => _countedCashText;
        set
        {
            var filtered = InputParser.KeepNumeric(value);
            if (SetProperty(ref _countedCashText, filtered))
            {
                RaiseCounted();
            }
            else if (!string.Equals(value, filtered, StringComparison.Ordinal))
            {
                OnPropertyChanged(nameof(CountedCashText));
            }
        }
    }

    public string ClosingNotesText
    {
        get => _closingNotesText;
        set => SetProperty(ref _closingNotesText, value);
    }

    public decimal CountedCash => InputParser.ParseDecimal(CountedCashText);
    public bool HasCountedCash => !string.IsNullOrWhiteSpace(CountedCashText);
    public decimal Difference => HasCountedCash ? Math.Round(CountedCash - ExpectedCash, 2) : 0m;
    public bool HasDifference => HasCountedCash && Math.Abs(Difference) > 0.005m;
    public string DifferenceText => HasCountedCash ? $"{Difference:N2} ₺" : "—";
    public string DifferenceCaption => !HasCountedCash
        ? "Sayım Bekliyor"
        : Difference switch
        {
            > 0.005m => "Fazla",
            < -0.005m => "Eksik",
            _ => "Fark Yok"
        };

    public ICommand OpenCommand { get; }
    public ICommand CloseCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand UseExpectedCommand { get; }

    public void Refresh()
    {
        _ = LoadAsync();
    }

    private async Task LoadAsync(bool force = false)
    {
        if (IsBusy && !force)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var (summary, sessions) = await ServiceLocator.RunAsync(async uow =>
            {
                var service = ServiceLocator.CreateCashRegisterService(uow);
                var summaryTask = service.GetSummaryAsync();
                var sessionsTask = service.GetSessionsAsync(40);
                await Task.WhenAll(summaryTask, sessionsTask);
                return ((await summaryTask), (await sessionsTask));
            });

            _summary = summary;

            Sessions.Clear();
            foreach (var session in sessions)
            {
                Sessions.Add(new CashRegisterSessionRow(session));
            }

            RaiseSummary();
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Kasa bilgileri yüklenemedi:\n{ex.Message}", "Kasa Hatası",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task OpenAsync()
    {
        var opening = InputParser.ParseDecimal(OpeningBalanceText);
        if (opening < 0)
        {
            NotificationService.Show("Açılış nakdi negatif olamaz.", "Geçersiz Tutar",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        IsBusy = true;
        try
        {
            var session = await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateCashRegisterService(uow)
                    .OpenAsync(opening, OpeningNotesText));

            NotificationService.Success(
                $"Kasa açıldı.\nAçılış nakdi: {session.OpeningBalance:N2} ₺\n" +
                $"Açılış: {session.OpenedAt:dd.MM.yyyy HH:mm}",
                "Kasa Açıldı");

            OpeningBalanceText = string.Empty;
            OpeningNotesText = string.Empty;
            CountedCashText = string.Empty;
            ClosingNotesText = string.Empty;
            await LoadAsync(true);
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Kasa açılamadı:\n{ex.Message}", "Kasa Hatası",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task CloseAsync()
    {
        if (!IsOpen)
        {
            NotificationService.Show("Kapatılacak açık kasa bulunmuyor.", "Kasa Kapalı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var counted = InputParser.ParseDecimal(CountedCashText);
        if (counted < 0)
        {
            NotificationService.Show("Sayılan nakit negatif olamaz.", "Geçersiz Tutar",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var difference = Math.Round(counted - ExpectedCash, 2);
        var warning = Math.Abs(difference) > 0.005m
            ? $"\n\nDİKKAT: Kasada {(difference > 0 ? "fazla" : "eksik")} {Math.Abs(difference):N2} ₺ var."
            : "\n\nKasa sayımı beklenen tutarla uyumlu.";

        var confirmed = NotificationService.Confirm(
            "Kasayı kapat",
            $"Kasa kapatılacak.\n\nBeklenen nakit: {ExpectedCash:N2} ₺\n" +
            $"Sayılan nakit: {counted:N2} ₺\nFark: {difference:N2} ₺{warning}\n\n" +
            "Kapanıştan sonra yeni satış için tekrar açılış yapılmalıdır. Devam edilsin mi?",
            "Kasayı Kapat",
            "Vazgeç",
            ConfirmTone.Dark);

        if (!confirmed)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var session = await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateCashRegisterService(uow)
                    .CloseAsync(counted, ClosingNotesText));

            NotificationService.Success(
                $"Kasa kapatıldı.\nBeklenen: {session.ExpectedCash:N2} ₺\n" +
                $"Sayılan: {session.CountedCash:N2} ₺\nFark: {session.Difference:N2} ₺",
                "Kasa Kapatıldı",
                7);

            CountedCashText = string.Empty;
            ClosingNotesText = string.Empty;
            await LoadAsync(true);
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Kasa kapatılamadı:\n{ex.Message}", "Kasa Hatası",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void RaiseSummary()
    {
        OnPropertyChanged(nameof(IsOpen));
        OnPropertyChanged(nameof(IsClosed));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusDetailText));
        OnPropertyChanged(nameof(OpeningBalance));
        OnPropertyChanged(nameof(CashSales));
        OnPropertyChanged(nameof(SaleRefunds));
        OnPropertyChanged(nameof(CustomerCollections));
        OnPropertyChanged(nameof(CustomerRefunds));
        OnPropertyChanged(nameof(SupplierCash));
        OnPropertyChanged(nameof(ManualCash));
        OnPropertyChanged(nameof(ExpectedCash));
        OnPropertyChanged(nameof(CalculatedAt));
        RaiseCounted();
    }

    private void RaiseCounted()
    {
        OnPropertyChanged(nameof(CountedCash));
        OnPropertyChanged(nameof(HasCountedCash));
        OnPropertyChanged(nameof(Difference));
        OnPropertyChanged(nameof(HasDifference));
        OnPropertyChanged(nameof(DifferenceText));
        OnPropertyChanged(nameof(DifferenceCaption));
    }
}

public class CashRegisterSessionRow
{
    public CashRegisterSessionRow(CashRegisterSession session)
    {
        Id = session.Id;
        OpenedAt = session.OpenedAt;
        OpenedBy = session.OpenedBy;
        OpeningBalance = session.OpeningBalance;
        ClosedAt = session.ClosedAt;
        ClosedBy = session.ClosedBy;
        ExpectedCash = session.ExpectedCash;
        CountedCash = session.CountedCash;
        Difference = session.Difference;
        Notes = session.Notes ?? string.Empty;
    }

    public int Id { get; }
    public DateTime OpenedAt { get; }
    public string OpenedBy { get; }
    public decimal OpeningBalance { get; }
    public DateTime? ClosedAt { get; }
    public string? ClosedBy { get; }
    public decimal? ExpectedCash { get; }
    public decimal? CountedCash { get; }
    public decimal? Difference { get; }
    public string Notes { get; }

    public string OpenedAtText => OpenedAt.ToString("dd.MM.yy HH:mm");
    public string OpenedByText => OpenedBy;
    public string ClosedAtText => ClosedAt?.ToString("dd.MM.yy HH:mm") ?? "Açık";
    public string StatusText => ClosedAt.HasValue ? "Kapalı" : "Açık";
    public string ExpectedCashText => ExpectedCash.HasValue ? $"{ExpectedCash.Value:N2} ₺" : "-";
    public string CountedCashText => CountedCash.HasValue ? $"{CountedCash.Value:N2} ₺" : "-";
    public string DifferenceText => Difference.HasValue ? $"{Difference.Value:N2} ₺" : "-";
}
