using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LaptopTester.App.Services;
using LaptopTester.Core.Localization;
using LaptopTester.Core.Models;
using LaptopTester.Core.Services;
using Microsoft.Win32;

namespace LaptopTester.App.ViewModels;

public partial class ReportViewModel : ObservableObject
{
    private readonly TestResultsStore _store;
    private readonly QuickTestEngine _engine;
    private readonly HardwareService _hardwareService;
    private readonly HistoryReportService _historyService;
    private readonly LocalizationService _loc;

    [ObservableProperty] private int _score = 100;
    [ObservableProperty] private VerdictBand _verdictBand = VerdictBand.Good;
    [ObservableProperty] private string _verdictText = "";
    [ObservableProperty] private bool _isCompleteSession;
    [ObservableProperty] private string _progressLabel = "0 / 10";
    [ObservableProperty] private string _displayHeadline = "Not Tested Yet";
    [ObservableProperty] private string _notes = "";
    [ObservableProperty] private string _exportStatus = "";
    [ObservableProperty] private string _titleText = "";
    [ObservableProperty] private string _saveBtnText = "";
    [ObservableProperty] private string _exportJsonBtnText = "";
    [ObservableProperty] private string _exportHtmlBtnText = "";

    public ObservableCollection<TestResultEntry> Results => _store.Results;
    public ObservableCollection<ScoreDeduction> Deductions { get; } = new();

    public ReportViewModel(
        TestResultsStore store,
        QuickTestEngine engine,
        HardwareService hardwareService,
        HistoryReportService historyService,
        LocalizationService loc)
    {
        _store = store;
        _engine = engine;
        _hardwareService = hardwareService;
        _historyService = historyService;
        _loc = loc;
        _store.ResultsChanged += (_, _) => Refresh();
        _loc.LanguageChanged += () => { RefreshLabels(); Refresh(); };
        RefreshLabels();
        Refresh();
    }

    private void RefreshLabels()
    {
        TitleText = _loc.Get("Report.Title");
        SaveBtnText = _loc.Get("Report.SaveSession");
        ExportJsonBtnText = _loc.Get("Report.ExportJson");
        ExportHtmlBtnText = _loc.Get("Report.ExportHtml");
        if (string.IsNullOrEmpty(ExportStatus)
            || ExportStatus.StartsWith("Review recorded", StringComparison.Ordinal)
            || ExportStatus.StartsWith("Xem lại kết quả", StringComparison.Ordinal))
            ExportStatus = _loc.Get("Report.DefaultStatus");
    }

    [RelayCommand]
    public void Refresh()
    {
        var (score, verdict, deductions) = _engine.Evaluate(_store.Results);
        Score = score;
        VerdictBand = verdict;
        VerdictText = verdict switch
        {
            VerdictBand.Good => _loc.Get("Verdict.Good"),
            VerdictBand.ConsiderCarefully => _loc.Get("Verdict.Consider"),
            _ => _loc.Get("Verdict.DoNotBuy")
        };

        int total = QuickTestEngine.StandardSteps.Count;
        int completed = QuickTestEngine.StandardSteps.Count(s =>
            _store.Get(s.Id) is { Status: not TestStatus.Pending and not TestStatus.Running });
        IsCompleteSession = completed >= total;
        ProgressLabel = $"{completed} / {total}";
        DisplayHeadline = completed == 0
            ? _loc.Get("Verdict.NotTested")
            : !IsCompleteSession
                ? _loc.Format("Dashboard.HeroInProgressTitle", completed, total)
                : VerdictText;

        Deductions.Clear();
        foreach (var d in deductions) Deductions.Add(d);
    }

    private async Task<QuickTestSession> BuildSessionAsync()
    {
        var hw = await _hardwareService.ScanHardwareAsync();
        var (score, verdict, deductions) = _engine.Evaluate(_store.Results);
        return new QuickTestSession(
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
            Notes);
    }

    [RelayCommand]
    private async Task SaveSessionAsync()
    {
        var session = await BuildSessionAsync();
        await _historyService.SaveSessionAsync(session);
        ExportStatus = _loc.Format("Report.SavedFmt", session.Id);
    }

