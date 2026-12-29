namespace MusselSheet.Internal;

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;

internal static class CellText
{
    public const string CheckedText = "☑";

    public const string UncheckedText = "☐";

    private const string DefaultTimeFormat = "HH:mm";

    private const string EditFormatBeforeEras = "yyyy'/'MM'/'dd";

    public static string Display(object? value, ResolvedCellSettings settings, CultureInfo culture, ReadingRules reading)
    {
        if (settings.Kind == CellKind.Checkbox)
        {
            return CheckText(IsChecked(value), settings);
        }

        if (value is null)
        {
            return string.Empty;
        }

        return settings.Kind switch
        {
            CellKind.Number => FormatNumber(value, settings.Format ?? "G", culture),
            CellKind.Date => FormatDate(value, settings.Format ?? reading.DateFormat, culture, reading.Dates),
            CellKind.Time => FormatTime(value, settings.Format ?? DefaultTimeFormat, culture),
            CellKind.List or CellKind.AutoComplete => ListText(value, settings.Items, culture),
            CellKind.Custom when (settings.Format is { } format) && (value is IFormattable formattable) => Format(formattable, format, culture),
            _ => Convert.ToString(value, culture) ?? string.Empty
        };
    }

    public static string Edit(object? value, ResolvedCellSettings settings, CultureInfo culture, ReadingRules reading)
    {
        if (value is null)
        {
            return string.Empty;
        }

        return settings.Kind switch
        {
            CellKind.Number => FormatNumber(EditNumber(value), "G", culture),
            CellKind.Date => FormatDate(value, reading.EditDateFormat, culture, reading.Dates, EditFormatBeforeEras),
            CellKind.Time => FormatTime(value, HasSeconds(value) ? "HH:mm:ss" : DefaultTimeFormat, culture),
            CellKind.Checkbox => IsTrue(value) ? "true" : "false",
            CellKind.List or CellKind.AutoComplete => ListText(value, settings.Items, culture),
            _ => Convert.ToString(value, culture) ?? string.Empty
        };
    }

    public static bool IsChecked(object? value) => (value is not null) && IsTrue(value);

    public static bool HasCheckText(ResolvedCellSettings settings) => (settings.CheckedText is not null) || (settings.UncheckedText is not null);

    private static string CheckText(bool on, ResolvedCellSettings settings)
    {
        if (HasCheckText(settings))
        {
            return (on ? settings.CheckedText : settings.UncheckedText) ?? string.Empty;
        }

        return on ? CheckedText : UncheckedText;
    }

    public static bool TryConvert<T>(object? value, out T? result)
    {
        result = default;
        if (value is null)
        {
            return default(T) is null;
        }

        if (value is T typed)
        {
            result = typed;
            return true;
        }

        var target = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        var converted = ConvertTo(value, target);
        if (converted is null)
        {
            return false;
        }

        result = (T)converted;
        return true;
    }

