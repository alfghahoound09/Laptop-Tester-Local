using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LaptopTester.App.Services;
using LaptopTester.App.ViewModels;
using LaptopTester.App.Views;
using LaptopTester.Core.Localization;
using LaptopTester.Core.Services;
using Microsoft.Extensions.DependencyInjection;

namespace LaptopTester.App;

public partial class App : Application
{
    private ServiceProvider? _serviceProvider;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        bool verifyMode = e.Args.Length >= 2 && e.Args[0] == "--verify-render";
        if (verifyMode)
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        var services = new ServiceCollection();
        ConfigureServices(services);
        _serviceProvider = services.BuildServiceProvider();

        var loc = _serviceProvider.GetRequiredService<LocalizationService>();
        LocProxy.Instance.Attach(loc);

        var updater = _serviceProvider.GetRequiredService<GitHubUpdateService>();
        var savedPrefs = updater.LoadSettings();
        if (!verifyMode)
        {
            loc.SetLanguage(savedPrefs.Language);
            ThemeManager.ApplyTheme(savedPrefs.ThemeMode);
        }
        else
        {
            ThemeManager.ApplyTheme("Dark");
        }

        var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
        var mainViewModel = _serviceProvider.GetRequiredService<MainViewModel>();
        mainWindow.Show();

