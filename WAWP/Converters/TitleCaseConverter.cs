using System;
using System.Globalization;
using System.Windows.Data;
using WAWP.Helpers;

namespace WAWP.Converters;

// "DIAMOND 2" → "Diamond 2", for rank names shown beside their icon.
public class TitleCaseConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        PlayerHints.TitleCase(value as string);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
