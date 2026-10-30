using System;
using System.Globalization;
using System.Windows.Data;

namespace KasapPOS.WPF.Converters;

public class DecimalToStringConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value == null) return "0,00";
        if (value is decimal d)
            return d.ToString("N4", new CultureInfo("tr-TR"));
        if (value is double dd)
            return dd.ToString("N4", new CultureInfo("tr-TR"));
        return value.ToString() ?? "0,00";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is string s)
        {
            if (decimal.TryParse(s, NumberStyles.Any, new CultureInfo("tr-TR"), out var result))
                return result;
        }
        return 0m;
    }
}
