using System.Windows.Media;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Aquila.Services;

/// <summary>
/// Owns what the application looks like: how bright the window is, which theme dresses it, and — through
/// <see cref="PresetService"/> — which preset the app's own surfaces paint their data with.
///
/// Two axes, kept apart on purpose. The THEME is the application: backgrounds, lettering, spacing, its own
/// semantic colours. The PRESET is what the data wears, and the two are meant to be mixed — widgets to
/// match a wallpaper over the stock shell is the case the separation exists for. A preset therefore never
/// dresses the window, and a theme never decides what a reading looks like.
///
/// The two theme settings are kept orthogonal — STYLE (Aquila or plain Fluent) and BRIGHTNESS (Light,
/// Dark, or follow Windows) — rather than enumerated as one list. Two controls beat four entries plus an
/// ambiguous "System", and adding a third style later costs one entry instead of three.
///
/// Named for both axes rather than for the theme, which also avoids colliding with WPF-UI's own
/// <c>Wpf.Ui.ThemeService</c>.
/// </summary>
public sealed class AppearanceService(
    SettingsService settings,
    PresetService presets,
    ThemeCatalog themes,
    MainWindowService mainWindow,
    ILogger<AppearanceService> logger)
{

    private ResourceDictionary? _overlay;
    private bool _watching;

    /// <summary>Which half of a profile's palette is in use.</summary>
    public bool IsDark { get; private set; } = true;

    /// <summary>Raised after the theme or profile has been applied, for anything that has to redraw
    /// itself rather than rely on a DynamicResource.</summary>
    public event Action? Changed;

    public void Initialize()
    {
        themes.Load();

        // Loaded here, beside the themes, and not by the caller: this service PUBLISHES a preset, so it
        // has to be the thing that makes sure there is one. When the caller owned the ordering, Publish
        // ran twelve lines before Load and painted everything in the fallback's blue while the settings
        // page — built later — correctly showed the chosen preset. The list said one thing and the screen
        // another.
        presets.Load();

        if (!_watching)
        {
            // Watching the OS switch ourselves, rather than through WPF-UI's SystemThemeWatcher, is
            // deliberate: that helper applies plain Fluent light or dark directly, which would strip the
            // Aquila overlay off the window every time Windows changed.
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            _watching = true;
        }

        Apply();
    }

    public void Shutdown()
    {
        if (!_watching) return;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _watching = false;
    }

    /// <summary>
    /// Applies the theme and the profile. Five steps, and the ORDER is the whole trick — see step 4.
    /// </summary>
    public void Apply()
    {
        var wanted = settings.Current.Theme switch
        {
            "Light" => false,
            "Dark" => true,
            _ => !IsSystemLight(),
        };

        // A theme with one side wins over the request. Not out of stubbornness: WPF-UI's base would swap
        // to light while the overlay handed back the only side it has, and the window came out in a pale
        // Fluent wearing dark tokens — half-dressed, which is the state the settings picker already
        // refuses to allow. Decided HERE so every way in obeys it: the picker, this toggle, and Windows
        // switching itself at sunset.
        IsDark = themes.For(settings.Current.ThemeStyle) switch
        {
            { HasBothSides: true } or null => wanted,
            { Dark: true } => true,
            _ => false,
        };

        var theme = IsDark ? ApplicationTheme.Dark : ApplicationTheme.Light;

        // 0. The kit dresses whatever window holds Application.MainWindow — Mica, its background removed —
        //    and started in the tray that would be the desktop surface or a page window, not ours.
        //    See MainWindowService.Claim.
        mainWindow.Claim();

        ApplicationThemeManager.Apply(theme);   // 1. WPF-UI's base look
        SwapOverlay();                          // 2. our theme file on top, or none under Fluent
        ApplyAccent();                          // 3. our accent, or the system's

        // 4. Again — and this is the part that is not obvious. Step 1 swaps WPF-UI's dictionaries, and
        //    every control re-reads its brushes at that instant, while the accent is still the previous
        //    theme's. Step 3 then writes the new one correctly, but nothing looks again, so the rail kept
        //    the colour it had already taken. Startup escaped it only because no window existed yet.
        //    updateAccent: false, or this pass would overwrite what it is here to publish.
        ApplicationThemeManager.Apply(theme, WindowBackdropType.Mica, updateAccent: false);

        ApplyChromeAccent();                    // 5. the app's own accent follows whichever was just applied
        ApplyProfile();                         // 6. the surface preset's colours, for the data
    }

    private const string ChromeAccent = "Aquila.Chrome.Accent";

    /// <summary>
    /// Aquila.Chrome.Accent — the badges and the dashed "add" outlines: the theme's colour when the theme
    /// declares one, and otherwise the accent the kit is using.
    ///
    /// The same rule the other chrome colours follow on their own, because their defaults are fixed values in
    /// Base.xaml that a theme simply overrides. This one's default is not fixed — it is whichever accent is in
    /// force — so it takes code. It used to ask "is this an Aquila theme", which made the key compulsory for
    /// that family and impossible for any other; the question that matters is whether THIS theme chose a
    /// colour for it. A theme that leaves it out gets badges in its own accent, which is what nearly every
    /// theme wants, and one that wants them different declares the key.
    ///
    /// The default is copied from the kit's AccentFillColorDefaultBrush, after step 4 has re-applied the
    /// theme, rather than named as a colour key in XAML: the kit fills accents with a DIFFERENT shade of the
    /// system accent in light and in dark — measured, SystemAccentColorSecondary in dark and
    /// SystemAccentColorPrimary in light — so no single key would be right in both. Under Fluent that is the
    /// Windows accent, which Base.xaml's hand-written orange once stood in for on three things; under Aquila
    /// it is Aquila.Accent, which step 3 handed to the kit.
    ///
    /// Set on the application's root dictionary, which outranks every merged one, and REMOVED when the theme
    /// declares the key, so the theme's own definition shows through.
    /// </summary>
    private void ApplyChromeAccent()
    {
        var resources = Application.Current.Resources;

        if (_overlay?.Contains(ChromeAccent) == true)
        {
            resources.Remove(ChromeAccent);
            return;
        }

        if (resources["AccentFillColorDefaultBrush"] is SolidColorBrush kit)
            resources[ChromeAccent] = new SolidColorBrush(kit.Color);
    }

    /// <summary>Puts our theme file over WPF-UI's, or takes it off. Fluent gets nothing of ours.</summary>
    private void SwapOverlay()
    {
        var merged = Application.Current.Resources.MergedDictionaries;

        if (_overlay is not null)
        {
            merged.Remove(_overlay);
            _overlay = null;
        }

        // Null for Fluent, and for a theme that is no longer installed — a layout naming a theme that
        // has gone should leave the app plain rather than refuse to draw.
        if (themes.Overlay(settings.Current.ThemeStyle, IsDark) is not { } source) return;

        try
        {
            _overlay = new ResourceDictionary { Source = new Uri(source, UriKind.Absolute) };
            merged.Add(_overlay);
        }
        catch (Exception ex)
        {
            // The Fluent base is already applied underneath, so a failure here leaves the window plain
            // rather than broken.
            logger.LogWarning(ex, "The Aquila theme could not be loaded; falling back to the plain base");
            _overlay = null;
        }
    }

    /// <summary>
    /// The accent, stated rather than derived.
    ///
    /// No overlay means Fluent — or a theme file that failed to load — and both want the user's own
    /// Windows accent, so one condition covers both. Otherwise the same colour is given four times, on
    /// purpose: the overload that takes a theme instead treats the colour as a base and works the rest
    /// out, lightening for dark and darkening for light. That is why one accent came out pale amber in
    /// dark and deep orange in light, and why changing it barely moved anything — the derivation was
    /// overruling the theme file.
    ///
    /// It reads the PALETTE entry, Aquila.Accent, and not a key of its own. There was a second key here —
    /// Aquila.Theme.Accent — holding the same six digits, so the one colour the whole app is built around
    /// was written twice in one file and could be changed in one of the two places. A value stated twice
    /// is a value that will eventually disagree with itself.
    /// </summary>
    private void ApplyAccent()
    {
        if (_overlay?["Aquila.Accent"] is Color accent)
            ApplicationAccentColorManager.Apply(accent, accent, accent, accent);
        else
            ApplicationAccentColorManager.ApplySystemAccent();
    }

    /// <summary>
    /// Flips between light and dark and pins the result.
    ///
    /// Deliberately leaves "System" behind rather than cycling back into it: someone reaching for the
    /// toggle wants this brightness now, and a three-way cycle would make the next click's outcome
    /// depend on what Windows happens to be set to. Following the system again is a deliberate choice,
    /// and it stays in Settings where deliberate choices live.
    /// </summary>
    /// <summary>Whether there is a second side to switch to. False for a theme that ships one, which is
    /// what hides the title bar's toggle: a control that visibly does nothing is worse than no control.
    /// </summary>
    public bool CanToggleBrightness =>
        themes.For(settings.Current.ThemeStyle) is not { HasBothSides: false };

    public void ToggleBrightness()
    {
        if (!CanToggleBrightness) return;

        settings.Current.Theme = IsDark ? "Light" : "Dark";
        settings.Save();
        Apply();
    }

    /// <summary>
    /// Offers the preset the window's look was made to go with (<see cref="ThemeCatalog.SuggestedPreset"/>) — the
    /// single link between the two axes, and it runs only in this direction. Asked after the user changes the theme or
    /// its side, never when Windows switches by itself: a question every evening would be learnt as noise.
    ///
    /// Never imposed. A theme dresses the application and a preset dresses the data, and someone may perfectly well
    /// want widgets matching a wallpaper over our own shell; taking that away because they changed theme would be
    /// answering a question they did not ask.
    ///
    /// Silent when the preset is not installed, and silent when it is already in use. A dialog that appears to tell
    /// you nothing changed is a dialog people learn to dismiss unread.
    /// </summary>
    public async Task OfferSuggestedPresetAsync()
    {
        var style = settings.Current.ThemeStyle;
        if (themes.SuggestedPreset(style, IsDark) is not { Length: > 0 } id || !presets.Has(id)) return;
        if (string.Equals(settings.Current.DashboardPresetId, id, StringComparison.OrdinalIgnoreCase)
            && string.Equals(settings.Current.DefaultPresetId, id, StringComparison.OrdinalIgnoreCase))
            return;

        var look = themes.For(style)?.Name ?? $"Windows Fluent {(IsDark ? "dark" : "light")}";
        var preset = presets.For(id);
        var answer = await Dialogs.Choose($"{look} suggests the {preset.Name} preset",
            $"{preset.Name} was made for {look}. It can dress the Home, and be what new widgets and pages wear.\n\n"
            + "Widgets that already wear a preset keep it — the starter page's included — unless you use it everywhere.",
            first: "Use it", second: "Use it everywhere", none: "Not now");
        if (answer == Wpf.Ui.Controls.MessageBoxResult.None) return;

        settings.Current.DashboardPresetId = id;
        settings.Current.DefaultPresetId = id;
        settings.Save();

        // Every widget, including the ones chosen by hand — only on the answer that says so.
        if (answer == Wpf.Ui.Controls.MessageBoxResult.Secondary
            && App.Services.GetService(typeof(DesktopWidgetService)) is DesktopWidgetService widgets)
            widgets.WearEverywhere(id);

        ApplyProfile();
    }

    /// <summary>Re-publishes the surface preset without touching the theme — for when only the preset
    /// changed.</summary>
    public void ApplyProfile()
    {
        presets.Publish(settings.Current.DashboardPresetId);
        Changed?.Invoke();
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General) return;
        if (settings.Current.Theme != "System") return;

        // Raised off the UI thread, and more than once for a single toggle — Apply is idempotent, so the
        // repeats cost nothing but a redraw.
        Application.Current?.Dispatcher.BeginInvoke(Apply);
    }

    /// <summary>Reads the setting the user actually toggles in Windows. Preferred over mapping WPF-UI's
    /// richer SystemTheme enum, where entries like Glow or Sunrise have no unambiguous light/dark
    /// answer.</summary>
    private static bool IsSystemLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value != 0;
        }
        catch
        {
            return false;
        }
    }
}
