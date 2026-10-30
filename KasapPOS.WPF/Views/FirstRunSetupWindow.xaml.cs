using System.Windows;
using System.Windows.Input;
using KasapPOS.Core;
using KasapPOS.WPF.Services;
using KasapPOS.Services;

namespace KasapPOS.WPF.Views;

public partial class FirstRunSetupWindow : Window
{
    private bool _isBusy;

    public FirstRunSetupWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => TxtFullName.Focus();
    }

    private async void Create_Click(object sender, RoutedEventArgs e)
    {
        await CreateAdminAsync();
    }

    private async void Input_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await CreateAdminAsync();
        }
    }

    private async Task CreateAdminAsync()
    {
        if (_isBusy)
        {
            return;
        }

        var fullName = TxtFullName.Text.Trim();
        var username = TxtUsername.Text.Trim();
        var password = TxtPassword.Password;
        var confirm = TxtConfirm.Password;

        if (string.IsNullOrWhiteSpace(fullName))
        {
            ShowError("Ad soyad girilmelidir.");
            TxtFullName.Focus();
            return;
        }

        if (username.Length < 3 || username.Any(char.IsWhiteSpace))
        {
            ShowError("Kullanıcı adı en az 3 karakter olmalı ve boşluk içermemelidir.");
            TxtUsername.Focus();
            return;
        }

        if (password.Length < 8)
        {
            ShowError("Parola en az 8 karakter olmalıdır.");
            TxtPassword.Focus();
            return;
        }

        if (password != confirm)
        {
            ShowError("Parola ve parola tekrarı aynı değil.");
            TxtConfirm.Focus();
            return;
        }

        _isBusy = true;
        BtnCreateAdmin.IsEnabled = false;
        BtnCreateAdmin.Content = "Oluşturuluyor...";
        TxtError.Visibility = Visibility.Collapsed;

        try
        {
            var admin = await ServiceLocator.RunAsync(async uow =>
                await new UserService(uow).CreateInitialAdminAsync(new User
                {
                    Username = username,
                    FullName = fullName,
                    Role = UserRole.Admin,
                    IsActive = true
                }, password));

            NotificationService.Show(
                $"Yönetici hesabı oluşturuldu.\n\nKullanıcı adı: {admin.Username}\n\n" +
                "Şimdi bu bilgilerle giriş yapabilirsiniz.",
                "İlk Kurulum Tamamlandı",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            await Task.Delay(TimeSpan.FromSeconds(1.8));
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ShowError($"Yönetici hesabı oluşturulamadı: {ex.Message}");
        }
        finally
        {
            _isBusy = false;
            BtnCreateAdmin.IsEnabled = true;
            BtnCreateAdmin.Content = "Yönetici Hesabını Oluştur";
        }
    }

    private void ShowError(string message)
    {
        TxtError.Text = message;
        TxtError.Visibility = Visibility.Visible;
    }
}
