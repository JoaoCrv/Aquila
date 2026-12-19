using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using Aquila.Models;
using Aquila.Services;
using Aquila.Services.LibreHardwareMonitor;
using Serilog.Events;
using Wpf.Ui;
using Wpf.Ui.Abstractions.Controls;

namespace Aquila.ViewModels.Pages
{
    public record PollingOption(string Label, int Ms);

    /// <summary>A named duration rather than a slider. The useful distinctions are "none", "barely" and
    /// "clearly", and a slider from 0 to 400 offers four hundred answers to a question with three.</summary>
    public record MotionOption(string Label, int Ms);

    /// <summary>A frame rate, named by its number: here the number IS the meaning, and anyone who has met a
    /// game's settings knows what it costs.</summary>
    public record FrameRateOption(string Label, int Fps);

    /// <summary>One entry in the theme list. <c>Id</c> is what goes into settings ("Light", "Dark",
    /// "System"); <c>Label</c> is what the user reads.</summary>
    public record ThemeOption(string Id, string Label);

    /// <summary>Settings' four tabs. Limits has one of its own because it is a list as long as the rest together.</summary>
    public enum SettingsTab { General, Appearance, Hardware, Limits }

    public partial class SettingsViewModel : ObservableObject, INavigationAware, IDisposable
    {
        private readonly UpdateService _updateService;
        private readonly SettingsService _settings;
        private readonly AquilaService _aquila;
        private readonly INavigationService _navigation;
        private readonly AppearanceService _theme;
        private readonly PresetService _presets;
        private readonly ThemeCatalog _themes;
        private readonly PawnIoService _pawnIo;

        /// <summary>
        /// When each family of readings stops being ordinary, edited in one place.
        ///
        /// One row per kind of reading — the part and the metric together — so a CPU at 83 °C can be warm
        /// while a GPU at 83 °C is ordinary. Rows are derived from the built-in presets, so a kind with no
        /// shared scale (watts, clocks) simply has none. Pressure is deliberately absent: it colours a value
        /// that has already been normalised, and its steps ARE that normalisation.
        /// </summary>
        public IReadOnlyList<ThresholdRow> Thresholds { get; }
        private bool _isInitialized = false;
        private bool _externalUpdate = false;

        public List<PollingOption> PollingIntervalOptions { get; } =
        [
            new("500 ms",  500),
            new("1 s",    1000),
            new("2 s",    2000),
            new("5 s",    5000),
        ];

        [ObservableProperty]
        private PollingOption _selectedPollingInterval = null!;

        /// <summary>Steps far enough apart to be told apart: 150/300/400 put Smooth and Relaxed a third apart,
        /// and they looked the same. Relaxed's 900 ms is nine tenths of the default one-second poll, the most
        /// Motion.Apply allows, so a sweep still arrives before the next reading; a faster poll lowers the
        /// ceiling further — at 500 ms Smooth and Relaxed are both held to 450.</summary>
        public List<MotionOption> MotionOptions { get; } =
        [
            new("Off",       0),
            new("Subtle",  300),
            new("Smooth",  600),
            new("Relaxed", 900),
        ];

        [ObservableProperty]
        private MotionOption _selectedMotion = null!;

        /// <summary>Each a whole share of a 60 Hz screen's refreshes, so every frame is held for the same number
        /// of them: 45 would hold one for two refreshes and the next for one, and the motion would limp.</summary>
        public List<FrameRateOption> FrameRateOptions { get; } =
        [
            new("15 fps", 15),
            new("20 fps", 20),
            new("30 fps", 30),
            new("60 fps", 60),
        ];

        [ObservableProperty]
        private FrameRateOption _selectedFrameRate = null!;

        public SettingsViewModel(UpdateService updateService, SettingsService settings, AquilaService aquila,
            INavigationService navigation, AppearanceService theme, PresetService presets,
            ThemeCatalog themes, VitalMonitor vitals, PawnIoService pawnIo)
        {
            _pawnIo = pawnIo;
            Thresholds = [.. Models.Thresholds.Configurable.Select(key => new ThresholdRow(vitals, key))];

            _updateService = updateService;
            _settings = settings;
            _aquila = aquila;
            _navigation = navigation;
            _theme = theme;
            _presets = presets;
            _themes = themes;
            // Here, not in InitializeViewModel: that runs on navigation, after the first page has bound an empty list.
            HardwareRows = [.. HardwareGroup.All.Select(g => new HardwareReadRow(g, g.Reads(settings.Current), OnHardwareMoved))];
            _updateService.StatusChanged += OnUpdateStatusChanged;
            _settings.Changed += OnSettingsChangedExternally;
        }

