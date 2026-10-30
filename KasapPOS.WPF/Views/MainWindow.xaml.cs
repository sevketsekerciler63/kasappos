using System.Globalization;
using System.Windows;
using KasapPOS.WPF.ViewModels;

namespace KasapPOS.WPF.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        ApplySizeOverride();

        _viewModel = new MainViewModel(AppSession.CurrentUser
            ?? throw new InvalidOperationException("Oturum açmış kullanıcı bulunamadı."));
        _viewModel.LogoutRequested += (_, _) => ((App)Application.Current).Logout();
        _viewModel.ChangePasswordRequested += (_, _) => ShowChangePassword();
        DataContext = _viewModel;

        Closed += (_, _) => ((App)Application.Current).RequestShutdown();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // 1366x768 gibi küçük ekranlarda (özellikle %125 ölçekte) pencere
        // çalışma alanından büyük açılmasın; alt aksiyonlar ekran dışında kalmasın.
        var workArea = SystemParameters.WorkArea;
        const double margin = 16;

        var width = Math.Min(Width, workArea.Width - margin);
        var height = Math.Min(Height, workArea.Height - margin);
        width = Math.Max(width, MinWidth);
        height = Math.Max(height, MinHeight);

        if (width < Width || height < Height)
        {
            Width = width;
            Height = height;
            Left = workArea.Left + (workArea.Width - width) / 2;
            Top = workArea.Top + (workArea.Height - height) / 2;
        }
    }

    /// <summary>
    /// Yerleşim testlerinde pencereyi belirli bir DIP boyutuna sabitlemek için
    /// KASAPPOS_WINDOW_SIZE=1093x614 biçiminde geçici boyut geçilebilir.
    /// </summary>
    private void ApplySizeOverride()
    {
        var raw = Environment.GetEnvironmentVariable("KASAPPOS_WINDOW_SIZE");
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        var parts = raw.Split('x', 'X');
        if (parts.Length != 2 ||
            !double.TryParse(parts[0], NumberStyles.Number, CultureInfo.InvariantCulture, out var width) ||
            !double.TryParse(parts[1], NumberStyles.Number, CultureInfo.InvariantCulture, out var height) ||
            width <= 0 || height <= 0)
        {
            return;
        }

        Width = Math.Max(MinWidth, width);
        Height = Math.Max(MinHeight, height);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = 0;
        Top = 0;
    }

    private void ShowChangePassword()
    {
        var window = new ChangePasswordWindow { Owner = this };
        window.ShowDialog();
    }
}
