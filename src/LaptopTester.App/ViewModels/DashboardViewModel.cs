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
    [ObservableProperty] private string _tileHardwareSub = "";
    [ObservableProperty] private TestStatus _tileHardwareStatus = TestStatus.Pending;

    [ObservableProperty] private string _tileBattery = "";
    [ObservableProperty] private string _tileBatterySub = "";
    [ObservableProperty] private TestStatus _tileBatteryStatus = TestStatus.Pending;

    [ObservableProperty] private string _tileAntiFake = "";
    [ObservableProperty] private string _tileAntiFakeSub = "";
    [ObservableProperty] private TestStatus _tileAntiFakeStatus = TestStatus.Pending;

    [ObservableProperty] private string _tileBenchmark = "";
    [ObservableProperty] private string _tileBenchmarkSub = "";
    [ObservableProperty] private TestStatus _tileBenchmarkStatus = TestStatus.Pending;

    [ObservableProperty] private string _systemInfoHeader = "";
    [ObservableProperty] private string _rescanLabel = "";
    [ObservableProperty] private string _copySpecsLabel = "";
    [ObservableProperty] private bool _isSpecsCopied;
    [ObservableProperty] private string _quickCheckCtaLabel = "";
    [ObservableProperty] private string _vmNotice = "";

    // Hero Health / Progress Ring
    [ObservableProperty] private double _heroRingPercent;
    [ObservableProperty] private string _heroRingPrimaryText = "—";
    [ObservableProperty] private string _heroRingCaption = "";
    [ObservableProperty] private string _heroHeadline = "";
    [ObservableProperty] private string _heroDescription = "";
    [ObservableProperty] private TestStatus _heroRingStatus = TestStatus.Pending;

    // System Specifications Table
    [ObservableProperty] private string _modelText = "";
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
            ApplyHardwareReport(report);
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

    private void ApplyHardwareReport(HardwareReport report)
    {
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
        BatteryText = FormatFriendlyBatterySummary(report.Battery);
        VmNotice = s.IsVirtualMachine ? _loc.Get("Dashboard.VmDetected") : "";

        // Live Quick Card 1: Hardware
        string shortCpu = ShortenCpuName(s.CpuName);
        TileHardwareSub = $"{shortCpu} · {s.RamSummary}";
        TileHardwareStatus = TestStatus.Passed;

        // Live Quick Card 2: Battery (StatusWarn < 75%, StatusFail < 40%, StatusPass >= 75%)
        var bat = report.Battery;
        if (!bat.HasBattery)
        {
            TileBatterySub = _loc.Get("Dashboard.BatteryAcOnly");
            TileBatteryStatus = TestStatus.Pending;
        }
        else if (bat.HealthPercent <= 0)
        {
            TileBatterySub = _loc.Format("Dashboard.BatteryUnknown", bat.ChargePercent);
            TileBatteryStatus = TestStatus.Pending;
        }
        else if (bat.HealthPercent < 40)
        {
            TileBatterySub = _loc.Format("Dashboard.BatteryCritical", bat.HealthPercent);
            TileBatteryStatus = TestStatus.Failed;
        }
        else if (bat.HealthPercent < 75)
        {
            TileBatterySub = _loc.Format("Dashboard.BatteryNeedsAttention", bat.HealthPercent);
            TileBatteryStatus = TestStatus.Warning;
        }
        else
        {
            TileBatterySub = _loc.Format("Dashboard.BatteryHealthy", bat.HealthPercent);
            TileBatteryStatus = TestStatus.Passed;
        }
    }

    [RelayCommand]
    private async Task CopySpecsAsync()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{_loc.Get("Dashboard.Row.Model")}: {ModelText}");
        sb.AppendLine($"{_loc.Get("Dashboard.Row.OS")}: {OsText}");
        sb.AppendLine($"{_loc.Get("Dashboard.Row.CPU")}: {CpuText}");
        sb.AppendLine($"{_loc.Get("Dashboard.Row.RAM")}: {RamText}");
        sb.AppendLine($"{_loc.Get("Dashboard.Row.GPU")}: {GpuText}");
        sb.AppendLine($"{_loc.Get("Dashboard.Row.Storage")}: {StorageText}");
        sb.AppendLine($"{_loc.Get("Dashboard.Row.Display")}: {DisplayText}");
        sb.AppendLine($"{_loc.Get("Dashboard.Row.Battery")}: {BatteryText}");

        try
        {
            if (Application.Current is not null)
                Clipboard.SetText(sb.ToString().TrimEnd());
        }
        catch { }

        IsSpecsCopied = true;
        CopySpecsLabel = _loc.Get("Dashboard.Copied");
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
            TileAntiFakeSub = _loc.Get("Dashboard.NotCheckedYet");
            TileAntiFakeStatus = TestStatus.Pending;
        }
        else if (hwEntry.Status == TestStatus.Passed)
        {
            TileAntiFakeSub = _loc.Get("Dashboard.VerifiedGenuine");
            TileAntiFakeStatus = TestStatus.Passed;
        }
        else
        {
            TileAntiFakeSub = hwEntry.Status == TestStatus.Failed
                ? _loc.Get("Dashboard.MismatchFlagged")
                : _loc.Get("Dashboard.ReviewRecommended");
            TileAntiFakeStatus = hwEntry.Status;
        }

        // Live Quick Card 4: Benchmark
        var benchEntry = _store.Get("benchmark");
        if (benchEntry is null || benchEntry.Status == TestStatus.Pending)
        {
            TileBenchmarkSub = _loc.Get("Dashboard.NotTestedYet");
            TileBenchmarkStatus = TestStatus.Pending;
        }
        else
        {
            TileBenchmarkSub = benchEntry.Summary;
            TileBenchmarkStatus = benchEntry.Status;
        }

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
            HeroRingCaption = _loc.Get("Dashboard.HeroNotTestedCaption");
            HeroHeadline = _loc.Get("Verdict.NotTested");
            HeroDescription = _loc.Get("Dashboard.HeroNotTestedDesc");
            HeroRingStatus = TestStatus.Pending;
        }
        else if (completedSteps < totalSteps)
        {
            HeroRingPercent = completedSteps * 100.0 / totalSteps;
            HeroRingPrimaryText = $"{completedSteps}/{totalSteps}";
            HeroRingCaption = _loc.Get("Dashboard.HeroInProgressCaption");
            HeroHeadline = hasCriticalFail
                ? _loc.Format("Dashboard.HeroInProgressIssueTitle", completedSteps, totalSteps)
                : _loc.Format("Dashboard.HeroInProgressTitle", completedSteps, totalSteps);
            HeroDescription = hasCriticalFail
                ? _loc.Get("Dashboard.HeroInProgressIssueDesc")
                : _loc.Format("Dashboard.HeroInProgressDesc", totalSteps - completedSteps);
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
                ? _loc.Get("Dashboard.HeroAllPassedDesc")
                : _loc.Format("Dashboard.HeroCompletedWithIssuesDesc", deductions.Count);
            HeroRingStatus = verdict switch
            {
                VerdictBand.Good => TestStatus.Passed,
                VerdictBand.ConsiderCarefully => TestStatus.Warning,
                _ => TestStatus.Failed
            };
        }
    }

    private string FormatFriendlyBatterySummary(BatteryDetails bat)
    {
        if (!bat.HasBattery) return _loc.Get("Dashboard.BatteryAcOnlyFull");
        string powerState = bat.IsOnAcPower ? _loc.Get("Dashboard.AcPlugged") : _loc.Get("Dashboard.OnBattery");
        string health = bat.HealthPercent > 0
            ? _loc.Format("Dashboard.HealthFmt", bat.HealthPercent)
            : _loc.Get("Dashboard.HealthNa");
        bool hasValidCycles = !string.IsNullOrWhiteSpace(bat.CycleDisplay)
            && !bat.CycleDisplay.Contains("EC N/R", StringComparison.OrdinalIgnoreCase)
            && !bat.CycleDisplay.Contains("N/R", StringComparison.OrdinalIgnoreCase);
        return hasValidCycles
            ? $"{bat.ChargePercent}% ({powerState}) · {health} · {_loc.Format("Dashboard.CyclesFmt", bat.CycleDisplay)}"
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
        CopySpecsLabel = IsSpecsCopied ? _loc.Get("Dashboard.Copied") : _loc.Get("Dashboard.CopySpecs");
        QuickCheckCtaLabel = _loc.Get("Dashboard.StartQuickCheck");

        if (_lastReport is not null)
        {
            ApplyHardwareReport(_lastReport);
        }
        else
        {
            ModelText = _loc.Get("Dashboard.Scanning");
            TileHardwareSub = _loc.Get("Dashboard.Scanning");
            TileBatterySub = _loc.Get("Dashboard.CheckingBattery");
        }

        RefreshFromStore();
    }
}
