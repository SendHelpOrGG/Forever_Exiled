using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ForeverExiled.App.Theming;
using ForeverExiled.Core.Formatting;
using ForeverExiled.Core.Models;
using ForeverExiled.Core.Net;

namespace ForeverExiled.App.ViewModels;

/// <summary>Settings: league, crawl depth, pacing, cache maintenance and exports.</summary>
public partial class MainViewModel
{
    private IndexState? _lastIndexState;

    private void BuildPillCollections()
    {
        foreach (var depth in new[] { 6, 10, 12, 20, 30 })
        {
            DepthPills.Add(new PillItem(depth.ToString(), depth.ToString(), string.Empty, SelectDepthPill));
        }

        foreach (var pacing in new[] { 3, 5, 8, 12 })
        {
            PacingPills.Add(new PillItem(pacing.ToString(), pacing + "s", string.Empty, SelectPacingPill));
        }

        GradingPills.Add(new PillItem("quick", "QUICK", string.Empty, SelectGradingPill));
        GradingPills.Add(new PillItem("full", "FULL", string.Empty, SelectGradingPill));

        foreach (var popularity in new[] { 0.5, 1.0, 2.0, 3.0, 5.0 })
        {
            PopularityPills.Add(new PillItem(
                popularity.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture),
                popularity.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "%",
                string.Empty,
                SelectPopularityPill));
        }
    }

    /// <summary>Settings has two panes: the stored options, and the palette picker.</summary>
    [ObservableProperty]
    private bool _themesPaneActive;

    /// <summary>
    /// The league the settings card shows, in the card's own case. A dropdown, because the list is two
    /// hundred and forty leagues long and three segments of it were never a choice: the league a
    /// reader wants is usually their own private one, and that was the one the segments could not show.
    /// </summary>
    public string SelectedLeagueText =>
        string.IsNullOrWhiteSpace(SelectedLeagueName) ? "CHOOSE" : SelectedLeagueName.ToUpperInvariant();

    [RelayCommand]
    private async Task PickLeagueAsync()
    {
        var page = Application.Current?.Windows.FirstOrDefault()?.Page;
        if (page is null)
        {
            return;
        }

        if (LeagueNames.Count == 0)
        {
            await RefreshLeaguesSilentlyAsync().ConfigureAwait(true);
        }

        if (LeagueNames.Count == 0)
        {
            StatusMessage = "No leagues listed yet — press SYNC once, then pick.";
            return;
        }

        var chosen = await page
            .DisplayActionSheetAsync("League", "Cancel", null, LeagueNames.ToArray())
            .ConfigureAwait(true);

        if (!string.IsNullOrEmpty(chosen) && !string.Equals(chosen, "Cancel", StringComparison.Ordinal))
        {
            SelectedLeagueName = chosen;
            StatusMessage = $"League set to {chosen} — press SYNC to load its ladder.";
        }
    }

    /// <summary>
    /// What the settings were when the page was opened. Save keeps the edits, Cancel puts this back:
    /// the page writes every change straight through (a theme has to apply to be judged), so undo is
    /// the only way to keep the two buttons honest.
    /// </summary>
    private AppSettings? _settingsDraft;

    private void BeginSettingsDraft() => _settingsDraft = _settings.Clone();

    [RelayCommand]
    private void SaveSettings()
    {
        _store.SaveSettings(_settings);
        _settingsDraft = null;
        StatusMessage = "Settings saved.";
        SelectTab(AppTab.ClusterJewels);
    }

    [RelayCommand]
    private void CancelSettings()
    {
        if (_settingsDraft is not null)
        {
            RestoreSettings(_settingsDraft);
            _settingsDraft = null;
        }

        StatusMessage = "Settings left as they were.";
        SelectTab(AppTab.ClusterJewels);
    }

    /// <summary>Puts a snapshot of the settings back, and re-applies everything that reads them.</summary>
    private void RestoreSettings(AppSettings draft)
    {
        _settings.LeagueUrl = draft.LeagueUrl;
        _settings.MinPopularityPercent = draft.MinPopularityPercent;
        _settings.MaxSkills = draft.MaxSkills;
        _settings.GradeEverySkill = draft.GradeEverySkill;
        _settings.PreferCharacterPages = draft.PreferCharacterPages;
        _settings.ShowUniqueJewels = draft.ShowUniqueJewels;
        _settings.SampleDepth = draft.SampleDepth;
        _settings.PacingSeconds = draft.PacingSeconds;
        _settings.Theme = draft.Theme;

        _store.SaveSettings(_settings);

        var pace = TimeSpan.FromSeconds(Math.Clamp(_settings.PacingSeconds, 2, 60));
        _sync.Client.Pacer.Interval = pace;
        _sync.Client.Pacer.Floor = pace;

        ShowUniqueJewels = _settings.ShowUniqueJewels;
        ThemeManager.Apply(_settings.Theme);
        RefreshSettingsSurface();
        Publish();
    }


    [RelayCommand]
    private void ShowGeneralPane() => ThemesPaneActive = false;

    [RelayCommand]
    private void ShowThemesPane() => ThemesPaneActive = true;

    private void BuildThemeOptions()
    {
        foreach (var theme in ThemeCatalog.Tokens)
        {
            ThemeOptions.Add(new ThemeOptionItem(theme, SelectTheme));
        }

        RefreshThemeSelection();
    }

    /// <summary>
    /// Repaints the app and remembers the choice. The palette is applied first, so the picker's own
    /// highlight is already in the new accent by the time it is redrawn.
    /// </summary>
    private void SelectTheme(ThemeOptionItem theme)
    {
        if (!ThemeManager.Apply(theme.Key))
        {
            RefreshThemeSelection();
            return;
        }

        DataSourceColor = IsSampleData ? ThemeManager.ColorOf("Warning") : ThemeManager.ColorOf("Success");

        // the one place a colour is baked into a view model rather than read by XAML: the meta
        // table's stat card bars. Cheap to rebuild, and it must not keep the old accent.
        RebuildMetaView();
        _settings.Theme = theme.Key;
        _store.SaveSettings(_settings);
        RefreshThemeSelection();
        StatusMessage = $"Theme set to {theme.Label}.";
    }

    private void RefreshThemeSelection()
    {
        foreach (var option in ThemeOptions)
        {
            option.IsSelected = option.Key == ThemeManager.Current.Id;
        }

        SettingsThemeText = ThemeManager.Current.Label + " \u00b7 " + ThemeManager.Current.Tag;
    }

    private void RefreshSettingsSurface()
    {
        SettingsSampleDepthText = _settings.SampleDepth + " builds per skill";
        SettingsPacingText = _settings.PacingSeconds + "s between requests";
        SettingsPopularityText = DpsFormatter.Percent(_settings.MinPopularityPercent) + " popularity floor";
        SettingsGradingText = _settings.GradeEverySkill
            ? "one request per skill · top builds"
            : "one request for the ladder · partial DPS";

        foreach (var pill in GradingPills)
        {
            pill.IsSelected = (pill.Key == "full") == _settings.GradeEverySkill;
        }

        foreach (var pill in DepthPills)
        {
            pill.IsSelected = pill.Key == _settings.SampleDepth.ToString();
        }

        foreach (var pill in PacingPills)
        {
            pill.IsSelected = pill.Key == _settings.PacingSeconds.ToString();
        }

        var popularityKey = _settings.MinPopularityPercent.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        foreach (var pill in PopularityPills)
        {
            pill.IsSelected = pill.Key == popularityKey;
        }


        RefreshThemeSelection();
        CacheSizeText = FormatBytes(_store.GetCacheSizeBytes());
        DataFolderText = _store.Root;

        if (_lastIndexState is not null)
        {
            var active = _lastIndexState.BuildLeagues.FirstOrDefault(l =>
                string.Equals(l.Url, _settings.LeagueUrl, StringComparison.OrdinalIgnoreCase));
            if (active is not null)
            {
                SelectedLeagueName = active.Name;
            }
        }
    }

    private void SelectDepthPill(PillItem pill)
    {
        if (int.TryParse(pill.Key, out var depth))
        {
            _settings.SampleDepth = depth;
            _store.SaveSettings(_settings);
            RefreshSettingsSurface();
            StatusMessage = $"Sample depth set to {depth} builds per skill — press SYNC to re-cut the ladder at that depth.";
        }
    }

    private void SelectGradingPill(PillItem pill)
    {
        _settings.GradeEverySkill = string.Equals(pill.Key, "full", StringComparison.Ordinal);
        _store.SaveSettings(_settings);
        RefreshSettingsSurface();
        StatusMessage = _settings.GradeEverySkill
            ? "Full grading: one request per skill, so each skill is ranked on its own top builds - the numbers the site shows."
            : "Quick grading: one request for the whole ladder. Fast, but the skills then share one page of builds and their DPS is not comparable to the site's.";
    }

    private void SelectPacingPill(PillItem pill)
    {
        if (!int.TryParse(pill.Key, out var seconds))
        {
            return;
        }

        _settings.PacingSeconds = seconds;
        _sync.Client.Pacer.Floor = TimeSpan.FromSeconds(seconds);
        _sync.Client.Pacer.Interval = TimeSpan.FromSeconds(seconds);
        _store.SaveSettings(_settings);
        RefreshSettingsSurface();
        StatusMessage = $"poe.ninja requests are now paced at one every {seconds}s.";
    }

    private void SelectPopularityPill(PillItem pill)
    {
        if (!double.TryParse(
                pill.Key,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out var popularity))
        {
            return;
        }

        _settings.MinPopularityPercent = popularity;
        _store.SaveSettings(_settings);
        RefreshSettingsSurface();
        Publish();
        StatusMessage = $"Popularity floor set to {DpsFormatter.Percent(popularity)}.";
    }

    partial void OnSelectedLeagueNameChanged(string value)
    {
        OnPropertyChanged(nameof(SelectedLeagueText));

        if (_lastIndexState is null || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var league = _lastIndexState.BuildLeagues.FirstOrDefault(l =>
            string.Equals(l.Name, value, StringComparison.OrdinalIgnoreCase));
        if (league is null)
        {
            return;
        }

        _settings.LeagueUrl = league.Url;
        _store.SaveSettings(_settings);
        StatusMessage = $"League set to {league.Name} — press Sync to load its ladder.";
    }

    [RelayCommand]
    private async Task RefreshLeaguesAsync()
    {
        await RefreshLeaguesSilentlyAsync().ConfigureAwait(true);
        StatusMessage = LeagueNames.Count == 0
            ? "Could not read the league list."
            : $"{LeagueNames.Count} leagues available.";
    }

    [RelayCommand]
    private async Task ClearCacheAsync()
    {
        _store.ClearCache();
        CacheSizeText = FormatBytes(_store.GetCacheSizeBytes());
        StatusMessage = "Cached snapshots and diagnostics deleted.";
        await Task.CompletedTask.ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task OpenDataFolderAsync()
    {
        try
        {
            await Launcher.Default.OpenAsync(new Uri(_store.Root)).ConfigureAwait(true);
        }
        catch (Exception)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = _store.Root,
                    UseShellExecute = true,
                });
            }
            catch (Exception ex)
            {
                StatusMessage = "Could not open the data folder: " + ex.Message;
            }
        }
    }

    /// <summary>
    /// The log this run is writing, opened in Notepad++. Notepad++ by request, and it earns the
    /// request: the log is read by searching it and by looking at the same lines twice, which the
    /// stock Windows editor makes harder than it needs to be.
    ///
    /// The install is looked for in the two places it is put and then handed to the shell, so a copy
    /// that lives somewhere else - or one registered through App Paths - still opens. When there is
    /// no Notepad++ at all the file goes to whatever Windows would open it with, and failing that it
    /// is shown selected in its folder.
    /// </summary>
    [RelayCommand]
    private async Task OpenLogFileAsync()
    {
        var path = _store.LogFile("census");
        if (!File.Exists(path))
        {
            await Launcher.Default.OpenAsync(new Uri(_store.LogFolder)).ConfigureAwait(true);
            StatusMessage = "No log yet this run — opened the folder it will be written to.";
            return;
        }

        var arguments = (char)34 + path + (char)34;

        if (StartEditor(FindNotepadPlusPlus() ?? "notepad++.exe", arguments))
        {
            StatusMessage = "Log file opened in Notepad++.";
            return;
        }

        try
        {
            await Launcher.Default.OpenAsync(new OpenFileRequest("census.log", new ReadOnlyFile(path))).ConfigureAwait(true);
            StatusMessage = "Log file opened.";
            return;
        }
        catch (Exception)
        {
            // no Notepad++ and nothing associated with .log; showing the file is still "here it is"
        }

        if (StartEditor("explorer.exe", "/select," + arguments))
        {
            StatusMessage = "Opened the log's folder — Notepad++ was not found.";
        }
        else
        {
            StatusMessage = "Could not open the log file.";
        }
    }

    /// <summary>Where Notepad++ puts itself, newest installer first. Null when neither place has it.</summary>
    private static string? FindNotepadPlusPlus()
    {
        var folders = new[]
        {
            Environment.GetEnvironmentVariable("ProgramFiles"),
            Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
        };

        return folders
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .Select(folder => Path.Combine(folder!, "Notepad++", "notepad++.exe"))
            .FirstOrDefault(File.Exists);
    }

    /// <summary>One process start that reports whether it happened, so the caller can try the next.</summary>
    private static bool StartEditor(string fileName, string arguments)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = true,
            });
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    [RelayCommand]
    private void CopyDataPath()
    {
        _ = Clipboard.Default.SetTextAsync(_store.Root);
        StatusMessage = "Data folder path copied to the clipboard.";
    }

    [RelayCommand]
    private async Task ExportReportAsync()
    {
        try
        {
            var builder = new StringBuilder();
            builder.AppendLine("skill,cluster_size,combination,builds,sample_size,percent,avg_dps,top_build,top_build_class,grant_type,passives");

            foreach (var profile in _analysis.Profiles)
            {
                foreach (var combo in profile.Large.Concat(profile.Medium).Concat(profile.Small))
                {
                    builder.AppendLine(string.Join(',',
                        Csv(profile.Skill),
                        Csv(combo.Size.ToLabel()),
                        Csv(combo.Label),
                        combo.BuildCount.ToString(),
                        profile.SampledBuilds.ToString(),
                        combo.PercentOfBuilds.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                        Math.Round(combo.AverageDps).ToString("0", System.Globalization.CultureInfo.InvariantCulture),
                        Csv(combo.TopBuildName),
                        Csv(combo.TopBuildClass),
                        Csv(combo.GrantType),
                        Csv(combo.PassivesLabel)));
                }
            }

            var path = Path.Combine(
                FileSystem.Current.AppDataDirectory,
                $"forever-exiled-clusters-{DateTime.Now:yyyyMMdd-HHmm}.csv");

            await File.WriteAllTextAsync(path, builder.ToString()).ConfigureAwait(true);
            StatusMessage = "Report exported to " + path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = "Export failed: " + ex.Message;
        }
    }

    [RelayCommand]
    private async Task AnalyzeAllAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (_snapshot.IsSample)
        {
            StatusMessage = "The bundled sample snapshot is read-only — sync live data first.";
            return;
        }

        // a skill is only finished when every build it lists has been read - "has at least one
        // sample" is not the same thing, and saying so while a hero card reads "21 of 40" was a
        // contradiction on screen
        var profiles = _analysis.Profiles.ToList();
        var pending = profiles
            .Where(p => p.PendingBuilds > 0)
            .Select(p => p.Skill)
            .ToList();

        if (pending.Count == 0)
        {
            StatusMessage = profiles.Count == 0
                ? "Nothing tracked yet — press SYNC."
                : $"Every tracked skill is sampled to its top builds ({profiles.Count} skills).";
            return;
        }

        var outstanding = profiles.Sum(p => p.PendingBuilds);

        _cancellation = new CancellationTokenSource();
        var token = _cancellation.Token;
        BeginBusy("SAMPLING ALL SKILLS", $"{pending.Count} skills, {outstanding} builds outstanding");
        ClearError();

        var progress = new Progress<SyncProgress>(OnSyncProgress);

        try
        {
            _snapshot = await _sync
                .SampleManyAsync(_snapshot, pending, _settings.SampleDepth, progress, token)
                .ConfigureAwait(true);
            Publish();
            StatusMessage = $"Sampled {_analysis.Global.CharactersSampled} builds across {_analysis.Profiles.Count} skills.";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Bulk sampling cancelled — progress so far is cached.";
            Publish();
        }
        catch (Exception ex) when (ex is PoeDataException or HttpRequestException or TaskCanceledException)
        {
            ReportError("Bulk sampling failed", ex);
        }
        finally
        {
            EndBusy();
            _cancellation?.Dispose();
            _cancellation = null;
        }
    }

    private static string Csv(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var needsQuotes = value.Contains(',') || value.Contains('"') || value.Contains('\n');
        var escaped = value.Replace("\"", "\"\"");
        return needsQuotes ? "\"" + escaped + "\"" : escaped;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 KB";
        }

        if (bytes < 1024 * 1024)
        {
            return Math.Round(bytes / 1024d, 1) + " KB";
        }

        return Math.Round(bytes / (1024d * 1024d), 1) + " MB";
    }
}
