using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LaptopTester.Core.Localization;
using LaptopTester.Core.Models;
using LaptopTester.Core.Services;

namespace LaptopTester.App.ViewModels;

public partial class WizardStepItem : ObservableObject
{
    public WizardStepItem(string id, string title, int weight, int priority, QuickTestRoundKind kind, string? deviceTarget, string pendingSummary, string stepLabel)
    {
        Id = id;
        _title = title;
        Weight = weight;
        Priority = priority;
        Kind = kind;
        DeviceTarget = deviceTarget;
        _summary = pendingSummary;
        _stepNumberLabel = stepLabel;
    }

    public string Id { get; }
    public int Weight { get; }
    public int Priority { get; }
    public QuickTestRoundKind Kind { get; }
    public bool IsCoreAutoScan => Priority <= 3;
    public string KindLabel => IsCoreAutoScan ? "Automatic" : "Interactive";
    public string? DeviceTarget { get; }

    [ObservableProperty] private string _title;
    [ObservableProperty] private string _stepNumberLabel;
    [ObservableProperty] private TestStatus _status = TestStatus.Pending;
    [ObservableProperty] private string _summary;
}

public partial class QuickTestViewModel : ObservableObject
{
    private const int QuickKeyTargetCount = 6;

    private readonly HardwareService _hardwareService;
    private readonly AntiFakeService _antiFakeService;
    private readonly StorageHealthService _storageService;
    private readonly BatteryService _batteryService;
    private readonly UsbConnectivityService _usbService;
    private readonly AudioCameraService _audioService;
    private readonly QuickTestEngine _engine;
    private readonly HistoryReportService _historyService;
    private readonly TestResultsStore _store;
    private readonly LocalizationService _loc;
    private readonly HashSet<string> _quickPressedKeys = new(StringComparer.OrdinalIgnoreCase);

    public event Action<string>? NavigateToDeviceRequested;
    public event Action<Action<TestStatus?>>? LaunchExpressDisplayRequested;

    [ObservableProperty] private bool _isRunningAuto;
    [ObservableProperty] private int _currentScore = 100;
    [ObservableProperty] private int _checkedCount;
    [ObservableProperty] private bool _isAllCompleted;
    [ObservableProperty] private double _completionPercent;
    [ObservableProperty] private string _verdictText = "";
    [ObservableProperty] private string _bannerTitle = "Not Tested Yet";
    [ObservableProperty] private string _bannerSubtitle = "Click 'Run Auto Checks' to scan core hardware, drive health, and battery first.";
    [ObservableProperty] private TestStatus _bannerStatus = TestStatus.Pending;
    [ObservableProperty] private VerdictBand _verdictBand = VerdictBand.Good;

    // Advanced Options Popover (hidden behind Gear icon in header)
    [ObservableProperty] private bool _isAdvancedOpen;
    [ObservableProperty] private bool _enableAcousticLoopback = true;
    [ObservableProperty] private bool _stopOnCriticalFailure = true;
    [ObservableProperty] private string _hybridQueueStatus = "Click 'Run Auto Checks' to run automated scans and step through interactive checks.";
    [ObservableProperty] private bool _hasCriticalAbort;
    [ObservableProperty] private string _criticalAbortMessage = "";

    // Guided Interactive Modal/Panel (Group 2: P4–P10)
    [ObservableProperty] private string _activeInteractiveStepId = "";
    [ObservableProperty] private string _activeInteractiveTitle = "";
    [ObservableProperty] private string _activeInteractivePrompt = "";
    [ObservableProperty] private string _activeConfirmYesLabel = "Yes, Working";
    [ObservableProperty] private string _activeConfirmNoLabel = "No / Issue Found";
    [ObservableProperty] private bool _quickTouchMoved;
    [ObservableProperty] private bool _quickTouchClicked;
    [ObservableProperty] private bool _quickTouchScrolled;
    [ObservableProperty] private int _quickKeysCount;
    [ObservableProperty] private string _quickKeyLastLabel = "";

