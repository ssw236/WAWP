using System;
using System.Globalization;
using System.Windows.Data;

namespace WAWP.Converters;

// "LAST 5 RANKED" as "Last 5 ranked", for a column's name.
public class SentenceCaseConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string { Length: > 0 } text
            ? char.ToUpper(text[0], culture) + text[1..].ToLower(culture)
            : value;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
