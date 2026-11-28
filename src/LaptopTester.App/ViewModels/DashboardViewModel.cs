using System.Text;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LaptopTester.Core.Localization;
using LaptopTester.Core.Models;
using LaptopTester.Core.Services;

namespace LaptopTester.App.ViewModels;

public partial class DashboardViewModel : ObservableObject
{
    private readonly HardwareService _hardwareService;
    private readonly LocalizationService _loc;
    private readonly TestResultsStore _store;
    private readonly QuickTestEngine _engine = new();
    private HardwareReport? _lastReport;

    public event Action<(AppTab Tab, string? SubSection)>? NavigateRequested;

    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private string _titleText = "";
    [ObservableProperty] private string _subtitleText = "";
    [ObservableProperty] private string _tileHardware = "";
    [ObservableProperty] private string _tileHardwareSub = "Scanning hardware...";
    [ObservableProperty] private TestStatus _tileHardwareStatus = TestStatus.Pending;

    [ObservableProperty] private string _tileBattery = "";
    [ObservableProperty] private string _tileBatterySub = "Checking battery...";
    [ObservableProperty] private TestStatus _tileBatteryStatus = TestStatus.Pending;

    [ObservableProperty] private string _tileAntiFake = "";
    [ObservableProperty] private string _tileAntiFakeSub = "Not checked yet";
    [ObservableProperty] private TestStatus _tileAntiFakeStatus = TestStatus.Pending;

    [ObservableProperty] private string _tileBenchmark = "";
    [ObservableProperty] private string _tileBenchmarkSub = "Not tested yet";
    [ObservableProperty] private TestStatus _tileBenchmarkStatus = TestStatus.Pending;

    [ObservableProperty] private string _systemInfoHeader = "";
    [ObservableProperty] private string _rescanLabel = "";
    [ObservableProperty] private string _copySpecsLabel = "Copy Specs";
    [ObservableProperty] private bool _isSpecsCopied;
    [ObservableProperty] private string _quickCheckCtaLabel = "Start Quick Check (3 min)";
    [ObservableProperty] private string _vmNotice = "";

    // Hero Health / Progress Ring
    [ObservableProperty] private double _heroRingPercent;
    [ObservableProperty] private string _heroRingPrimaryText = "0/10";
    [ObservableProperty] private string _heroRingCaption = "Not Tested";
    [ObservableProperty] private string _heroHeadline = "Not Tested Yet";
    [ObservableProperty] private string _heroDescription = "Run a guided 10-step inspection covering genuine specs, storage health, battery wear, screen, audio, and keyboard.";
    [ObservableProperty] private TestStatus _heroRingStatus = TestStatus.Pending;

    // System Specifications Table
    [ObservableProperty] private string _modelText = "Scanning...";
    [ObservableProperty] private string _osText = "—";
    [ObservableProperty] private string _cpuText = "—";
    [ObservableProperty] private string _ramText = "—";
    [ObservableProperty] private string _gpuText = "—";
    [ObservableProperty] private string _storageText = "—";
    [ObservableProperty] private string _displayText = "—";
    [ObservableProperty] private string _batteryText = "—";

    public DashboardViewModel(HardwareService hardwareService, LocalizationService loc, TestResultsStore store)
    {
        _hardwareService = hardwareService;
        _loc = loc;
        _store = store;

        _store.ResultsChanged += (_, _) => RefreshFromStore();
        _loc.LanguageChanged += RefreshLabels;
        RefreshLabels();
        RefreshFromStore();
        _ = ScanSystemAsync();
    }

