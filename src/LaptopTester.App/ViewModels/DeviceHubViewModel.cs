using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LaptopTester.Core.Localization;
using LaptopTester.Core.Models;
using LaptopTester.Core.Services;

namespace LaptopTester.App.ViewModels;

public partial class KeyTileState : ObservableObject
{
    public KeyTileState(string code, string label, double x, double y, double width, double height = 46)
    {
        Code = code;
        Label = label;
        X = x;
        Y = y;
        Width = width;
        Height = height;
        KeyValue = Enum.TryParse<Key>(code, true, out var parsed) ? parsed : null;
    }

    public string Code { get; }
    public string Label { get; }
    public double X { get; }
    public double Y { get; }
    public double Width { get; }
    public double Height { get; }
    public Key? KeyValue { get; }
    [ObservableProperty] private bool _isPressed;
    [ObservableProperty] private bool _isTested;
}

public partial class DeviceHubViewModel : ObservableObject, IDisposable
{
    private readonly UsbConnectivityService _usbService;
    private readonly AudioCameraService _audioService;
    private readonly WindowsCameraCaptureService _cameraCapture;
    private readonly BatteryService _batteryService;
    private readonly TestResultsStore _store;
    private readonly LocalizationService _loc;
    private readonly EventHandler<string> _usbTopologyHandler;
    private readonly EventHandler<double> _micLevelHandler;
    private readonly EventHandler<CameraFrameData> _cameraFrameHandler;
    private readonly EventHandler<string> _cameraErrorHandler;
    private double _latestMicLevel;
    private int _micDispatchQueued;
    private CameraFrameData? _latestCameraFrame;
    private int _cameraDispatchQueued;
    private int _selectedCameraIndex;
    private string? _activeCameraName;
    private int _activeCameraWidth;
    private int _activeCameraHeight;
    private BluetoothDetails? _lastBluetooth;
    private BatteryDetails? _lastChargerBattery;

    private static readonly string[] SequentialOrder =
    [
        "Keyboard", "Display", "Touchpad", "Audio", "USB", "Connectivity", "Camera", "Charger", "Physical"
    ];

    [ObservableProperty] private string _activeSection = "Hub";
    [ObservableProperty] private bool _isSequentialRun;
    [ObservableProperty] private string _sequentialStepLabel = "";
    [ObservableProperty] private string _sequentialNextLabel = "Next Test →";

    // Immediate live status badges per device test
    [ObservableProperty] private TestStatus _keyboardStatus = TestStatus.Pending;
    [ObservableProperty] private TestStatus _displayStatus = TestStatus.Pending;
    [ObservableProperty] private TestStatus _touchpadStatus = TestStatus.Pending;
    [ObservableProperty] private TestStatus _speakerStatus = TestStatus.Pending;
    [ObservableProperty] private TestStatus _microphoneStatus = TestStatus.Pending;
    [ObservableProperty] private TestStatus _audioHubStatus = TestStatus.Pending;
    [ObservableProperty] private TestStatus _usbStatus = TestStatus.Pending;
    [ObservableProperty] private TestStatus _connectivityStatus = TestStatus.Pending;
    [ObservableProperty] private TestStatus _cameraStatus = TestStatus.Pending;
    [ObservableProperty] private TestStatus _chargerStatus = TestStatus.Pending;
    [ObservableProperty] private TestStatus _physicalStatus = TestStatus.Pending;

    // Keyboard
    [ObservableProperty] private string _lastKeyText = "Press any key on your keyboard to test it...";
    [ObservableProperty] private int _testedKeyCount;
    [ObservableProperty] private int _totalKeyCount;
    public ObservableCollection<ObservableCollection<KeyTileState>> KeyboardRows { get; } = new();
    public ObservableCollection<KeyTileState> KeyboardKeys { get; } = new();

    // Display
    [ObservableProperty] private string _displaySummary = "Full-screen color and grid checks to spot dead pixels, color tints, or light bleed";
    public ObservableCollection<DisplayDetails> Displays { get; } = new();
    public event Action<string>? LaunchDisplayFullScreenRequested;