    [ObservableProperty] private string _titleText = "";
    [ObservableProperty] private string _subtitleText = "";
    [ObservableProperty] private string _runAutoLabel = "";
    [ObservableProperty] private string _saveLabel = "";
    [ObservableProperty] private string _passLabel = "";
    [ObservableProperty] private string _failLabel = "";
    [ObservableProperty] private string _skipLabel = "";
    [ObservableProperty] private string _openTestLabel = "";
    [ObservableProperty] private string _verifyLabel = "";
    [ObservableProperty] private string _quickKeysSummaryText = "";

    public ObservableCollection<WizardStepItem> Steps { get; } = new();
    public ObservableCollection<WizardStepItem> AutomatedSteps { get; } = new();
    public ObservableCollection<WizardStepItem> InteractiveSteps { get; } = new();

    public QuickTestViewModel(
        HardwareService hardwareService,
        AntiFakeService antiFakeService,
        StorageHealthService storageService,
        BatteryService batteryService,
        UsbConnectivityService usbService,
        QuickTestEngine engine,
        HistoryReportService historyService,
        TestResultsStore store,
        LocalizationService loc,
        AudioCameraService? audioService = null)
    {
        _hardwareService = hardwareService;
        _antiFakeService = antiFakeService;
        _storageService = storageService;
        _batteryService = batteryService;
        _usbService = usbService;
        _engine = engine;
        _historyService = historyService;
        _store = store;
        _loc = loc;
        _audioService = audioService ?? new AudioCameraService();

        RefreshLabels();
        BuildSteps();
        _store.ResultsChanged += (_, _) => SyncFromStore();
        _loc.LanguageChanged += RefreshLabels;
    }

    private void RefreshLabels()
    {
        TitleText = _loc.Get("QuickTest.Title");
        SubtitleText = _loc.Get("QuickTest.Subtitle");
        RunAutoLabel = _loc.Get("QuickTest.RunAuto");
        SaveLabel = _loc.Get("Report.SaveSession");
        PassLabel = _loc.Get("QuickTest.Pass");
        FailLabel = _loc.Get("QuickTest.Fail");
        SkipLabel = _loc.Get("QuickTest.Skip");
        OpenTestLabel = _loc.Get("QuickTest.OpenFullTest");
        VerifyLabel = _loc.Get("QuickTest.Verify");
        QuickKeysSummaryText = _loc.Format("QuickTest.VerifiedKeysFmt", QuickKeysCount);

        foreach (var step in Steps)
        {
            step.Title = _loc.Get($"QuickTest.Step.{step.Id}");
            step.StepNumberLabel = _loc.Format("QuickTest.StepLabel", step.Priority);
            if (step.Status == TestStatus.Pending && _store.Get(step.Id) is null)
                step.Summary = _loc.Get("QuickTest.WaitingToRun");
        }

        if (!string.IsNullOrEmpty(ActiveInteractiveStepId))
        {
            var activeStep = Steps.FirstOrDefault(s => s.Id == ActiveInteractiveStepId);
            if (activeStep is not null)
                SetGuidedPrompt(activeStep.Id, activeStep.Title, activeStep.Priority);
        }

        SyncFromStore();
    }

    private void BuildSteps()
    {
        Steps.Clear();
        AutomatedSteps.Clear();
        InteractiveSteps.Clear();

        string pendingText = _loc.Get("QuickTest.WaitingToRun");
        var queue = QuickTestEngine.BuildRoundQueue();
        while (queue.TryDequeue(out var round, out _))
        {
            string? target = round.StepId switch
            {
                "display" => "Display",
                "keyboard" => "Keyboard",
                "touchpad" => "Touchpad",
                "speaker" => "Audio",
                "microphone" => "Audio",
                "camera" => "Camera",
                "connectivity" => "Connectivity",
                _ => null
            };
            string localizedTitle = _loc.Get($"QuickTest.Step.{round.StepId}");
            string stepLabel = _loc.Format("QuickTest.StepLabel", round.Priority);
            var item = new WizardStepItem(round.StepId, localizedTitle, round.Weight, round.Priority, round.Kind, target, pendingText, stepLabel);
            Steps.Add(item);
            if (item.IsCoreAutoScan)
                AutomatedSteps.Add(item);
            else
                InteractiveSteps.Add(item);
        }
        SyncFromStore();
    }

