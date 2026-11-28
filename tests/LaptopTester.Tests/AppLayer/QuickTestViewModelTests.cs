using LaptopTester.App.ViewModels;
using LaptopTester.Core.Localization;
using LaptopTester.Core.Models;
using LaptopTester.Core.Services;
using LaptopTester.Tests.TestInfrastructure;
using Xunit;

namespace LaptopTester.Tests.AppLayer;

public sealed class QuickTestViewModelTests
{
    private static (QuickTestViewModel Vm, TestResultsStore Store, LocalizationService Loc, TempDirectory Dir) CreateSut()
    {
        var dir = new TempDirectory();
        var storage = new StorageHealthService();
        var battery = new BatteryService();
        var hw = new HardwareService(battery, storage);
        var antiFake = new AntiFakeService(storage);
        var usb = new UsbConnectivityService();
        var engine = new QuickTestEngine();
        var history = new HistoryReportService(dir.Path);
        var store = new TestResultsStore();
        var loc = new LocalizationService();

        var vm = new QuickTestViewModel(hw, antiFake, storage, battery, usb, engine, history, store, loc);
        return (vm, store, loc, dir);
    }

    [Fact]
    public void StepsAndTargets_AreInitializedCorrectly()
    {
        var (vm, _, _, dir) = CreateSut();
        using (dir)
        {
            Assert.Equal(10, vm.Steps.Count);
            Assert.Null(vm.Steps.First(s => s.Id == "hardware").DeviceTarget);
            Assert.Null(vm.Steps.First(s => s.Id == "storage").DeviceTarget);
            Assert.Null(vm.Steps.First(s => s.Id == "battery").DeviceTarget);
            Assert.Equal("Display", vm.Steps.First(s => s.Id == "display").DeviceTarget);
            Assert.Equal("Keyboard", vm.Steps.First(s => s.Id == "keyboard").DeviceTarget);
            Assert.Equal("Touchpad", vm.Steps.First(s => s.Id == "touchpad").DeviceTarget);
            Assert.Equal("Audio", vm.Steps.First(s => s.Id == "speaker").DeviceTarget);
            Assert.Equal("Audio", vm.Steps.First(s => s.Id == "microphone").DeviceTarget);
            Assert.Equal("Camera", vm.Steps.First(s => s.Id == "camera").DeviceTarget);
            Assert.Equal("Connectivity", vm.Steps.First(s => s.Id == "connectivity").DeviceTarget);
        }
    }

    [Fact]
    public void SetStepStatusLanguageSwitchAndNavigation_WorkTogether()
    {
        var (vm, store, loc, dir) = CreateSut();
        using (dir)
        {
            vm.SetStepStatusCommand.Execute("display|Fail");
            Assert.Equal(TestStatus.Failed, store.Get("display")?.Status);
            Assert.Equal(TestStatus.Failed, vm.Steps.First(s => s.Id == "display").Status);
            Assert.Equal(88, vm.CurrentScore);
            Assert.Equal(VerdictBand.DoNotBuy, vm.VerdictBand);
            Assert.Equal(1, vm.CheckedCount);

            vm.SetStepStatusCommand.Execute("keyboard|Skip");
            Assert.Equal(TestStatus.Skipped, vm.Steps.First(s => s.Id == "keyboard").Status);
            Assert.Equal(88, vm.CurrentScore);

            Assert.Equal("Hardware & Authenticity Check", vm.Steps[0].Title);
            Assert.Equal(TestStatus.Failed, vm.Steps.First(s => s.Id == "display").Status);
            Assert.Equal(TestStatus.Skipped, vm.Steps.First(s => s.Id == "keyboard").Status);

            string? navTarget = null;
            vm.NavigateToDeviceRequested += t => navTarget = t;
            vm.OpenDeviceTestCommand.Execute(vm.Steps.First(s => s.Id == "keyboard"));
            Assert.Equal("Keyboard", navTarget);
        }
    }

    [Fact]
    public void HybridInlineTouchpadAndKeyboard_AutoPassWhenThresholdsAreMet()
    {
        var (vm, store, _, dir) = CreateSut();
        using (dir)
        {
            // Mark Priority 8 (display) done so Priority Queue advances from Priority 9 (touchpad) to Priority 10 (keyboard)
            vm.SetStepStatusCommand.Execute("display|Pass");
            vm.ActiveInteractiveStepId = "touchpad";
            vm.RecordQuickTouchpadActivity(moved: true, clicked: false, scrolled: false);
            Assert.Equal(TestStatus.Pending, vm.Steps.First(s => s.Id == "touchpad").Status);

            vm.RecordQuickTouchpadActivity(moved: false, clicked: true, scrolled: true);
            Assert.Equal(TestStatus.Passed, store.Get("touchpad")?.Status);
            Assert.Equal(TestStatus.Passed, vm.Steps.First(s => s.Id == "touchpad").Status);
            Assert.Equal("keyboard", vm.ActiveInteractiveStepId);

            foreach (string key in new[] { "A", "S", "D", "F", "G" })
                vm.RecordQuickKeyPress(key);
            Assert.Equal(5, vm.QuickKeysCount);
            Assert.Equal(TestStatus.Pending, vm.Steps.First(s => s.Id == "keyboard").Status);

            vm.RecordQuickKeyPress("H");
            Assert.Equal(TestStatus.Passed, store.Get("keyboard")?.Status);
            Assert.Equal(TestStatus.Passed, vm.Steps.First(s => s.Id == "keyboard").Status);
        }
    }

    [Fact]
    public void TwoStageSplit_PrematureScoreGuard_AndGuidedInteractivePrompts_FollowV2Spec()
    {
        var (vm, _, _, dir) = CreateSut();
        using (dir)
        {
            // Two-stage separation: P1-P3 automated only, P4-P10 interactive
            Assert.Equal(3, vm.AutomatedSteps.Count);
            Assert.Equal(7, vm.InteractiveSteps.Count);
            Assert.All(vm.AutomatedSteps, s => Assert.True(s.IsCoreAutoScan));
            Assert.All(vm.InteractiveSteps, s => Assert.False(s.IsCoreAutoScan));

            // Never displays 100/100 Good prematurely when < 10/10 tests completed
            Assert.False(vm.IsAllCompleted);
            Assert.Equal("Not Tested Yet", vm.BannerTitle);

            vm.SetStepStatusCommand.Execute("hardware|Pass");
            Assert.False(vm.IsAllCompleted);
            Assert.Equal("In Progress (1/10)", vm.BannerTitle);

            // Opening an automated step does not open an interactive prompt
            vm.OpenInteractivePromptCommand.Execute(vm.AutomatedSteps[0]);
            Assert.Equal("", vm.ActiveInteractiveStepId);

            // Opening speaker step shows clear plain-language guided prompt
            var speakerStep = vm.InteractiveSteps.First(s => s.Id == "speaker");
            vm.OpenInteractivePromptCommand.Execute(speakerStep);
            Assert.Equal("speaker", vm.ActiveInteractiveStepId);
            Assert.Contains("both speakers", vm.ActiveInteractivePrompt, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("Yes, Clear", vm.ActiveConfirmYesLabel);
            Assert.Equal("No / Distorted", vm.ActiveConfirmNoLabel);

            // Completing all 10 steps reveals final score & verdict
            foreach (var step in vm.Steps)
                vm.SetStepStatusCommand.Execute($"{step.Id}|Pass");

            Assert.True(vm.IsAllCompleted);
            Assert.Equal(10, vm.CheckedCount);
            Assert.Equal(100, vm.CurrentScore);
            Assert.Contains("Good", vm.BannerTitle);
        }
    }
}
