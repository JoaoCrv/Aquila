namespace Aquila.Models;

public class AppSettings
{
    /// <summary>Schema version of this file, so a one-time fix-up can tell "already applied" from
    /// "the user has since changed their mind". Without it a migration keyed on the state it repairs
    /// re-applies itself on every launch, and overwrites the very choice it was meant to preserve.</summary>
    public int    SettingsVersion   { get; set; } = 0;

    /// <summary>"Light", "Dark", or "System" to follow Windows. Brightness only — kept separate from
    /// <see cref="ThemeStyle"/> so "System" keeps meaning exactly one thing, and so the two never have to
    /// be enumerated as a combinatorial list.</summary>
    public string Theme             { get; set; } = "System";

    /// <summary>"Aquila" for our own look, "Fluent" for the untouched WPF-UI base — for anyone who would
    /// rather the app matched the rest of Windows, including its accent colour.</summary>
    public string ThemeStyle        { get; set; } = "Aquila";

    /// <summary>The preset the app's own surfaces are drawn in — the Home's summary, the pages, the
    /// pressure pills. Independent of the theme: one dresses the data, the other the window, and the user
    /// is expected to mix them freely. Replaces ColorProfileId, which named the same thing in the format
    /// presets have since replaced.</summary>
    public string DashboardPresetId { get; set; } = "ember";

    /// <summary>The preset a widget wears when it names none, and what everything falls back to when the
    /// one it names is gone. Stored rather than compiled in, so "make this my default" is a thing a user
    /// can say.</summary>
    public string DefaultPresetId   { get; set; } = "ember";

    public int    PollingIntervalMs { get; set; } = 1000;

    /// <summary>How long a reading takes to travel to its new value. Zero is no animation — the duration
    /// IS the switch, following the charting library's own convention, so there is no second field beside
    /// it that could say otherwise.
    ///
    /// 600 ms — Smooth — and not zero. With a one-second poll the reading has arrived with 400 ms left to
    /// show it at rest; Relaxed's 900 ms leaves a tenth of the second, so the slower one is a choice and not
    /// the default.</summary>
    public int    AnimationSpeedMs  { get; set; } = 600;

    /// <summary>The most frames a second anything moving may draw — dials, bars, the clock's rings. 15 to 60.
    ///
    /// Thirty and not sixty. This is a monitor: it draws for hours in the corner of a screen, and every frame
    /// it spends is taken from the machine it is measuring. Half the frames are not visible in a 300 ms sweep
    /// and are plainly visible in a task manager. Beside the speed, and a setting rather than a constant,
    /// because what a frame is worth depends on the machine paying for it.</summary>
    public int    MaxFrameRate      { get; set; } = 30;

    /// <summary>Whether a chart's line slides steadily left between readings, rather than standing still until the next
    /// one moves it on a step. Off by default: the one movement that never stops, so it is drawn at the frame rate for
    /// as long as a chart is on screen. Needs motion on — with motion off nothing moves.</summary>
    public bool   SlideCharts       { get; set; } = false;

    /// <summary>Whether WPF draws with the graphics card instead of the processor. Taken once, at start.
    ///
    /// Off by default (#50, measured 2026-10-22). Drawing with the card costs ~80 MB before a single window shows
    /// anything (an empty WPF window: 90 MB against 12), and more per window: in the tray with the widgets 340 MB
    /// against 138, with the main window open 460 against 190. Software costs processor in proportion to the frames
    /// drawn: at rest about a point of one core at 30 fps and five at 60 (the clock's rings), with the main window
    /// maximized eight at 60. Nothing Aquila draws looked any different.</summary>
    public bool   DrawWithGraphicsCard { get; set; } = false;
    public bool   MinimizeToTray   { get; set; } = false;
    public bool   StartMinimized   { get; set; } = false;
    public double WindowLeft       { get; set; } = double.NaN;
    public double WindowTop        { get; set; } = double.NaN;
    public double WindowWidth      { get; set; } = 1600;
    public double WindowHeight     { get; set; } = 900;
    public bool   WindowMaximized  { get; set; } = false;
    public bool   EnableVerboseLogging  { get; set; } = false;

    /// <summary>Whether Aquila has offered to install PawnIO. Offered once: "Not now" is an answer, and Settings
    /// keeps the button. See PawnIoService.</summary>
    public bool   PawnIoOffered         { get; set; } = false;