    [RelayCommand]
    private void ToggleAdvancedOptions() => IsAdvancedOpen = !IsAdvancedOpen;

    [RelayCommand]
    private void OpenInteractivePrompt(WizardStepItem? step)
    {
        if (step is null || step.IsCoreAutoScan) return;
        SetGuidedPrompt(step.Id, step.Title, step.Priority);
    }

    [RelayCommand]
    private void CloseInteractivePrompt()
    {
        ActiveInteractiveStepId = "";
        ActiveInteractiveTitle = "";
        ActiveInteractivePrompt = "";
    }

    [RelayCommand]
    private Task PlayQuickSpeakerToneAsync() => Task.Run(() => _audioService.PlayStereoTest(true, true, 440));

    [RelayCommand]
    private async Task RunAutoChecksAsync()
    {
        IsAdvancedOpen = false;
        await RunPriorityQueueAsync(bypassAbortStop: false);
    }

    [RelayCommand]
    private async Task ContinueAfterAbortAsync()
    {
        HasCriticalAbort = false;
        CriticalAbortMessage = "";
        await RunPriorityQueueAsync(bypassAbortStop: true);
    }

    private async Task RunPriorityQueueAsync(bool bypassAbortStop)
    {
        if (IsRunningAuto) return;
        IsRunningAuto = true;
        if (!bypassAbortStop)
        {
            HasCriticalAbort = false;
            CriticalAbortMessage = "";
            ResetInlineMicroInputs();
        }

        try
        {
            var queue = QuickTestEngine.BuildRoundQueue();
            HardwareReport? hwSnapshot = null;
            AntiFakeReport? antiFakeSnapshot = null;
            AcousticLoopbackResult? audioLoopback = null;

            Task<IReadOnlyList<string>>? camerasTask = null;
            Task<IReadOnlyList<DriverIssueDetails>>? pnpIssuesTask = null;

            while (queue.TryDequeue(out var round, out _))
            {
                if (bypassAbortStop && _store.Get(round.StepId) is { Status: not TestStatus.Pending })
                    continue;

                if (round.Kind == QuickTestRoundKind.Interactive)
                {
                    await PrecheckInteractiveDriverAsync(round.StepId, pnpIssuesTask);
                    continue;
                }

                string localizedStepTitle = _loc.Get($"QuickTest.Step.{round.StepId}");
                string scanningText = _loc.Format("QuickTest.ScanningStepFmt", localizedStepTitle);
                MarkRunning(round.StepId, scanningText);
                HybridQueueStatus = scanningText;

                if (round.StepId == "hardware")
                {
                    var hwTask = _hardwareService.ScanHardwareAsync();
                    var afTask = _antiFakeService.ScanForSpoofingAsync();
                    camerasTask ??= _audioService.EnumerateCamerasAsync();
                    pnpIssuesTask ??= new SystemAuditService().ScanDriverIssuesAsync();

                    await Task.WhenAll(hwTask, afTask);
                    hwSnapshot = hwTask.Result;
                    antiFakeSnapshot = afTask.Result;

                    var hwStatus = antiFakeSnapshot.IsClean
                        ? TestStatus.Passed
                        : antiFakeSnapshot.OverallRisk == SpoofingRisk.High
                            ? TestStatus.Failed
                            : TestStatus.Warning;

                    string hwMsg = antiFakeSnapshot.IsClean
                        ? _loc.Format("QuickTest.HwVerifiedFmt", hwSnapshot.Summary.CpuName, hwSnapshot.Summary.RamSummary)
                        : _loc.Format("QuickTest.HwRiskFmt", hwSnapshot.Summary.CpuName, antiFakeSnapshot.OverallRisk);

                    _store.Upsert("hardware", localizedStepTitle, "Core", hwStatus, hwMsg);

                    if (hwStatus == TestStatus.Failed && StopOnCriticalFailure && !bypassAbortStop)
                    {
                        HasCriticalAbort = true;
                        CriticalAbortMessage = _loc.Format("QuickTest.HwMismatchAbortFmt", hwMsg);
                        break;
                    }
                }
                else if (round.StepId == "storage")
                {
                    var drives = hwSnapshot?.Drives ?? await _storageService.GetDrivesAsync();
                    bool smartRisk = drives.Any(d => d.SmartFailurePredicted == true || d.HealthStatus == "Unhealthy");
                    bool mislabeledSsd = antiFakeSnapshot?.Indicators.Any(i => i.Category.Equals("Storage", StringComparison.OrdinalIgnoreCase)) == true;

                    var stStatus = (drives.Count == 0 || smartRisk || mislabeledSsd)
                        ? TestStatus.Failed
                        : TestStatus.Passed;

                    string stMsg = smartRisk
                        ? _loc.Get("QuickTest.StorageSmartFail")
                        : mislabeledSsd
                            ? _loc.Get("QuickTest.StorageFakeSsd")
                            : drives.Count == 0
                                ? _loc.Get("QuickTest.StorageNone")
                                : _loc.Format("QuickTest.StorageHealthyFmt", drives.Count);

                    _store.Upsert("storage", localizedStepTitle, "Storage", stStatus, stMsg);

                    if (stStatus == TestStatus.Failed && StopOnCriticalFailure && !bypassAbortStop)
                    {
                        HasCriticalAbort = true;
                        CriticalAbortMessage = _loc.Format("QuickTest.StorageAbortFmt", stMsg);
                        break;
                    }
                }
                else if (round.StepId == "battery")
                {
                    var bat = hwSnapshot?.Battery ?? await _batteryService.GetBatteryInfoAsync();
                    var batStatus = !bat.HasBattery
                        ? TestStatus.Passed
                        : bat.HealthPercent is > 0 and < 40
                            ? TestStatus.Failed
                            : bat.HealthPercent is > 0 and < 75
                                ? TestStatus.Warning
                                : TestStatus.Passed;

                    string batMsg = !bat.HasBattery
                        ? _loc.Get("Battery.NoInternal")
                        : _loc.Format("Battery.SummaryNoCyclesFmt", bat.HealthPercent, bat.FullChargedCapacityMwh, bat.DesignedCapacityMwh);

                    _store.Upsert("battery", localizedStepTitle, "Power", batStatus, batMsg);
                }
                else if (round.StepId == "connectivity")
                {
                    var usbTask = _usbService.ScanUsbAsync();
                    var btTask = _usbService.ScanBluetoothAsync();
                    var wifiTask = _usbService.ScanWifiAsync();
                    await Task.WhenAll(usbTask, btTask, wifiTask);

                    var (ctrls, devs) = usbTask.Result;
                    var bt = btTask.Result;
                    var (wifiAdapters, wifiNetworks) = wifiTask.Result;

                    var connStatus = ctrls.Count == 0
                        ? TestStatus.Failed
                        : wifiAdapters.Count == 0 && !bt.HasRadio
                            ? TestStatus.Warning
                            : TestStatus.Passed;

                    string btLabel = bt.HasRadio ? _loc.Get("QuickTest.ConnBtOk") : _loc.Get("QuickTest.ConnBtUnavailable");
                    _store.Upsert("connectivity", localizedStepTitle, "Connectivity", connStatus,
                        _loc.Format("QuickTest.ConnSummaryFmt", ctrls.Count, devs.Count, wifiNetworks.Count, btLabel));
                }
                else if (round.StepId == "camera")
                {
                    var cams = camsOrEmpty(await (camerasTask ?? _audioService.EnumerateCamerasAsync()));
                    var issues = await (pnpIssuesTask ?? Task.FromResult<IReadOnlyList<DriverIssueDetails>>([]));
                    bool camDriverErr = issues.Any(i => i.PnpClass.Equals("Camera", StringComparison.OrdinalIgnoreCase)
                                                     || i.PnpClass.Equals("Image", StringComparison.OrdinalIgnoreCase));

                    var camStatus = camDriverErr
                        ? TestStatus.Failed
                        : cams.Count > 0
                            ? TestStatus.Passed
                            : TestStatus.Warning;

                    string camMsg = camDriverErr
                        ? _loc.Get("QuickTest.CamDriverError")
                        : cams.Count > 0
                            ? _loc.Format("QuickTest.CamDetectedFmt", cams[0])
                            : _loc.Get("QuickTest.CamNone");

                    _store.Upsert("camera", localizedStepTitle, "Input", camStatus, camMsg);
                }
                else if (round.StepId is "speaker" or "microphone")
                {
                    if (round.StepId == "speaker")
                    {
                        if (EnableAcousticLoopback)
                        {
                            using var audioCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                            try
                            {
                                audioLoopback = await _audioService.RunAcousticLoopbackTestAsync(ct: audioCts.Token);
                            }
                            catch (OperationCanceledException)
                            {
                                var devs = await Task.Run(() => _audioService.GetAudioDevices());
                                audioLoopback = new AcousticLoopbackResult(
                                    devs.OutputDeviceCount > 0,
                                    devs.InputDeviceCount > 0,
                                    0,
                                    false,
                                    _loc.Get("QuickTest.AudioClickPlay"));
                            }
                            catch (Exception ex)
                            {
                                var devs = await Task.Run(() => _audioService.GetAudioDevices());
                                audioLoopback = new AcousticLoopbackResult(
                                    devs.OutputDeviceCount > 0,
                                    devs.InputDeviceCount > 0,
                                    0,
                                    false,
                                    _loc.Format("QuickTest.AudioProbeSkippedFmt", ex.Message));
                            }
                        }
                        else
                        {
                            var devs = await Task.Run(() => _audioService.GetAudioDevices());
                            audioLoopback = BuildDeviceOnlyAudioResult(devs);
                        }

                        var spkStatus = !audioLoopback.OutputPresent
                            ? TestStatus.Failed
                            : audioLoopback.LoopbackDetected
                                ? TestStatus.Passed
                                : TestStatus.Pending;

                        string spkMsg = !audioLoopback.OutputPresent
                            ? _loc.Get("QuickTest.AudioNoSpeaker")
                            : string.IsNullOrWhiteSpace(audioLoopback.Summary)
                                ? _loc.Get("QuickTest.AudioSpeakerReady")
                                : audioLoopback.Summary;

                        _store.Upsert("speaker", _loc.Get("QuickTest.Step.speaker"), "Audio", spkStatus, spkMsg);
                    }
                    else
                    {
                        audioLoopback ??= BuildDeviceOnlyAudioResult(await Task.Run(() => _audioService.GetAudioDevices()));
                        var micStatus = !audioLoopback.InputPresent
                            ? TestStatus.Failed
                            : audioLoopback.LoopbackDetected
                                ? TestStatus.Passed
                                : TestStatus.Pending;

                        string micMsg = !audioLoopback.InputPresent
                            ? _loc.Get("QuickTest.AudioNoMic")
                            : audioLoopback.LoopbackDetected
                                ? audioLoopback.Summary
                                : _loc.Get("QuickTest.AudioMicReady");

                        _store.Upsert("microphone", _loc.Get("QuickTest.Step.microphone"), "Audio", micStatus, micMsg);
                    }
                }
            }

            if (!HasCriticalAbort)
                AdvanceInteractiveQueue();
            else
                HybridQueueStatus = CriticalAbortMessage;
        }
        finally
        {
            IsRunningAuto = false;
            SyncFromStore();
        }

        static IReadOnlyList<string> camsOrEmpty(IReadOnlyList<string>? list) => list ?? [];
    }

