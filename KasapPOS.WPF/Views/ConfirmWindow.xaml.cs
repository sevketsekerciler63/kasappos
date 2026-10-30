using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.Views;

public partial class ConfirmWindow : Window
{
    public ConfirmWindow(string title, string message, string confirmText, string cancelText, ConfirmTone tone)
    {
        InitializeComponent();

        TitleText.Text = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
        CancelButton.Content = cancelText;
        Title = title;

        ApplyTone(tone);

        ConfirmButton.Click += (_, _) => DialogResult = true;
        Loaded += (_, _) => CancelButton.Focus();
    }

    private void ApplyTone(ConfirmTone tone)
    {
        switch (tone)
        {
            case ConfirmTone.Danger:
                AccentBar.Background = Resource("DangerBrush");
                IconBadge.Background = Resource("DangerSoftBrush");
                IconGlyph.Foreground = Resource("DangerBrush");
                IconGlyph.Text = "\uE7BA";
                ConfirmButton.Style = (Style)FindResource("ModernButton.Danger");
                break;
            case ConfirmTone.Dark:
                AccentBar.Background = Resource("SidebarBrush");
                IconBadge.Background = Resource("SurfaceDeepBrush");
                IconGlyph.Foreground = Resource("InkSoftBrush");
                IconGlyph.Text = "\uE7BA";
                ConfirmButton.Style = (Style)FindResource("ModernButton.Dark");
                break;
            default:
                AccentBar.Background = Resource("BrandBrush");
                IconBadge.Background = Resource("BrandSoftBrush");
                IconGlyph.Foreground = Resource("BrandBrush");
                IconGlyph.Text = "\uE946";
                ConfirmButton.Style = (Style)FindResource("ModernButton");
                break;
        }
    }

    private Brush Resource(string key) => (Brush)FindResource(key);

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