        [RelayCommand]
        private void OpenLhmExplorer() => _navigation.Navigate(typeof(Views.Pages.LhmExplorerPage));

        private void OnSettingsChangedExternally()
        {
            if (!_isInitialized) return;
            _externalUpdate = true;
            MinimizeToTray = _settings.Current.MinimizeToTray;
            // The title bar's toggle writes the same setting this combo shows. Without this the page
            // would keep displaying "Match Windows" long after the toggle had pinned a brightness.
            SelectedTheme  = ThemeOptions.FirstOrDefault(o => o.Id == _settings.Current.Theme)
                             ?? SelectedTheme;
            _externalUpdate = false;
        }

        // ── Appearance ─────────────────────────────────────────────────────────────────────────────
        // Two independent axes, and they stay independent: the THEME dresses the window and is ours, the
        // PROFILE dresses the data and is the user's. Mixing them freely — the new theme with the Sky
        // profile, say — is the point, not an edge case.

        /// <summary>Which look. Kept apart from brightness so the two never become a combinatorial list
        /// with an ambiguous "System" entry in it.</summary>
        /// <summary>Every theme installed, plus Fluent — which is not a folder but the absence of one,
        /// and is offered last because it is the answer for someone who wants their Windows accent rather
        /// than ours.</summary>
        public IReadOnlyList<ThemeOption> ThemeStyleOptions { get; private set; } = [];

        [ObservableProperty] private ThemeOption? _selectedThemeStyle;

        /// <summary>How bright.</summary>
        private static readonly ThemeOption[] AllSides =
        [
            new("System", "Match Windows"),
            new("Light", "Light"),
            new("Dark", "Dark"),
        ];

        /// <summary>
        /// The sides this theme actually has.
        ///
        /// A theme may ship one — Aquila is dark only — and offering a side it cannot dress would either
        /// leave the app half-themed or quietly override what was asked for. Neither is honest, so the
        /// choice simply is not offered, and the hint underneath says why.
        /// </summary>
        public IReadOnlyList<ThemeOption> ThemeOptions { get; private set; } = AllSides;

        public bool CanChooseSide => ThemeOptions.Count > 1;

        public string SideHint => CanChooseSide
            ? "Match Windows follows the system light/dark setting."
            : $"{SelectedThemeStyle?.Label} ships one side only, so there is nothing to choose here.";

        [ObservableProperty] private ThemeOption? _selectedTheme;

