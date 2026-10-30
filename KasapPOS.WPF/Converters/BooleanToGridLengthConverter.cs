using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace KasapPOS.WPF.Converters;

/// <summary>
/// Açık/kapalı durumuna göre Grid satır yüksekliği üretir. Kasa kapalıyken
/// ödeme alanının satırı tamamen daraltılır; sepet daha fazla yer kazanır.
/// </summary>
public class BooleanToGridLengthConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is true
            ? new GridLength(1.6, GridUnitType.Star)
            : new GridLength(0);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