    private async Task PrecheckInteractiveDriverAsync(string stepId, Task<IReadOnlyList<DriverIssueDetails>>? issuesTask)
    {
        if (issuesTask is not null)
        {
            var issues = await issuesTask;
            string? targetPnp = stepId switch
            {
                "keyboard" => "Keyboard",
                "touchpad" => "Mouse",
                "display" => "Monitor",
                _ => null
            };
            if (targetPnp is not null && issues.Any(i => i.PnpClass.Equals(targetPnp, StringComparison.OrdinalIgnoreCase)))
            {
                string label = Steps.FirstOrDefault(s => s.Id == stepId)?.Title ?? _loc.Get($"QuickTest.Step.{stepId}");
                _store.Upsert(stepId, label, "Input", TestStatus.Failed, _loc.Format("QuickTest.DriverErrorFmt", targetPnp));
                return;
            }
        }

        if (stepId == "keyboard")
        {
            var stuck = FindCurrentlyPressedNonModifierKeys();
            if (stuck.Count > 0)
            {
                string label = Steps.FirstOrDefault(s => s.Id == "keyboard")?.Title ?? _loc.Get("QuickTest.Step.keyboard");
                _store.Upsert("keyboard", label, "Input", TestStatus.Failed, _loc.Format("QuickTest.StuckKeyFmt", string.Join(", ", stuck)));
            }
        }
    }

