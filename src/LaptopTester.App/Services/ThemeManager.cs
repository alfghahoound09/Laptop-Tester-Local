using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace LaptopTester.App.Services;

public static class ThemeManager
{
    private const string DarkColorsUri = "Themes/Colors.xaml";
    private const string LightColorsUri = "Themes/Colors.Light.xaml";

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static string CurrentPreference { get; private set; } = "Dark";
    public static bool IsLightActive { get; private set; }

    public static event Action<bool>? ThemeApplied;

    public static bool ResolveIsLight(string? preference)
    {
        string normalized = NormalizePreference(preference);
        if (normalized == "Light") return true;
        if (normalized == "Dark") return false;
        return IsWindowsAppsLightMode();
    }

    public static string NormalizePreference(string? preference) =>
        preference?.Trim().ToLowerInvariant() switch
        {
            "light" => "Light",
            "system" => "System",
            _ => "Dark"
        };

    public static void ApplyTheme(string? preference)
    {
        CurrentPreference = NormalizePreference(preference);
        bool useLight = ResolveIsLight(CurrentPreference);
        IsLightActive = useLight;

        var app = Application.Current;
        if (app is not null)
        {
            var merged = app.Resources.MergedDictionaries;
            string targetUri = useLight ? LightColorsUri : DarkColorsUri;

            int existingIdx = -1;
            for (int i = 0; i < merged.Count; i++)
            {
                string? src = merged[i].Source?.OriginalString;
                if (src is not null &&
                    (src.EndsWith("Colors.xaml", StringComparison.OrdinalIgnoreCase)
                     || src.EndsWith("Colors.Light.xaml", StringComparison.OrdinalIgnoreCase)))
                {
                    existingIdx = i;
                    break;
                }
            }

            var newDict = new ResourceDictionary { Source = new Uri(targetUri, UriKind.Relative) };
            if (existingIdx >= 0)
                merged[existingIdx] = newDict;
            else
                merged.Insert(0, newDict);

            foreach (Window win in app.Windows)
                ApplyWindowChrome(win, useLight);
        }

        ThemeApplied?.Invoke(useLight);
    }

    public static void ApplyWindowChrome(Window window, bool? isLightOverride = null)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            bool isLight = isLightOverride ?? IsLightActive;
            int dark = isLight ? 0 : 1;
            DwmSetWindowAttribute(hwnd, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref dark, sizeof(int));

            int corner = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref corner, sizeof(int));

            // COLORREF is 0x00BBGGRR: Dark #2C2C30 -> 0x00302C2C, Light #E1E1E6 -> 0x00E6E1E1
            int borderColor = isLight ? 0x00E6E1E1 : 0x00302C2C;
            DwmSetWindowAttribute(hwnd, 34 /* DWMWA_BORDER_COLOR */, ref borderColor, sizeof(int));
        }
        catch { }
    }

    private static bool IsWindowsAppsLightMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            object? val = key?.GetValue("AppsUseLightTheme");
            return val is int i && i == 1;
        }
        catch
        {
            return false;
        }
    }
}
