using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using KasapPOS.Core;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.ViewModels;

public class AuditLogViewModel : ViewModelBase
{
    private DateTime? _startDate;
    private DateTime? _endDate;
    private string _searchText = string.Empty;
    private string _summaryText = "İşlem kaydı bulunmuyor.";

    public AuditLogViewModel()
    {
        var today = DateTime.Today;
        _startDate = today.AddDays(-30);
        _endDate = today;

        RefreshCommand = new RelayCommand(async _ => await LoadAsync());
        ApplyFilterCommand = new RelayCommand(async _ => await LoadAsync());
        TodayCommand = new RelayCommand(async _ =>
        {
            StartDate = DateTime.Today;
            EndDate = DateTime.Today;
            await LoadAsync();
        });

        _ = LoadAsync();
    }

    public ObservableCollection<AuditLogRow> Logs { get; } = new();

    public DateTime? StartDate
    {
        get => _startDate;
        set => SetProperty(ref _startDate, value);
    }

    public DateTime? EndDate
    {
        get => _endDate;
        set => SetProperty(ref _endDate, value);
    }

    public string SearchText
    {
        get => _searchText;
        set => SetProperty(ref _searchText, value);
    }

    public string SummaryText
    {
        get => _summaryText;
        private set => SetProperty(ref _summaryText, value);
    }

    public bool HasLogs => Logs.Count > 0;

    public bool IsAdmin => AppSession.IsAdmin;

    public ICommand RefreshCommand { get; }
    public ICommand ApplyFilterCommand { get; }
    public ICommand TodayCommand { get; }

    private async Task LoadAsync()
    {
        try
        {
            var logs = await ServiceLocator.RunAsync(async uow =>
                (await ServiceLocator.CreateAuditService(uow)
                    .GetLogsAsync(StartDate, EndDate, SearchText)).ToList());

            Logs.Clear();
            foreach (var log in logs)
            {
                Logs.Add(new AuditLogRow
                {
                    Id = log.Id,
                    Date = log.CreatedAt,
                    Username = log.Username,
                    UserRole = log.UserRole,
                    ActionName = log.ActionName,
                    EntityType = log.EntityType,
                    Description = log.Description,
                    AmountText = log.Amount.HasValue ? $"{log.Amount.Value:N2} ₺" : string.Empty,
                    MachineName = log.MachineName ?? string.Empty
                });
            }

            OnPropertyChanged(nameof(HasLogs));
            SummaryText = logs.Count == 0
                ? "Seçili filtrelerde işlem kaydı bulunmuyor."
                : $"{logs.Count} işlem kaydı listeleniyor. En yeni kayıt üsttedir.";
        }
        catch (Exception ex)
        {
            Logs.Clear();
            OnPropertyChanged(nameof(HasLogs));
            SummaryText = "İşlem geçmişi yüklenemedi.";
            NotificationService.Show($"İşlem geçmişi yüklenemedi:\n{ex.Message}", "İşlem Geçmişi",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}

public class AuditLogRow
{
    public int Id { get; set; }
    public DateTime Date { get; set; }
    public string Username { get; set; } = string.Empty;
    public string UserRole { get; set; } = string.Empty;
    public string ActionName { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string AmountText { get; set; } = string.Empty;
    public string MachineName { get; set; } = string.Empty;
}
