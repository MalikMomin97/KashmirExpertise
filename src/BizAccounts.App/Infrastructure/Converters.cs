using System.Globalization;
using System.Windows;
using System.Windows.Data;
using BizAccounts.Domain;
using BizAccounts.Services;

namespace BizAccounts.App.Infrastructure;

public class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        (value is true) ^ Invert ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => (value is Visibility.Visible) ^ Invert;
}

public class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c) =>
        value == null || value as string == "" ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public class MoneyConverter : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c) => value switch
    {
        long l => Money.Format(l),
        int i => Money.Format(i),
        null => "",
        _ => value.ToString() ?? ""
    };
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public class DateOnlyConverter : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c) =>
        value is DateOnly d ? d.ToString("d", CultureInfo.CurrentCulture) : value is DateTime dt ? dt.ToString("g", CultureInfo.CurrentCulture) : "";
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public class TxnTypeLabelConverter : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c) => value is TxnType tt ? TxnTypeInfo.Label(tt) : "";
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Visible when the bound enum equals ConverterParameter (comma-separated list allowed).</summary>
public class EnumEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c)
    {
        var names = (p as string ?? "").Split(',', StringSplitOptions.TrimEntries);
        var match = value != null && names.Contains(value.ToString());
        return t == typeof(bool) || t == typeof(bool?) ? match : match ? Visibility.Visible : Visibility.Collapsed;
    }
    /// <summary>For radio buttons: checking one selects its value; unchecking the others changes nothing.</summary>
    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        value is true && p is string name ? Enum.Parse(t, name) : Binding.DoNothing;
}

public class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value is not true;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => value is not true;
}

/// <summary>"CreditPurchase" → "Credit purchase".</summary>
public class HumanizeConverter : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c)
    {
        var s = value?.ToString() ?? "";
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (i > 0 && char.IsUpper(s[i])) sb.Append(' ').Append(char.ToLower(s[i]));
            else sb.Append(s[i]);
        }
        return sb.ToString();
    }
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>True for formatted amounts below zero, so they can be shown in red as well as with a minus sign.</summary>
public class NegativeTextConverter : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c) => value is string { Length: > 1 } s && s[0] == '-' && s.Any(char.IsDigit);
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Quantities are stored × 1000: 2500 is shown as 2.5.</summary>
public class QuantityConverter : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c) => value is long q ? (q / 1000m).ToString("0.###", CultureInfo.CurrentCulture) : "";
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public class FileSizeConverter : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c) =>
        value is long b ? b >= 1 << 20 ? $"{b / 1048576.0:N1} MB" : $"{b / 1024.0:N0} KB" : "";
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}
