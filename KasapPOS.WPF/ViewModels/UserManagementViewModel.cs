using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using KasapPOS.Core;
using KasapPOS.WPF.Views;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.ViewModels;

public class UserManagementViewModel : ViewModelBase
{
    public UserManagementViewModel()
    {
        AddCommand = new RelayCommand(async _ => await AddUserAsync());
        EditCommand = new RelayCommand(async parameter => await EditUserAsync(parameter));
        ToggleActiveCommand = new RelayCommand(async parameter => await ToggleActiveAsync(parameter));
        DeleteCommand = new RelayCommand(async parameter => await DeleteUserAsync(parameter));
        RefreshCommand = new RelayCommand(async _ => await LoadUsersAsync());

        _ = LoadUsersAsync();
    }

    public ObservableCollection<UserRow> Users { get; } = new();

    private UserRow? _selectedUser;
    public UserRow? SelectedUser
    {
        get => _selectedUser;
        set => SetProperty(ref _selectedUser, value);
    }

    public bool HasUsers => Users.Count > 0;

    public ICommand AddCommand { get; }
    public ICommand EditCommand { get; }
    public ICommand ToggleActiveCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand RefreshCommand { get; }

    private async Task LoadUsersAsync()
    {
        var users = await ServiceLocator.RunAsync(async uow =>
            (await ServiceLocator.CreateUserService(uow).GetAllUsersAsync()).ToList());

        var selectedId = SelectedUser?.Id;
        Users.Clear();
        foreach (var user in users)
        {
            Users.Add(new UserRow
            {
                Id = user.Id,
                Username = user.Username,
                FullName = user.FullName,
                Role = user.Role,
                RoleText = user.Role == UserRole.Admin ? "Yönetici" : "Kasiyer",
                IsActive = user.IsActive,
                LastLoginAt = user.LastLoginAt,
                LastLoginText = user.LastLoginAt.HasValue
                    ? user.LastLoginAt.Value.ToString("dd.MM.yyyy HH:mm")
                    : "Hiç giriş yapmadı",
                IsCurrentUser = AppSession.CurrentUser?.Id == user.Id
            });
        }

        SelectedUser = Users.FirstOrDefault(u => u.Id == selectedId) ?? Users.FirstOrDefault();
        OnPropertyChanged(nameof(HasUsers));
    }

    private async Task AddUserAsync()
    {
        var dialog = new UserEditWindow
        {
            Owner = Application.Current.MainWindow
        };

        if (dialog.ShowDialog() != true || dialog.Result == null)
        {
            return;
        }

        try
        {
            await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateUserService(uow)
                    .CreateUserAsync(dialog.Result, dialog.NewPassword ?? string.Empty));

            NotificationService.Show("Kullanıcı eklendi.", "İşlem Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);
            await LoadUsersAsync();
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Kullanıcı eklenemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task EditUserAsync(object? parameter)
    {
        var row = parameter as UserRow ?? SelectedUser;
        if (row == null)
        {
            NotificationService.Show("Düzenlemek için bir kullanıcı seçin.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var user = await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateUserService(uow).GetUserByIdAsync(row.Id));

            if (user == null)
            {
                NotificationService.Show("Kullanıcı bulunamadı.", "Hata",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var dialog = new UserEditWindow(user)
            {
                Owner = Application.Current.MainWindow
            };

            if (dialog.ShowDialog() != true || dialog.Result == null)
            {
                return;
            }

            await ServiceLocator.RunAsync(async uow =>
            {
                await ServiceLocator.CreateUserService(uow).UpdateUserAsync(dialog.Result);
                if (!string.IsNullOrWhiteSpace(dialog.NewPassword))
                {
                    await ServiceLocator.CreateAuthService(uow)
                        .ResetPasswordAsync(dialog.Result.Id, dialog.NewPassword);
                }
            });

            NotificationService.Show("Kullanıcı güncellendi.", "İşlem Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);

            if (row.IsCurrentUser && dialog.Result.Id == AppSession.CurrentUser?.Id)
            {
                NotificationService.Show(
                    "Kendi kullanıcı bilgilerinizi güncellediniz. Değişikliklerin tamamı bir sonraki girişte geçerli olacaktır.",
                    "Bilgi",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            await LoadUsersAsync();
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Kullanıcı güncellenemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task ToggleActiveAsync(object? parameter)
    {
        var row = parameter as UserRow ?? SelectedUser;
        if (row == null)
        {
            return;
        }

        if (row.IsCurrentUser && row.IsActive)
        {
            NotificationService.Show("Kendi hesabınızı pasife alamazsınız.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var newState = !row.IsActive;
            await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateUserService(uow).SetActiveAsync(row.Id, newState));

            NotificationService.Show(newState ? "Kullanıcı aktifleştirildi." : "Kullanıcı pasife alındı.",
                "İşlem Başarılı", MessageBoxButton.OK, MessageBoxImage.Information);
            await LoadUsersAsync();
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Kullanıcı durumu değiştirilemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task DeleteUserAsync(object? parameter)
    {
        var row = parameter as UserRow ?? SelectedUser;
        if (row == null)
        {
            return;
        }

        if (row.IsCurrentUser)
        {
            NotificationService.Show("Kendi hesabınızı silemezsiniz.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!NotificationService.Confirm(
                "Kullanıcıyı Sil",
                $"'{row.FullName}' kullanıcısını silmek istediğinize emin misiniz?",
                "Kullanıcıyı Sil",
                "Vazgeç",
                ConfirmTone.Danger))
        {
            return;
        }

        try
        {
            await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateUserService(uow).DeleteUserAsync(row.Id));

            NotificationService.Show("Kullanıcı silindi.", "İşlem Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);
            await LoadUsersAsync();
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Kullanıcı silinemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}

public class UserRow
{
    public int Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public UserRole Role { get; set; }
    public string RoleText { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public string LastLoginText { get; set; } = string.Empty;
    public bool IsCurrentUser { get; set; }
    public string StatusText => IsActive ? "Aktif" : "Pasif";
    public string ToggleText => IsActive ? "Pasife Al" : "Aktifleştir";
}
