using System.Windows;
using System.Windows.Input;

namespace KasapPOS.WPF.Views;

public partial class LoginWindow : Window
{
    private bool _isBusy;

    public LoginWindow()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            TxtUsername.Focus();
        };
    }

    private async void Login_Click(object sender, RoutedEventArgs e)
    {
        await LoginAsync();
    }

    private async void Input_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await LoginAsync();
        }
    }

    private async Task LoginAsync()
    {
        if (_isBusy)
        {
            return;
        }

        var username = TxtUsername.Text.Trim();
        var password = TxtPassword.Password;
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
        {
            ShowError("Kullanıcı adı ve parola girilmelidir.");
            return;
        }

        _isBusy = true;
        BtnLogin.IsEnabled = false;
        BtnLogin.Content = "Giriş yapılıyor...";
        TxtError.Visibility = Visibility.Collapsed;

        try
        {
            var user = await ServiceLocator.RunAsync(async uow =>
            {
                var auth = ServiceLocator.CreateAuthService(uow);
                return await auth.AuthenticateAsync(username, password);
            });

            if (user == null)
            {
                ShowError("Kullanıcı adı veya parola hatalı. Hesabınız pasif olabilir.");
                TxtPassword.Clear();
                TxtPassword.Focus();
                return;
            }

            AppSession.SignIn(user);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ShowError($"Giriş yapılamadı: {ex.Message}");
        }
        finally
        {
            _isBusy = false;
            BtnLogin.IsEnabled = true;
            BtnLogin.Content = "Giriş Yap";
        }
    }

    private void ShowError(string message)
    {
        TxtError.Text = message;
        TxtError.Visibility = Visibility.Visible;
    }
}
