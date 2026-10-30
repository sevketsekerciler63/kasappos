using System;
using System.Globalization;
using System.Windows.Data;

namespace KasapPOS.WPF.Converters;

public class EnumToBooleanConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value == null || parameter == null)
        {
            return false;
        }

        return string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not bool isChecked || !isChecked || parameter == null)
        {
            return Binding.DoNothing;
        }

        var enumType = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (!enumType.IsEnum)
        {
            return Binding.DoNothing;
        }

        try
        {
            return Enum.Parse(enumType, parameter.ToString()!, ignoreCase: true);
        }
        catch
        {
            return Binding.DoNothing;
        }
    }
}
