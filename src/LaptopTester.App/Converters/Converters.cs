using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using LaptopTester.App.Services;
using LaptopTester.Core.Models;

namespace LaptopTester.App.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool flag = value is true;
        if (parameter is string s && s.Equals("invert", StringComparison.OrdinalIgnoreCase))
            flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Visibility.Visible;
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is not true;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is not true;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool hasVal = value is string str ? !string.IsNullOrWhiteSpace(str) : value is not null;
        if (parameter is string s && s.Equals("invert", StringComparison.OrdinalIgnoreCase))
            hasVal = !hasVal;
        return hasVal ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

internal static class ThemeBrushHelper
{
    public static SolidColorBrush Freeze(string hex)
    {
        var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        b.Freeze();
        return b;
    }

    public static Brush Resolve(string resourceKey, SolidColorBrush fallback)
    {
        if (Application.Current?.TryFindResource(resourceKey) is Brush b)
            return b;
        return fallback;
    }
}

public sealed class StatusToBrushConverter : IValueConverter
{
    // Exact v2.0 Ultra-Neutral Monochrome Dark tokens (fallbacks for headless tests)
    private static readonly SolidColorBrush PassBrush = ThemeBrushHelper.Freeze("#34D399");
    private static readonly SolidColorBrush WarnBrush = ThemeBrushHelper.Freeze("#FBBF24");
    private static readonly SolidColorBrush RunningBrush = ThemeBrushHelper.Freeze("#ECECEE");
    private static readonly SolidColorBrush FailBrush = ThemeBrushHelper.Freeze("#F87171");
    private static readonly SolidColorBrush PendingBrush = ThemeBrushHelper.Freeze("#71717A");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is TestStatus ts)
        {
            return ts switch
            {
                TestStatus.Passed => ThemeBrushHelper.Resolve("StatusPassBrush", PassBrush),
                TestStatus.Warning => ThemeBrushHelper.Resolve("StatusWarnBrush", WarnBrush),
                TestStatus.Running => ThemeBrushHelper.Resolve("TextPrimaryBrush", RunningBrush),
                TestStatus.Failed => ThemeBrushHelper.Resolve("StatusFailBrush", FailBrush),
                _ => ThemeBrushHelper.Resolve("StatusPendingBrush", PendingBrush)
            };
        }
        if (value is bool ok)
            return ok
                ? ThemeBrushHelper.Resolve("StatusPassBrush", PassBrush)
                : ThemeBrushHelper.Resolve("StatusFailBrush", FailBrush);
        if (value is SpoofingRisk risk)
        {
            return risk switch
            {
                SpoofingRisk.None => ThemeBrushHelper.Resolve("StatusPassBrush", PassBrush),
                SpoofingRisk.Low => ThemeBrushHelper.Resolve("StatusWarnBrush", WarnBrush),
                _ => ThemeBrushHelper.Resolve("StatusFailBrush", FailBrush)
            };
        }
        return ThemeBrushHelper.Resolve("StatusPendingBrush", PendingBrush);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class StatusToBgBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush PassBg = ThemeBrushHelper.Freeze("#11241D");
    private static readonly SolidColorBrush WarnBg = ThemeBrushHelper.Freeze("#261F10");
    private static readonly SolidColorBrush RunningBg = ThemeBrushHelper.Freeze("#232326");
    private static readonly SolidColorBrush FailBg = ThemeBrushHelper.Freeze("#291617");
    private static readonly SolidColorBrush PendingBg = ThemeBrushHelper.Freeze("#1E1E21");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is TestStatus ts)
        {
            return ts switch
            {
                TestStatus.Passed => ThemeBrushHelper.Resolve("StatusPassBgBrush", PassBg),
                TestStatus.Warning => ThemeBrushHelper.Resolve("StatusWarnBgBrush", WarnBg),
                TestStatus.Running => ThemeBrushHelper.Resolve("BgElevatedBrush", RunningBg),
                TestStatus.Failed => ThemeBrushHelper.Resolve("StatusFailBgBrush", FailBg),
                _ => ThemeBrushHelper.Resolve("StatusPendingBgBrush", PendingBg)
            };
        }
        if (value is bool ok)
            return ok
                ? ThemeBrushHelper.Resolve("StatusPassBgBrush", PassBg)
                : ThemeBrushHelper.Resolve("StatusFailBgBrush", FailBg);
        return ThemeBrushHelper.Resolve("StatusPendingBgBrush", PendingBg);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class StatusToBorderBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush PassBorder = ThemeBrushHelper.Freeze("#1F4D3D");
    private static readonly SolidColorBrush WarnBorder = ThemeBrushHelper.Freeze("#544218");
    private static readonly SolidColorBrush RunningBorder = ThemeBrushHelper.Freeze("#3B3B40");
    private static readonly SolidColorBrush FailBorder = ThemeBrushHelper.Freeze("#5E272A");
    private static readonly SolidColorBrush PendingBorder = ThemeBrushHelper.Freeze("#2C2C30");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is TestStatus ts)
        {
            return ts switch
            {
                TestStatus.Passed => ThemeBrushHelper.Resolve("StatusPassBorderBrush", PassBorder),
                TestStatus.Warning => ThemeBrushHelper.Resolve("StatusWarnBorderBrush", WarnBorder),
                TestStatus.Running => ThemeBrushHelper.Resolve("BorderStrongBrush", RunningBorder),
                TestStatus.Failed => ThemeBrushHelper.Resolve("StatusFailBorderBrush", FailBorder),
                _ => ThemeBrushHelper.Resolve("BorderSubtleBrush", PendingBorder)
            };
        }
        if (value is bool ok)
            return ok
                ? ThemeBrushHelper.Resolve("StatusPassBorderBrush", PassBorder)
                : ThemeBrushHelper.Resolve("StatusFailBorderBrush", FailBorder);
        return ThemeBrushHelper.Resolve("BorderSubtleBrush", PendingBorder);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class StatusToCardBorderBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush PassBorder = ThemeBrushHelper.Freeze("#1F4D3D");
    private static readonly SolidColorBrush WarnBorder = ThemeBrushHelper.Freeze("#544218");
    private static readonly SolidColorBrush FailBorder = ThemeBrushHelper.Freeze("#5E272A");
    private static readonly SolidColorBrush DefaultBorder = ThemeBrushHelper.Freeze("#2C2C30");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is TestStatus ts)
        {
            return ts switch
            {
                TestStatus.Passed => ThemeBrushHelper.Resolve("StatusPassBorderBrush", PassBorder),
                TestStatus.Warning => ThemeBrushHelper.Resolve("StatusWarnBorderBrush", WarnBorder),
                TestStatus.Failed => ThemeBrushHelper.Resolve("StatusFailBorderBrush", FailBorder),
                _ => ThemeBrushHelper.Resolve("BorderSubtleBrush", DefaultBorder)
            };
        }
        return ThemeBrushHelper.Resolve("BorderSubtleBrush", DefaultBorder);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class StatusToLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is TestStatus ts)
            return LocProxy.Instance[$"Status.{ts}"];
        return value?.ToString() ?? "";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Multi-binding status label converter that re-evaluates automatically whenever CurrentLanguage changes.</summary>
