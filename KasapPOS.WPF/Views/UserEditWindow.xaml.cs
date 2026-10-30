using System.Collections.ObjectModel;
using System.Windows;
using KasapPOS.Core;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.Views;

public partial class UserEditWindow : Window
{
    private readonly User? _existing;

    public UserEditWindow(User? user = null)
    {
        InitializeComponent();
        _existing = user;

        Roles = new ObservableCollection<RoleOption>
        {
            new() { Value = UserRole.Admin, Name = "Yönetici" },
            new() { Value = UserRole.Kasiyer, Name = "Kasiyer" }
        };

        if (user == null)
        {
            Username = string.Empty;
            FullName = string.Empty;
            SelectedRole = UserRole.Kasiyer;
            IsActiveUser = true;
        }
        else
        {
            Username = user.Username;
            FullName = user.FullName;
            SelectedRole = user.Role;
            IsActiveUser = user.IsActive;
            TitleText.Text = "Kullanıcıyı Düzenle";
            Title = $"Kullanıcıyı Düzenle - {user.FullName}";
            PasswordHint.Text = "Yeni Parola (isteğe bağlı)";
        }

        DataContext = this;
    }

    public string Username { get; set; }
    public string FullName { get; set; }
    public UserRole SelectedRole { get; set; }
    public bool IsActiveUser { get; set; }
    public ObservableCollection<RoleOption> Roles { get; }
    public User? Result { get; private set; }
    public string? NewPassword { get; private set; }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        SaveButton.Focus();

        if (string.IsNullOrWhiteSpace(Username))
        {
            NotificationService.Show("Kullanıcı adı zorunludur.", "Eksik Bilgi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtUsername.Focus();
            return;
        }

        if (string.IsNullOrWhiteSpace(FullName))
        {
            NotificationService.Show("Ad soyad zorunludur.", "Eksik Bilgi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtFullName.Focus();
            return;
        }

        var password = TxtPassword.Password;
        var confirm = TxtPasswordConfirm.Password;

        if (_existing == null)
        {
            if (string.IsNullOrEmpty(password) || password.Length < 6)
            {
                NotificationService.Show("Parola en az 6 karakter olmalıdır.", "Eksik Bilgi",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                TxtPassword.Focus();
                return;
            }
        }
        else if (!string.IsNullOrEmpty(password) && password.Length < 6)
        {
            NotificationService.Show("Yeni parola en az 6 karakter olmalıdır.", "Eksik Bilgi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtPassword.Focus();
            return;
        }

        if (!string.IsNullOrEmpty(password) && password != confirm)
        {
            NotificationService.Show("Parola ve parola tekrarı aynı değil.", "Eksik Bilgi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtPasswordConfirm.Focus();
            return;
        }

        Result = new User
        {
            Id = _existing?.Id ?? 0,
            Username = Username.Trim(),
            FullName = FullName.Trim(),
            Role = SelectedRole,
            IsActive = IsActiveUser,
            PasswordHash = _existing?.PasswordHash ?? string.Empty,
            LastLoginAt = _existing?.LastLoginAt
        };
        NewPassword = string.IsNullOrEmpty(password) ? null : password;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}

public class RoleOption
{
    public UserRole Value { get; set; }
    public string Name { get; set; } = string.Empty;
}