    private static List<string> FindCurrentlyPressedNonModifierKeys()
    {
        var stuck = new List<string>();
        try
        {
            if (System.Windows.Application.Current is null) return stuck;
            for (Key k = Key.Back; k <= Key.OemQuotes; k++)
            {
                if (k is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt)
                    continue;
                if (Keyboard.IsKeyDown(k))
                    stuck.Add(k.ToString());
            }
        }
        catch { }
        return stuck;
    }

    private AcousticLoopbackResult BuildDeviceOnlyAudioResult(AudioDeviceSummary summary) =>
        new(summary.OutputDeviceCount > 0, summary.InputDeviceCount > 0, 0, false,
            summary.OutputDeviceCount > 0 && summary.InputDeviceCount > 0
                ? _loc.Get("QuickTest.AudioDetectedManual")
                : _loc.Get("QuickTest.AudioMissing"));

    private void MarkRunning(string stepId, string message)
    {
        var step = Steps.FirstOrDefault(s => s.Id == stepId);
        if (step is not null)
        {
            step.Status = TestStatus.Running;
            step.Summary = message;
        }
    }

    public void RecordQuickTouchpadActivity(bool moved, bool clicked, bool scrolled)
    {
        if (ActiveInteractiveStepId != "touchpad") return;
        if (moved) QuickTouchMoved = true;
        if (clicked) QuickTouchClicked = true;
        if (scrolled) QuickTouchScrolled = true;

        if (QuickTouchMoved && QuickTouchClicked && QuickTouchScrolled)
        {
            _store.Upsert("touchpad", _loc.Get("QuickTest.Step.touchpad"), "Input", TestStatus.Passed,
                _loc.Get("QuickTest.TouchpadAutoPass"));
        }
    }

