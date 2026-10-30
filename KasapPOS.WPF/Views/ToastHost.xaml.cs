using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.Views;

public partial class ToastHost : UserControl
{
    private readonly ListCollectionView _view;

    public ToastHost()
    {
        InitializeComponent();

        // Toast'lar yalnızca gösterildikleri pencerede görünür. Böylece bir
        // modal pencerede doğrulama uyarısı açıkken pencere kapanıp başka bir
        // modal açıldığında eski uyarı yeni pencerede tekrar görünmez.
        _view = new ListCollectionView(NotificationService.Items)
        {
            Filter = item => item is NotificationMessage message &&
                             (message.OwnerWindow is null ||
                              ReferenceEquals(message.OwnerWindow, Window.GetWindow(this)))
        };
        Notifications.ItemsSource = _view;

        Loaded += (_, _) => _view.Refresh();
    }

    private void Dismiss_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: NotificationMessage message })
        {
            NotificationService.Dismiss(message);
        }
    }
}