    internal static object? ConvertTo(object value, Type target)
    {
        try
        {
            return value switch
            {
                DateTime dateTime when target == typeof(DateOnly) => DateOnly.FromDateTime(dateTime),
                DateOnly date when target == typeof(DateTime) => date.ToDateTime(TimeOnly.MinValue),
                TimeSpan span when target == typeof(TimeOnly) => TimeOnly.FromTimeSpan(span),
                TimeOnly time when target == typeof(TimeSpan) => time.ToTimeSpan(),
                double or float when target == typeof(decimal) => TryToDecimal(value, out var number) ? number : null,
                decimal number when target == typeof(double) => ToFloatingPoint<double>(number),
                decimal number when target == typeof(float) => ToFloatingPoint<float>(number),
                IConvertible convertible when typeof(IConvertible).IsAssignableFrom(target) => Convert.ChangeType(convertible, target, CultureInfo.InvariantCulture),
                _ => null
            };
        }
        catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException or ArgumentException)
        {
            return null;
        }
    }

    internal static bool TryToDecimal(object value, out decimal number)
    {
        if (value is not (double or float))
        {
            number = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
            return true;
        }

        Span<char> text = stackalloc char[32];
        Span<char> back = stackalloc char[32];
        number = 0m;
        if (value is double real)
        {
            return real.TryFormat(text, out var written, "G15", CultureInfo.InvariantCulture)
                && Decimal.TryParse(text[..written], NumberStyles.Float, CultureInfo.InvariantCulture, out number)
                && ((double)number).TryFormat(back, out var read, "G15", CultureInfo.InvariantCulture)
                && back[..read].SequenceEqual(text[..written]);
        }

        return ((float)value).TryFormat(text, out var length, "G7", CultureInfo.InvariantCulture)
            && Decimal.TryParse(text[..length], NumberStyles.Float, CultureInfo.InvariantCulture, out number)
            && ((float)number).TryFormat(back, out var size, "G7", CultureInfo.InvariantCulture)
            && back[..size].SequenceEqual(text[..length]);
    }

    internal static T ToFloatingPoint<T>(decimal value)
        where T : IBinaryFloatingPointIeee754<T>
    {
        Span<char> text = stackalloc char[32];
        _ = value.TryFormat(text, out var written, default, CultureInfo.InvariantCulture);
        return T.Parse(text[..written], NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    // The edit text takes no exponent, so a double or float is written as the decimal it reads as
    private static object EditNumber(object value) => (value is double or float) && TryToDecimal(value, out var number) ? number : value;

    public static string Format(IFormattable value, string format, CultureInfo culture)
    {
        try
        {
            return value.ToString(format, culture);
        }
        catch (FormatException)
        {
            return value.ToString(null, culture);
        }
    }

    internal static bool IsNumber([NotNullWhen(true)] object? value) => value is decimal or double or float or int or long or short or byte or uint or ulong or ushort or sbyte;

    private static string FormatNumber(object value, string format, CultureInfo culture) =>
        IsNumber(value) ? Format((IFormattable)value, format, culture) : Convert.ToString(value, culture) ?? string.Empty;

    public static string FormatDate(DateOnly date, string format, CultureInfo culture, DateRules dates, string? beforeEras = null) =>
        DateRules.IsEraFormat(format) ? dates.Format(date, format, culture, beforeEras) : Format(date, format, culture);

    private static string FormatDate(object value, string format, CultureInfo culture, DateRules dates, string? beforeEras = null) => value switch
    {
        DateOnly date => FormatDate(date, format, culture, dates, beforeEras),
        DateTime dateTime => DateRules.IsEraFormat(format) ? FormatDate(DateOnly.FromDateTime(dateTime), format, culture, dates, beforeEras) : Format(dateTime, format, culture),
        DateTimeOffset offset => DateRules.IsEraFormat(format) ? FormatDate(DateOnly.FromDateTime(offset.DateTime), format, culture, dates, beforeEras) : Format(offset.DateTime, format, culture),
        _ => Convert.ToString(value, culture) ?? string.Empty
    };

    private static string FormatTime(object value, string format, CultureInfo culture) => value switch
    {
        TimeOnly time => Format(time, format, culture),
        TimeSpan span when (span >= TimeSpan.Zero) && (span < TimeSpan.FromDays(1)) => Format(TimeOnly.FromTimeSpan(span), format, culture),
        DateTime dateTime => Format(TimeOnly.FromDateTime(dateTime), format, culture),
        _ => Convert.ToString(value, culture) ?? string.Empty
    };

    private static bool HasSeconds(object value) => value switch
    {
        TimeOnly time => time.Second != 0,
        TimeSpan span => span.Seconds != 0,
        DateTime dateTime => dateTime.Second != 0,
        _ => false
    };

    private static bool IsTrue(object value) => value switch
    {
        bool flag => flag,
        string text => String.Equals(text, "true", StringComparison.OrdinalIgnoreCase),
        _ => false
    };

    public static CellListItem? ItemOf(object? value, ResolvedCellSettings settings, CultureInfo culture) =>
        (value is not null) && (settings.Kind is CellKind.List or CellKind.AutoComplete) && (settings.Items.Count > 0) ? ItemOf(Convert.ToString(value, culture) ?? string.Empty, settings.Items) : null;

    private static CellListItem? ItemOf(string value, IEnumerable<CellListItem> items)
    {
        foreach (var item in items)
        {
            if (String.Equals(item.Value, value, StringComparison.Ordinal))
            {
                return item;
            }
        }

        return null;
    }

    private static string ListText(object value, IEnumerable<CellListItem> items, CultureInfo culture)
    {
        var text = Convert.ToString(value, culture) ?? string.Empty;
        return ItemOf(text, items)?.DisplayText ?? text;
    }
}