    [RelayCommand]
    private async Task ExportHtmlAsync()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "HTML Report (*.html)|*.html",
            FileName = $"LaptopTester_Report_{DateTime.Now:yyyyMMdd_HHmm}.html"
        };
        if (dlg.ShowDialog() != true) return;
        var session = await BuildSessionAsync();
        await _historyService.ExportHtmlAsync(dlg.FileName, session);
        ExportStatus = _loc.Format("Report.ExportedHtmlFmt", dlg.FileName);
        try { Process.Start(new ProcessStartInfo(dlg.FileName) { UseShellExecute = true }); } catch { }
    }

    [RelayCommand]
    private async Task ExportJsonAsync()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "JSON Data (*.json)|*.json",
            FileName = $"LaptopTester_Report_{DateTime.Now:yyyyMMdd_HHmm}.json"
        };
        if (dlg.ShowDialog() != true) return;
        var session = await BuildSessionAsync();
        await _historyService.ExportJsonAsync(dlg.FileName, session);
        ExportStatus = _loc.Format("Report.ExportedJsonFmt", dlg.FileName);
    }
}

public partial class HistoryViewModel : ObservableObject
{
    private readonly HistoryReportService _historyService;
    private readonly LocalizationService _loc;

    [ObservableProperty] private QuickTestSession? _selectedSession;
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private string _titleText = "";
    [ObservableProperty] private string _refreshBtnText = "";
    [ObservableProperty] private string _clearBtnText = "";
    public ObservableCollection<QuickTestSession> Sessions { get; } = new();

    public HistoryViewModel(HistoryReportService historyService, LocalizationService loc)
    {
        _historyService = historyService;
        _loc = loc;
        _loc.LanguageChanged += RefreshLabels;
        RefreshLabels();
    }

    private void RefreshLabels()
    {
        TitleText = _loc.Get("History.Title");
        RefreshBtnText = _loc.Get("History.Refresh");
        ClearBtnText = _loc.Get("History.Clear");
        StatusText = _loc.Format("History.CountFmt", Sessions.Count);
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        string? prevId = SelectedSession?.Id;
        var list = await _historyService.LoadSessionsAsync();
        Sessions.Clear();
        foreach (var s in list) Sessions.Add(s);
        StatusText = _loc.Format("History.CountFmt", Sessions.Count);

        // Auto-select the most recent saved session so Session Details is never empty when history exists
        SelectedSession = !string.IsNullOrEmpty(prevId)
            ? Sessions.FirstOrDefault(s => s.Id == prevId) ?? Sessions.FirstOrDefault()
            : Sessions.FirstOrDefault();
    }

