using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ForeverExiled.App.Theming;
using ForeverExiled.App.Models;

namespace ForeverExiled.App.ViewModels;

/// <summary>
/// Settings: sample analysis, palette and local paperwork, plus the public Faustus economy's league,
/// history, refresh, row motion and User-Agent contact options. There is no account crawl or trade-search flow.
/// </summary>
public partial class MainViewModel
{
    /// <summary>The selected-league Economy snapshot shown by the Settings open-file action.</summary>
    public string EconomySnapshotPath => _store.EconomyPricesPath;

    private void BuildPillCollections()
    {
        foreach (var depth in new[] { 6, 10, 12, 20, 30 })
        {
            DepthPills.Add(new PillItem(depth.ToString(), depth.ToString(), string.Empty, SelectDepthPill));
        }

        foreach (var popularity in new[] { 0.5, 1.0, 2.0, 3.0, 5.0 })
        {
            PopularityPills.Add(new PillItem(
                popularity.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture),
                popularity.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "%",
                string.Empty,
                SelectPopularityPill));
        }
    }

    /// <summary>The selected Settings section: general, economy, appearance or device.</summary>
    [ObservableProperty]
    private string _settingsSection = "general";

    public bool IsSettingsGeneralActive => SettingsSection == "general";

    public bool IsSettingsEconomyActive => SettingsSection == "economy";

    public bool IsSettingsAppearanceActive => SettingsSection == "appearance";

    public bool IsSettingsDeviceActive => SettingsSection == "device";

    /// <summary>Kept for callers that still ask for the palette pane by its old name.</summary>
    public bool ThemesPaneActive => SettingsSection == "appearance";

    partial void OnSettingsSectionChanged(string value)
    {
        OnPropertyChanged(nameof(IsSettingsGeneralActive));
        OnPropertyChanged(nameof(IsSettingsEconomyActive));
        OnPropertyChanged(nameof(IsSettingsAppearanceActive));
        OnPropertyChanged(nameof(IsSettingsDeviceActive));
        OnPropertyChanged(nameof(ThemesPaneActive));
    }

    [ObservableProperty]
    private bool _settingsHasUnsavedChanges;

    [ObservableProperty]
    private string _settingsSaveStateText = "All changes saved";

    [ObservableProperty]
    private string _settingsSaveDetailText = "No unsaved changes";

    /// <summary>
    /// What the settings were when the page was opened. Save keeps the edits, Cancel puts this back:
    /// the page writes every change straight through (a theme has to apply to be judged), so undo is
    /// the only way to keep the two buttons honest.
    /// </summary>
    private AppSettings? _settingsDraft;

    private void BeginSettingsDraft()
    {
        _settingsDraft = _settings.Clone();
        RefreshSettingsDirtyState();
    }

    /// <summary>Compares the live settings with the draft taken when Settings opened.</summary>
    private static bool CardNamesEqual(List<string>? left, List<string>? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left is null || right is null) return false;
        return left.Count == right.Count && left.SequenceEqual(right, StringComparer.OrdinalIgnoreCase);
    }

    private void RefreshSettingsDirtyState()
    {
        if (_settingsDraft is null)
        {
            SettingsHasUnsavedChanges = false;
            SettingsSaveStateText = "All changes saved";
            SettingsSaveDetailText = "No unsaved changes";
            return;
        }

        var changes = 0;
        if (Math.Abs(_settings.MinPopularityPercent - _settingsDraft.MinPopularityPercent) > 0.0001) changes++;
        if (_settings.ShowUniqueJewels != _settingsDraft.ShowUniqueJewels) changes++;
        if (_settings.SampleDepth != _settingsDraft.SampleDepth) changes++;
        if (!string.Equals(_settings.Theme, _settingsDraft.Theme, StringComparison.Ordinal)) changes++;
        if (!string.Equals(_settings.EconomyLeague, _settingsDraft.EconomyLeague, StringComparison.Ordinal)) changes++;
        if (_settings.EconomyHistoryHours != _settingsDraft.EconomyHistoryHours) changes++;
        if (!string.Equals((SettingsContactEmail ?? string.Empty).Trim(), _settingsDraft.ContactEmail.Trim(), StringComparison.Ordinal)) changes++;
        if (_settings.AnimateMarketRows != _settingsDraft.AnimateMarketRows) changes++;
        if (_settings.AutoRefreshEconomy != _settingsDraft.AutoRefreshEconomy) changes++;
        if (_settings.ShowPrivateLeagues != _settingsDraft.ShowPrivateLeagues) changes++;
        if (!CardNamesEqual(_settings.EconomyDivinationCardNames, _settingsDraft.EconomyDivinationCardNames)) changes++;

        SettingsHasUnsavedChanges = changes > 0;
        SettingsSaveStateText = changes > 0 ? "Unsaved changes" : "All changes saved";
        SettingsSaveDetailText = changes > 0
            ? changes + (changes == 1 ? " unsaved change" : " unsaved changes")
            : "No unsaved changes";
    }

    partial void OnSettingsContactEmailChanged(string value)
    {
        if (_settingsDraft is not null)
        {
            RefreshSettingsDirtyState();
        }
    }

    [RelayCommand]
    private void SaveSettings()
    {
        _settings.ContactEmail = SettingsContactEmail.Trim();
        _store.SaveSettings(_settings);
        _economy.Configure(_settings);
        SettingsContactEmail = _settings.ContactEmail;
        RefreshEconomySettingsSurface();
        _settingsDraft = null;
        RefreshSettingsDirtyState();
        StatusMessage = "Settings saved.";
        ShowToast("Settings saved to this device");
        SelectTab(AppTab.ClusterJewels);
    }

    [RelayCommand]
    private void CancelSettings()
    {
        if (_settingsDraft is not null)
        {
            RestoreSettings(_settingsDraft);
            _settingsDraft = null;
            RefreshSettingsDirtyState();
        }

        StatusMessage = "Settings left as they were.";
        ShowToast("Changes reverted");
        SelectTab(AppTab.ClusterJewels);
    }

    /// <summary>Puts a snapshot of the settings back, and re-applies everything that reads them.</summary>
    private void RestoreSettings(AppSettings draft)
    {
        _settings.MinPopularityPercent = draft.MinPopularityPercent;
        _settings.ShowUniqueJewels = draft.ShowUniqueJewels;
        _settings.SampleDepth = draft.SampleDepth;
        _settings.Theme = draft.Theme;
        _settings.EconomyLeague = draft.EconomyLeague;
        _settings.EconomyHistoryHours = draft.EconomyHistoryHours;
        _settings.ContactEmail = draft.ContactEmail;
        _settings.AnimateMarketRows = draft.AnimateMarketRows;
        _settings.AutoRefreshEconomy = draft.AutoRefreshEconomy;
        _settings.ShowPrivateLeagues = draft.ShowPrivateLeagues;
        _settings.EconomyDivinationCardNames = draft.EconomyDivinationCardNames is null
            ? null
            : new List<string>(draft.EconomyDivinationCardNames);

        _store.SaveSettings(_settings);
        LoadDivinationCardSelection();
        _economy.Configure(_settings);

        ShowUniqueJewels = _settings.ShowUniqueJewels;
        SettingsContactEmail = _settings.ContactEmail;
        ThemeManager.Apply(_settings.Theme);
        RefreshSettingsSurface();
        RefreshEconomySettingsSurface();
        RefreshSettingsDirtyState();
        Publish();
    }

    [RelayCommand]
    private void ShowGeneralPane() => SettingsSection = "general";

    [RelayCommand]
    private void ShowThemesPane() => SettingsSection = "appearance";

    [RelayCommand]
    private void ShowSettingsGeneral() => SettingsSection = "general";

    [RelayCommand]
    private void ShowSettingsEconomy() => SettingsSection = "economy";

    [RelayCommand]
    private void ShowSettingsAppearance() => SettingsSection = "appearance";

    [RelayCommand]
    private void ShowSettingsDevice() => SettingsSection = "device";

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

        // the one place a colour is baked into a view model rather than read by XAML: the meta
        // table's stat card bars. Cheap to rebuild, and it must not keep the old accent.
        RebuildMetaView();
        _settings.Theme = theme.Key;
        _store.SaveSettings(_settings);
        RefreshThemeSelection();
        RefreshSettingsDirtyState();
        StatusMessage = $"Theme set to {theme.Label}.";
        ShowToast($"Palette: {theme.Label}");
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
        SettingsPopularityText = DpsFormatter.Percent(_settings.MinPopularityPercent) + " popularity floor";

        foreach (var pill in DepthPills)
        {
            pill.IsSelected = pill.Key == _settings.SampleDepth.ToString();
        }

        var popularityKey = _settings.MinPopularityPercent.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        foreach (var pill in PopularityPills)
        {
            pill.IsSelected = pill.Key == popularityKey;
        }

        RefreshThemeSelection();
        CacheSizeText = FormatBytes(_store.GetCacheSizeBytes());
        DataFolderText = _store.Root;
        RefreshSettingsDirtyState();
    }

    private void SelectDepthPill(PillItem pill)
    {
        if (int.TryParse(pill.Key, out var depth))
        {
            _settings.SampleDepth = depth;
            _store.SaveSettings(_settings);
            RefreshSettingsSurface();
            StatusMessage = $"Sample depth set to {depth} builds per skill.";
        }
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

    [RelayCommand]
    private async Task ClearCacheAsync()
    {
        await _economy.ClearCacheAsync().ConfigureAwait(true);
        CacheSizeText = FormatBytes(_store.GetCacheSizeBytes());
        StatusMessage = "Economy history, cached icons, diagnostics and logs deleted.";
        ShowToast("Cache cleared");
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

    /// <summary>Opens the selected-league prices.json snapshot in Windows Notepad.</summary>
    [RelayCommand]
    private async Task OpenEconomySnapshotAsync()
    {
        var path = _store.EconomyPricesPath;
        if (!File.Exists(path))
        {
            try
            {
                Directory.CreateDirectory(_store.EconomyRoot);
                await Launcher.Default.OpenAsync(new Uri(_store.EconomyRoot)).ConfigureAwait(true);
                StatusMessage = $"No cached Economy snapshot yet. Refresh Economy first; the file will be saved to {path}.";
            }
            catch (Exception ex)
            {
                StatusMessage = $"No Economy snapshot exists yet; refresh Economy to create {path}. {ex.Message}";
            }

            return;
        }

        var arguments = (char)34 + path + (char)34;
        var notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
        if (File.Exists(notepad) && StartEditor(notepad, arguments))
        {
            StatusMessage = "Economy snapshot opened in Notepad.";
            return;
        }

        // Do not use the .json file association here: it may be Visual Studio or another editor.
        // If Windows Notepad cannot be started, show the containing folder rather than opening
        // the snapshot in an unexpected application.
        try
        {
            await Launcher.Default.OpenAsync(new Uri(_store.EconomyRoot)).ConfigureAwait(true);
            StatusMessage = "Could not launch Notepad; opened the Economy folder. Snapshot: " + path;
        }
        catch (Exception ex)
        {
            StatusMessage = "Could not open the Economy folder. The snapshot is at " + path + ". " + ex.Message;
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

        var notepadPlusPlus = FindNotepadPlusPlus();
        if (notepadPlusPlus is not null && StartEditor(notepadPlusPlus, arguments))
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
        ShowToast("Path copied to the clipboard");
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
            ShowToast("Tables exported as CSV");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = "Export failed: " + ex.Message;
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
