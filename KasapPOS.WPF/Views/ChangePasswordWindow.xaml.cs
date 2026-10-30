using System.Windows;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.Views;

public partial class ChangePasswordWindow : Window
{
    private bool _isBusy;

    public ChangePasswordWindow()
    {
        InitializeComponent();

        var user = AppSession.CurrentUser;
        UserText.Text = user == null
            ? "Oturum bilgisi bulunamadı."
            : $"{user.FullName} ({user.Username}) hesabının parolasını değiştiriyorsunuz.";

        Loaded += (_, _) => TxtCurrent.Focus();
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        var user = AppSession.CurrentUser;
        if (user == null)
        {
            ShowError("Oturum bilgisi bulunamadı. Lütfen yeniden giriş yapın.");
            return;
        }

        var current = TxtCurrent.Password;
        var newPassword = TxtNew.Password;
        var confirm = TxtConfirm.Password;

        if (string.IsNullOrEmpty(current))
        {
            ShowError("Mevcut parola girilmelidir.");
            TxtCurrent.Focus();
            return;
        }

        if (string.IsNullOrEmpty(newPassword) || newPassword.Length < 6)
        {
            ShowError("Yeni parola en az 6 karakter olmalıdır.");
            TxtNew.Focus();
            return;
        }

        if (newPassword != confirm)
        {
            ShowError("Yeni parola ve tekrarı aynı değil.");
            TxtConfirm.Focus();
            return;
        }

        if (newPassword == current)
        {
            ShowError("Yeni parola mevcut paroladan farklı olmalıdır.");
            TxtNew.Focus();
            return;
        }

        _isBusy = true;
        BtnSave.IsEnabled = false;
        BtnSave.Content = "Kaydediliyor...";
        TxtError.Visibility = Visibility.Collapsed;

        try
        {
            await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateAuthService(uow)
                    .ChangePasswordAsync(user.Id, current, newPassword));

            NotificationService.Show(
                "Parolanız değiştirildi. Bir sonraki girişte yeni parolanızı kullanın.",
                "İşlem Başarılı",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            await Task.Delay(TimeSpan.FromSeconds(1.4));
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ShowError($"Parola değiştirilemedi: {ex.Message}");
        }
        finally
        {
            _isBusy = false;
            BtnSave.IsEnabled = true;
            BtnSave.Content = "Parolayı Değiştir";
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void ShowError(string message)
    {
        TxtError.Text = message;
        TxtError.Visibility = Visibility.Visible;
    }
}
