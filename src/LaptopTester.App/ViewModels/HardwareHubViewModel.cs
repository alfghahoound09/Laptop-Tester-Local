using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LaptopTester.Core.Localization;
using LaptopTester.Core.Models;
using LaptopTester.Core.Services;

namespace LaptopTester.App.ViewModels;

public partial class ChecklistToggleItem : ObservableObject
{
    public ChecklistToggleItem(string label, bool isChecked = false)
    {
        _label = label;
        _isChecked = isChecked;
    }

    [ObservableProperty] private string _label;
    [ObservableProperty] private bool _isChecked;
}

public partial class HardwareHubViewModel : ObservableObject
{
    private readonly HardwareService _hardwareService;
    private readonly AntiFakeService _antiFakeService;
    private readonly BatteryService _batteryService;
    private readonly StorageHealthService _storageService;
    private readonly BenchmarkThermalService _benchService;
    private readonly SystemAuditService _auditService;
    private readonly TestResultsStore _store;
    private readonly LocalizationService _loc;
    private CancellationTokenSource? _stressCts;

    [ObservableProperty] private string _activeSubTab = "Hardware";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusBanner = "";

    // Localized Sub-Tabs & Labels
    [ObservableProperty] private string _tabHardwareLabel = "";
    [ObservableProperty] private string _tabAntiFakeLabel = "";
    [ObservableProperty] private string _tabBatteryLabel = "";
    [ObservableProperty] private string _tabThermalLabel = "";
    [ObservableProperty] private string _tabStorageAuditLabel = "";
    [ObservableProperty] private string _stressButtonText = "";

    // Hardware details
    [ObservableProperty] private HardwareReport? _hardwareReport;
    public ObservableCollection<RamModuleDetails> RamModules { get; } = new();
    public ObservableCollection<GpuDetails> Gpus { get; } = new();
    public ObservableCollection<StorageDriveDetails> Drives { get; } = new();
    public ObservableCollection<DisplayDetails> Displays { get; } = new();

    // Anti-Fake
    [ObservableProperty] private AntiFakeReport? _antiFakeReport;
    [ObservableProperty] private string _antiFakeBannerText = "";
    [ObservableProperty] private bool _antiFakeIsClean = true;
    public ObservableCollection<SourceComparisonRow> Comparisons { get; } = new();
    public ObservableCollection<SpoofingIndicator> Indicators { get; } = new();