    public void RecordQuickKeyPress(string keyCode)
    {
        if (ActiveInteractiveStepId != "keyboard" || string.IsNullOrWhiteSpace(keyCode)) return;
        _quickPressedKeys.Add(keyCode);
        QuickKeysCount = _quickPressedKeys.Count;
        QuickKeysSummaryText = _loc.Format("QuickTest.VerifiedKeysFmt", QuickKeysCount);
        QuickKeyLastLabel = _loc.Format("QuickTest.CapturedKeyFmt", QuickKeysCount, QuickKeyTargetCount, keyCode);

        if (QuickKeysCount >= QuickKeyTargetCount)
        {
            _store.Upsert("keyboard", _loc.Get("QuickTest.Step.keyboard"), "Input", TestStatus.Passed,
                _loc.Format("QuickTest.KeyboardAutoPassFmt", QuickKeysCount));
        }
    }

    [RelayCommand]
    private void OpenFullKeyboardTest() => NavigateToDeviceRequested?.Invoke("Keyboard");

    [RelayCommand]
    private void LaunchExpressDisplay()
    {
        LaunchExpressDisplayRequested?.Invoke(verdict =>
        {
            if (verdict is { } status)
            {
                _store.Upsert("display", _loc.Get("QuickTest.Step.display"), "Display", status,
                    status == TestStatus.Passed ? _loc.Get("QuickTest.ConfirmedWorking") : _loc.Get("QuickTest.IssueReported"));
            }
        });
    }

