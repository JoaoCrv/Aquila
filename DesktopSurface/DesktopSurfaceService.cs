using System.Windows;
using System.Windows.Controls;
using Microsoft.Extensions.Logging;

namespace Aquila.DesktopSurface;

/// <summary>
/// Owns the surface windows: one <see cref="ScreenCanvasWindow"/> per physical screen, each anchored to the desktop
/// via an <see cref="IDesktopAnchor"/>, and the page windows (<see cref="PageWindow"/>) the app asks for. Deliberately
/// knows nothing about the Aquila domain (no AquilaState/SensorNode/widgets/pages) — the widget slices of #24 reach
/// IN to each window's canvas, this service never reaches out. That one-way boundary is what keeps the whole folder
/// extractable and lets a future "place inside Progman" anchor drop in by swapping the injected
/// <see cref="IDesktopAnchor"/> factory alone.
///
/// Screens are rebuilt when the display configuration changes (monitor plugged/unplugged/disabled,
/// resolution or arrangement changed). Note that powering a monitor OFF is not such a change: Windows
/// keeps the display connected and the desktop still extends onto it, which is why icons and widgets stay
/// put — nothing to react to, and nothing to recover. Page windows are ordinary windows, and Windows moves them.
/// </summary>
public sealed class DesktopSurfaceService(Func<IDesktopAnchor> anchorFactory,
    ILogger<DesktopSurfaceService> logger) : IDisposable
{
    private readonly List<(ScreenCanvasWindow Window, IDesktopAnchor Anchor)> _screens = [];
    private readonly List<PageWindow> _windows = [];

    private bool _clickThrough = true;
    private bool _editing;
    private bool _watchingDisplayChanges;
    private System.Windows.Threading.DispatcherTimer? _displayChangeDebounce;

    public bool IsShown => _screens.Count > 0;

    /// <summary>Raised after the screens are rebuilt for a display change — the canvases are new, so
    /// whoever put content on them has to put it back.</summary>
    public event Action? SurfacesRebuilt;

    /// <summary>What a caller needs to place content on one surface, with no window type leaking out.
    /// <paramref name="Bounds"/> is in physical pixels — a screen's, or a page window's room; <paramref name="Canvas"/>
    /// coordinates are DIPs relative to its top-left. <paramref name="Key"/> is the stable identity to store in a saved
    /// layout: a monitor's (see <see cref="ScreenIdentity"/>) — never the index or DeviceName — or the one a page
    /// window was opened with.</summary>
    public readonly record struct Surface(Canvas Canvas, System.Drawing.Rectangle Bounds, string Label, string Key);

    /// <summary>The live surfaces: one per screen, then the open page windows. Domain code (widgets) reaches IN through
    /// this; this service never reaches out into the domain.</summary>
    public IReadOnlyList<Surface> Surfaces => [.. All.Select(ToSurface)];

    private IEnumerable<ISurfaceWindow> All => _screens.Select(s => (ISurfaceWindow)s.Window).Concat(_windows);

    private static Surface ToSurface(ISurfaceWindow w) => new(w.Widgets.Surface, w.Area, w.Label, w.Key);

    public void Show(bool clickThrough = true)
    {
        if (IsShown) return;

        _clickThrough = clickThrough;
        StartWatchingDisplayChanges();

        var index = 1;
        foreach (var screen in System.Windows.Forms.Screen.AllScreens)
        {
            var label = $"Screen {index}{(screen.Primary ? " (primary)" : "")}";
            var window = new ScreenCanvasWindow(screen.Bounds, label, ScreenIdentity.KeyFor(screen),
                clickThrough);
            Wire(window);
            window.Show();

            var anchor = anchorFactory();
            anchor.Attach(window); // after Show — the HWND now exists

            _screens.Add((window, anchor));
            index++;
        }

        logger.LogInformation("Desktop surface shown on {Count} screen(s)", _screens.Count);
    }

    /// <summary>Passes a window's widget events on, each with the surface it came from where the caller needs it.</summary>
    private void Wire(ISurfaceWindow window)
    {
        var widgets = window.Widgets;
        widgets.WidgetMoved += (element, x, y) => WidgetMoved?.Invoke(ToSurface(window), element, x, y);
        widgets.WidgetResized += (element, w, h) => WidgetResized?.Invoke(element, w, h);
        widgets.WidgetRightClicked += element => WidgetRightClicked?.Invoke(ToSurface(window), element);
        widgets.WidgetPressed += (element, toggle) => WidgetPressed?.Invoke(element, toggle);
        widgets.WidgetClicked += element => WidgetClicked?.Invoke(element);
        widgets.WidgetsBanded += (elements, adds) => WidgetsBanded?.Invoke(elements, adds);
    }

    // --- Page windows (docs/paginas-passo-2, phase 3) ---

    /// <summary>
    /// Opens a page window, or brings it forward if it is open. <paramref name="at"/> is where it stood, in DIPs —
    /// none, or one on a screen no longer here, opens it in the middle of the primary. Its key and label are the
    /// caller's; this layer knows no pages.
    /// </summary>
    public void OpenWindow(string key, string label, Rect? at, bool fits, bool maximized, bool frameless, bool activate)
    {
        if (_windows.Find(w => w.Key == key) is { } open)
        {
            if (activate) open.BringToFront();
            return;
        }

        var window = new PageWindow(key, label, at, fits, maximized, frameless) { ShowActivated = activate };
        Wire(window);
        window.Placed += () =>
            WindowPlaced?.Invoke(key, window.Place, window.Fits, window.Maximized);
        // Gone however it went — its user, the app, or a WM_CLOSE from elsewhere — so a closed window is never listed
        // as open. Only its user's closing keeps it closed at the next start.
        window.Closed += (_, _) => _windows.Remove(window);
        window.ClosedByUser += () => WindowClosed?.Invoke(key);
        _windows.Add(window);
        window.Show();
        if (_editing) window.SetEditing(true);
    }

    /// <summary>Puts an open page window in the middle of its screen, once it has taken its new size; nothing for a key
    /// that is not an open window.</summary>
    public void CentreWindow(string key) => _windows.Find(w => w.Key == key)?.Centre();

    /// <summary>Closes a page window, as the app — the user did not close it, so <see cref="WindowClosed"/> stays quiet.
    /// </summary>
    public void CloseWindow(string key)
    {
        if (_windows.Find(w => w.Key == key) is not { } window) return;
        _windows.Remove(window);
        window.Close();
    }

    public bool IsOpen(string key) => _windows.Exists(w => w.Key == key);

    /// <summary>Sizes a page window to its widgets again, from now on.</summary>
    public void FitWindow(string key) => _windows.Find(w => w.Key == key)?.Fit();

    /// <summary>An open page window with or without its frame.</summary>
    public void SetFrameless(string key, bool frameless) => _windows.Find(w => w.Key == key)?.SetFrameless(frameless);

    /// <summary>What a page window's title bar and taskbar entry say.</summary>
    public void RetitleWindow(string key, string title) => _windows.Find(w => w.Key == key)?.Retitle(title);

    /// <summary>Raised when a page window is moved, sized, maximized, restored or fitted, with where it stands when
    /// not maximized (DIPs), whether it is sized to its widgets and whether it is maximized.</summary>
    public event Action<string, Rect, bool, bool>? WindowPlaced;

    /// <summary>Raised when the user closed a page window.</summary>
    public event Action<string>? WindowClosed;

    private void StartWatchingDisplayChanges()
    {
        if (_watchingDisplayChanges) return;
        _watchingDisplayChanges = true;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    /// <summary>
    /// A real display change (monitor added/removed/disabled, resolution or arrangement changed) fires
    /// this several times in a burst, and the screen list is unreliable mid-burst — so debounce and only
    /// rebuild once things have settled. SystemEvents can raise on a non-UI thread, hence the marshal.
    /// </summary>
    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null) return;

        dispatcher.BeginInvoke(() =>
        {
            _displayChangeDebounce ??= CreateDebounceTimer(dispatcher);
            _displayChangeDebounce.Stop();
            _displayChangeDebounce.Start();
        });
    }

    private System.Windows.Threading.DispatcherTimer CreateDebounceTimer(System.Windows.Threading.Dispatcher dispatcher)
    {
        var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Normal, dispatcher)
        {
            Interval = TimeSpan.FromSeconds(1.5),
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            RebuildForDisplayChange();
        };
        return timer;
    }

    /// <summary>The screens only: the page windows are ordinary windows, which Windows has already moved.</summary>
    private void RebuildForDisplayChange()
    {
        if (!IsShown) return;

        logger.LogInformation("Display configuration changed, rebuilding desktop surfaces");

        var editing = _editing;
        HideScreens();
        Show(_clickThrough);
        if (editing) SetEditing(true);

        SurfacesRebuilt?.Invoke();
    }

    /// <summary>
    /// Flashes a big label on every screen at once, so the user can see which monitor is which — the same
    /// overlay shown when hovering a "send to screen" entry, rather than a second mechanism doing the same
    /// job. Replaced an always-on label drawn on the surface: identifying a screen is something you want
    /// for a moment while deciding, not a permanent fixture on your desktop.
    /// </summary>
    public void IdentifyScreens() =>
        ScreenIdentifyOverlay.ShowAll(_screens.Select(s => (s.Window.Area, s.Window.Label)));

    /// <summary>
    /// Enters/leaves edit mode (#30) on every surface: widgets become draggable and get a dashed outline.
    /// One switch for all of them — the mode is a state of the app, not of an individual widget or canvas.
    /// The bar that ends it is not this layer's: it knows what a widget, a preset and a preview are.
    /// </summary>
    public void SetEditing(bool editing)
    {
        _editing = editing; // remembered so a display-change rebuild or a window opened doesn't drop the user out of it
        foreach (var window in All)
            window.SetEditing(editing);
    }

    /// <summary>Draws widgets as pointed at — each on whichever surface holds it — or none. The colours and the label
    /// are the caller's: this layer knows neither the theme nor what the widgets are called.</summary>
    public void SetHighlighted(IReadOnlyCollection<UIElement> widgets, System.Windows.Media.Brush accent,
        System.Windows.Media.Brush onAccent, string label)
    {
        foreach (var window in All)
            window.Widgets.SetHighlighted(widgets, accent, onAccent, label);
    }

    /// <summary>
    /// Draws the widgets being edited — each by whichever surface holds it — or none. The colours, and whether the
    /// editor's lock keeps the shape, are the caller's to say: this layer knows neither the theme nor the editor.
    /// </summary>
    public void SetSelected(IReadOnlyCollection<UIElement> widgets, System.Windows.Media.Brush accent,
        System.Windows.Media.Brush onAccent, bool keepShape)
    {
        foreach (var window in All)
            window.Widgets.SetSelected(widgets, accent, onAccent, keepShape);
    }

    /// <summary>Moves widgets by the arrow keys, those of each surface as one, held on it; reported as
    /// <see cref="WidgetMoved"/>, like a drag.</summary>
    public void Nudge(IReadOnlyList<UIElement> widgets, double dx, double dy)
    {
        foreach (var window in All)
            if (widgets.Where(window.Widgets.Surface.Children.Contains).ToList() is { Count: > 0 } mine)
                window.Widgets.Nudge(mine, dx, dy);
    }

    /// <summary>Raised when a widget is dragged to a new position, with the surface it belongs to. The
    /// seam for persisting layout.</summary>
    public event Action<Surface, UIElement, double, double>? WidgetMoved;

    /// <summary>Raised after a widget is resized with the wheel, with its new size.</summary>
    public event Action<UIElement, double, double>? WidgetResized;

    /// <summary>Raised after a widget is sent to another surface, with its new surface and position.</summary>
    public event Action<Surface, UIElement, double, double>? WidgetScreenChanged;

    /// <summary>Raised when a widget is right-clicked in edit mode. The menu is built by the
    /// caller, not here: actions like edit/remove are domain concepts, and this service must not learn
    /// what a widget means.</summary>
    public event Action<Surface, UIElement>? WidgetRightClicked;

    /// <summary>Raised when a widget is pressed in edit mode, with whether Ctrl was held. What "selected" means is the
    /// caller's business — this service only reports that one was reached for — and the caller says it at once
    /// (<see cref="SetSelected"/>), because a drag takes the widgets chosen with the one pressed.</summary>
    public event Action<UIElement, bool>? WidgetPressed;

    /// <summary>Raised when a widget pressed without Ctrl is let go where it was pressed.</summary>
    public event Action<UIElement>? WidgetClicked;

    /// <summary>Raised when a rectangle drawn on one surface is let go, with the widgets it touched there and whether
    /// Ctrl was held.</summary>
    public event Action<IReadOnlyList<UIElement>, bool>? WidgetsBanded;

    /// <summary>Moves a widget to another surface's canvas, keeping its position where it fits.</summary>
    public void SendWidgetToScreen(UIElement widget, Surface target)
    {
        HideScreenIdentify();

        var from = All.FirstOrDefault(w => w.Widgets.Surface.Children.Contains(widget));
        var to = All.FirstOrDefault(w => w.Widgets.Surface == target.Canvas);
        if (from is null || to is null || from == to) return;

        var x = Canvas.GetLeft(widget);
        var y = Canvas.GetTop(widget);

        from.Widgets.ReleaseWidget(widget);
        to.Widgets.AdoptWidget(widget, double.IsNaN(x) ? 0 : x, double.IsNaN(y) ? 0 : y);

        WidgetScreenChanged?.Invoke(ToSurface(to), widget, Canvas.GetLeft(widget), Canvas.GetTop(widget));
    }

    /// <summary>Lights up a physical monitor — or a page window — with a big label, so a picker can show WHICH one an
    /// entry means instead of relying on a name the user can't map to hardware.</summary>
    public void ShowScreenIdentify(Surface surface) => ScreenIdentifyOverlay.Show(surface.Bounds, surface.Label);

    public void HideScreenIdentify() => ScreenIdentifyOverlay.Hide();

    /// <summary>Re-syncs the edit-mode outlines after widgets are added or removed.</summary>
    public void RefreshEditModeAdorners()
    {
        foreach (var window in All)
            window.Widgets.RefreshEditModeAdorners();
    }

    private void HideScreens()
    {
        foreach (var (window, anchor) in _screens)
        {
            anchor.Dispose();
            window.Close();
        }
        _screens.Clear();
    }

    /// <summary>Takes every surface down, the page windows with the screens: they are surfaces too, and the switch that
    /// turns widgets off turns them all off.</summary>
    public void Hide()
    {
        HideScreens();
        foreach (var window in _windows.ToList()) CloseWindow(window.Key);
    }

    public void Dispose()
    {
        Hide();

        // SystemEvents keeps a static handler list, so not unsubscribing would leak this service for the
        // process's lifetime.
        if (_watchingDisplayChanges)
        {
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _watchingDisplayChanges = false;
        }

        _displayChangeDebounce?.Stop();
        _displayChangeDebounce = null;
    }
}