    // Battery
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BatteryHealthDisplay))]
    [NotifyPropertyChangedFor(nameof(BatteryHealthStatus))]
    [NotifyPropertyChangedFor(nameof(BatteryCycleFriendlyDisplay))]
    private BatteryDetails? _battery;

    public string BatteryHealthDisplay => Battery is { HasBattery: true } b ? $"{b.HealthPercent:F0}%" : "N/A";

    public TestStatus BatteryHealthStatus => Battery switch
    {
        null or { HasBattery: false } => TestStatus.Pending,
        { HealthPercent: <= 0 } => TestStatus.Pending,
        { HealthPercent: < 40 } => TestStatus.Failed,
        { HealthPercent: < 75 } => TestStatus.Warning,
        _ => TestStatus.Passed
    };

    /// <summary>Human-friendly cycle count display (hides raw 'EC N/R' dev jargon in primary UI).</summary>
    public string BatteryCycleFriendlyDisplay
    {
        get
        {
            if (Battery is null || !Battery.HasBattery) return "N/A";
            string raw = Battery.CycleDisplay ?? "";
            if (string.IsNullOrWhiteSpace(raw)
                || raw.Contains("EC N/R", StringComparison.OrdinalIgnoreCase)
                || raw.Contains("N/R", StringComparison.OrdinalIgnoreCase))
                return _loc.Get("Common.NotReported");
            return raw;
        }
    }

    [ObservableProperty] private bool _isStressRunning;
    [ObservableProperty] private string _stressStatusText = "";
    [ObservableProperty] private int _stressProgressPercent;
    public ObservableCollection<ChecklistToggleItem> BatteryChecklist { get; } = new();

    // Storage Speed & System Audit
    [ObservableProperty] private string _storageBenchResult = "";
    public ObservableCollection<DriverIssueDetails> DriverIssues { get; } = new();
    public ObservableCollection<StartupEntryDetails> StartupEntries { get; } = new();

    // Thermal & CPU/RAM Benchmark
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CpuPackageDisplay))]
    private TemperatureSnapshot? _thermal;
    [ObservableProperty] private BenchmarkReport? _benchmark;
    [ObservableProperty] private string _benchmarkStatus = "";

    public string CpuPackageDisplay => Thermal?.CpuPackageC is { } c
        ? $"CPU: {c:0.#} °C"
        : _loc.Get("Common.AdminRequired");

    public HardwareHubViewModel(
        HardwareService hardwareService,
        AntiFakeService antiFakeService,
        BatteryService batteryService,
        StorageHealthService storageService,
        BenchmarkThermalService benchService,
        SystemAuditService auditService,
        TestResultsStore store,
        LocalizationService loc)
    {
        _hardwareService = hardwareService;
        _antiFakeService = antiFakeService;
        _batteryService = batteryService;
        _storageService = storageService;
        _benchService = benchService;
        _auditService = auditService;
        _store = store;
        _loc = loc;

        BatteryChecklist.Add(new ChecklistToggleItem(_loc.Get("Battery.Check1")));
        BatteryChecklist.Add(new ChecklistToggleItem(_loc.Get("Battery.Check2")));
        BatteryChecklist.Add(new ChecklistToggleItem(_loc.Get("Battery.Check3")));
        BatteryChecklist.Add(new ChecklistToggleItem(_loc.Get("Battery.Check4")));

        _loc.LanguageChanged += RefreshLabels;
        RefreshLabels();
        _ = RefreshHardwareAsync();
    }

    private void RefreshLabels()
    {
        TabHardwareLabel = _loc.Get("Dashboard.Tile.Hardware");
        TabAntiFakeLabel = _loc.Get("Dashboard.Tile.AntiFake");
        TabBatteryLabel = _loc.Get("Dashboard.Tile.Battery");
        TabThermalLabel = _loc.Get("Dashboard.Tile.Benchmark");
        TabStorageAuditLabel = _loc.Get("Hardware.Tab.StorageDrivers");
        StressButtonText = IsStressRunning ? _loc.Get("Battery.StressStop") : _loc.Get("Battery.StressStart");

        if (BatteryChecklist.Count >= 4)
        {
            BatteryChecklist[0].Label = _loc.Get("Battery.Check1");
            BatteryChecklist[1].Label = _loc.Get("Battery.Check2");
            BatteryChecklist[2].Label = _loc.Get("Battery.Check3");
            BatteryChecklist[3].Label = _loc.Get("Battery.Check4");
        }

        if (HardwareReport is not null)
            StatusBanner = _loc.Format("Hardware.ScannedAtFmt", HardwareReport.Summary.Model, HardwareReport.ScannedAt.ToString("HH:mm:ss"));

        AntiFakeBannerText = AntiFakeReport is null
            ? _loc.Get("AntiFake.DefaultBanner")
            : AntiFakeReport.IsClean
                ? _loc.Get("AntiFake.Clean")
                : $"{_loc.Get("AntiFake.Warning")} ({AntiFakeReport.OverallRisk})";

        if (!IsStressRunning && StressProgressPercent == 0)
            StressStatusText = _loc.Get("Battery.DrainReady");
        if (string.IsNullOrEmpty(StorageBenchResult) || StorageBenchResult.StartsWith("Storage speed", StringComparison.Ordinal) || StorageBenchResult.StartsWith("Chưa chạy", StringComparison.Ordinal))
            StorageBenchResult = _loc.Get("StorageAudit.DefaultStatus");
        if (Benchmark is null)
            BenchmarkStatus = _loc.Get("Benchmark.DefaultStatus");
        else
            BenchmarkStatus = _loc.Format("Benchmark.CompletedFmt", Benchmark.OverallTier);

        OnPropertyChanged(nameof(BatteryCycleFriendlyDisplay));
        OnPropertyChanged(nameof(CpuPackageDisplay));

        // Re-localize active in-session store summaries if scans already ran in another language
        if (AntiFakeReport is not null && _store.Get("hardware") is { } hwExisting)
        {
            _store.Upsert("hardware", _loc.Get("QuickTest.Step.hardware"), hwExisting.Category, hwExisting.Status, AntiFakeBannerText);
        }
        if (Battery is not null && _store.Get("battery") is { } batExisting)
        {
            _store.Upsert("battery", _loc.Get("QuickTest.Step.battery"), batExisting.Category, batExisting.Status, FormatBatteryStoreSummary(Battery));
        }
        if (Benchmark is not null && _store.Get("benchmark") is { } benchExisting)
        {
            _store.Upsert("benchmark", _loc.Get("QuickTest.Step.benchmark"), benchExisting.Category, benchExisting.Status,
                _loc.Format("Benchmark.ScoreSummaryFmt", Benchmark.CpuMultiScore, Benchmark.OverallTier));
        }
    }

    private string FormatBatteryStoreSummary(BatteryDetails bat) => bat.HasBattery
        ? _loc.Format("Battery.SummaryFmt", bat.HealthPercent, BatteryCycleFriendlyDisplay, bat.FullChargedCapacityMwh, bat.DesignedCapacityMwh)
        : _loc.Get("Battery.NoInternal");

    [RelayCommand]
    public void SelectSubTab(string subTab) => ActiveSubTab = subTab;

    [RelayCommand]
    public async Task RefreshHardwareAsync()
    {
        IsBusy = true;
        try
        {
            var r = await _hardwareService.ScanHardwareAsync();
            HardwareReport = r;
            RamModules.Clear();
            foreach (var m in r.Ram.Modules) RamModules.Add(m);
            Gpus.Clear();
            foreach (var g in r.Gpus) Gpus.Add(g);
            Drives.Clear();
            foreach (var d in r.Drives) Drives.Add(d);
            Displays.Clear();
            foreach (var disp in r.Displays) Displays.Add(disp);
            Battery = r.Battery;
            StatusBanner = _loc.Format("Hardware.ScannedAtFmt", r.Summary.Model, r.ScannedAt.ToString("HH:mm:ss"));
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    public async Task RunAntiFakeScanAsync()
    {
        IsBusy = true;
        try
        {
            var r = await _antiFakeService.ScanForSpoofingAsync();
            AntiFakeReport = r;
            AntiFakeIsClean = r.IsClean;
            AntiFakeBannerText = r.IsClean
                ? _loc.Get("AntiFake.Clean")
                : $"{_loc.Get("AntiFake.Warning")} ({r.OverallRisk})";

            Comparisons.Clear();
            foreach (var c in r.Comparisons) Comparisons.Add(c);
            Indicators.Clear();
            foreach (var ind in r.Indicators) Indicators.Add(ind);

            _store.Upsert("hardware", _loc.Get("QuickTest.Step.hardware"), "Core",
                r.IsClean ? TestStatus.Passed : (r.OverallRisk == SpoofingRisk.High ? TestStatus.Failed : TestStatus.Warning),
                AntiFakeBannerText);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    public async Task CheckBatteryAsync()
    {
        IsBusy = true;
        try
        {
            Battery = await _batteryService.GetBatteryInfoAsync();
            if (Battery.HasBattery)
            {
                var st = Battery.HealthPercent is > 0 and < 40
                    ? TestStatus.Failed
                    : Battery.HealthPercent is > 0 and < 75
                        ? TestStatus.Warning
                        : TestStatus.Passed;
                _store.Upsert("battery", _loc.Get("QuickTest.Step.battery"), "Power", st, FormatBatteryStoreSummary(Battery));
            }
            else
            {
                _store.Upsert("battery", _loc.Get("QuickTest.Step.battery"), "Power", TestStatus.Passed, _loc.Get("Battery.NoInternal"));
            }
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task ToggleBatteryStressAsync()
    {
        if (IsStressRunning)
        {
            _stressCts?.Cancel();
            return;
        }

        _stressCts = new CancellationTokenSource();
        IsStressRunning = true;
        StressButtonText = _loc.Get("Battery.StressStop");
        StressProgressPercent = 0;
        try
        {
            var progress = new Progress<BatteryStressProgress>(p =>
            {
                StressProgressPercent = (int)Math.Round(p.ElapsedSeconds * 100.0 / p.TotalSeconds);
                StressStatusText = $"{p.ElapsedSeconds}s / {p.TotalSeconds}s · {p.CurrentPercent}% · {p.StatusText}";
            });
            await _batteryService.RunStressTestAsync(30, progress, _stressCts.Token);
            await CheckBatteryAsync();
            StressStatusText = _loc.Get("Battery.DrainDone");
        }
        catch (OperationCanceledException)
        {
            StressStatusText = _loc.Get("Battery.DrainStopped");
        }
        finally
        {
            IsStressRunning = false;
            StressButtonText = _loc.Get("Battery.StressStart");
            _stressCts.Dispose();
            _stressCts = null;
        }
    }

    [RelayCommand]
    public async Task RunStorageSpeedTestAsync()
    {
        IsBusy = true;
        StorageBenchResult = _loc.Get("StorageAudit.Testing");
        try
        {
            var (read, write) = await _storageService.RunSpeedTestAsync(sizeMb: 128);
            StorageBenchResult = _loc.Format("StorageAudit.SpeedResultFmt", read, write);
            _store.Upsert("storage", _loc.Get("QuickTest.Step.storage"), "Storage", TestStatus.Passed, StorageBenchResult);
        }
        catch (Exception ex)
        {
            StorageBenchResult = _loc.Format("StorageAudit.ErrorFmt", ex.Message);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    public async Task RunSystemAuditAsync()
    {
        IsBusy = true;
        try
        {
            var drvTask = _auditService.ScanDriverIssuesAsync();
            var stTask = _auditService.ScanStartupEntriesAsync();
            await Task.WhenAll(drvTask, stTask);
            DriverIssues.Clear();
            foreach (var d in drvTask.Result) DriverIssues.Add(d);
            StartupEntries.Clear();
            foreach (var s in stTask.Result) StartupEntries.Add(s);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    public async Task RefreshThermalAsync()
    {
        Thermal = await _benchService.CaptureThermalSnapshotAsync();
    }

    [RelayCommand]
    public async Task RunBenchmarkAsync()
    {
        IsBusy = true;
        try
        {
            var progress = new Progress<string>(msg => BenchmarkStatus = msg);
            Benchmark = await _benchService.RunBenchmarkAsync(includeDisk: true, progress);
            BenchmarkStatus = _loc.Format("Benchmark.CompletedFmt", Benchmark.OverallTier);
            Thermal = await _benchService.CaptureThermalSnapshotAsync();
            _store.Upsert("benchmark", _loc.Get("QuickTest.Step.benchmark"), "Core", TestStatus.Passed,
                _loc.Format("Benchmark.ScoreSummaryFmt", Benchmark.CpuMultiScore, Benchmark.OverallTier));
        }
        finally { IsBusy = false; }
    }
}
