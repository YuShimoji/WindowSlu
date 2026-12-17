using System.Globalization;
using System.Windows.Data;

namespace WindowSlu.Converters;

public sealed class HasSelectionConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object parameter, CultureInfo culture) => value != null;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
