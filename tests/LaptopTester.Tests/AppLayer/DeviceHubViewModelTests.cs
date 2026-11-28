using System.Windows.Input;
using LaptopTester.App.ViewModels;
using LaptopTester.Core.Localization;
using LaptopTester.Core.Models;
using LaptopTester.Core.Services;
using Xunit;

namespace LaptopTester.Tests.AppLayer;

public sealed class DeviceHubViewModelTests
{
    private static (DeviceHubViewModel Vm, TestResultsStore Store) CreateSut()
    {
        var store = new TestResultsStore();
        var vm = new DeviceHubViewModel(
            new UsbConnectivityService(),
            new AudioCameraService(),
            new BatteryService(),
            store,
            new LocalizationService());
        return (vm, store);
    }

    [Fact]
    public void KeyboardLayout_EveryTileHasDistinctCodeAndParsableKey_AndRegistersFromWpfKeyToString()
    {
        var (vm, _) = CreateSut();
        using (vm)
        {
            Assert.Equal(6, vm.KeyboardRows.Count);
            Assert.Equal(104, vm.TotalKeyCount);
            Assert.Equal(104, vm.KeyboardKeys.Count);

            var tiles = vm.KeyboardKeys.ToList();
            Assert.Equal(tiles.Count, tiles.Select(t => t.Code).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(tiles, t =>
            {
                Assert.NotNull(t.KeyValue);
                Assert.True(t.Width > 0);
                Assert.True(t.Height > 0);
            });

            foreach (var tile in tiles)
            {
                Key parsed = (Key)Enum.Parse(typeof(Key), tile.Code, ignoreCase: true);
                vm.RecordKeyEvent(parsed.ToString(), isDown: true);
                Assert.True(tile.IsPressed);
                Assert.True(tile.IsTested);

                vm.RecordKeyEvent(parsed.ToString(), isDown: false);
                Assert.False(tile.IsPressed);
                Assert.True(tile.IsTested);
            }

            Assert.Equal(104, vm.TestedKeyCount);

            vm.ResetKeyboardCommand.Execute(null);
            Assert.Equal(0, vm.TestedKeyCount);
            Assert.All(tiles, t =>
            {
                Assert.False(t.IsPressed);
                Assert.False(t.IsTested);
            });

            // Main Enter vs Numpad Enter extended-key disambiguation + compatibility with Enter alias
            var enterTile = tiles.Single(t => t.Code == "Return");
            var numEnterTile = tiles.Single(t => t.Code == "Enter");

            vm.RecordKeyEvent("Return", isDown: true, isExtended: false);
            Assert.True(enterTile.IsTested);
            Assert.False(numEnterTile.IsTested);

            vm.RecordKeyEvent("Return", isDown: true, isExtended: true);
            Assert.True(numEnterTile.IsTested);

            vm.ResetKeyboardCommand.Execute(null);
            vm.RecordKeyEvent("Enter", isDown: true);
            Assert.True(enterTile.IsTested);
            vm.ResetKeyboardCommand.Execute(null);
            vm.RecordKeyEvent("Return", isDown: true);
            Assert.True(enterTile.IsTested);
        }
    }

    [Fact]
    public void MarkDeviceResult_ImmediatelyUpdatesStatusPropertiesAcrossAllTests()
    {
        var (vm, _) = CreateSut();
        using (vm)
        {
            Assert.Equal(TestStatus.Pending, vm.KeyboardStatus);
            Assert.Equal(TestStatus.Pending, vm.DisplayStatus);
            Assert.Equal(TestStatus.Pending, vm.AudioHubStatus);

            vm.MarkDeviceResultCommand.Execute("keyboard|Keyboard Key Test|Input|Pass");
            vm.MarkDeviceResultCommand.Execute("display|Screen & Dead Pixel Check|Display|Pass");
            vm.MarkDeviceResultCommand.Execute("touchpad|Touchpad & Pointer|Input|Pass");
            vm.MarkDeviceResultCommand.Execute("speaker|Stereo Speakers|Audio|Pass");
            Assert.Equal(TestStatus.Warning, vm.AudioHubStatus); // Speaker passed, Mic pending

            vm.MarkDeviceResultCommand.Execute("microphone|Microphone Recording|Audio|Pass");
            vm.MarkDeviceResultCommand.Execute("usb|USB Ports|Connectivity|Pass");
            vm.MarkDeviceResultCommand.Execute("connectivity|USB, Wi-Fi & Bluetooth|Connectivity|Pass");
            vm.MarkDeviceResultCommand.Execute("camera|Webcam Preview|Input|Pass");
            vm.MarkDeviceResultCommand.Execute("charger|AC Charger & Power|Power|Pass");
            vm.MarkDeviceResultCommand.Execute("physical|Physical Body & Hinges|Physical|Pass");

            Assert.Equal(TestStatus.Passed, vm.KeyboardStatus);
            Assert.Equal(TestStatus.Passed, vm.DisplayStatus);
            Assert.Equal(TestStatus.Passed, vm.TouchpadStatus);
            Assert.Equal(TestStatus.Passed, vm.SpeakerStatus);
            Assert.Equal(TestStatus.Passed, vm.MicrophoneStatus);
            Assert.Equal(TestStatus.Passed, vm.AudioHubStatus);
            Assert.Equal(TestStatus.Passed, vm.UsbStatus);
            Assert.Equal(TestStatus.Passed, vm.ConnectivityStatus);
            Assert.Equal(TestStatus.Passed, vm.CameraStatus);
            Assert.Equal(TestStatus.Passed, vm.ChargerStatus);
            Assert.Equal(TestStatus.Passed, vm.PhysicalStatus);

            vm.MarkDeviceResultCommand.Execute("microphone|Microphone Recording|Audio|Fail");
            Assert.Equal(TestStatus.Failed, vm.MicrophoneStatus);
            Assert.Equal(TestStatus.Failed, vm.AudioHubStatus);
        }
    }

    [Fact]
    public void MarkDeviceResult_And_ResetTouchpad_WorkAndIgnoreMalformedInput()
    {
        var (vm, store) = CreateSut();
        using (vm)
        {
            vm.MarkDeviceResultCommand.Execute("bad_spec");
            Assert.Empty(store.Results);

            vm.MarkDeviceResultCommand.Execute("keyboard|Keyboard Test|Input|Pass");
            Assert.Equal(TestStatus.Passed, store.Get("keyboard")?.Status);

            vm.LeftClicks = 3;
            vm.RightClicks = 2;
            vm.MiddleClicks = 1;
            vm.WheelEvents = 7;
            vm.ResetTouchpadCommand.Execute(null);
            Assert.Equal(0, vm.LeftClicks);
            Assert.Equal(0, vm.RightClicks);
            Assert.Equal(0, vm.MiddleClicks);
            Assert.Equal(0, vm.WheelEvents);
        }
    }

    [Fact]
    public void SequentialDeviceRun_WalksAllNineSectionsAndReturnsToHub()
    {
        var (vm, _) = CreateSut();
        using (vm)
        {
            Assert.False(vm.IsSequentialRun);
            vm.StartSequentialRunCommand.Execute(null);
            Assert.True(vm.IsSequentialRun);
            Assert.Equal("Keyboard", vm.ActiveSection);
            Assert.Contains("1 of 9", vm.SequentialStepLabel);

            vm.NextSequentialStepCommand.Execute(null);
            Assert.Equal("Display", vm.ActiveSection);
            Assert.Contains("2 of 9", vm.SequentialStepLabel);

            vm.StopSequentialRunCommand.Execute(null);
            Assert.False(vm.IsSequentialRun);
            Assert.Equal("Hub", vm.ActiveSection);
        }
    }

    [Fact]
    public void PressingPass_ImmediatelyReturnsToDevicesHub_WhileFailStaysOnCurrentTest()
    {
        var (vm, _) = CreateSut();
        using (vm)
        {
            // Single-test sub-pages return immediately to Hub on Pass
            vm.SelectSection("Keyboard");
            Assert.Equal("Keyboard", vm.ActiveSection);
            vm.MarkDeviceResultCommand.Execute("keyboard|Keyboard Key Test|Input|Fail");
            Assert.Equal("Keyboard", vm.ActiveSection); // Fail keeps user on test page

            vm.MarkDeviceResultCommand.Execute("keyboard|Keyboard Key Test|Input|Pass");
            Assert.Equal("Hub", vm.ActiveSection);
            Assert.Equal(TestStatus.Passed, vm.KeyboardStatus);

            vm.SelectSection("Camera");
            Assert.Equal("Camera", vm.ActiveSection);
            vm.MarkDeviceResultCommand.Execute("camera|Webcam Preview|Input|Pass");
            Assert.Equal("Hub", vm.ActiveSection);
            Assert.Equal(TestStatus.Passed, vm.CameraStatus);

            // Audio page holds Speakers & Mic side-by-side: stays until both Pass, then returns to Hub
            vm.SelectSection("Audio");
            vm.MarkDeviceResultCommand.Execute("speaker|Stereo Speakers|Audio|Pass");
            Assert.Equal("Audio", vm.ActiveSection);
            vm.MarkDeviceResultCommand.Execute("microphone|Microphone Recording|Audio|Pass");
            Assert.Equal("Hub", vm.ActiveSection);
            Assert.Equal(TestStatus.Passed, vm.AudioHubStatus);
        }
    }

    [Fact]
    public void CameraSection_AsksUserPermissionBeforeOpeningCamera_AndHandlesDeclineAndReset()
    {
        var (vm, _) = CreateSut();
        using (vm)
        {
            vm.SelectSection("Camera");
            Assert.True(vm.IsCameraPermissionPromptVisible);
            Assert.False(vm.IsCameraPermissionGranted);
            Assert.False(vm.IsCameraPermissionDenied);
            Assert.False(vm.IsCameraStreaming);

            vm.DenyCameraPermissionCommand.Execute(null);
            Assert.True(vm.IsCameraPermissionDenied);
            Assert.False(vm.IsCameraPermissionPromptVisible);
            Assert.False(vm.IsCameraStreaming);

            vm.RequestCameraPermissionCommand.Execute(null);
            Assert.True(vm.IsCameraPermissionPromptVisible);
            Assert.False(vm.IsCameraPermissionDenied);
        }
    }

    [Fact]
    public void WindowsCameraCaptureService_FrameConverters_ProduceExpectedTopDownBgr32()
    {
        // YUY2 (2x1 neutral mid-gray pixels: Y=128, U=128, V=128) -> BGR32 (~130, 130, 130, 255)
        byte[] yuy2 = [128, 128, 128, 128];
        byte[] bgr = WindowsCameraCaptureService.ConvertYuy2BytesToBgr32(yuy2, width: 2, height: 1, srcStride: 4);
        Assert.Equal(8, bgr.Length);
        Assert.Equal(255, bgr[3]);
        Assert.Equal(255, bgr[7]);
        Assert.InRange(bgr[0], (byte)120, (byte)140);
        Assert.InRange(bgr[1], (byte)120, (byte)140);
        Assert.InRange(bgr[2], (byte)120, (byte)140);

        // Bottom-up RGB32 flip (negative stride): row 0 in memory is bottom row, should land on row 1 in top-down output
        byte[] src = [10, 20, 30, 255, 110, 120, 130, 255]; // 1x2 image
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(src, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            byte[]? flipped = WindowsCameraCaptureService.CopyRgb32ToTopDownBgr32(
                handle.AddrOfPinnedObject(), src.Length, width: 1, height: 2, defaultStride: -4);
            Assert.NotNull(flipped);
            Assert.Equal(new byte[] { 110, 120, 130, 255, 10, 20, 30, 255 }, flipped);
        }
        finally
        {
            handle.Free();
        }
    }

    [SkippableFact]
    [Trait("Category", "Hardware")]
    public void SelectSection_Display_EnumeratesAttachedDisplays()
    {
        var (vm, _) = CreateSut();
        using (vm)
        {
            vm.SelectSection("Display");
            Skip.If(vm.Displays.Count == 0, "No attached displays detected in headless environment.");
            Assert.All(vm.Displays, d => Assert.True(d.WidthPx > 0));
        }
    }
}