    private void ResetInlineMicroInputs()
    {
        QuickTouchMoved = false;
        QuickTouchClicked = false;
        QuickTouchScrolled = false;
        _quickPressedKeys.Clear();
        QuickKeysCount = 0;
        QuickKeysSummaryText = _loc.Format("QuickTest.VerifiedKeysFmt", 0);
        QuickKeyLastLabel = "";
    }

    private void SetGuidedPrompt(string stepId, string title, int priority)
    {
        ActiveInteractiveStepId = stepId;
        ActiveInteractiveTitle = _loc.Format("QuickTest.StepHeaderFmt", priority, title);
        ActiveInteractivePrompt = stepId == "keyboard"
            ? _loc.Format("QuickTest.Prompt.keyboard", QuickKeyTargetCount)
            : _loc.Get($"QuickTest.Prompt.{stepId}");
        ActiveConfirmYesLabel = _loc.Get($"QuickTest.Yes.{stepId}");
        ActiveConfirmNoLabel = _loc.Get($"QuickTest.No.{stepId}");
    }

    private void AdvanceInteractiveQueue()
    {
        var interactiveQueue = QuickTestEngine.BuildRoundQueue(
            QuickTestEngine.DefaultHybridRounds.Where(r => r.Kind == QuickTestRoundKind.Interactive));

        while (interactiveQueue.TryDequeue(out var next, out _))
        {
            var existing = _store.Get(next.StepId);
            if (existing is null || existing.Status == TestStatus.Pending)
            {
                string localizedNextTitle = _loc.Get($"QuickTest.Step.{next.StepId}");
                SetGuidedPrompt(next.StepId, localizedNextTitle, next.Priority);
                HybridQueueStatus = _loc.Format("QuickTest.ReadyForStepFmt", next.Priority, localizedNextTitle);
                return;
            }
        }

        ActiveInteractiveStepId = "";
        ActiveInteractiveTitle = "";
        ActiveInteractivePrompt = "";
        if (!HasCriticalAbort && CheckedCount > 0)
            HybridQueueStatus = _loc.Format("QuickTest.AllFinishedFmt", CheckedCount, Steps.Count);
    }

    [RelayCommand]
    private void SetStepStatus(string spec)
    {
        var parts = spec.Split('|');
        if (parts.Length < 2) return;
        string id = parts[0];
        var status = parts[1] switch
        {
            "Pass" => TestStatus.Passed,
            "Fail" => TestStatus.Failed,
            _ => TestStatus.Skipped
        };
        var step = Steps.FirstOrDefault(s => s.Id == id);
        if (step is null) return;
        string summary = status switch
        {
            TestStatus.Passed => _loc.Get("QuickTest.ConfirmedWorking"),
            TestStatus.Failed => _loc.Get("QuickTest.IssueReported"),
            _ => _loc.Get("Status.Skipped")
        };
        _store.Upsert(id, step.Title, "QuickTest", status, summary);
    }

