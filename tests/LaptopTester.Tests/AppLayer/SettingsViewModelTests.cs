using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using LaptopTester.App.Converters;
using LaptopTester.App.Services;
using LaptopTester.App.ViewModels;
using LaptopTester.Core.Localization;
using LaptopTester.Core.Models;
using LaptopTester.Core.Services;
using LaptopTester.Tests.TestInfrastructure;
using Xunit;

namespace LaptopTester.Tests.AppLayer;

public sealed class SettingsViewModelTests
{
    private sealed class MockHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }

    [Fact]
    public async Task CheckForUpdates_AndPersistence_UpdatePropertiesAndRaiseNotification()
    {
        using var dir = new TempDirectory();
        string cfgPath = Path.Combine(dir.Path, "updater.json");
        string updatesDir = Path.Combine(dir.Path, "updates");

        string releaseJson = """
            {
              "tag_name": "v9.9.9",
              "name": "LaptopTester v9.9.9",
              "html_url": "https://github.com/alfghahoound09/Laptop-Tester-Local/releases/tag/v9.9.9",
              "body": "- Added instant updates",
              "prerelease": false,
              "published_at": "2026-11-26T12:00:00Z",
              "assets": [
                {
                  "name": "LaptopTester-Setup-9.9.9-win-x64.exe",
                  "browser_download_url": "https://github.com/alfghahoound09/Laptop-Tester-Local/releases/download/v9.9.9/LaptopTester-Setup-9.9.9-win-x64.exe",
                  "url": "https://api.github.com/repos/alfghahoound09/Laptop-Tester-Local/releases/assets/10",
                  "size": 45000000
                }
              ]
            }
            """;

        using var handler = new MockHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(releaseJson, Encoding.UTF8, "application/json")
            });
        using var http = new HttpClient(handler);
        var updater = new GitHubUpdateService(http, cfgPath, updatesDir);

        var vm = new SettingsViewModel(
            new LocalizationService(),
            new HistoryReportService(Path.Combine(dir.Path, "history")),
            updater,
            shutdownApp: () => { });

        bool notified = false;
        vm.UpdateStatusChanged += r => notified = r.IsUpdateAvailable;

        Assert.Equal($"v{GitHubUpdateService.GetCurrentVersion()}", vm.CurrentVersionText);
        Assert.False(vm.HasAvailableUpdate);
        Assert.False(vm.CanInstallUpdate);

        await vm.CheckForUpdatesCommand.ExecuteAsync(null);

        Assert.True(notified);
        Assert.True(vm.HasAvailableUpdate);
        Assert.True(vm.CanInstallUpdate);
        Assert.Equal("v9.9.9", vm.AvailableUpdateTag);
        Assert.Contains("Added instant updates", vm.UpdateReleaseNotes);

        // Persisting AutoCheckUpdates and optional GitHub token
        vm.AutoCheckUpdates = false;
        vm.GitHubTokenInput = "test-pat-123";
        vm.SaveTokenCommand.Execute(null);

        var saved = updater.LoadSettings();
        Assert.False(saved.AutoCheckOnStartup);
        Assert.Equal("test-pat-123", saved.GitHubToken);

        // Theme & Language preferences persist cleanly
        vm.SetThemeCommand.Execute("Light");
        vm.SetLanguageCommand.Execute("vi");
        saved = updater.LoadSettings();
        Assert.Equal("Light", saved.ThemeMode);
        Assert.Equal("vi", saved.Language);
        Assert.Equal("Cài đặt", vm.TitleText);
    }

    [Fact]
    public void FormatReleaseNotes_CleansMarkdownAndDeduplicatesFullChangelog()
    {
        string raw = """
            ## What's New in v2.0
            - **Monochrome Dark UI** with Light Mode support
            - Custom `Precision Hinge` app icon

            **Full Changelog**: https://github.com/alfghahoound09/Laptop-Tester-Local/compare/v1.0.1...v2.0.0

            **Full Changelog**: https://github.com/alfghahoound09/Laptop-Tester-Local/compare/v1.0.1...v2.0.0
            """;

        var (body, url) = SettingsViewModel.FormatReleaseNotes(raw);

        Assert.DoesNotContain("**", body);
        Assert.DoesNotContain("Full Changelog", body);
        Assert.Contains("What's New in v2.0", body);
        Assert.Contains("• Monochrome Dark UI with Light Mode support", body);
        Assert.Equal("https://github.com/alfghahoound09/Laptop-Tester-Local/compare/v1.0.1...v2.0.0", url);
    }

    [Fact]
    public async Task HistoryViewModel_AutoSelectsNewestSavedSessionOnLoad()
    {
        using var dir = new TempDirectory();
        var history = new HistoryReportService(dir.Path);
        await history.SaveSessionAsync(new Core.Models.QuickTestSession(
            "sess0001",
            DateTimeOffset.UtcNow.AddMinutes(-5),
            "ThinkPad X1",
            "Core i7",
            "16 GB",
            "512 GB NVMe",
            94,
            Core.Models.VerdictBand.Good,
            [],
            [],
            "Older run"));
        await history.SaveSessionAsync(new Core.Models.QuickTestSession(
            "sess0002",
            DateTimeOffset.UtcNow,
            "Dell XPS 15",
            "Core i9",
            "32 GB",
            "1 TB NVMe",
            88,
            Core.Models.VerdictBand.Good,
            [],
            [],
            "Newest run"));

        var vm = new HistoryViewModel(history, new LocalizationService());
        await vm.LoadAsync();

        Assert.Equal(2, vm.Sessions.Count);
        Assert.NotNull(vm.SelectedSession);
        Assert.Equal(vm.Sessions[0].Id, vm.SelectedSession!.Id);
    }

    [Fact]
    public void LocalizationMultiConverters_TranslateTitlesPenaltiesStatusesAndSessionNotesLive()
    {
        var loc = new LocalizationService();
        LocProxy.Instance.Attach(loc);
        try
        {
            var statusConv = new LocalizedStatusMultiConverter();
            var titleConv = new LocalizedTestTitleMultiConverter();
            var penaltyConv = new LocalizedPenaltyMultiConverter();
            var noteConv = new LocalizedSessionNoteMultiConverter();

            Assert.Equal("Passed", statusConv.Convert([TestStatus.Passed, "en"], typeof(string), null!, CultureInfo.InvariantCulture));
            Assert.Equal("Battery Health & Real Capacity", titleConv.Convert(["battery", "Fallback", "en"], typeof(string), null!, CultureInfo.InvariantCulture));
            Assert.Equal("-14 pts", penaltyConv.Convert([14, "en"], typeof(string), null!, CultureInfo.InvariantCulture));
            Assert.Equal("-7 pts · ", penaltyConv.Convert([7, "en"], typeof(string), "bullet", CultureInfo.InvariantCulture));
            Assert.Equal("Quick Test Wizard session", noteConv.Convert(["Quick Test Wizard session", "en"], typeof(string), null!, CultureInfo.InvariantCulture));

            loc.SetLanguage("vi");

            Assert.Equal("Đạt", statusConv.Convert([TestStatus.Passed, "vi"], typeof(string), null!, CultureInfo.InvariantCulture));
            Assert.Equal("Cảnh báo", statusConv.Convert([TestStatus.Warning, "vi"], typeof(string), null!, CultureInfo.InvariantCulture));
            Assert.Equal("Sức khỏe pin & dung lượng thực", titleConv.Convert(["battery", "Battery Health & Real Capacity", "vi"], typeof(string), null!, CultureInfo.InvariantCulture));
            Assert.Equal("Custom Title", titleConv.Convert(["unknown_id", "Custom Title", "vi"], typeof(string), null!, CultureInfo.InvariantCulture));
            Assert.Equal("-14 điểm", penaltyConv.Convert([14, "vi"], typeof(string), null!, CultureInfo.InvariantCulture));
            Assert.Equal("-7 điểm · ", penaltyConv.Convert([7, "vi"], typeof(string), "bullet", CultureInfo.InvariantCulture));
            Assert.Equal("Phiên kiểm tra nhanh", noteConv.Convert(["Quick Test Wizard session", "vi"], typeof(string), null!, CultureInfo.InvariantCulture));
            Assert.Equal("My custom note", noteConv.Convert(["My custom note", "vi"], typeof(string), null!, CultureInfo.InvariantCulture));
        }
        finally
        {
            loc.SetLanguage("en");
        }
    }
}