        if (verifyMode)
        {
            try
            {
                await RunVisualVerificationAsync(mainWindow, mainViewModel, e.Args[1]);
            }
            catch (Exception ex)
            {
                Directory.CreateDirectory(e.Args[1]);
                File.WriteAllText(Path.Combine(e.Args[1], "verify_error.txt"), ex.ToString());
            }
            Shutdown(0);
        }
        else
        {
            updater.CleanupOldUpdateDownloads();
            _ = mainViewModel.CheckForUpdateInBackgroundAsync();
        }
    }

    private static async Task RunVisualVerificationAsync(MainWindow win, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        await Task.Delay(2200); // allow initial hardware scan to populate

        await SaveWindowRenderAsync(win, Path.Combine(outDir, "01_dashboard_dark.png"));

        vm.Navigate(AppTab.QuickTest);
        await Task.Delay(350);
        await SaveWindowRenderAsync(win, Path.Combine(outDir, "02_quicktest_dark.png"));

        vm.Navigate(AppTab.Hardware);
        await vm.Hardware.RunAntiFakeScanAsync();
        vm.Hardware.SelectSubTab("AntiFake");
        await Task.Delay(350);
        await SaveWindowRenderAsync(win, Path.Combine(outDir, "03_hardware_antifake_dark.png"));

        vm.Hardware.SelectSubTab("Battery");
        await vm.Hardware.CheckBatteryAsync();
        await Task.Delay(350);
        await SaveWindowRenderAsync(win, Path.Combine(outDir, "04_hardware_battery_dark.png"));

        vm.Navigate(AppTab.Devices);
        vm.Devices.SelectSection("Hub");
        await Task.Delay(300);
        await SaveWindowRenderAsync(win, Path.Combine(outDir, "05_devices_hub_dark.png"));

        vm.Devices.SelectSection("Camera");
        await Task.Delay(350);
        await SaveWindowRenderAsync(win, Path.Combine(outDir, "05b_devices_camera_dark.png"));
        vm.Devices.SelectSection("Hub");

        vm.Navigate(AppTab.Report);
        await Task.Delay(300);
        await SaveWindowRenderAsync(win, Path.Combine(outDir, "06_report_dark.png"));

        vm.Navigate(AppTab.History);
        await Task.Delay(350);
        await SaveWindowRenderAsync(win, Path.Combine(outDir, "07_history_dark.png"));

        vm.Navigate(AppTab.Settings);
        await Task.Delay(300);
        await SaveWindowRenderAsync(win, Path.Combine(outDir, "08_settings_dark.png"));

        // Verify Light Mode switch live
        vm.Settings.SelectedTheme = "Light";
        ThemeManager.ApplyTheme("Light");
        await Task.Delay(300);
        await SaveWindowRenderAsync(win, Path.Combine(outDir, "09_settings_light.png"));

        vm.Navigate(AppTab.Dashboard);
        await Task.Delay(300);
        await SaveWindowRenderAsync(win, Path.Combine(outDir, "10_dashboard_light.png"));

        // Verify Vietnamese localization across ALL screens live
        vm.Settings.SelectedTheme = "Dark";
        ThemeManager.ApplyTheme("Dark");
        vm.Settings.SetLanguageCommand.Execute("vi");
        await Task.Delay(300);
        await SaveWindowRenderAsync(win, Path.Combine(outDir, "11_dashboard_vi.png"));

        vm.Navigate(AppTab.QuickTest);
        await Task.Delay(250);
        await SaveWindowRenderAsync(win, Path.Combine(outDir, "12_quicktest_vi.png"));

        vm.Navigate(AppTab.Hardware);
        vm.Hardware.SelectSubTab("Battery");
        await Task.Delay(250);
        await SaveWindowRenderAsync(win, Path.Combine(outDir, "13_hardware_battery_vi.png"));

        vm.Navigate(AppTab.Devices);
        vm.Devices.SelectSection("Hub");
        await Task.Delay(250);
        await SaveWindowRenderAsync(win, Path.Combine(outDir, "14_devices_hub_vi.png"));

        vm.Devices.SelectSection("Camera");
        await Task.Delay(350);
        await SaveWindowRenderAsync(win, Path.Combine(outDir, "18_devices_camera_vi.png"));
        vm.Devices.SelectSection("Hub");

        vm.Navigate(AppTab.Report);
        await Task.Delay(250);
        await SaveWindowRenderAsync(win, Path.Combine(outDir, "15_report_vi.png"));

        vm.Navigate(AppTab.History);
        await Task.Delay(250);
        await SaveWindowRenderAsync(win, Path.Combine(outDir, "16_history_vi.png"));

        vm.Navigate(AppTab.Settings);
        await Task.Delay(250);
        await SaveWindowRenderAsync(win, Path.Combine(outDir, "17_settings_vi.png"));

        // Restore English preference so verify run does not mutate user's saved language
        vm.Settings.SetLanguageCommand.Execute("en");
    }

    private static async Task SaveWindowRenderAsync(Window win, string path)
    {
        await win.Dispatcher.InvokeAsync(() =>
        {
            win.UpdateLayout();
            int w = Math.Max(1, (int)Math.Ceiling(win.ActualWidth));
            int h = Math.Max(1, (int)Math.Ceiling(win.ActualHeight));
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            if (win.Content is Visual contentVisual)
                rtb.Render(contentVisual);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(path);
            enc.Save(fs);
        }, DispatcherPriority.Render);
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<LocalizationService>();
        services.AddSingleton<TestResultsStore>();
        services.AddSingleton<BatteryService>();
        services.AddSingleton<StorageHealthService>();
        services.AddSingleton<HardwareService>();
        services.AddSingleton<AntiFakeService>();
        services.AddSingleton<UsbConnectivityService>();
        services.AddSingleton<AudioCameraService>();
        services.AddSingleton<WindowsCameraCaptureService>();
        services.AddSingleton<BenchmarkThermalService>();
        services.AddSingleton<SystemAuditService>();
        services.AddSingleton<QuickTestEngine>();
        services.AddSingleton<HistoryReportService>();
        services.AddSingleton<GitHubUpdateService>();

        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<HardwareHubViewModel>();
        services.AddSingleton<DeviceHubViewModel>();
        services.AddSingleton<QuickTestViewModel>();
        services.AddSingleton<ReportViewModel>();
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainViewModel>();

        services.AddSingleton<MainWindow>();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show($"Unexpected UI error: {e.Exception.Message}", "LaptopTester", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _serviceProvider?.Dispose();
        base.OnExit(e);
    }
}