    [RelayCommand]
    private void OpenDeviceTest(WizardStepItem step)
    {
        if (!string.IsNullOrEmpty(step.DeviceTarget))
            NavigateToDeviceRequested?.Invoke(step.DeviceTarget);
    }

    [RelayCommand]
    private async Task SaveQuickSessionAsync()
    {
        var hw = await _hardwareService.ScanHardwareAsync();
        var (score, verdict, deductions) = _engine.Evaluate(_store.Results);
        var session = new QuickTestSession(
            Guid.NewGuid().ToString("N")[..8],
            DateTimeOffset.Now,
            $"{hw.Summary.Manufacturer} {hw.Summary.Model}".Trim(),
            hw.Summary.CpuName,
            hw.Summary.RamSummary,
            hw.Summary.StorageSummary,
            score,
            verdict,
            _store.Results.ToList(),
            deductions,
            _loc.Get("QuickTest.SessionDefaultNote"));
        await _historyService.SaveSessionAsync(session);
        BannerSubtitle = _loc.Format("QuickTest.SavedSessionFmt", session.Id);
    }

    private void SyncFromStore()
    {
        int done = 0;
        bool hasCriticalFail = false;

        foreach (var step in Steps)
        {
            var r = _store.Get(step.Id);
            if (r is not null)
            {
                step.Status = r.Status;
                step.Summary = r.Summary;
                if (r.Status is not TestStatus.Pending and not TestStatus.Running)
                {
                    done++;
                    if (r.Status == TestStatus.Failed && step.Id is "hardware" or "storage" or "display")
                        hasCriticalFail = true;
                }
            }
        }

        CheckedCount = done;
        IsAllCompleted = Steps.Count > 0 && done >= Steps.Count;
        CompletionPercent = Steps.Count > 0 ? done * 100.0 / Steps.Count : 0;

        var (score, verdict, _) = _engine.Evaluate(_store.Results);
        CurrentScore = score;
        VerdictBand = verdict;
        VerdictText = verdict switch
        {
            VerdictBand.Good => _loc.Get("Verdict.Good"),
            VerdictBand.ConsiderCarefully => _loc.Get("Verdict.Consider"),
            _ => _loc.Get("Verdict.DoNotBuy")
        };

        // Strict v2.0 rule: NEVER display "100 / 100 — Good" prematurely when < 10/10 tests completed
        if (done == 0)
        {
            BannerTitle = _loc.Get("Verdict.NotTested");
            BannerSubtitle = _loc.Get("QuickTest.BannerNotTestedSub");
            BannerStatus = TestStatus.Pending;
        }
        else if (!IsAllCompleted)
        {
            BannerTitle = _loc.Format("Dashboard.HeroInProgressTitle", done, Steps.Count);
            BannerSubtitle = hasCriticalFail
                ? _loc.Get("QuickTest.BannerInProgressIssueSub")
                : _loc.Format("QuickTest.BannerInProgressSub", Steps.Count);
            BannerStatus = hasCriticalFail ? TestStatus.Failed : TestStatus.Running;
        }
        else
        {
            BannerTitle = VerdictText;
            BannerSubtitle = _loc.Format("QuickTest.BannerCompletedSub", Steps.Count, CurrentScore);
            BannerStatus = verdict switch
            {
                VerdictBand.Good => TestStatus.Passed,
                VerdictBand.ConsiderCarefully => TestStatus.Warning,
                _ => TestStatus.Failed
            };
        }

        if (!IsRunningAuto && !string.IsNullOrEmpty(ActiveInteractiveStepId))
            AdvanceInteractiveQueue();
    }
}