public sealed class LocalizedStatusMultiConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length > 0 && values[0] is TestStatus ts)
            return LocProxy.Instance[$"Status.{ts}"];
        return values.Length > 0 ? values[0]?.ToString() ?? "" : "";
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Translates a recorded TestResultEntry / ScoreDeduction title from its stable TestId whenever CurrentLanguage changes.</summary>
public sealed class LocalizedTestTitleMultiConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        string? testId = values.Length > 0 ? values[0]?.ToString() : null;
        string fallback = values.Length > 1 ? values[1]?.ToString() ?? "" : "";
        if (!string.IsNullOrWhiteSpace(testId))
        {
            string key = $"QuickTest.Step.{testId.Trim().ToLowerInvariant()}";
            string resolved = LocProxy.Instance[key];
            if (!string.Equals(resolved, key, StringComparison.OrdinalIgnoreCase))
                return resolved;
        }
        return fallback;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Formats score deduction points with localized unit ("-14 pts" / "-14 điểm").</summary>
public sealed class LocalizedPenaltyMultiConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        int pts = values.Length > 0 && values[0] is int n ? n : 0;
        string unit = LocProxy.Instance["Common.Pts"];
        bool withBullet = parameter is string s && s.Equals("bullet", StringComparison.OrdinalIgnoreCase);
        return withBullet ? $"-{pts} {unit} · " : $"-{pts} {unit}";
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Translates default auto-generated session note labels while preserving custom technician notes.</summary>
public sealed class LocalizedSessionNoteMultiConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        string note = values.Length > 0 ? values[0]?.ToString() ?? "" : "";
        if (string.Equals(note, "Quick Test Wizard session", StringComparison.OrdinalIgnoreCase)
            || string.Equals(note, "Phiên kiểm tra nhanh", StringComparison.OrdinalIgnoreCase))
            return LocProxy.Instance["QuickTest.SessionDefaultNote"];
        return note;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class FailedOrWarnToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is TestStatus.Failed or TestStatus.Warning ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class VerdictToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush GoodBrush = ThemeBrushHelper.Freeze("#34D399");
    private static readonly SolidColorBrush ConsiderBrush = ThemeBrushHelper.Freeze("#FBBF24");
    private static readonly SolidColorBrush BadBrush = ThemeBrushHelper.Freeze("#F87171");
    private static readonly SolidColorBrush DefaultBrush = ThemeBrushHelper.Freeze("#71717A");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is VerdictBand band
            ? band switch
            {
                VerdictBand.Good => ThemeBrushHelper.Resolve("StatusPassBrush", GoodBrush),
                VerdictBand.ConsiderCarefully => ThemeBrushHelper.Resolve("StatusWarnBrush", ConsiderBrush),
                VerdictBand.DoNotBuy => ThemeBrushHelper.Resolve("StatusFailBrush", BadBrush),
                _ => ThemeBrushHelper.Resolve("StatusPendingBrush", DefaultBrush)
            }
            : ThemeBrushHelper.Resolve("StatusPendingBrush", DefaultBrush);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class VerdictToBgBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush GoodBg = ThemeBrushHelper.Freeze("#11241D");
    private static readonly SolidColorBrush ConsiderBg = ThemeBrushHelper.Freeze("#261F10");
    private static readonly SolidColorBrush BadBg = ThemeBrushHelper.Freeze("#291617");
    private static readonly SolidColorBrush DefaultBg = ThemeBrushHelper.Freeze("#1E1E21");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is VerdictBand band
            ? band switch
            {
                VerdictBand.Good => ThemeBrushHelper.Resolve("StatusPassBgBrush", GoodBg),
                VerdictBand.ConsiderCarefully => ThemeBrushHelper.Resolve("StatusWarnBgBrush", ConsiderBg),
                VerdictBand.DoNotBuy => ThemeBrushHelper.Resolve("StatusFailBgBrush", BadBg),
                _ => ThemeBrushHelper.Resolve("StatusPendingBgBrush", DefaultBg)
            }
            : ThemeBrushHelper.Resolve("StatusPendingBgBrush", DefaultBg);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Builds a circular arc PathGeometry (0..100%) on a 96x96 coordinate box (center 48,48 radius 40).</summary>
