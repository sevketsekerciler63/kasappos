using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using KasapPOS.Data;
using KasapPOS.Services;
using KasapPOS.WPF.Services;
using KasapPOS.WPF.Views;

namespace KasapPOS.WPF;

public partial class App : Application
{
    private bool _isLoggingOut;
    private Mutex? _singleInstanceMutex;

    static App()
    {
        // WPF bağlamaları varsayılan olarak en-US biçimlendirir; arayüzde Türkçe
        // ondalık/binlik ayırıcı ve tarih biçimi kullanılması için tr-TR zorlanır.
        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement),
            new FrameworkPropertyMetadata(
                XmlLanguage.GetLanguage(CultureInfo.GetCultureInfo("tr-TR").IetfLanguageTag)));
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (!TryAcquireSingleInstance(e.Args))
        {
            MessageBox.Show(
                "KasapPOS bu veritabanı için zaten açık.\n\n" +
                "Aynı anda iki kasa penceresi açmak veri çakışmasına yol açabilir. " +
                "Lütfen açık olan KasapPOS penceresini kullanın.",
                "KasapPOS Zaten Açık",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        if (!TryInitializeDatabase())
        {
            Shutdown(-1);
            return;
        }

        if (!EnsureInitialAdmin())
        {
            Shutdown();
            return;
        }

        try
        {
            // Yedek dosya işlemleri UI iş parçacığını meşgul etmesin ve açılışta
            // kilitlenme oluşmasın diye arka planda çalıştırılır.
            Task.Run(BackupStartup.RunIfDueAsync).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            LogError(ex);
        }

        if (!ShowLogin())
        {
            Shutdown();
            return;
        }

        ShowMainWindow();
    }

    public bool ShowLogin()
    {
        var login = new LoginWindow
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };

        var result = login.ShowDialog();
        return result == true && AppSession.IsAuthenticated;
    }

    public void ShowMainWindow()
    {
        var main = new MainWindow();
        MainWindow = main;
        main.Show();
    }

    public void Logout()
    {
        _isLoggingOut = true;
        try
        {
            var main = MainWindow;
            MainWindow = null;
            main?.Close();
            AppSession.SignOut();

            if (ShowLogin())
            {
                ShowMainWindow();
            }
            else
            {
                Shutdown();
            }
        }
        finally
        {
            _isLoggingOut = false;
        }
    }

    public void RequestShutdown()
    {
        if (!_isLoggingOut)
        {
            Shutdown();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_singleInstanceMutex != null)
        {
            try
            {
                _singleInstanceMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Mutex zaten bırakılmış olabilir; kapanışı engelleme.
            }

            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }

        base.OnExit(e);
    }

    /// <summary>
    /// Aynı veritabanına iki uygulama penceresinin aynı anda yazmasını engeller.
    /// Geri yükleme sonrası yeniden başlatmada yeni süreç, eski sürecin
    /// kapanmasını kısa süre bekler.
    /// </summary>
    private bool TryAcquireSingleInstance(string[] args)
    {
        var mutex = new Mutex(false, GetInstanceMutexName());
        var isRestart = args.Any(argument =>
            string.Equals(argument, "--restart", StringComparison.OrdinalIgnoreCase));

        try
        {
            if (!mutex.WaitOne(isRestart ? TimeSpan.FromSeconds(30) : TimeSpan.Zero))
            {
                mutex.Dispose();
                return false;
            }
        }
        catch (AbandonedMutexException)
        {
            // Önceki süreç beklenmedik şekilde kapanmış; mutex artık bize ait.
        }

        _singleInstanceMutex = mutex;
        return true;
    }

    private static string GetInstanceMutexName()
    {
        var databasePath = BackupService.ResolveDatabasePath().ToUpperInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(databasePath)));
        return $@"Local\KasapPOS-{hash[..16]}";
    }

    private bool TryInitializeDatabase()
    {
        try
        {
            using var context = new AppDbContext();
            DatabaseInitializer.InitializeAsync(context).GetAwaiter().GetResult();
            return true;
        }
        catch (Exception ex)
        {
            LogError(ex);
            MessageBox.Show(
                $"Veritabanı başlatılamadı:\n{ex.Message}\n\nHata kaydı: {GetLogPath()}",
                "Başlatma Hatası",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return false;
        }
    }

    private bool EnsureInitialAdmin()
    {
        try
        {
            var hasAdmin = ServiceLocator
                .RunAsync(async uow => await new UserService(uow).HasActiveAdminAsync())
                .GetAwaiter()
                .GetResult();

            if (hasAdmin)
            {
                return true;
            }

            var setup = new FirstRunSetupWindow
            {
                WindowStartupLocation = WindowStartupLocation.CenterScreen
            };

            var result = setup.ShowDialog();
            return result == true;
        }
        catch (Exception ex)
        {
            LogError(ex);
            MessageBox.Show(
                $"İlk yönetici hesabı hazırlanamadı:\n{ex.Message}\n\nHata kaydı: {GetLogPath()}",
                "İlk Kurulum Hatası",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return false;
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogError(e.Exception);
        MessageBox.Show(
            $"Beklenmeyen bir hata oluştu:\n{e.Exception.Message}\n\nİşlem tamamlanmadı. " +
            $"Ayrıntılar hata kaydına yazıldı:\n{GetLogPath()}",
            "Beklenmeyen Hata",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    private static void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
        {
            LogError(exception);
        }
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LogError(e.Exception);
        e.SetObserved();
    }

    private static void LogError(Exception exception)
    {
        try
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "KasapPOS");
            Directory.CreateDirectory(directory);
            File.AppendAllText(
                GetLogPath(),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // Hata kaydı yazılamazsa uygulamayı engelleme.
        }
    }

    private static string GetLogPath()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KasapPOS",
            "error.log");
    }
}
