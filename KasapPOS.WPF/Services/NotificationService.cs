using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using KasapPOS.WPF.Views;

namespace KasapPOS.WPF.Services;

public enum NotificationKind
{
    Info,
    Success,
    Warning,
    Error
}

public enum ConfirmTone
{
    Brand,
    Dark,
    Danger
}

public sealed class NotificationMessage
{
    private static readonly BrushConverter BrushConverter = new();

    public NotificationMessage(NotificationKind kind, string title, string message, Window? ownerWindow = null)
    {
        Kind = kind;
        Title = title;
        Message = message;
        OwnerWindow = ownerWindow;

        (Glyph, var accent, var soft) = kind switch
        {
            NotificationKind.Success => ("\uE73E", "#2E6B4F", "#E5EFE7"),
            NotificationKind.Warning => ("\uE7BA", "#A4681D", "#FBF0DC"),
            NotificationKind.Error => ("\uEA39", "#A3312C", "#F8E4E1"),
            _ => ("\uE946", "#3A5A78", "#EEF1F4")
        };

        AccentBrush = CreateBrush(accent);
        SoftBrush = CreateBrush(soft);
    }

    public Guid Id { get; } = Guid.NewGuid();
    public NotificationKind Kind { get; }
    public string Title { get; }
    public string Message { get; }
    /// <summary>Bildirimin gösterildiği pencere. Toast yalnızca bu pencerede görünür.</summary>
    public Window? OwnerWindow { get; }
    public string Glyph { get; }
    public Brush AccentBrush { get; }
    public Brush SoftBrush { get; }
    internal DispatcherTimer? DismissTimer { get; set; }

    private static Brush CreateBrush(string hex)
    {
        var brush = (SolidColorBrush)BrushConverter.ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// Uygulama içi bildirimler. Windows MessageBox yerine sağ üstte kısa
/// süreli toast, yıkıcı işlemlerde ise uygulamanın kendi onay penceresi.
/// </summary>
public static class NotificationService
{
    private const int MaxVisible = 4;

    public static ObservableCollection<NotificationMessage> Items { get; } = new();

    public static void Info(string message, string title = "Bilgi", int seconds = 5) =>
        Show(NotificationKind.Info, title, message, seconds);

    public static void Success(string message, string title = "Tamamlandı", int seconds = 5) =>
        Show(NotificationKind.Success, title, message, seconds);

    public static void Warning(string message, string title = "Uyarı", int seconds = 6) =>
        Show(NotificationKind.Warning, title, message, seconds);

    public static void Error(string message, string title = "Hata", int seconds = 8) =>
        Show(NotificationKind.Error, title, message, seconds);

    public static void Show(NotificationKind kind, string title, string message, int seconds = 5)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.CheckAccess())
        {
            dispatcher.Invoke(() => Show(kind, title, message, seconds));
            return;
        }

        var item = new NotificationMessage(kind, title, message, GetActiveWindow());
        Items.Insert(0, item);
        while (Items.Count > MaxVisible)
        {
            Dismiss(Items[^1]);
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Max(1, seconds)) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Dismiss(item);
        };
        item.DismissTimer = timer;
        timer.Start();
    }

    // Eski MessageBox çağrılarının kademeli geçişi için ince uyumluluk katmanı.
    public static void Show(string message, string title) =>
        Warning(message, title);

    public static void Show(string message, string title, MessageBoxButton button, MessageBoxImage image)
    {
        if (button != MessageBoxButton.OK)
        {
            throw new InvalidOperationException("Onay gerektiren işlemlerde NotificationService.Confirm kullanılmalıdır.");
        }

        var kind = image switch
        {
            MessageBoxImage.Error => NotificationKind.Error,
            MessageBoxImage.Warning => NotificationKind.Warning,
            MessageBoxImage.Information => NotificationKind.Success,
            _ => NotificationKind.Info
        };
        Show(kind, title, message, kind == NotificationKind.Error ? 8 : 5);
    }

    private static Window? GetActiveWindow() =>
        Application.Current?.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive);

    public static void Dismiss(NotificationMessage message)
    {
        message.DismissTimer?.Stop();
        Items.Remove(message);
    }

    public static bool Confirm(
        string title,
        string message,
        string confirmText = "Onayla",
        string cancelText = "Vazgeç",
        ConfirmTone tone = ConfirmTone.Brand)
    {
        var app = Application.Current;
        if (app?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            return dispatcher.Invoke(() => Confirm(title, message, confirmText, cancelText, tone));
        }

        var dialog = new ConfirmWindow(title, message, confirmText, cancelText, tone);
        var owner = app?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? app?.MainWindow;
        if (owner != null && owner.IsVisible && !ReferenceEquals(owner, dialog))
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        return dialog.ShowDialog() == true;
    }
}