    // Touchpad
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(LeftClicksDisplay))] private int _leftClicks;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(RightClicksDisplay))] private int _rightClicks;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(MiddleClicksDisplay))] private int _middleClicks;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(WheelEventsDisplay))] private int _wheelEvents;

    public string LeftClicksDisplay => _loc.Format("Devices.Touchpad.LeftClick", LeftClicks);
    public string RightClicksDisplay => _loc.Format("Devices.Touchpad.RightClick", RightClicks);
    public string MiddleClicksDisplay => _loc.Format("Devices.Touchpad.MiddleClick", MiddleClicks);
    public string WheelEventsDisplay => _loc.Format("Devices.Touchpad.Scroll", WheelEvents);

    // Speaker, Mic & Live Camera Preview
    [ObservableProperty] private string _audioSummary = "";
    [ObservableProperty] private bool _isRecordingMic;
    [ObservableProperty] private string _micButtonText = "Start Recording";
    [ObservableProperty] private double _micLevelPercent;
    [ObservableProperty] private bool _hasRecordedAudio;
    public ObservableCollection<string> DetectedCameras { get; } = new();
    public ObservableCollection<CameraDeviceInfo> AvailableVideoDevices { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCameraPermissionPromptVisible))]
    [NotifyPropertyChangedFor(nameof(IsCameraPermissionDenied))]
    [NotifyPropertyChangedFor(nameof(IsCameraPermissionGranted))]
    private string _cameraPermissionState = "Prompt"; // Prompt | Granted | Denied

    [ObservableProperty] private bool _isCameraStreaming;
    [ObservableProperty] private bool _isCameraPrivacyBlocked;
    [ObservableProperty] private bool _hasMultipleCameras;
    [ObservableProperty] private string _cameraStatusText = "";
    [ObservableProperty] private WriteableBitmap? _cameraPreviewFrame;

    public bool IsCameraPermissionPromptVisible => CameraPermissionState == "Prompt";
    public bool IsCameraPermissionDenied => CameraPermissionState == "Denied";
    public bool IsCameraPermissionGranted => CameraPermissionState == "Granted";

    // USB & Connectivity
    [ObservableProperty] private string _usbWatcherLog = "Plug or unplug a USB device into each port to confirm Windows detects it";
    [ObservableProperty] private string _bluetoothSummary = "Not scanned yet";
    public ObservableCollection<UsbControllerDetails> UsbControllers { get; } = new();
    public ObservableCollection<UsbDeviceDetails> UsbDevices { get; } = new();
    public ObservableCollection<WifiNetworkSummary> WifiNetworks { get; } = new();

    // Charger & Physical
    [ObservableProperty] private string _chargerSummary = "Not checked yet";
    public ObservableCollection<ChecklistToggleItem> PhysicalChecklist { get; } = new();

    public DeviceHubViewModel(
        UsbConnectivityService usbService,
        AudioCameraService audioService,
        BatteryService batteryService,
        TestResultsStore store,
        LocalizationService loc,
        WindowsCameraCaptureService? cameraCapture = null)
    {
        _usbService = usbService;
        _audioService = audioService;
        _cameraCapture = cameraCapture ?? new WindowsCameraCaptureService();
        _batteryService = batteryService;
        _store = store;
        _loc = loc;

        _usbTopologyHandler = (_, msg) =>
        {
            var disp = Application.Current?.Dispatcher;
            if (disp is null || disp.HasShutdownStarted || disp.HasShutdownFinished) return;
            disp.BeginInvoke(DispatcherPriority.Background, () =>
            {
                UsbWatcherLog = $"{DateTime.Now:HH:mm:ss} — {msg}";
                _ = ScanUsbAsync();
            });
        };
        _usbService.UsbTopologyChanged += _usbTopologyHandler;

        _micLevelHandler = (_, lvl) =>
        {
            Volatile.Write(ref _latestMicLevel, Math.Round(lvl * 100.0, 1));
            var disp = Application.Current?.Dispatcher;
            if (disp is null || disp.HasShutdownStarted || disp.HasShutdownFinished) return;
            if (Interlocked.CompareExchange(ref _micDispatchQueued, 1, 0) != 0) return;
            disp.BeginInvoke(DispatcherPriority.Background, () =>
            {
                Interlocked.Exchange(ref _micDispatchQueued, 0);
                MicLevelPercent = Volatile.Read(ref _latestMicLevel);
            });
        };
        _audioService.MicrophoneLevelMeasured += _micLevelHandler;

        _cameraFrameHandler = (_, frame) =>
        {
            Volatile.Write(ref _latestCameraFrame, frame);
            var disp = Application.Current?.Dispatcher;
            if (disp is null || disp.HasShutdownStarted || disp.HasShutdownFinished) return;
            if (Interlocked.CompareExchange(ref _cameraDispatchQueued, 1, 0) != 0) return;
            disp.BeginInvoke(DispatcherPriority.Render, () =>
            {
                Interlocked.Exchange(ref _cameraDispatchQueued, 0);
                var next = Volatile.Read(ref _latestCameraFrame);
                if (next is null || !IsCameraStreaming) return;
                RenderCameraFrameOnUiThread(next);
            });
        };
        _cameraCapture.FrameCaptured += _cameraFrameHandler;

        _cameraErrorHandler = (_, err) =>
        {
            var disp = Application.Current?.Dispatcher;
            if (disp is null || disp.HasShutdownStarted || disp.HasShutdownFinished) return;
            disp.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                IsCameraStreaming = false;
                CameraStatusText = _loc.Format("Devices.Camera.StatusErrorFmt", err);
            });
        };
        _cameraCapture.CaptureError += _cameraErrorHandler;

        _store.ResultsChanged += (_, _) => SyncStatusesFromStore();
        _loc.LanguageChanged += RefreshLabels;

        InitKeyboardRows();
        InitPhysicalChecklist();
        RefreshLabels();
        SyncStatusesFromStore();
    }

    private void SyncStatusesFromStore()
    {
        KeyboardStatus = _store.Get("keyboard")?.Status ?? TestStatus.Pending;
        DisplayStatus = _store.Get("display")?.Status ?? TestStatus.Pending;
        TouchpadStatus = _store.Get("touchpad")?.Status ?? TestStatus.Pending;
        SpeakerStatus = _store.Get("speaker")?.Status ?? TestStatus.Pending;
        MicrophoneStatus = _store.Get("microphone")?.Status ?? TestStatus.Pending;
        UsbStatus = _store.Get("usb")?.Status ?? TestStatus.Pending;
        ConnectivityStatus = _store.Get("connectivity")?.Status ?? TestStatus.Pending;
        CameraStatus = _store.Get("camera")?.Status ?? TestStatus.Pending;
        ChargerStatus = _store.Get("charger")?.Status ?? TestStatus.Pending;
        PhysicalStatus = _store.Get("physical")?.Status ?? TestStatus.Pending;

        AudioHubStatus = (SpeakerStatus, MicrophoneStatus) switch
        {
            (TestStatus.Failed, _) or (_, TestStatus.Failed) => TestStatus.Failed,
            (TestStatus.Passed, TestStatus.Passed) => TestStatus.Passed,
            (TestStatus.Passed, _) or (_, TestStatus.Passed) => TestStatus.Warning,
            _ => TestStatus.Pending
        };
    }

    private void RefreshLabels()
    {
        MicButtonText = IsRecordingMic ? _loc.Get("Devices.Audio.StopRec") : _loc.Get("Devices.Audio.StartRec");
        if (TestedKeyCount == 0)
            LastKeyText = _loc.Get("Devices.Keyboard.Prompt");
        if (UsbControllers.Count == 0)
            UsbWatcherLog = _loc.Get("Devices.Usb.DefaultLog");
        if (_lastBluetooth is not null)
            BluetoothSummary = _lastBluetooth.HasRadio ? $"{_lastBluetooth.RadioName} ({_lastBluetooth.Address})" : _loc.Get("Devices.Wireless.NoBt");
        else
            BluetoothSummary = _loc.Get("Devices.Wireless.NotScanned");

        if (_lastChargerBattery is not null)
            ApplyChargerSummary(_lastChargerBattery);
        else
            ChargerSummary = _loc.Get("Devices.Charger.NotChecked");

        RefreshAudioDevices();
        RefreshCameraStatusLabel();

        if (PhysicalChecklist.Count >= 5)
        {
            PhysicalChecklist[0].Label = _loc.Get("Devices.Physical.Check1");
            PhysicalChecklist[1].Label = _loc.Get("Devices.Physical.Check2");
            PhysicalChecklist[2].Label = _loc.Get("Devices.Physical.Check3");
            PhysicalChecklist[3].Label = _loc.Get("Devices.Physical.Check4");
            PhysicalChecklist[4].Label = _loc.Get("Devices.Physical.Check5");
        }

        if (IsSequentialRun)
        {
            int idx = Array.FindIndex(SequentialOrder, s => s.Equals(ActiveSection, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                SequentialStepLabel = _loc.Format("Devices.SeqStepFmt", idx + 1, SequentialOrder.Length);
                SequentialNextLabel = idx + 1 < SequentialOrder.Length
                    ? _loc.Get("Devices.SeqNext")
                    : _loc.Get("Devices.SeqFinish");
            }
        }

        OnPropertyChanged(nameof(LeftClicksDisplay));
        OnPropertyChanged(nameof(RightClicksDisplay));
        OnPropertyChanged(nameof(MiddleClicksDisplay));
        OnPropertyChanged(nameof(WheelEventsDisplay));
    }

    [RelayCommand]
    public void StartSequentialRun()
    {
        IsSequentialRun = true;
        SelectSection(SequentialOrder[0]);
    }

    [RelayCommand]
    public void NextSequentialStep()
    {
        int idx = Array.FindIndex(SequentialOrder, s => s.Equals(ActiveSection, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0 && idx + 1 < SequentialOrder.Length)
        {
            SelectSection(SequentialOrder[idx + 1]);
        }
        else
        {
            IsSequentialRun = false;
            SequentialStepLabel = "";
            SelectSection("Hub");
        }
    }

    [RelayCommand]
    public void StopSequentialRun()
    {
        IsSequentialRun = false;
        SequentialStepLabel = "";
        SelectSection("Hub");
    }

    public void StopActiveMedia()
    {
        StopCameraPreview();
        try { _audioService.StopPlayback(); } catch { }
        if (IsRecordingMic)
        {
            try { _audioService.StopMicrophoneRecording(); } catch { }
            IsRecordingMic = false;
            MicLevelPercent = 0;
            MicButtonText = _loc.Get("Devices.Audio.StartRec");
        }
    }

    [RelayCommand]
    public void SelectSection(string section)
    {
        if (!string.Equals(ActiveSection, section, StringComparison.OrdinalIgnoreCase))
        {
            if (ActiveSection.Equals("Camera", StringComparison.OrdinalIgnoreCase))
                StopCameraPreview();
            else if (ActiveSection.Equals("Audio", StringComparison.OrdinalIgnoreCase))
                StopActiveMedia();
        }

        ActiveSection = section;
        if (section == "Hub")
        {
            IsSequentialRun = false;
            SequentialStepLabel = "";
        }
        else if (IsSequentialRun)
        {
            int idx = Array.FindIndex(SequentialOrder, s => s.Equals(section, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                SequentialStepLabel = _loc.Format("Devices.SeqStepFmt", idx + 1, SequentialOrder.Length);
                SequentialNextLabel = idx + 1 < SequentialOrder.Length
                    ? _loc.Get("Devices.SeqNext")
                    : _loc.Get("Devices.SeqFinish");
            }
        }

        if (section == "USB")
        {
            _usbService.StartUsbWatcher();
            _ = ScanUsbAsync();
        }
        else if (section == "Connectivity")
        {
            _ = ScanConnectivityAsync();
        }
        else if (section == "Display")
        {
            Displays.Clear();
            foreach (var d in HardwareService.EnumerateDisplays()) Displays.Add(d);
        }
        else if (section == "Camera")
        {
            // Always ask explicit user permission before activating the laptop webcam
            CameraPermissionState = "Prompt";
            IsCameraPrivacyBlocked = _cameraCapture.CheckWindowsPrivacyPolicy() == CameraPrivacyStatus.DeniedByWindowsPolicy;
            RefreshCameraStatusLabel();
            _ = ScanCamerasAsync();
        }
        else if (section == "Charger")
        {
            _ = CheckChargerAsync();
        }
    }

    public void RecordKeyEvent(string keyCode, bool isDown, bool? isExtended = null)
    {
        bool hasParsedKey = Enum.TryParse<Key>(keyCode, true, out var incomingKey);
        foreach (var tile in KeyboardKeys)
        {
            bool matches = (hasParsedKey && tile.KeyValue == incomingKey)
                || tile.Code.Equals(keyCode, StringComparison.OrdinalIgnoreCase);

            if (matches && isExtended.HasValue && hasParsedKey && incomingKey == Key.Return)
            {
                // Distinguish physical Numpad Enter (extended flag = true) from Main Enter (false).
                matches = isExtended.Value
                    ? tile.Code.Equals("Enter", StringComparison.OrdinalIgnoreCase)
                    : tile.Code.Equals("Return", StringComparison.OrdinalIgnoreCase);
            }

            if (matches)
            {
                tile.IsPressed = isDown;
                if (isDown)
                {
                    tile.IsTested = true;
                    LastKeyText = _loc.Format("Devices.Keyboard.LastKeyFmt", tile.Label, keyCode);
                }
            }
        }
        TestedKeyCount = KeyboardKeys.Count(k => k.IsTested);
    }

    [RelayCommand]
    private void ResetKeyboard()
    {
        foreach (var tile in KeyboardKeys)
        {
            tile.IsPressed = false;
            tile.IsTested = false;
        }
        TestedKeyCount = 0;
        LastKeyText = _loc.Get("Devices.Keyboard.ResetMsg");
    }

    [RelayCommand]
    private void MarkDeviceResult(string spec)
    {
        var parts = spec.Split('|');
        if (parts.Length < 4) return;
        var st = parts[3].Equals("Pass", StringComparison.OrdinalIgnoreCase) ? TestStatus.Passed : TestStatus.Failed;
        string testId = parts[0].Trim().ToLowerInvariant();
        string stepKey = $"QuickTest.Step.{testId}";
        string localizedTitle = _loc.Get(stepKey);
        if (string.Equals(localizedTitle, stepKey, StringComparison.OrdinalIgnoreCase))
            localizedTitle = parts[1];
        _store.Upsert(parts[0], localizedTitle, parts[2], st,
            st == TestStatus.Passed ? _loc.Get("Devices.UserPass") : _loc.Get("Devices.UserFail"));

        // Immediately return to Devices Hub when user clicks Pass
        // (On Audio sub-page, Speakers & Mic sit side-by-side so return once both pass)
        if (st == TestStatus.Passed && ActiveSection != "Hub")
        {
            bool isAudioSubTest = testId is "speaker" or "microphone";
            if (!isAudioSubTest || AudioHubStatus == TestStatus.Passed)
            {
                SelectSection("Hub");
            }
        }
    }

    [RelayCommand]
    private void LaunchDisplayTest(string mode) => LaunchDisplayFullScreenRequested?.Invoke(mode);

    [RelayCommand]
    private void ResetTouchpad()
    {
        LeftClicks = 0;
        RightClicks = 0;
        MiddleClicks = 0;
        WheelEvents = 0;
    }

    public void RefreshAudioDevices()
    {
        var dev = _audioService.GetAudioDevices();
        AudioSummary = _loc.Format("Devices.Audio.SummaryFmt", dev.OutputDeviceCount, dev.PrimaryOutputName, dev.InputDeviceCount, dev.PrimaryInputName);
    }

    [RelayCommand] private Task PlayLeftSpeakerAsync() => Task.Run(() => _audioService.PlayStereoTest(true, false, 440));
    [RelayCommand] private Task PlayRightSpeakerAsync() => Task.Run(() => _audioService.PlayStereoTest(false, true, 523));
    [RelayCommand] private Task PlayBothSpeakersAsync() => Task.Run(() => _audioService.PlayStereoTest(true, true, 440));
    [RelayCommand] private Task PlaySweepAsync() => Task.Run(() => _audioService.PlaySweepTest());
    [RelayCommand] private Task StopAudioAsync() => Task.Run(() => _audioService.StopPlayback());

    [RelayCommand]
    private async Task ToggleMicRecordingAsync()
    {
        if (IsRecordingMic)
        {
            await Task.Run(() => _audioService.StopMicrophoneRecording());
            IsRecordingMic = false;
            MicLevelPercent = 0;
            HasRecordedAudio = _audioService.HasRecordedAudio;
        }
        else
        {
            IsRecordingMic = await Task.Run(() => _audioService.StartMicrophoneRecording());
        }
        RefreshLabels();
    }

    [RelayCommand]
    private Task PlayRecordedMicAsync() => Task.Run(() => _audioService.PlayRecordedMicrophone());

    [RelayCommand]
    public async Task ScanCamerasAsync()
    {
        IsCameraPrivacyBlocked = _cameraCapture.CheckWindowsPrivacyPolicy() == CameraPrivacyStatus.DeniedByWindowsPolicy;

        var wmiTask = _audioService.EnumerateCamerasAsync();
        var mfTask = Task.Run(() => _cameraCapture.EnumerateVideoDevices());
        await Task.WhenAll(wmiTask, mfTask);

        AvailableVideoDevices.Clear();
        foreach (var dev in mfTask.Result)
            AvailableVideoDevices.Add(dev);
        HasMultipleCameras = AvailableVideoDevices.Count > 1;
        if (_selectedCameraIndex >= AvailableVideoDevices.Count)
            _selectedCameraIndex = 0;

        DetectedCameras.Clear();
        var combined = new List<string>();
        foreach (var d in AvailableVideoDevices)
            combined.Add($"{d.Name} (Windows Media Foundation)");
        foreach (var w in wmiTask.Result)
        {
            if (!combined.Any(c => c.Contains(w.Split('(')[0].Trim(), StringComparison.OrdinalIgnoreCase)))
                combined.Add(w);
        }

        if (combined.Count == 0)
            DetectedCameras.Add(_loc.Get("Devices.Camera.None"));
        else
            foreach (var c in combined) DetectedCameras.Add(c);
    }

    [RelayCommand]
    public async Task AllowAndStartCameraAsync()
    {
        CameraPermissionState = "Granted";
        IsCameraPrivacyBlocked = _cameraCapture.CheckWindowsPrivacyPolicy() == CameraPrivacyStatus.DeniedByWindowsPolicy;
        if (IsCameraPrivacyBlocked)
        {
            IsCameraStreaming = false;
            CameraStatusText = _loc.Get("Devices.Camera.StatusPrivacyBlocked");
            return;
        }

        CameraStatusText = _loc.Get("Devices.Camera.StatusOpening");
        var res = await _cameraCapture.StartCaptureAsync(_selectedCameraIndex);
        if (res.Started)
        {
            _activeCameraName = res.DeviceName ?? "Webcam";
            _activeCameraWidth = res.Width;
            _activeCameraHeight = res.Height;
            IsCameraStreaming = true;
            IsCameraPrivacyBlocked = false;
            CameraStatusText = _loc.Format("Devices.Camera.StatusStreamingFmt", _activeCameraName, _activeCameraWidth, _activeCameraHeight);
        }
        else
        {
            IsCameraStreaming = false;
            CameraPreviewFrame = null;
            if (res.AccessDenied)
            {
                IsCameraPrivacyBlocked = true;
                CameraStatusText = _loc.Get("Devices.Camera.StatusPrivacyBlocked");
            }
            else if (AvailableVideoDevices.Count == 0 && (res.ErrorDetail?.Contains("No active webcam", StringComparison.OrdinalIgnoreCase) ?? false))
            {
                CameraStatusText = _loc.Get("Devices.Camera.StatusNoDevice");
            }
            else
            {
                CameraStatusText = _loc.Format("Devices.Camera.StatusErrorFmt", res.ErrorDetail ?? "Unknown error");
            }
        }
    }

    [RelayCommand]
    public void DenyCameraPermission()
    {
        StopCameraPreview();
        CameraPermissionState = "Denied";
        CameraStatusText = _loc.Get("Devices.Camera.StatusDeclined");
    }

    [RelayCommand]
    public void RequestCameraPermission()
    {
        StopCameraPreview();
        CameraPermissionState = "Prompt";
        RefreshCameraStatusLabel();
    }

    [RelayCommand]
    public void StopCameraPreview()
    {
        _cameraCapture.StopCapture();
        IsCameraStreaming = false;
        Volatile.Write(ref _latestCameraFrame, null);
        CameraPreviewFrame = null;
        if (CameraPermissionState == "Granted")
            CameraStatusText = _loc.Get("Devices.Camera.StatusStopped");
    }

    [RelayCommand]
    public async Task SwitchCameraAsync()
    {
        if (AvailableVideoDevices.Count < 2) return;
        _selectedCameraIndex = (_selectedCameraIndex + 1) % AvailableVideoDevices.Count;
        await AllowAndStartCameraAsync();
    }

    [RelayCommand]
    private void OpenWindowsCameraPrivacy()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:privacy-webcam") { UseShellExecute = true });
        }
        catch { }
    }

    [RelayCommand]
    private void OpenSystemCameraApp()
    {
        try
        {
            // Release our local Media Foundation handle first so Windows Camera can open the device cleanly
            StopCameraPreview();
            Process.Start(new ProcessStartInfo("microsoft.windows.camera:") { UseShellExecute = true });
        }
        catch { }
    }

    private void RefreshCameraStatusLabel()
    {
        if (IsCameraStreaming && !string.IsNullOrEmpty(_activeCameraName))
            CameraStatusText = _loc.Format("Devices.Camera.StatusStreamingFmt", _activeCameraName, _activeCameraWidth, _activeCameraHeight);
        else if (IsCameraPrivacyBlocked)
            CameraStatusText = _loc.Get("Devices.Camera.StatusPrivacyBlocked");
        else if (CameraPermissionState == "Denied")
            CameraStatusText = _loc.Get("Devices.Camera.StatusDeclined");
        else if (CameraPermissionState == "Prompt")
            CameraStatusText = _loc.Get("Devices.Camera.StatusAwaiting");
        else
            CameraStatusText = _loc.Get("Devices.Camera.StatusStopped");
    }

    private void RenderCameraFrameOnUiThread(CameraFrameData frame)
    {
        try
        {
            if (CameraPreviewFrame is null
                || CameraPreviewFrame.PixelWidth != frame.Width
                || CameraPreviewFrame.PixelHeight != frame.Height)
            {
                CameraPreviewFrame = new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr32, null);
            }

            CameraPreviewFrame.WritePixels(
                new Int32Rect(0, 0, frame.Width, frame.Height),
                frame.Bgr32Pixels,
                frame.Stride,
                0);
        }
        catch
        {
        }
    }

    [RelayCommand]
    public async Task ScanUsbAsync()
    {
        var (controllers, devices) = await _usbService.ScanUsbAsync();
        UsbControllers.Clear();
        foreach (var c in controllers) UsbControllers.Add(c);
        UsbDevices.Clear();
        foreach (var d in devices) UsbDevices.Add(d);
    }

    [RelayCommand]
    public async Task ScanConnectivityAsync()
    {
        var wifiTask = _usbService.ScanWifiAsync();
        var btTask = _usbService.ScanBluetoothAsync();
        await Task.WhenAll(wifiTask, btTask);

        WifiNetworks.Clear();
        foreach (var n in wifiTask.Result.Networks) WifiNetworks.Add(n);
        var bt = btTask.Result;
        _lastBluetooth = bt;
        BluetoothSummary = bt.HasRadio ? $"{bt.RadioName} ({bt.Address})" : _loc.Get("Devices.Wireless.NoBt");
        _store.Upsert("connectivity", _loc.Get("QuickTest.Step.connectivity"), "Connectivity", TestStatus.Passed,
            _loc.Format("Devices.Wireless.SummaryFmt", WifiNetworks.Count, BluetoothSummary));
    }

    [RelayCommand]
    public async Task CheckChargerAsync()
    {
        var b = await _batteryService.GetBatteryInfoAsync();
        _lastChargerBattery = b;
        ApplyChargerSummary(b);
    }

    private void ApplyChargerSummary(BatteryDetails b)
    {
        ChargerSummary = !b.HasBattery
            ? _loc.Get("Devices.Charger.Desktop")
            : b.IsOnAcPower
                ? _loc.Format("Devices.Charger.ConnectedFmt", b.ChargePercent, b.RateWatts, b.VoltageVolts)
                : _loc.Format("Devices.Charger.BatteryFmt", b.ChargePercent, b.RateWatts);
    }

    private void InitKeyboardRows()
    {
        const double pitch = 52.0;
        const double gap = 4.0;
        const double rowH = 46.0;
        const double tallH = 98.0; // Spans 2 rows + vertical spacing (46 + 6 + 46)

        double[] rowY = [0, 62, 114, 166, 218, 270];

        (string Code, string Label, double Col, double Units, double Height)[][] layout =
        [
            // Row 0: Function row + PrintScreen/ScrollLock/Pause (16 keys)
            [
                ("Escape","Esc",0,1,rowH),
                ("F1","F1",2,1,rowH),("F2","F2",3,1,rowH),("F3","F3",4,1,rowH),("F4","F4",5,1,rowH),
                ("F5","F5",6.5,1,rowH),("F6","F6",7.5,1,rowH),("F7","F7",8.5,1,rowH),("F8","F8",9.5,1,rowH),
                ("F9","F9",11,1,rowH),("F10","F10",12,1,rowH),("F11","F11",13,1,rowH),("F12","F12",14,1,rowH),
                ("Snapshot","PrtSc",15.5,1,rowH),("Scroll","ScrLk",16.5,1,rowH),("Pause","Pause",17.5,1,rowH)
            ],
            // Row 1: Number row + Ins/Home/PgUp + Numpad top (21 keys)
            [
                ("Oem3","`",0,1,rowH),("D1","1",1,1,rowH),("D2","2",2,1,rowH),("D3","3",3,1,rowH),("D4","4",4,1,rowH),
                ("D5","5",5,1,rowH),("D6","6",6,1,rowH),("D7","7",7,1,rowH),("D8","8",8,1,rowH),("D9","9",9,1,rowH),
                ("D0","0",10,1,rowH),("OemMinus","-",11,1,rowH),("OemPlus","=",12,1,rowH),("Back","Backspace",13,2,rowH),
                ("Insert","Ins",15.5,1,rowH),("Home","Home",16.5,1,rowH),("PageUp","PgUp",17.5,1,rowH),
                ("NumLock","Num",19,1,rowH),("Divide","/",20,1,rowH),("Multiply","*",21,1,rowH),("Subtract","-",22,1,rowH)
            ],
            // Row 2: QWERTY + Del/End/PgDn + Numpad 7-9/+ (21 keys)
            [
                ("Tab","Tab",0,1.5,rowH),("Q","Q",1.5,1,rowH),("W","W",2.5,1,rowH),("E","E",3.5,1,rowH),("R","R",4.5,1,rowH),
                ("T","T",5.5,1,rowH),("Y","Y",6.5,1,rowH),("U","U",7.5,1,rowH),("I","I",8.5,1,rowH),("O","O",9.5,1,rowH),
                ("P","P",10.5,1,rowH),("OemOpenBrackets","[",11.5,1,rowH),("Oem6","]",12.5,1,rowH),("Oem5","\\",13.5,1.5,rowH),
                ("Delete","Del",15.5,1,rowH),("End","End",16.5,1,rowH),("Next","PgDn",17.5,1,rowH),
                ("NumPad7","7",19,1,rowH),("NumPad8","8",20,1,rowH),("NumPad9","9",21,1,rowH),("Add","+",22,1,tallH)
            ],
            // Row 3: Home row + Numpad 4-6 (16 keys)
            [
                ("Capital","Caps",0,1.75,rowH),("A","A",1.75,1,rowH),("S","S",2.75,1,rowH),("D","D",3.75,1,rowH),("F","F",4.75,1,rowH),
                ("G","G",5.75,1,rowH),("H","H",6.75,1,rowH),("J","J",7.75,1,rowH),("K","K",8.75,1,rowH),("L","L",9.75,1,rowH),
                ("Oem1",";",10.75,1,rowH),("OemQuotes","'",11.75,1,rowH),("Return","Enter",12.75,2.25,rowH),
                ("NumPad4","4",19,1,rowH),("NumPad5","5",20,1,rowH),("NumPad6","6",21,1,rowH)
            ],
            // Row 4: Shift row + Up arrow + Numpad 1-3/Enter (17 keys)
            [
                ("LeftShift","Shift",0,2.25,rowH),("Z","Z",2.25,1,rowH),("X","X",3.25,1,rowH),("C","C",4.25,1,rowH),("V","V",5.25,1,rowH),
                ("B","B",6.25,1,rowH),("N","N",7.25,1,rowH),("M","M",8.25,1,rowH),("OemComma",",",9.25,1,rowH),("OemPeriod",".",10.25,1,rowH),
                ("OemQuestion","/",11.25,1,rowH),("RightShift","Shift",12.25,2.75,rowH),
                ("Up","↑",16.5,1,rowH),
                ("NumPad1","1",19,1,rowH),("NumPad2","2",20,1,rowH),("NumPad3","3",21,1,rowH),("Enter","Enter",22,1,tallH)
            ],
            // Row 5: Bottom modifier row + Left/Down/Right + Numpad 0/. (13 keys)
            [
                ("LeftCtrl","Ctrl",0,1.25,rowH),("LWin","Win",1.25,1.25,rowH),("LeftAlt","Alt",2.5,1.25,rowH),("Space","Space",3.75,6.25,rowH),
                ("RightAlt","Alt",10,1.25,rowH),("RWin","Win",11.25,1.25,rowH),("Apps","Menu",12.5,1.25,rowH),("RightCtrl","Ctrl",13.75,1.25,rowH),
                ("Left","←",15.5,1,rowH),("Down","↓",16.5,1,rowH),("Right","→",17.5,1,rowH),
                ("NumPad0","0",19,2,rowH),("Decimal",".",21,1,rowH)
            ]
        ];

        for (int rIdx = 0; rIdx < layout.Length; rIdx++)
        {
            var row = new ObservableCollection<KeyTileState>();
            double y = rowY[rIdx];
            foreach (var (code, label, col, units, h) in layout[rIdx])
            {
                var tile = new KeyTileState(code, label, col * pitch, y, units * pitch - gap, h);
                row.Add(tile);
                KeyboardKeys.Add(tile);
            }
            KeyboardRows.Add(row);
        }
        TotalKeyCount = KeyboardKeys.Count;
    }

    private void InitPhysicalChecklist()
    {
        PhysicalChecklist.Add(new ChecklistToggleItem(_loc.Get("Devices.Physical.Check1")));
        PhysicalChecklist.Add(new ChecklistToggleItem(_loc.Get("Devices.Physical.Check2")));
        PhysicalChecklist.Add(new ChecklistToggleItem(_loc.Get("Devices.Physical.Check3")));
        PhysicalChecklist.Add(new ChecklistToggleItem(_loc.Get("Devices.Physical.Check4")));
        PhysicalChecklist.Add(new ChecklistToggleItem(_loc.Get("Devices.Physical.Check5")));
    }

    public void Dispose()
    {
        _loc.LanguageChanged -= RefreshLabels;
        _usbService.UsbTopologyChanged -= _usbTopologyHandler;
        _audioService.MicrophoneLevelMeasured -= _micLevelHandler;
        _cameraCapture.FrameCaptured -= _cameraFrameHandler;
        _cameraCapture.CaptureError -= _cameraErrorHandler;
        _cameraCapture.Dispose();
        _usbService.Dispose();
        _audioService.Dispose();
    }
}