    [RelayCommand]
    private async Task DeleteSelectedAsync()
    {
        if (SelectedSession is null) return;
        _historyService.DeleteSession(SelectedSession.Id);
        SelectedSession = null;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ClearAllAsync()
    {
        _historyService.ClearAllHistory();
        SelectedSession = null;
        await LoadAsync();
    }
}

public partial class SettingsViewModel : ObservableObject
{
    private static readonly Regex ChangelogUrlRegex = new(
        @"https://github\.com/[^\s\)\]]+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly LocalizationService _loc;
    private readonly HistoryReportService _historyService;
    private readonly GitHubUpdateService _updateService;
    private readonly Action _shutdownApp;
    private readonly bool _isInitializing = true;
    private UpdateCheckResult? _latestCheck;

    public event Action<UpdateCheckResult>? UpdateStatusChanged;

    [ObservableProperty] private string _privilegeText = "";
    [ObservableProperty] private string _historyFolder = "";
    [ObservableProperty] private string _titleText = "";
    [ObservableProperty] private string _privilegeHeader = "";

    // User Preferences (Theme + Language)
    [ObservableProperty] private string _selectedTheme = "Dark";
    [ObservableProperty] private string _selectedLanguage = "en";

    // In-App GitHub Updater State
    [ObservableProperty] private string _currentVersionText = "";
    [ObservableProperty] private string _installModeBadge = "";
    [ObservableProperty] private string _lastCheckedText = "Never";
    [ObservableProperty] private bool _autoCheckUpdates = true;
    [ObservableProperty] private string _gitHubTokenInput = "";
    [ObservableProperty] private bool _isCheckingUpdates;
    [ObservableProperty] private bool _isDownloadingUpdate;
    [ObservableProperty] private bool _hasAvailableUpdate;
    [ObservableProperty] private string _availableUpdateTag = "";
    [ObservableProperty] private string _updateStatusText = "Click 'Check for Updates' to check GitHub for a newer release.";
    [ObservableProperty] private int _updateDownloadPercent;
    [ObservableProperty] private string _updateReleaseNotes = "";
    [ObservableProperty] private string _releaseChangelogUrl = "";
    [ObservableProperty] private bool _hasReleaseNotes;
    [ObservableProperty] private string _updateReleaseUrl = GitHubUpdateService.DefaultReleasesUrl;
    [ObservableProperty] private string _buildIntegritySummary = "";

    public bool IsUpdateIdle => !IsCheckingUpdates && !IsDownloadingUpdate;
    public bool CanInstallUpdate => HasAvailableUpdate && IsUpdateIdle && _latestCheck?.PrimaryAsset is not null;

    public SettingsViewModel(
        LocalizationService loc,
        HistoryReportService historyService,
        GitHubUpdateService? updateService = null,
        Action? shutdownApp = null)
    {
        _loc = loc;
        _historyService = historyService;
        _updateService = updateService ?? new GitHubUpdateService();
        _shutdownApp = shutdownApp ?? (() => Application.Current?.Dispatcher.Invoke(() => Application.Current.Shutdown()));

        PrivilegeText = HardwareService.IsCurrentProcessAdministrator()
            ? "Administrator — Full hardware, drive health & motherboard sensor access enabled"
            : "Standard User — Core checks work normally (run as Administrator to read CPU motherboard temperature sensors)";
        HistoryFolder = _historyService.HistoryDirectory;

        CurrentVersionText = $"v{GitHubUpdateService.GetCurrentVersion()}";
        InstallModeBadge = FormatInstallMode(GitHubUpdateService.DetectInstallMode(Environment.ProcessPath));
        UpdateReleaseUrl = _updateService.ReleasesPageUrl;

        var saved = _updateService.LoadSettings();
        _autoCheckUpdates = saved.AutoCheckOnStartup;
        _gitHubTokenInput = saved.GitHubToken ?? "";
        _selectedTheme = ThemeManager.NormalizePreference(saved.ThemeMode);
        _selectedLanguage = LocalizationService.NormalizeLanguage(saved.Language);
        LastCheckedText = saved.LastCheckedAt.HasValue
            ? saved.LastCheckedAt.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
            : "Never";

        RefreshBuildIntegritySummary(saved);
        _loc.LanguageChanged += RefreshLabels;
        _isInitializing = false;
        RefreshLabels();
    }

    private void RefreshBuildIntegritySummary(UpdaterSettings saved)
    {
        string commit = GitHubUpdateService.GetCurrentCommitSha() ?? "local-dev";
        string shortCommit = commit.Length > 12 ? commit[..12] : commit;
        string appliedSha = string.IsNullOrWhiteSpace(saved.InstalledHotfixSha256)
            ? _loc.Get("Settings.IntegrityAuto")
            : saved.InstalledHotfixSha256;
        BuildIntegritySummary = _loc.Format("Settings.IntegrityFmt", shortCommit, appliedSha);
    }

    private void RefreshLabels()
    {
        TitleText = _loc.Get("Settings.Title");
        PrivilegeHeader = _loc.Get("Settings.Privilege");
        PrivilegeText = HardwareService.IsCurrentProcessAdministrator()
            ? _loc.Get("Settings.PrivilegeAdmin")
            : _loc.Get("Settings.PrivilegeStd");

        var mode = _latestCheck?.InstallMode ?? GitHubUpdateService.DetectInstallMode(Environment.ProcessPath);
        InstallModeBadge = FormatInstallMode(mode);

        var saved = _updateService.LoadSettings();
        LastCheckedText = saved.LastCheckedAt.HasValue
            ? saved.LastCheckedAt.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
            : _loc.Get("Common.Never");

        if (_latestCheck is null)
            UpdateStatusText = _loc.Get("Settings.UpdatesDefaultStatus");

        RefreshBuildIntegritySummary(saved);
    }

    [RelayCommand]
    private void SetTheme(string mode)
    {
        string normalized = ThemeManager.NormalizePreference(mode);
        SelectedTheme = normalized;
        ThemeManager.ApplyTheme(normalized);
        var s = _updateService.LoadSettings();
        s.ThemeMode = normalized;
        _updateService.SaveSettings(s);
    }

    [RelayCommand]
    private void SetLanguage(string languageCode)
    {
        string normalized = LocalizationService.NormalizeLanguage(languageCode);
        SelectedLanguage = normalized;
        _loc.SetLanguage(normalized);
        var s = _updateService.LoadSettings();
        s.Language = normalized;
        _updateService.SaveSettings(s);
    }

    partial void OnAutoCheckUpdatesChanged(bool value)
    {
        if (_isInitializing) return;
        var s = _updateService.LoadSettings();
        s.AutoCheckOnStartup = value;
        _updateService.SaveSettings(s);
    }

    partial void OnIsCheckingUpdatesChanged(bool value)
    {
        OnPropertyChanged(nameof(IsUpdateIdle));
        OnPropertyChanged(nameof(CanInstallUpdate));
    }

    partial void OnIsDownloadingUpdateChanged(bool value)
    {
        OnPropertyChanged(nameof(IsUpdateIdle));
        OnPropertyChanged(nameof(CanInstallUpdate));
    }

    partial void OnHasAvailableUpdateChanged(bool value) => OnPropertyChanged(nameof(CanInstallUpdate));

    [RelayCommand]
    public async Task CheckForUpdatesAsync()
    {
        if (IsCheckingUpdates || IsDownloadingUpdate) return;
        IsCheckingUpdates = true;
        UpdateStatusText = _loc.Get("Settings.UpdatesChecking");
        try
        {
            var res = await _updateService.CheckForUpdatesAsync(
                tokenOverride: string.IsNullOrWhiteSpace(GitHubTokenInput) ? null : GitHubTokenInput.Trim());
            ApplyCheckResult(res);
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    public async Task CheckQuietlyOnStartupAsync()
    {
        if (!AutoCheckUpdates || IsCheckingUpdates || IsDownloadingUpdate) return;
        IsCheckingUpdates = true;
        try
        {
            var res = await _updateService.CheckForUpdatesAsync(
                tokenOverride: string.IsNullOrWhiteSpace(GitHubTokenInput) ? null : GitHubTokenInput.Trim());
            if (res.LatestRelease is not null)
                ApplyCheckResult(res);
        }
        catch { }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    [RelayCommand]
    public async Task InstallUpdateAsync()
    {
        if (_latestCheck is null || !_latestCheck.IsUpdateAvailable || _latestCheck.PrimaryAsset is null)
            return;
        if (IsDownloadingUpdate || IsCheckingUpdates)
            return;

        IsDownloadingUpdate = true;
        UpdateDownloadPercent = 0;
        try
        {
            var progress = new Progress<UpdateDownloadProgress>(p =>
            {
                UpdateDownloadPercent = p.Percent;
                UpdateStatusText = p.StatusText;
            });

            var prepared = await _updateService.DownloadAndVerifyAsync(
                _latestCheck,
                progress,
                tokenOverride: string.IsNullOrWhiteSpace(GitHubTokenInput) ? null : GitHubTokenInput.Trim());

            UpdateStatusText = prepared.InstallMode == AppInstallMode.Portable
                ? _loc.Format("Settings.UpdatingPortableFmt", Path.GetFileName(prepared.TargetExePath))
                : _loc.Format("Settings.UpdatingInstallerFmt", prepared.VersionTag);

            _updateService.LaunchUpdaterProcess(prepared);
            _shutdownApp();
        }
        catch (Exception ex)
        {
            UpdateStatusText = _loc.Format("Settings.UpdateFailedFmt", ex.Message);
        }
        finally
        {
            IsDownloadingUpdate = false;
        }
    }

    [RelayCommand]
    private void SaveToken()
    {
        var s = _updateService.LoadSettings();
        s.GitHubToken = string.IsNullOrWhiteSpace(GitHubTokenInput) ? null : GitHubTokenInput.Trim();
        _updateService.SaveSettings(s);
        UpdateStatusText = string.IsNullOrWhiteSpace(s.GitHubToken)
            ? _loc.Get("Settings.TokenCleared")
            : _loc.Get("Settings.TokenSaved");
    }

    [RelayCommand]
    private void OpenReleasePage()
    {
        if (!GitHubUpdateService.IsTrustedGitHubUrl(UpdateReleaseUrl)) return;
        try
        {
            Process.Start(new ProcessStartInfo(UpdateReleaseUrl) { UseShellExecute = true });
        }
        catch { }
    }

    [RelayCommand]
    private void OpenChangelogUrl()
    {
        if (string.IsNullOrWhiteSpace(ReleaseChangelogUrl)) return;
        if (!GitHubUpdateService.IsTrustedGitHubUrl(ReleaseChangelogUrl)) return;
        try
        {
            Process.Start(new ProcessStartInfo(ReleaseChangelogUrl) { UseShellExecute = true });
        }
        catch { }
    }

    [RelayCommand]
    private void OpenHistoryFolder()
    {
        try
        {
            Directory.CreateDirectory(HistoryFolder);
            Process.Start(new ProcessStartInfo("explorer.exe", HistoryFolder) { UseShellExecute = true });
        }
        catch { }
    }

    /// <summary>Cleans raw GitHub release markdown (strips **Full Changelog** duplicates, markdown headings/bold markers) and extracts a single changelog URL.</summary>
    public static (string FormattedBody, string? ChangelogUrl) FormatReleaseNotes(string? rawNotes)
    {
        if (string.IsNullOrWhiteSpace(rawNotes))
            return ("", null);

        var lines = rawNotes.Replace("\r\n", "\n").Split('\n');
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sb = new StringBuilder();
        string? changelogUrl = null;

        foreach (string raw in lines)
        {
            string line = raw.Trim();
            if (string.IsNullOrEmpty(line))
            {
                if (sb.Length > 0 && !sb.ToString().EndsWith("\n\n", StringComparison.Ordinal))
                    sb.AppendLine();
                continue;
            }

            if (line.Contains("Full Changelog", StringComparison.OrdinalIgnoreCase))
            {
                var m = ChangelogUrlRegex.Match(line);
                if (m.Success && changelogUrl is null)
                    changelogUrl = m.Value.TrimEnd('.', ',', ';');
                continue;
            }

            // Strip markdown heading prefixes & bold markers cleanly
            string cleaned = line;
            if (cleaned.StartsWith("### ", StringComparison.Ordinal)) cleaned = cleaned[4..].Trim();
            else if (cleaned.StartsWith("## ", StringComparison.Ordinal)) cleaned = cleaned[3..].Trim();
            else if (cleaned.StartsWith("# ", StringComparison.Ordinal)) cleaned = cleaned[2..].Trim();
            else if (cleaned.StartsWith("- ", StringComparison.Ordinal) || cleaned.StartsWith("* ", StringComparison.Ordinal))
                cleaned = "• " + cleaned[2..].Trim();

            cleaned = cleaned.Replace("**", "").Replace("`", "");

            if (!seen.Add(cleaned))
                continue;

            sb.AppendLine(cleaned);
        }

        string body = sb.ToString().Trim();
        if (string.IsNullOrEmpty(body) && !string.IsNullOrEmpty(changelogUrl))
            body = "View the full list of commits and changes on GitHub.";

        return (body, changelogUrl);
    }

    private void ApplyCheckResult(UpdateCheckResult res)
    {
        _latestCheck = res;
        HasAvailableUpdate = res.IsUpdateAvailable && res.PrimaryAsset is not null;
        AvailableUpdateTag = res.LatestRelease?.TagName ?? "";
        UpdateStatusText = res.StatusMessage;

        var (formattedNotes, changelogUrl) = FormatReleaseNotes(res.LatestRelease?.ReleaseNotes);
        if (string.Equals(formattedNotes, "View the full list of commits and changes on GitHub.", StringComparison.Ordinal))
            formattedNotes = _loc.Get("Settings.ReleaseNotesFallback");
        UpdateReleaseNotes = formattedNotes;
        ReleaseChangelogUrl = changelogUrl ?? "";
        HasReleaseNotes = !string.IsNullOrWhiteSpace(formattedNotes) || !string.IsNullOrWhiteSpace(changelogUrl);

        UpdateReleaseUrl = res.LatestRelease?.HtmlUrl ?? _updateService.ReleasesPageUrl;
        InstallModeBadge = FormatInstallMode(res.InstallMode);

        var s = _updateService.LoadSettings();
        LastCheckedText = s.LastCheckedAt.HasValue
            ? s.LastCheckedAt.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
            : DateTime.Now.ToString("yyyy-MM-dd HH:mm");
        RefreshBuildIntegritySummary(s);

        OnPropertyChanged(nameof(CanInstallUpdate));
        UpdateStatusChanged?.Invoke(res);
    }

    private string FormatInstallMode(AppInstallMode mode) => mode switch
    {
        AppInstallMode.Installer => _loc.Get("Settings.ModeInstalled"),
        AppInstallMode.Portable => _loc.Get("Settings.ModePortable"),
        _ => _loc.Get("Settings.ModeDev")
    };
}