public sealed class PercentToArcGeometryConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        double pct = value switch
        {
            double d => d,
            int i => i,
            float f => f,
            _ => 0
        };
        pct = Math.Clamp(pct, 0, 100);
        if (pct <= 0.1) return Geometry.Empty;

        const double cx = 48.0;
        const double cy = 48.0;
        const double r = 40.0;

        // Avoid 360-degree degenerate point by clamping full ring to 359.9 degrees
        double angleDeg = pct >= 99.95 ? 359.9 : pct * 3.6;
        double startRad = -Math.PI / 2.0;
        double endRad = startRad + angleDeg * Math.PI / 180.0;

        var startPt = new Point(cx + r * Math.Cos(startRad), cy + r * Math.Sin(startRad));
        var endPt = new Point(cx + r * Math.Cos(endRad), cy + r * Math.Sin(endRad));
        bool isLargeArc = angleDeg > 180.0;

        var seg = new ArcSegment(endPt, new Size(r, r), 0, isLargeArc, SweepDirection.Clockwise, true);
        var fig = new PathFigure(startPt, [seg], false);
        var geo = new PathGeometry([fig]);
        geo.Freeze();
        return geo;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class EqualsToBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is null || parameter is null) return false;
        return string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class EqualsToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is null || parameter is null) return Visibility.Collapsed;
        return string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class PositiveIntToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int n && n > 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class ZeroIntToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int n && n == 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