    /// <summary>
    /// Limits the user has changed, by family name — "Temperature" to "75,85,95".
    ///
    /// Only what was changed is stored, so a family absent here still follows the built-in preset and keeps
    /// following it if that preset is ever revised. Written as text rather than as an object so the file
    /// stays legible and hand-editable, which is the same reason widgets.json stores enum names.
    /// </summary>
    public Dictionary<string, string> Thresholds { get; set; } = [];

    /// <summary>
    /// Which kinds of hardware LibreHardwareMonitor reads, by group — "Storage" to false (#66: hard drives that
    /// should sleep). Only what the user changed is stored, as for the limits, so a group added later starts at its
    /// own default. The list and the defaults are <c>HardwareGroup.All</c>. Read once, when the hardware is opened.
    /// </summary>
    public Dictionary<string, bool> HardwareRead { get; set; } = [];

    // Desktop widgets (#24). Off by default while the feature is built out. The widget layout itself
    // lives in widgets.json, not here — it's a document, not a preference.
    public bool DesktopSurfaceEnabled { get; set; } = false;

    /// <summary>Whether the edit bar's first tip — click a widget, drag it, pull a corner — has been seen: closed,
    /// or made unnecessary by a first selection. Shown once, ever; after that the gestures are known.</summary>
    public bool EditTipSeen { get; set; } = false;

    /// <summary>Where the editor panel was dragged to — the screen's key and its position in DIPs — or, with the
    /// position NaN, nowhere: docked on the primary screen. Kept across sessions, since a panel placed by hand never
    /// jumps on its own; a double-click on its header docks it again.</summary>
    public string? EditorPanelScreen { get; set; }
    public double EditorPanelLeft { get; set; } = double.NaN;
    public double EditorPanelTop { get; set; } = double.NaN;

    /// <summary>The page each screen shows, by the screen's key and the page's file name, so the desktop opens where it
    /// was. A screen not named here — or naming a page it no longer has — shows its first page. Here and not in the
    /// pages: which page is showing belongs to this machine's screens, and a shared page must not bring it.</summary>
    public Dictionary<string, string> ShowingPages { get; set; } = [];

    /// <summary>Which screens turn their pages by themselves, and how often, by the screen's key. A screen not named
    /// here does not turn. Of this machine, like the page on show.</summary>
    public Dictionary<string, ScreenRotation> PageRotation { get; set; } = [];

    /// <summary>The page windows (docs/paginas-passo-2, phase 3), by their key (<c>window:1</c>): where each stands and
    /// whether it is open. A window exists while it is named here; its pages say only which window they are in, so a
    /// page naming a window this machine does not have brings the window with it. Of this machine, like the screens.
    /// </summary>
    public Dictionary<string, PageWindowPlace> PageWindows { get; set; } = [];

    /// <summary>The window dashboard mode's window became (v4 of these settings), to be given the Home's summary once
    /// pages are loaded — this run only: the window itself is in <see cref="PageWindows"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? DashboardBecame { get; set; }
}

/// <summary>Where a page window stands, in DIPs — NaN until it has stood anywhere, when it opens in the middle of the
/// primary screen — whether it is sized to its widgets or by hand, maximized, open, and frameless: no title bar, no
/// border, not in the taskbar, dragged by anywhere — what the dashboard window was.</summary>
public class PageWindowPlace
{
    public bool Open { get; set; } = true;
    public double Left { get; set; } = double.NaN;
    public double Top { get; set; } = double.NaN;
    public double Width { get; set; } = double.NaN;
    public double Height { get; set; } = double.NaN;
    public bool Fits { get; set; } = true;
    public bool Maximized { get; set; }
    public bool Frameless { get; set; }
}

/// <summary>One screen's pages turning on their own: on or off, and every so many seconds — kept while off, so turning
/// it on again brings back the interval chosen.</summary>
public class ScreenRotation
{
    public const int LeastSeconds = 5;
    public const int MostSeconds = 3600;

    public bool Rotate { get; set; }
    public int Seconds { get; set; } = 30;

    /// <summary>The interval, held between a few seconds and an hour: the file is the user's to edit.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public TimeSpan Every => TimeSpan.FromSeconds(Math.Clamp(Seconds, LeastSeconds, MostSeconds));
}