    [RelayCommand]
    public async Task ScanSystemAsync()
    {
        if (IsScanning) return;
        IsScanning = true;
        try
        {
            var report = await _hardwareService.ScanHardwareAsync();
            _lastReport = report;
            var s = report.Summary;

            ModelText = string.IsNullOrWhiteSpace($"{s.Manufacturer} {s.Model}".Trim())
                ? "Unknown Laptop"
                : $"{s.Manufacturer} {s.Model}".Trim();
            OsText = $"{s.OsName} (Build {s.OsBuild})";
            CpuText = $"{s.CpuName} ({s.PhysicalCores}C/{s.LogicalProcessors}T)";
            RamText = s.RamSummary;
            GpuText = s.GpuSummary;
            StorageText = s.StorageSummary;
            DisplayText = s.DisplaySummary;
            BatteryText = FormatFriendlyBatterySummary(report.Battery, s.BatterySummary);
            VmNotice = s.IsVirtualMachine ? "Virtual Machine detected" : "";

            // Live Quick Card 1: Hardware
            string shortCpu = ShortenCpuName(s.CpuName);
            TileHardwareSub = $"{shortCpu} · {s.RamSummary}";
            TileHardwareStatus = TestStatus.Passed;

            // Live Quick Card 2: Battery (StatusWarn < 75%, StatusFail < 40%, StatusPass >= 75%)
            var bat = report.Battery;
            if (!bat.HasBattery)
            {
                TileBatterySub = "AC Power Only";
                TileBatteryStatus = TestStatus.Pending;
            }
            else if (bat.HealthPercent <= 0)
            {
                TileBatterySub = $"{bat.ChargePercent}% · Capacity unknown";
                TileBatteryStatus = TestStatus.Pending;
            }
            else if (bat.HealthPercent < 40)
            {
                TileBatterySub = $"{bat.HealthPercent:F0}% — Critical Wear";
                TileBatteryStatus = TestStatus.Failed;
            }
            else if (bat.HealthPercent < 75)
            {
                TileBatterySub = $"{bat.HealthPercent:F0}% — Needs Attention";
                TileBatteryStatus = TestStatus.Warning;
            }
            else
            {
                TileBatterySub = $"{bat.HealthPercent:F0}% — Healthy";
                TileBatteryStatus = TestStatus.Passed;
            }
        }
        catch (Exception ex)
        {
            ModelText = $"Scan warning: {ex.Message}";
        }
        finally
        {
            IsScanning = false;
            RefreshFromStore();
        }
    }

    [RelayCommand]
    private async Task CopySpecsAsync()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Model:   {ModelText}");
        sb.AppendLine($"OS:      {OsText}");
        sb.AppendLine($"CPU:     {CpuText}");
        sb.AppendLine($"RAM:     {RamText}");
        sb.AppendLine($"GPU:     {GpuText}");
        sb.AppendLine($"Storage: {StorageText}");
        sb.AppendLine($"Display: {DisplayText}");
        sb.AppendLine($"Battery: {BatteryText}");

        try
        {
            if (Application.Current is not null)
                Clipboard.SetText(sb.ToString().TrimEnd());
        }
        catch { }