        /// <summary>The presets the app's own surfaces can wear. Chosen here and nowhere else: making
        /// and editing them belongs to the widget editor, and a second place to manage them would be the
        /// duplication this whole change exists to remove.</summary>
        public ObservableCollection<Preset> Presets { get; } = [];

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(SurfacePresetDescription))]
        private Preset? _selectedSurfacePreset;

        public string SurfacePresetDescription =>
            SelectedSurfacePreset?.Description
            ?? "The colours the dashboard, the pages and the pressure pills are drawn in. Widgets on the desktop wear their own.";

        [ObservableProperty]
        private string _appVersion = string.Empty;

        [ObservableProperty]
        private string _updateStatusMessage = "Check manually for new Aquila releases.";

        /// <summary>Passed through untouched: the service classified it where it was written.</summary>
        [ObservableProperty]
        private StatusKind _updateStatusKind = StatusKind.Plain;

        [ObservableProperty]
        private bool _isCheckingForUpdates;

        /// <summary>Whether PawnIO's driver answers, its sentence, and whether the Install button applies. Asked
        /// again every time the page is shown, since another program can install or remove PawnIO meanwhile.</summary>
        [ObservableProperty]
        private string _pawnIoStatus = string.Empty;

        [ObservableProperty]
        private bool _canInstallPawnIo;

        [ObservableProperty]
        private bool _isInstallingPawnIo;

        [ObservableProperty]
        private bool _drawWithGraphicsCard;

        [ObservableProperty]
        private bool _slideCharts;

        [ObservableProperty]
        private bool _minimizeToTray;

        [ObservableProperty]
        private bool _startMinimized;

        [ObservableProperty]
        private bool _startWithWindows;

        [ObservableProperty]
        private bool _enableVerboseLogging;


        public Task OnNavigatedToAsync()
        {
            if (!_isInitialized)
                InitializeViewModel();

            RefreshPawnIo();
            return Task.CompletedTask;
        }

        private void RefreshPawnIo()
        {
            bool elevated = ElevationService.IsElevated();
            bool answers = elevated && PawnIoService.DriverAnswers();

            PawnIoStatus = !elevated
                ? "Aquila needs administrator rights to read through PawnIO, or to tell whether it is installed."
                : answers
                    ? $"Installed. Aquila reads {PawnIoService.WhatItReads} through it."
                    : $"Not installed, so {PawnIoService.WhatItReads} are missing. Aquila downloads it from its "
                      + "official release and checks its signature before running it.";
            CanInstallPawnIo = elevated && !answers && !IsInstallingPawnIo;
        }

        [RelayCommand]
        private async Task InstallPawnIoAsync()
        {
            if (IsInstallingPawnIo) return;

            IsInstallingPawnIo = true;
            CanInstallPawnIo = false;
            try
            {
                // Restarts Aquila when it succeeds, so what follows only runs when it did not.
                await _pawnIo.InstallAndRestartAsync();
            }
            finally
            {
                IsInstallingPawnIo = false;
                RefreshPawnIo();
            }
        }

        public Task OnNavigatedFromAsync() => Task.CompletedTask;

        // ── Hardware ───────────────────────────────────────────────────────────────────────────────

        /// <summary>What LibreHardwareMonitor reads, a switch per kind of hardware (#66).</summary>
        public IReadOnlyList<HardwareReadRow> HardwareRows { get; }

        /// <summary>The switches differ from what the hardware was opened with. They are read once, at start: a
        /// group turned off while open would leave its readings frozen, so Aquila restarts instead.</summary>
        [ObservableProperty]
        private bool _needsRestart;

        private void OnHardwareMoved()
        {
            // Only what differs from the default is stored, as for the limits.
            foreach (var row in HardwareRows)
                if (row.IsOn == row.Group.OnByDefault) _settings.Current.HardwareRead.Remove(row.Group.Key);
                else _settings.Current.HardwareRead[row.Group.Key] = row.IsOn;
            _settings.Save();

            // Nothing opened the hardware (Aquila unelevated): the next start reads the switches anyway.
            NeedsRestart = _aquila.Computer is { } computer && HardwareRows.Any(r => r.IsOn != r.Group.IsOn(computer));
        }

        [RelayCommand]
        private void RestartAquila() => App.Restart();

        public void Dispose()
        {
            _updateService.StatusChanged -= OnUpdateStatusChanged;
            _settings.Changed -= OnSettingsChangedExternally;
        }

        private void InitializeViewModel()
        {
            LoadAppearance();

            AppVersion = $"Current version: {GetAssemblyVersion()}";
            UpdateStatusMessage = _updateService.StatusMessage;
            UpdateStatusKind = _updateService.StatusKind;
            UpdateAvailable = _updateService.IsUpdateAvailable;
            SelectedPollingInterval =
                PollingIntervalOptions.FirstOrDefault(o => o.Ms == _settings.Current.PollingIntervalMs)
                ?? PollingIntervalOptions[1];

            SelectedMotion =
                MotionOptions.FirstOrDefault(o => o.Ms == _settings.Current.AnimationSpeedMs)
                ?? MotionOptions[2];

            SelectedFrameRate =
                FrameRateOptions.FirstOrDefault(o => o.Fps == _settings.Current.MaxFrameRate)
                ?? FrameRateOptions[2];

            DrawWithGraphicsCard = _settings.Current.DrawWithGraphicsCard;
            SlideCharts      = _settings.Current.SlideCharts;
            MinimizeToTray   = _settings.Current.MinimizeToTray;
            StartMinimized   = _settings.Current.StartMinimized;
            StartWithWindows    = ElevationService.HasLogonTrigger();
            EnableVerboseLogging  = _settings.Current.EnableVerboseLogging;

            _isInitialized = true;
        }

        private static string GetAssemblyVersion() =>
            Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? string.Empty;

        private void OnUpdateStatusChanged()
        {
            UpdateStatusMessage = _updateService.StatusMessage;
            UpdateStatusKind = _updateService.StatusKind;
            UpdateAvailable = _updateService.IsUpdateAvailable;
        }

        /// <summary>Whether an update is known to be waiting — the button then installs it rather than looking for
        /// one. The same command either way: it checks, asks once and installs.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(UpdateButtonText))]
        private bool _updateAvailable;

        public string UpdateButtonText => UpdateAvailable ? "Install update" : "Check for updates";

        /// <summary>Set by whoever opens Settings FOR its updates — an update's notification — and taken by the page,
        /// which opens the section and brings it into view.</summary>
        public bool UpdatesWanted { get; set; }

        /// <summary>Raised when the updates are wanted while the page is already showing.</summary>
        public event Action? UpdatesRequested;

        /// <summary>The tab on show. Kept for the session, as the view model is: Settings opens where it was left.</summary>
        [ObservableProperty]
        private SettingsTab _selectedTab = SettingsTab.General;

        [RelayCommand]
        private void ShowTab(SettingsTab tab) => SelectedTab = tab;

        public void ShowUpdates()
        {
            SelectedTab = SettingsTab.General;
            UpdatesWanted = true;
            UpdatesRequested?.Invoke();
        }

        // ── Appearance ─────────────────────────────────────────────────────────────────────────────

        /// <summary>Fills the pickers from settings without letting them write back — the change handlers
        /// below would otherwise save and re-apply once per assignment during startup.</summary>
        private void LoadAppearance()
        {
            _externalUpdate = true;

            // Built here rather than in a field initialiser: the catalogue is loaded during startup, and a
            // list captured before that would be Fluent and nothing else, for the life of the window.
            ThemeStyleOptions =
            [
                .. _themes.Themes.Select(t => new ThemeOption(t.Id, t.Name)),
                new(ThemeCatalog.Fluent, "Windows Fluent"),
            ];
            OnPropertyChanged(nameof(ThemeStyleOptions));

            SelectedThemeStyle = ThemeStyleOptions.FirstOrDefault(o => o.Id == _settings.Current.ThemeStyle)
                                 ?? ThemeStyleOptions[0];
            SelectedTheme = ThemeOptions.FirstOrDefault(o => o.Id == _settings.Current.Theme)
                            ?? ThemeOptions[0];

            RefreshProfileList();

            _externalUpdate = false;
        }

        private void RefreshProfileList()
        {
            Presets.Clear();
            foreach (var preset in _presets.Presets) Presets.Add(preset);

            // Resolved the way the dashboard resolves it. Matched by hand, a preset that had gone fell to
            // the FIRST in the list while the dashboard fell to the default — the picker said Classic over
            // a dashboard drawn in Ember.
            SelectedSurfacePreset = _presets.For(_settings.Current.DashboardPresetId);
        }

        partial void OnSelectedThemeStyleChanged(ThemeOption? value)
        {
            // A theme with one side moves the side first, which is a change of its own: asked once, below.
            _choosingStyle = true;
            try { OfferSides(value); }
            finally { _choosingStyle = false; }

            if (!_isInitialized || _externalUpdate || value is null) return;
            _settings.Current.ThemeStyle = value.Id;
            _settings.Save();
            _theme.Apply();

            OfferSuggestedPreset();
        }

        private bool _choosingStyle;

        /// <summary>The preset the new look suggests (<see cref="AppearanceService.OfferSuggestedPresetAsync"/>), and
        /// the picker brought up to date after.</summary>
        private async void OfferSuggestedPreset()
        {
            await _theme.OfferSuggestedPresetAsync();

            _externalUpdate = true;
            try { RefreshProfileList(); }
            finally { _externalUpdate = false; }
        }

        /// <summary>Narrows the brightness list to what the chosen theme can dress, and moves the
        /// selection when what was picked is no longer on offer.</summary>
        private void OfferSides(ThemeOption? style)
        {
            var theme = _themes.For(style?.Id);

            // Fluent dresses neither side itself, so it follows Windows like anything unstyled would.
            ThemeOptions = theme is null || theme.HasBothSides
                ? AllSides
                : [.. AllSides.Where(o => o.Id == (theme.Dark ? "Dark" : "Light"))];

            OnPropertyChanged(nameof(ThemeOptions));
            OnPropertyChanged(nameof(CanChooseSide));
            OnPropertyChanged(nameof(SideHint));

            if (SelectedTheme is null || ThemeOptions.Any(o => o.Id == SelectedTheme.Id)) return;

            SelectedTheme = ThemeOptions[0];
        }

        partial void OnSelectedThemeChanged(ThemeOption? value)
        {
            if (!_isInitialized || _externalUpdate || value is null) return;
            _settings.Current.Theme = value.Id;
            _settings.Save();
            _theme.Apply();

            // Fluent's two sides suggest different presets: Paper on the light one.
            if (!_choosingStyle) OfferSuggestedPreset();
        }

        partial void OnSelectedSurfacePresetChanged(Preset? value)
        {
            if (!_isInitialized || _externalUpdate || value is null) return;
            _settings.Current.DashboardPresetId = value.Id;
            _settings.Save();
            _theme.ApplyProfile();
        }




        partial void OnSelectedPollingIntervalChanged(PollingOption value)
        {
            if (!_isInitialized) return;
            _aquila.SetInterval(value.Ms);
            _settings.Current.PollingIntervalMs = value.Ms;
            _settings.Save();

            // The animation speed in force depends on the poll too: a faster poll lowers its ceiling.
            Controls.Motion.Apply(_settings.Current);
        }

        /// <summary>Applied to the static as well as saved: the pieces read it on their next tick, so
        /// the change is visible within a second without anything having to subscribe to anything.</summary>
        partial void OnSelectedMotionChanged(MotionOption value)
        {
            if (!_isInitialized) return;

            _settings.Current.AnimationSpeedMs = value.Ms;
            _settings.Save();

            Controls.Motion.Apply(_settings.Current);
        }

        /// <summary>Applied like the speed: every animation made after this carries the new rate, the charts' included
        /// — they are drawn by Aquila now, and no longer take a rate once at start as LiveCharts did.</summary>
        partial void OnSelectedFrameRateChanged(FrameRateOption value)
        {
            if (!_isInitialized) return;

            _settings.Current.MaxFrameRate = value.Fps;
            _settings.Save();

            Controls.Motion.Apply(_settings.Current);
        }

        /// <summary>Applied like the speed: a chart starts or stops sliding at its next reading.</summary>
        partial void OnSlideChartsChanged(bool value)
        {
            if (!_isInitialized) return;

            _settings.Current.SlideCharts = value;
            _settings.Save();

            Controls.Motion.Apply(_settings.Current);
        }

        /// <summary>Stored only: the render mode is taken once, before the first window (see App.OnStartup), and the
        /// hint says so.</summary>
        partial void OnDrawWithGraphicsCardChanged(bool value)
        {
            if (!_isInitialized) return;
            _settings.Current.DrawWithGraphicsCard = value;
            _settings.Save();
        }

        partial void OnMinimizeToTrayChanged(bool value)
        {
            if (!_isInitialized || _externalUpdate) return;
            _settings.Current.MinimizeToTray = value;
            _settings.Save();
        }

        partial void OnStartMinimizedChanged(bool value)
        {
            if (!_isInitialized) return;
            _settings.Current.StartMinimized = value;
            _settings.Save();
        }

        partial void OnStartWithWindowsChanged(bool value)
        {
            if (!_isInitialized || _externalUpdate) return;

            // Auto-start rides on the elevation task's logon trigger. The app is already elevated
            // (launched by that task), so this needs no UAC prompt. If the task isn't there (e.g.
            // dev, or elevation was declined), revert and tell the user.
            if (!ElevationService.SetLogonTrigger(value))
            {
                _externalUpdate = true;
                StartWithWindows = !value;
                _externalUpdate = false;

                // Not awaited, and safe not to be: the toggle has already been put back on the line above,
                // so nothing after this depends on the answer. A property-changed callback cannot await
                // anyway, and forcing it to would block the thread the dialog needs to be answered on.
                _ = Dialogs.Tell(
                    "Start with Windows",
                    "Aquila could not change the startup setting. This requires the app to be running "
                    + "with administrator privileges.");
            }
        }

        partial void OnEnableVerboseLoggingChanged(bool value)
        {
            if (!_isInitialized) return;
            App.LogLevel.MinimumLevel = value ? LogEventLevel.Debug : LogEventLevel.Warning;
            _settings.Current.EnableVerboseLogging = value;
            _settings.Save();
        }

        [RelayCommand]
        private async Task CheckForUpdatesAsync()
        {
            if (IsCheckingForUpdates)
                return;

            IsCheckingForUpdates = true;

            try
            {
                await _updateService.RunUserInitiatedUpdateAsync();
            }
            finally
            {
                IsCheckingForUpdates = false;
            }
        }
    }
}