        IsSpecsCopied = true;
        CopySpecsLabel = "Copied!";
        await Task.Delay(2000);
        IsSpecsCopied = false;
        CopySpecsLabel = _loc.Get("Dashboard.CopySpecs");
    }

    [RelayCommand]
    private void OpenHardwareTile(string section) => NavigateRequested?.Invoke((AppTab.Hardware, section));

    [RelayCommand]
    private void StartQuickTest() => NavigateRequested?.Invoke((AppTab.QuickTest, null));

    private void RefreshFromStore()
    {
        // Live Quick Card 3: Genuine Audit
        var hwEntry = _store.Get("hardware");
        if (hwEntry is null || hwEntry.Status == TestStatus.Pending)
        {
            TileAntiFakeSub = "Not checked yet";
            TileAntiFakeStatus = TestStatus.Pending;
        }
        else if (hwEntry.Status == TestStatus.Passed)
        {
            TileAntiFakeSub = "Verified Genuine";
            TileAntiFakeStatus = TestStatus.Passed;
        }
        else
        {
            TileAntiFakeSub = hwEntry.Status == TestStatus.Failed ? "Mismatch Flagged" : "Review Recommended";
            TileAntiFakeStatus = hwEntry.Status;
        }

        // Live Quick Card 4: Benchmark
        var benchEntry = _store.Get("benchmark");
        if (benchEntry is null || benchEntry.Status == TestStatus.Pending)
        {
            TileBenchmarkSub = "Not tested yet";
            TileBenchmarkStatus = TestStatus.Pending;
        }
        else
        {
            TileBenchmarkSub = benchEntry.Summary;
            TileBenchmarkStatus = benchEntry.Status;
        }

        // Count completed standard Quick Test steps (10 steps total)
        int totalSteps = QuickTestEngine.StandardSteps.Count;
        int completedSteps = 0;
        bool hasCriticalFail = false;

        foreach (var (id, _, _) in QuickTestEngine.StandardSteps)
        {
            var entry = _store.Get(id);
            if (entry is not null && entry.Status is not TestStatus.Pending and not TestStatus.Running)
            {
                completedSteps++;
                if (entry.Status == TestStatus.Failed && id is "hardware" or "storage" or "display")
                    hasCriticalFail = true;
            }
        }

        if (completedSteps == 0)
        {
            HeroRingPercent = 0;
            HeroRingPrimaryText = "—";
            HeroRingCaption = "Not Tested";
            HeroHeadline = _loc.Get("Verdict.NotTested");
            HeroDescription = "Run a guided 10-step check for genuine hardware, drive health, battery wear, display, audio, and keyboard.";
            HeroRingStatus = TestStatus.Pending;
        }
        else if (completedSteps < totalSteps)
        {
            HeroRingPercent = completedSteps * 100.0 / totalSteps;
            HeroRingPrimaryText = $"{completedSteps}/{totalSteps}";
            HeroRingCaption = "In Progress";
            HeroHeadline = hasCriticalFail
                ? $"In Progress ({completedSteps}/{totalSteps}) — Issue Flagged"
                : $"In Progress ({completedSteps}/{totalSteps})";
            HeroDescription = hasCriticalFail
                ? "A critical hardware, drive, or display fault was flagged. Open Quick Test to review or finish remaining steps."
                : $"Complete the remaining {totalSteps - completedSteps} step(s) in Quick Test to calculate the final /100 health score.";
            HeroRingStatus = hasCriticalFail ? TestStatus.Failed : TestStatus.Running;
        }
        else
        {
            var (score, verdict, deductions) = _engine.Evaluate(_store.Results);
            HeroRingPercent = score;
            HeroRingPrimaryText = $"{score}";
            HeroRingCaption = "/ 100";
            HeroHeadline = verdict switch
            {
                VerdictBand.Good => _loc.Get("Verdict.Good"),
                VerdictBand.ConsiderCarefully => _loc.Get("Verdict.Consider"),
                _ => _loc.Get("Verdict.DoNotBuy")
            };
            HeroDescription = deductions.Count == 0
                ? "All 10 diagnostic checks passed cleanly with no deductions."
                : $"{deductions.Count} item(s) flagged across 10 checks. Open Report (F5) to inspect details and export.";
            HeroRingStatus = verdict switch
            {
                VerdictBand.Good => TestStatus.Passed,
                VerdictBand.ConsiderCarefully => TestStatus.Warning,
                _ => TestStatus.Failed
            };
        }
    }

    private static string FormatFriendlyBatterySummary(BatteryDetails bat, string fallback)
    {
        if (!bat.HasBattery) return "AC Power Only (No Battery)";
        string powerState = bat.IsOnAcPower ? "AC Plugged" : "On Battery";
        string health = bat.HealthPercent > 0 ? $"Health {bat.HealthPercent:F0}%" : "Health N/A";
        bool hasValidCycles = !string.IsNullOrWhiteSpace(bat.CycleDisplay)
            && !bat.CycleDisplay.Contains("EC N/R", StringComparison.OrdinalIgnoreCase)
            && !bat.CycleDisplay.Contains("N/R", StringComparison.OrdinalIgnoreCase);
        return hasValidCycles
            ? $"{bat.ChargePercent}% ({powerState}) · {health} · Cycles {bat.CycleDisplay}"
            : $"{bat.ChargePercent}% ({powerState}) · {health}";
    }

    private static string ShortenCpuName(string cpu)
    {
        if (string.IsNullOrWhiteSpace(cpu)) return "Unknown CPU";
        string clean = cpu
            .Replace("(R)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("(TM)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("12th Gen ", "", StringComparison.OrdinalIgnoreCase)
            .Replace("13th Gen ", "", StringComparison.OrdinalIgnoreCase)
            .Replace("14th Gen ", "", StringComparison.OrdinalIgnoreCase)
            .Replace("Intel Core ", "Core ", StringComparison.OrdinalIgnoreCase)
            .Replace("AMD ", "", StringComparison.OrdinalIgnoreCase)
            .Trim();
        int atIdx = clean.IndexOf('@');
        if (atIdx > 0) clean = clean[..atIdx].Trim();
        return clean.Length > 24 ? clean[..24].Trim() + "…" : clean;
    }

    private void RefreshLabels()
    {
        TitleText = _loc.Get("Dashboard.Title");
        SubtitleText = _loc.Get("Dashboard.Subtitle");
        TileHardware = _loc.Get("Dashboard.Tile.Hardware");
        TileBattery = _loc.Get("Dashboard.Tile.Battery");
        TileAntiFake = _loc.Get("Dashboard.Tile.AntiFake");
        TileBenchmark = _loc.Get("Dashboard.Tile.Benchmark");
        SystemInfoHeader = _loc.Get("Dashboard.SystemInfo");
        RescanLabel = _loc.Get("Dashboard.Rescan");
        if (!IsSpecsCopied)
            CopySpecsLabel = _loc.Get("Dashboard.CopySpecs");
        QuickCheckCtaLabel = _loc.Get("Dashboard.StartQuickCheck");
        RefreshFromStore();
    }
}
