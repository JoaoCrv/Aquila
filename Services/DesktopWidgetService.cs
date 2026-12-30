using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Aquila.Controls;
using Aquila.Controls.Primitives;
using Aquila.DesktopSurface;
using Aquila.Helpers;
using Aquila.Models;

namespace Aquila.Services;

/// <summary>
/// Puts live widgets on the desktop surface. This is the DOMAIN side of the boundary: it knows about
/// sensors and #23 controls and reaches IN to <see cref="DesktopSurfaceService"/>'s canvases —
/// <see cref="Aquila.DesktopSurface"/> itself stays free of any Aquila type so it remains extractable.
///
/// Widgets come from persisted <see cref="DesktopWidgetDefinition"/>s, so the layout survives restarts.
/// On a machine with no layout yet, a small starter set is seeded from whatever sensors that hardware
/// actually exposes. The pin-from-Explorer flow (#24) will add definitions to the same list — it changes
/// where definitions come from, not how widgets are built.
/// </summary>
public sealed class DesktopWidgetService
{
    private readonly AquilaService _aquila;
    private readonly DesktopSurfaceService _surfaces;
    private readonly DesktopLayoutService _layout;
    private readonly NoticeService _notices;
    private readonly PresetService _presets;
    private readonly PackService _packs;
    private readonly SettingsService _settings;

    /// <summary>Every widget of every page, in one list — what everything here works on. Each names its page
    /// (<see cref="DesktopWidgetDefinition.Page"/>); <see cref="_pages"/> holds the pages themselves, for the save.</summary>
    private List<DesktopWidgetDefinition>? _widgets;
    private List<WidgetPage> _pages = [];
    private readonly Dictionary<UIElement, DesktopWidgetDefinition> _byElement = [];

    /// <summary>The properties panel, alive only while edit mode is on and on screen only while a widget is
    /// selected. One for the whole session, not one per widget — that is what lets the selection move between
    /// widgets without dismissing anything.</summary>
    private Views.Windows.WidgetEditorPanel? _panel;

    /// <summary>The widgets being edited, in the order they were chosen — none, one, or several on one screen's page
    /// on show (see <see cref="SetSelection"/>).</summary>
    private readonly List<DesktopWidgetDefinition> _selection = [];

    /// <summary>The widget being edited when it is the only one: what the panel's tabs, the handles and the menu's
    /// layer steps are about.</summary>
    private DesktopWidgetDefinition? Single => _selection.Count == 1 ? _selection[0] : null;

    /// <summary>The edit bar, alive exactly as long as the session: the way to add a widget, find one, preview the
    /// desktop in a state, and leave. Here and not in the surface layer, which may not know what any of that is.
    /// </summary>
    private Views.Windows.EditBar? _bar;
    private bool _barRefreshPending;

    /// <summary>The session at one moment: each widget with a copy of it, in the layout's order, and the presets'
    /// part (<see cref="PresetService.Session"/>). The fingerprint is all of it as text, to tell two moments apart.
    /// </summary>
    private sealed record EditState(
        IReadOnlyList<(DesktopWidgetDefinition Widget, DesktopWidgetDefinition Copy)> Widgets,
        IReadOnlyList<WidgetPage> Pages,
        string PagesPrint,
        PresetService.Session Presets,
        string Fingerprint);

    /// <summary>The session's steps, to undo and redo (<see cref="EditMode.EditHistory{T}"/>); and the state after
    /// the last step — null outside a session. A gesture that goes on (a drag, the wheel, a slider, typing) settles
    /// into one step once it has been still for <see cref="SettleTime"/>.</summary>
    private readonly EditMode.EditHistory<EditState> _history = new();
    private EditState? _committed;
    private System.Windows.Threading.DispatcherTimer? _settle;
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(600);

    /// <summary>
    /// The layout as it was when edit mode began, and the fact that a session is open at all — non-null IS
    /// "we are editing", so there is no second flag that could disagree with this one.
    ///
    /// Held in memory rather than re-read from the page files on Discard: a file is only as good as the
    /// last write, and a read that fails would lose everything the session was meant to be able to undo.
    /// </summary>
    private List<DesktopWidgetDefinition>? _snapshot;

    /// <summary>The pages as they were when the session began, for Discard: a session can make one — a widget sent to
    /// a screen with none gives it a Default page.</summary>
    private List<WidgetPage> _pagesAtStart = [];

    /// <summary>The windows made during the session, for Discard: they go with it, having no page to go back to.</summary>
    private readonly List<string> _windowsMadeInSession = [];

    /// <summary>The widgets a preset was actually edited THROUGH during this session. A variant follows
    /// these and not everything wearing the preset, so "make the clock different" can be answered without
    /// dragging the other five widgets along with it.</summary>
    private readonly HashSet<DesktopWidgetDefinition> _dressed = [];

    public DesktopWidgetService(AquilaService aquila, DesktopSurfaceService surfaces,
        DesktopLayoutService layout, PresetService presets, NoticeService notices, SettingsService settings,
        PackService packs)
    {
        _packs = packs;
        _aquila = aquila;
        _surfaces = surfaces;
        _layout = layout;
        _presets = presets;
        _notices = notices;
        _settings = settings;
        _presets.RampRenamed += OnRampRenamed;
        _surfaces.WidgetMoved += OnWidgetMoved;
        _surfaces.WidgetResized += OnWidgetResized;
        _surfaces.WidgetScreenChanged += OnWidgetScreenChanged;
        _surfaces.WindowPlaced += OnWindowPlaced;
        _surfaces.WindowClosed += OnWindowClosed;

        // A display change rebuilds the canvases, so the widgets have to be placed again — and this is
        // where a widget whose monitor just disappeared gets resolved onto the primary screen instead.
        _surfaces.SurfacesRebuilt += Populate;

        // The menu is built here, not in the surface service: edit/remove are domain concepts, and
        // Aquila.DesktopSurface must not learn what a widget means.
        _surfaces.WidgetRightClicked += OnWidgetRightClicked;

        // Selecting on the desktop is what fills the panel. The surface reports that a widget was reached
        // for; deciding that this means "edit this one" is a domain concept and belongs here.
        _surfaces.WidgetPressed += OnWidgetPressed;
        _surfaces.WidgetClicked += OnWidgetClicked;
        _surfaces.WidgetsBanded += OnWidgetsBanded;
    }

    /// <summary>Starter layout for a machine with no widgets yet — sensor lookups rather than fixed
    /// identifiers, since those differ per machine; whatever isn't present is simply skipped.</summary>
    private static readonly (DesktopWidgetKind Kind, string Title, Func<HardwareNode, SensorNode?> Sensor,
        double X, double Y, double Width, double Height)[] _starter =
    [
        // Coloured by their own readings, like every other single-reading widget: a starter set that sits
        // in one flat colour teaches the wrong thing about what these are for.
        (DesktopWidgetKind.RadialGauge,   "CPU Load",  h => h.Cpus.Count > 0 ? h.Cpus[0].Load.Total : null,
            32, 150, 170, 190),
        (DesktopWidgetKind.Chart,         "CPU Temp",  h => h.Cpus.Count > 0 ? h.Cpus[0].Temperature.Primary : null,
            32, 360, 240, 100),
        (DesktopWidgetKind.BarChart,      "CPU Power", h => h.Cpus.Count > 0 ? h.Cpus[0].Power.Package : null,
            32, 480, 240,  80),
    ];

    public void Populate()
    {
        if (!_surfaces.IsShown) return; // surface not shown (feature disabled)

        var hardware = _aquila.State.Hardware;
        _widgets ??= LoadOrSeed();
        OpenWindows();
        var surfaces = _surfaces.Surfaces;

        // Idempotent on purpose: remove anything placed before, so calling this twice (a display rebuild
        // racing a settings toggle, say) can't leave duplicate widgets stacked on the canvas.
        foreach (var element in _byElement.Keys.ToList())
        {
            (VisualTreeHelper.GetParent(element) as Canvas)?.Children.Remove(element);
            DetachSensor(element);
        }
        _byElement.Clear();

        // A page turning half-way is over: every screen is drawn again, whole and at once.
        _turnOf.Clear();
        foreach (var surface in surfaces)
        {
            surface.Canvas.BeginAnimation(UIElement.OpacityProperty, null);
            surface.Canvas.Opacity = 1;
        }

        _shown = ShownPages(surfaces);
        _silent.Clear();

        foreach (var definition in _widgets)
        {
            // Only the page each screen shows is drawn. The others cost nothing — but their charts keep enough
            // readings, which cannot be had back later, for when their page comes into view.
            if (_shown.TryGetValue(definition.Page, out var surface)) Place(definition, surface);
            else KeepEnoughHistory(definition, ResolveSensors(definition));
        }

        ReportSilentWidgets(hardware);

        // Every element is new, so the outlines are too — including the selected widget's, which now has a new
        // element to be drawn around.
        ShowSelection();
        ScheduleRotation();
        RetitleWindows();
        ShownChanged?.Invoke();
    }

    /// <summary>The widgets on show that draw nothing, for <see cref="ReportSilentWidgets"/>: counted again from nothing
    /// by <see cref="Populate"/>, and for one screen by a page turning.</summary>
    private readonly HashSet<DesktopWidgetDefinition> _silent = [];

    /// <summary>Draws one widget on a screen. Sensors can vanish between runs (hardware changed, a driver renamed one):
    /// Build returns null when none of them resolve, and the definition is kept so the widget comes back if they do.
    /// </summary>
    private void Place(DesktopWidgetDefinition definition, DesktopSurfaceService.Surface surface)
    {
        var element = Build(definition, _aquila.State);
        if (element is null)
        {
            _silent.Add(definition);
            return;
        }

        Canvas.SetLeft(element, definition.X);
        Canvas.SetTop(element, definition.Y);
        surface.Canvas.Children.Add(element);
        _byElement[element] = definition;
    }

    /// <summary>
    /// Says which widgets are not being drawn, and stops saying it when they are.
    ///
    /// The line above this used to be a bare `continue`: a widget whose sensor is not on this machine
    /// leaves a hole in the wallpaper and no account of itself anywhere. The definition is kept on purpose
    /// — unplugging a drive should not delete the widget watching it — but "kept invisibly" and "gone" look
    /// identical from the desktop.
    ///
    /// Reported from HERE rather than from Build, because Populate rebuilds the whole list from nothing
    /// every time. That is what lets the condition genuinely clear itself instead of being patched up
    /// incrementally: whatever is missing is recounted from scratch, so a sensor coming back withdraws the
    /// notice without anybody having to remember that it had been raised.
    ///
    /// ONE condition, not one per widget. Three widgets not drawing is a single fact about the machine, and
    /// three lines saying the same thing would be the panel padding itself.
    ///
    /// SILENT WHEN THERE IS NOTHING TO READ AT ALL. This notice means "these particular widgets cannot find
    /// their sensors", and with an empty hardware tree that sentence has stopped being about the widgets —
    /// the source did not start, something else already says so, and this one would only send the user off
    /// to inspect widgets that are fine. Decided from the HARDWARE rather than by asking whether the driver
    /// condition is raised: that would tie this notice to another one by its key, which is the general
    /// dependency mechanism we chose not to build, smuggled in for one case.
    /// </summary>
    private void ReportSilentWidgets(HardwareNode hardware)
    {
        const string key = "widgets.silent";

        var silent = _silent.Select(Names).ToList();
        var nothingToRead = hardware.Cpus.Count == 0 && hardware.Gpus.Count == 0
            && hardware.Storages.Count == 0 && hardware.Networks.Count == 0;

        if (silent.Count == 0 || nothingToRead)
        {
            _notices.Clear(key);
            return;
        }

        _notices.Set(
            key,
            silent.Count == 1
                ? "A widget is not being drawn"
                : $"{silent.Count} widgets are not being drawn",
            $"{string.Join(", ", silent)} — this machine is not reporting the readings they name. They are kept, "
            + "and come back on their own when it does.",
            Models.StatusKind.Caution);
    }

    /// <summary>What to call a widget in a message: what the user titled it, or failing that what kind it
    /// is. A widget with no title is normal — the title is decoration on most kinds — and "a widget" three
    /// times over would name nothing.</summary>
    private static string Names(DesktopWidgetDefinition definition) =>
        string.IsNullOrWhiteSpace(definition.Title) ? definition.Kind.ToString() : definition.Title;

    /// <summary>The page each screen shows, by the page's file name, and the screen it is drawn on — set by
    /// <see cref="Populate"/>. A widget is drawn exactly when its page is here.</summary>
    private Dictionary<string, DesktopSurfaceService.Surface> _shown = [];

    /// <summary>
    /// Which page each screen shows (docs/paginas-passo-1): the one settings remember, if it is still the screen's,
    /// else its first. Every widget is given to a page first — one just added or sent somewhere goes to the page shown
    /// there — and a page or widget with no screen named at all adopts the primary, as a widget from before screens
    /// were named always did.
    ///
    /// The pages of a screen that is not connected are not drawn and do not rotate: they would get in the way of what
    /// the screens here were given. A plain notice says so; undocking a laptop is normal, not a fault. The exception is
    /// when NO screen here has pages of its own — a monitor swapped, a cable moved to another port, and the screen's
    /// key with it — where the desktop would otherwise go empty: then they show on the primary, as widgets used to.
    /// </summary>
    private Dictionary<string, DesktopSurfaceService.Surface> ShownPages(IReadOnlyList<DesktopSurfaceService.Surface> surfaces)
    {
        var primary = PrimarySurface(surfaces);
        var home = WidgetSurface.Screen(primary.Key);
        foreach (var page in _pages.Where(p => p.Surface.Length == 0)) page.Surface = home;
        foreach (var widget in (_widgets ?? []).Where(w => w.Surface.Length == 0)) widget.Surface = home;

        string? Remembered(string screen) => _settings.Current.ShowingPages.GetValueOrDefault(screen);
        if (_widgets is not null)
            DesktopLayoutService.Paginate(_pages, _widgets, DesktopLayoutService.Taken,
                surface => Remembered(WidgetSurface.KeyOf(surface) ?? string.Empty));

        var here = surfaces.Select(s => s.Key).ToList();
        var shown = DesktopLayoutService.Shown(_pages, here, primary.Key, Remembered)
            .ToDictionary(pair => pair.Value, pair => surfaces.First(s => s.Key == pair.Key));

        ReportAwayPages(_pages.Count(p => !WidgetSurface.IsWindow(p.Surface)
            && !(WidgetSurface.KeyOf(p.Surface) is { } key && here.Contains(key)) && !shown.ContainsKey(p.File)));
        return shown;
    }

    /// <summary>
    /// Puts a widget arriving on a screen — added, pinned, sent or dragged there — on the page that screen shows, and
    /// so on that page's screen. A screen showing nothing gets a Default page, shown at once.
    /// </summary>
    private void Arrive(DesktopWidgetDefinition definition, DesktopSurfaceService.Surface surface)
    {
        var page = PageShownOn(surface);
        definition.Page = page.File;
        definition.Surface = page.Surface;
    }

    /// <summary>The page a screen shows — a Default page, shown at once, on a screen showing nothing.</summary>
    private WidgetPage PageShownOn(DesktopSurfaceService.Surface surface)
    {
        var page = _pages.Find(p => _shown.TryGetValue(p.File, out var on) && on.Key == surface.Key);
        if (page is null)
        {
            page = NewPage(WidgetPage.DefaultName, WidgetSurface.Of(surface.Key), 0);
            _pages.Add(page);
            _shown[page.File] = surface;
        }
        return page;
    }

    /// <summary>A page not yet in the list, with a file name nothing else has — on disk, or among the pages, deleted
    /// ones of this session included until it is saved.</summary>
    private WidgetPage NewPage(string name, string surface, int order) => new()
    {
        Name = name,
        Surface = surface,
        Order = order,
        File = DesktopLayoutService.FileNameFor(name, file => DesktopLayoutService.Taken(file) || _pages.Exists(p => p.File == file)),
    };

    // --- Pages in an edit session: the bar's tabs and the panel's Page card (docs/paginas-passo-1, phase 3) ---

    /// <summary>A page as the edit bar's tabs and the panel's Page card show it.</summary>
    public sealed record PageTab(string File, string Name, bool Showing);

    /// <summary>The screen whose pages the bar's tabs show: the selected widget's, else the one last chosen, else the
    /// primary.</summary>
    private string? _editedScreen;

    private DesktopSurfaceService.Surface EditedSurface()
    {
        var surfaces = _surfaces.Surfaces;
        if (surfaces.Count == 0) return default;
        var chosen = surfaces.FirstOrDefault(s => s.Key == _editedScreen);
        return chosen.Canvas is not null ? chosen : PrimarySurface(surfaces);
    }

    /// <summary>The name of the screen being edited, for the bar to say which screen its tabs are — only asked while
    /// there is more than one.</summary>
    public string EditedScreenName => EditedSurface().Label ?? string.Empty;

    /// <summary>The bar's screen menu: shows that screen's pages in the tabs.</summary>
    public void EditScreen(string key)
    {
        _editedScreen = key;
        RefreshBarSoon();
    }

    private List<WidgetPage> PagesOn(string? screenKey) =>
        [.. _pages.Where(p => WidgetSurface.KeyOf(p.Surface) == screenKey).OrderBy(p => p.Order)];

    private string? ShownOn(string screenKey) => _shown.FirstOrDefault(pair => pair.Value.Key == screenKey).Key;

    /// <summary>The pages of the screen being edited, in order, and the one it shows.</summary>
    public IReadOnlyList<PageTab> PageTabs()
    {
        var screen = EditedSurface();
        if (screen.Canvas is null) return [];
        var shown = ShownOn(screen.Key);
        return [.. PagesOn(screen.Key).Select(p => new PageTab(p.File, p.Name, p.File == shown))];
    }

    /// <summary>The pages a widget can be moved to — its screen's — for the panel's Page card.</summary>
    private IReadOnlyList<PageTab> PagesFor(DesktopWidgetDefinition definition)
    {
        var key = WidgetSurface.KeyOf(definition.Surface);
        var shown = key is null ? null : ShownOn(key);
        return [.. PagesOn(key).Select(p => new PageTab(p.File, p.Name, p.File == shown))];
    }

    /// <summary>
    /// Shows a page on its own screen. In an edit session, a tab clicked: at once, with no transition. Outside one,
    /// from the Widgets page: turned, as the tray's Next page turns it. Which page a screen shows belongs to this
    /// machine, not to the session — kept in settings at once, not undone, and not thrown away by Discard.
    /// </summary>
    public void ShowPage(string file)
    {
        var page = _pages.Find(p => p.File == file);
        var screen = _surfaces.Surfaces.FirstOrDefault(s => s.Key == WidgetSurface.KeyOf(page?.Surface));
        if (screen.Canvas is null || ShownOn(screen.Key) == file) return;   // a double-click's first clicks

        if (_snapshot is null)
        {
            Turn(screen, file, byHand: true);
            return;
        }

        _settings.Current.ShowingPages[screen.Key] = file;
        _settings.Save();
        Populate();

        KeepSelection();
        RefreshBarSoon();
    }

    /// <summary>The bar's "+": a page after the last, shown at once — empty, ready for widgets.</summary>
    public void AddPage()
    {
        var screen = EditedSurface();
        if (screen.Canvas is not null) ShowPage(CreatePage(screen.Key));
    }

    /// <summary>
    /// A page after a screen's last, returned by its file: its first page is a Default page, any other "Page N". Empty,
    /// or the starter page — the Widgets page's "Start your first page". Saved at once outside an edit session,
    /// like every page change here, and a step inside one.
    /// </summary>
    public string CreatePage(string screenKey, bool starter = false, string preset = "")
    {
        var widgets = Loaded();
        var own = PagesOn(screenKey);
        var name = own.Count == 0
            ? WidgetPage.DefaultName
            : Enumerable.Range(own.Count + 1, 1000).Select(n => $"Page {n}").First(n => !own.Exists(p => p.Name == n));
        var page = NewPage(name, WidgetSurface.Of(screenKey), own.Count == 0 ? 0 : own[^1].Order + 1);

        _pages.Add(page);
        if (starter) widgets.AddRange(StarterOn(page, preset));
        SaveUnlessEditing();
        Step();
        Populate();   // a screen that showed nothing shows it now
        if (starter) _surfaces.CentreWindow(WidgetSurface.KeyOf(page.Surface) ?? string.Empty);
        return page.File;
    }

    /// <summary>The starter page on a page that holds nothing yet — the Widgets page's offer under an empty
    /// page.</summary>
    public void UseStarter(string file)
    {
        if (_pages.Find(p => p.File == file) is not { } page) return;
        Loaded().AddRange(StarterOn(page));
        SaveUnlessEditing();
        Step();
        Populate();
        _surfaces.CentreWindow(WidgetSurface.KeyOf(page.Surface) ?? string.Empty);
    }

    public void RenamePage(string file, string name)
    {
        var page = _pages.Find(p => p.File == file);
        name = name.Trim();
        if (page is null || name.Length == 0 || name == page.Name) return;

        // The file keeps its name: it is the page's identity, and what settings remember it by.
        page.Name = name;
        SaveUnlessEditing();
        Step();
        RetitleWindows();
    }

    /// <summary>A copy of a page and its widgets, right after it, returned by its file — the bar then shows it.</summary>
    /// <summary>Inside an edit session: what an import brings belongs to it, and Discard takes it away again.</summary>
    public bool IsEditing => _snapshot is not null;

    /// <summary>
    /// Pages that arrived in a pack (<see cref="PackService.Import"/>), after the screen's or window's last: each under
    /// a name no page there has ("Gaming 2"), shrunk alike until it fits the room — a page made on a larger screen —
    /// and keeping what this build could not read of it. Returns the first one's file.
    /// </summary>
    public string? AddPages(IReadOnlyList<WidgetPage> arriving, string screenKey)
    {
        var widgets = Loaded();
        var room = RoomOf(screenKey);
        string? first = null;
        foreach (var arrived in arriving)
        {
            var own = PagesOn(screenKey);
            var name = own.Exists(p => p.Name == arrived.Name)
                ? EditMode.Folders.CopyName(arrived.Name, own.Select(p => p.Name)) : arrived.Name;
            var page = NewPage(name, WidgetSurface.Of(screenKey), own.Count == 0 ? 0 : own[^1].Order + 1);
            (page.Pinned, page.Unread, page.Extra) = (arrived.Pinned, arrived.Unread, arrived.Extra);
            _pages.Add(page);

            PackService.Fit(arrived.Widgets, room);
            foreach (var widget in arrived.Widgets) (widget.Page, widget.Surface) = (page.File, page.Surface);
            widgets.AddRange(arrived.Widgets);
            first ??= page.File;
        }
        SaveUnlessEditing();
        Step();
        Populate();   // a screen that showed nothing shows it now
        return first;
    }

    /// <summary>A card that arrived in a pack, onto a page: shrunk alike if it does not fit the room, at the first spot
    /// clear of the page's widgets, as a folder of its name — numbered on when the page has one ("CPU 2").</summary>
    public void AddCard(WidgetPage card, string file)
    {
        var widgets = Loaded();
        if (_pages.Find(p => p.File == file) is not { } page || card.Widgets.Count == 0) return;

        var room = RoomOf(WidgetSurface.KeyOf(page.Surface) ?? string.Empty);
        PackService.Fit(card.Widgets, room);
        var size = new Size(card.Widgets.Max(w => w.X + w.Width), card.Widgets.Max(w => w.Y + w.Height));
        var mine = widgets.Where(w => w.Page == file).ToList();
        var spot = EditMode.FreeSpot.Find(new Rect(room), [.. mine.Select(w => new Rect(w.X, w.Y, w.Width, w.Height))], size);

        var folders = mine.Select(w => w.Group).Where(g => g.Length > 0).ToList();
        var group = folders.Contains(card.Name) ? EditMode.Folders.CopyName(card.Name, folders) : card.Name;
        foreach (var widget in card.Widgets)
            (widget.X, widget.Y, widget.Group, widget.Page, widget.Surface) =
                (widget.X + spot.X, widget.Y + spot.Y, group, file, page.Surface);
        widgets.AddRange(card.Widgets);
        SaveUnlessEditing();
        Step();
        Populate();
    }

    /// <summary>The room a screen or window gives its widgets, in DIPs: a screen's size; a window sized to its widgets
    /// grows to what it holds, so it has the working area's.</summary>
    private Size RoomOf(string key) => PagesByScreen().FirstOrDefault(s => s.Key == key) is { } place
        ? place.IsWindow && place.Fits ? SystemParameters.WorkArea.Size : place.Size
        : new Size(1920, 1080);

    /// <summary>A page and its widgets, to be shared — the live objects; a pack copies what it writes.</summary>
    public (WidgetPage Page, IReadOnlyList<DesktopWidgetDefinition> Widgets)? PageToShare(string file)
    {
        var page = _pages.Find(p => p.File == file);
        return page is null || _widgets is null ? null : (page, [.. _widgets.Where(w => w.Page == file)]);
    }

    public string? DuplicatePage(string file)
    {
        var page = _pages.Find(p => p.File == file);
        if (page is null || _widgets is null) return null;

        foreach (var later in _pages.Where(p => p.Surface == page.Surface && p.Order > page.Order)) later.Order++;
        var copy = NewPage($"{page.Name} copy", page.Surface, page.Order + 1);
        _pages.Add(copy);

        foreach (var widget in _widgets.Where(w => w.Page == file).ToList())
        {
            var twin = widget.Clone();
            twin.Page = copy.File;
            _widgets.Add(twin);
        }

        SaveUnlessEditing();
        Step();
        Populate();   // a screen with two pages now may start turning them
        return copy.File;
    }

    /// <summary>A page one place earlier (−1) or later (+1) among its screen's.</summary>
    public void MovePage(string file, int step)
    {
        var page = _pages.Find(p => p.File == file);
        if (page is null) return;

        var own = PagesOn(WidgetSurface.KeyOf(page.Surface));
        var at = own.IndexOf(page);
        if (at + step < 0 || at + step >= own.Count) return;

        (own[at], own[at + step]) = (own[at + step], own[at]);
        for (var i = 0; i < own.Count; i++) own[i].Order = i;
        SaveUnlessEditing();
        Step();
    }

    /// <summary>A page and its widgets moved to another screen, after its pages — the Widgets page's "Move to", above
    /// all for a page whose screen is not connected. The widgets are held on the new screen, as a widget sent there is.
    /// </summary>
    public void MovePageTo(string file, string screenKey)
    {
        var page = _pages.Find(p => p.File == file);
        if (page is null || _widgets is null || WidgetSurface.KeyOf(page.Surface) == screenKey) return;

        var own = PagesOn(screenKey);
        page.Surface = WidgetSurface.Of(screenKey);
        page.Order = own.Count == 0 ? 0 : own[^1].Order + 1;
        var moving = _widgets.Where(w => w.Page == file).ToList();
        foreach (var widget in moving) widget.Surface = page.Surface;

        // Into a window, the page keeps its layout and loses its place on the screen: a window grows to what it holds,
        // and a page from the middle of a desktop would stretch it across one.
        if (WidgetSurface.IsWindow(screenKey) && moving.Count > 0)
        {
            var (left, top) = (moving.Min(w => w.X), moving.Min(w => w.Y));
            foreach (var widget in moving) (widget.X, widget.Y) = (widget.X - left, widget.Y - top);
        }

        SaveUnlessEditing();
        Step();
        Populate();
        _surfaces.Nudge([.. moving.Select(ElementOf).OfType<UIElement>()], 0, 0);
        KeepSelection();
        RefreshBarSoon();
    }

    /// <summary>Deletes a page and its widgets — asking first when it has any. In an edit session Undo brings them back
    /// until the save, which deletes the file. The last page of a screen can go: the screen is then empty.</summary>
    public async Task DeletePage(string file)
    {
        var page = _pages.Find(p => p.File == file);
        if (page is null || _widgets is null) return;

        var count = _widgets.Count(w => w.Page == file);
        var undo = _snapshot is null ? "" : $" Undo brings {(count == 1 ? "it" : "them")} back until you save.";
        if (count > 0 && !await Dialogs.Ask($"Delete {page.Name}?",
                $"{(count == 1 ? "Its widget goes" : $"Its {count} widgets go")} with it.{undo}",
                yes: "Delete", no: "Keep"))
            return;

        _widgets.RemoveAll(w => w.Page == file);
        _pages.Remove(page);
        SaveUnlessEditing();
        Step();
        Populate();

        KeepSelection();
        RefreshBarSoon();
    }

    // --- The Widgets page (docs/paginas-passo-1, phase 5) ---

    /// <summary>A screen or a window as the Widgets page shows it: its size in DIPs, for the thumbnails — a screen not
    /// connected has none and is drawn 16:9, a closed window the size it had — its pages in order, each saying whether
    /// it is on show, and for a window, whether it is sized to its widgets. A window is "connected" while it is open.
    /// </summary>
    public sealed record ScreenPages(string Key, string Label, bool Primary, bool Connected, Size Size,
        IReadOnlyList<PageTab> Pages, bool IsWindow = false, bool Fits = true, bool Frameless = false);

    /// <summary>The connected screens, those not connected that still have pages, then the windows, open or not. None
    /// while the surface is off: there are no screens drawn to speak of.</summary>
    public IReadOnlyList<ScreenPages> PagesByScreen()
    {
        Loaded();
        var surfaces = _surfaces.Surfaces;
        if (surfaces.Count == 0) return [];

        var primary = PrimarySurface(surfaces).Key;
        IReadOnlyList<PageTab> Tabs(string key) =>
            [.. PagesOn(key).Select(p => new PageTab(p.File, p.Name, _shown.ContainsKey(p.File)))];

        var screens = surfaces.Where(s => !WidgetSurface.IsWindow(s.Key))
            .Select(s => new ScreenPages(s.Key, s.Label, s.Key == primary, true, SizeOf(s), Tabs(s.Key)))
            .ToList();

        var away = _pages.Select(p => WidgetSurface.KeyOf(p.Surface)).OfType<string>().Distinct()
            .Where(key => !WidgetSurface.IsWindow(key) && !screens.Exists(s => s.Key == key));
        screens.AddRange(away.Select(key => new ScreenPages(key, "Not connected", false, false, new Size(1920, 1080), Tabs(key))));

        foreach (var (key, place) in _settings.Current.PageWindows.OrderBy(w => WidgetSurface.NumberOf(w.Key) ?? int.MaxValue))
        {
            var open = surfaces.FirstOrDefault(s => s.Key == key);
            var size = open.Canvas is not null && open.Bounds.Width > 0 ? SizeOf(open)
                : double.IsFinite(place.Width) && place.Width > 0 && place.Height > 0 ? new Size(place.Width, place.Height)
                : new Size(1280, 720);
            screens.Add(new ScreenPages(key, WindowLabel(key), false, open.Canvas is not null, size, Tabs(key),
                IsWindow: true, place.Fits, place.Frameless));
        }
        return screens;
    }

    /// <summary>Raised when what the screens show may have changed — drawn again, or a page turned — so the Widgets
    /// page can say which page is on show while it is open.</summary>
    public event Action? ShownChanged;

    /// <summary>A screen's rule for turning its pages, kept while off so the interval comes back with it.</summary>
    public ScreenRotation RotationOf(string screenKey) =>
        _settings.Current.PageRotation.GetValueOrDefault(screenKey) ?? new ScreenRotation();

    public void SetRotation(string screenKey, bool rotate, int seconds)
    {
        _settings.Current.PageRotation[screenKey] = new ScreenRotation { Rotate = rotate, Seconds = seconds };
        _settings.Save();
        ScheduleRotation();
    }

    // --- Page windows (docs/paginas-passo-2, phase 3) ---

    /// <summary>
    /// Opens the page windows that were open, and registers a window a page names but this machine does not know — a
    /// page copied in from another PC brings its window with it. A window is a surface like a screen: once open, its
    /// pages are shown, turned and edited as a screen's are.
    /// </summary>
    private void OpenWindows()
    {
        var windows = _settings.Current.PageWindows;
        foreach (var key in _pages.Select(p => p.Surface).Where(WidgetSurface.IsWindow).Distinct())
            windows.TryAdd(key, new PageWindowPlace());

        foreach (var (key, place) in windows.Where(w => w.Value.Open))
            OpenWindow(key, place, activate: false);

        // v4 of the settings: dashboard mode's window became a page window, given here — where pages are known — the
        // summary the dashboard showed, in its preset. Drawn by the Populate this is part of.
        if (_settings.Current.DashboardBecame is { } dashboard && _widgets is not null)
        {
            _settings.Current.DashboardBecame = null;
            if (PagesOn(dashboard).Count == 0)
            {
                var page = NewPage(WidgetPage.DefaultName, WidgetSurface.Of(dashboard), 0);
                _pages.Add(page);
                _widgets.AddRange(StarterOn(page, _settings.Current.DashboardPresetId));
                SaveUnlessEditing();
                _surfaces.CentreWindow(dashboard);   // never placed, it grew from its corner; placed, it stays put
            }
        }
    }

    private void OpenWindow(string key, PageWindowPlace place, bool activate) =>
        _surfaces.OpenWindow(key, WindowLabel(key),
            double.IsFinite(place.Left) && double.IsFinite(place.Top)
                ? new Rect(place.Left, place.Top, place.Width, place.Height) : null,
            place.Fits, place.Maximized, place.Frameless, activate);

    /// <summary>A surface's size in DIPs: its bounds are device pixels.</summary>
    private static Size SizeOf(DesktopSurfaceService.Surface surface)
    {
        var dpi = VisualTreeHelper.GetDpi(surface.Canvas);
        return new Size(surface.Bounds.Width / dpi.DpiScaleX, surface.Bounds.Height / dpi.DpiScaleY);
    }

    /// <summary>A screen's working area — short of the taskbar — in DIPs, from the screen's corner.</summary>
    private static Rect WorkingAreaOf(DesktopSurfaceService.Surface surface)
    {
        var dpi = VisualTreeHelper.GetDpi(surface.Canvas);
        var area = System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s => s.Bounds == surface.Bounds)?.WorkingArea
            ?? surface.Bounds;
        return new Rect((area.Left - surface.Bounds.Left) / dpi.DpiScaleX, (area.Top - surface.Bounds.Top) / dpi.DpiScaleY,
            area.Width / dpi.DpiScaleX, area.Height / dpi.DpiScaleY);
    }

    /// <summary>What a window is called where windows are listed: "Window 2".</summary>
    private static string WindowLabel(string key) =>
        WidgetSurface.NumberOf(key) is { } number ? $"Window {number}" : key;

    /// <summary>Each open window's title is the page it shows, or its own name while it shows none — its last page
    /// deleted or moved away.</summary>
    private void RetitleWindows()
    {
        foreach (var surface in _surfaces.Surfaces.Where(s => WidgetSurface.IsWindow(s.Key)))
        {
            var file = _shown.FirstOrDefault(s => s.Value.Key == surface.Key).Key;
            _surfaces.RetitleWindow(surface.Key, _pages.Find(p => p.File == file)?.Name ?? WindowLabel(surface.Key));
        }
    }

    /// <summary>A window moved or sized is remembered at once and written a second later: a drag moves it many times.
    /// </summary>
    private void OnWindowPlaced(string key, Rect at, bool fits, bool maximized)
    {
        var place = _settings.Current.PageWindows.TryGetValue(key, out var known) ? known : new PageWindowPlace();
        (place.Left, place.Top, place.Width, place.Height, place.Fits, place.Maximized) =
            (at.X, at.Y, at.Width, at.Height, fits, maximized);
        _settings.Current.PageWindows[key] = place;

        _placeSave ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromSeconds(1),
            System.Windows.Threading.DispatcherPriority.Background, (_, _) =>
            {
                _placeSave!.Stop();
                _settings.Save();
            }, Application.Current.Dispatcher);
        _placeSave.Stop();
        _placeSave.Start();
    }

    private System.Windows.Threading.DispatcherTimer? _placeSave;

    /// <summary>A window's place still waiting for its second, written now: the app is on its way out.</summary>
    public void SaveWindowPlaces()
    {
        if (_placeSave is not { IsEnabled: true }) return;
        _placeSave.Stop();
        _settings.Save();
    }

    /// <summary>A window the user closed stays closed, at the next start too, until it is opened from the Widgets page.
    /// Its widgets go with it — drawn again from nothing, like a screen unplugged.</summary>
    private void OnWindowClosed(string key)
    {
        if (_settings.Current.PageWindows.TryGetValue(key, out var place)) place.Open = false;
        _settings.Save();
        if (_editedScreen == key) _editedScreen = null;
        Populate();
        KeepSelection();   // its widgets left the screen: the panel lets go of them
        RefreshBarSoon();
    }

    /// <summary>The Widgets page's "+": a new window, open and in front, with no page yet — the Widgets page then
    /// offers the starter page or an empty one, as for a screen with none. Returned by its key.</summary>
    public string CreateWindow()
    {
        Loaded();
        var windows = _settings.Current.PageWindows;
        var taken = windows.Keys.Concat(_pages.Select(p => p.Surface)).Select(WidgetSurface.NumberOf).OfType<int>().ToList();
        var key = WidgetSurface.Window(taken.Count == 0 ? 1 : taken.Max() + 1);

        windows[key] = new PageWindowPlace();
        _settings.Save();
        if (_snapshot is not null) _windowsMadeInSession.Add(key);
        OpenPageWindow(key);
        return key;
    }

    /// <summary>The Home's "Customize": its summary copied into a new window, in the preset the Home draws it in — the
    /// user's from then on, a page like any other. Every press makes another. Returned by the window's key and the
    /// page's file, for edit mode to open on it.</summary>
    public (string Window, string Page) CustomizeHome()
    {
        var window = CreateWindow();
        return (window, CreatePage(window, starter: true, _settings.Current.DashboardPresetId));
    }

    /// <summary>Opens a window from the Widgets page — or brings it to the front, if it is open.</summary>
    public void OpenPageWindow(string key)
    {
        if (!_settings.Current.PageWindows.TryGetValue(key, out var place)) return;
        place.Open = true;
        _settings.Save();

        if (!_surfaces.IsShown) _surfaces.Show();
        OpenWindow(key, place, activate: true);
        Populate();
    }

    public bool IsWindowOpen(string key) => _surfaces.IsOpen(key);

    /// <summary>Sizes a window to its widgets again, from now on.</summary>
    public void FitWindow(string key) => _surfaces.FitWindow(key);

    /// <summary>A window with or without its title bar, border and taskbar button — saved at once, as a window's place
    /// is.</summary>
    public void SetFrameless(string key, bool frameless)
    {
        if (!_settings.Current.PageWindows.TryGetValue(key, out var place) || place.Frameless == frameless) return;
        place.Frameless = frameless;
        _settings.Save();
        _surfaces.SetFrameless(key, frameless);
    }

    /// <summary>Removes a window, its pages and their widgets — asking first. Outside an edit session only, like every
    /// change to what the windows are: settings are not undone.</summary>
    public async Task RemoveWindow(string key)
    {
        if (_snapshot is not null || _widgets is null) return;

        var files = PagesOn(key).Select(p => p.File).ToHashSet();
        var count = _widgets.Count(w => files.Contains(w.Page));
        if ((files.Count > 0 || count > 0) && !await Dialogs.Ask($"Remove {WindowLabel(key)}?",
                $"{Plural(files.Count, "Its page goes", "Its {0} pages go")} with it"
                + (count == 0 ? "." : $", and {Plural(count, "its widget", "their {0} widgets")}."),
                yes: "Remove", no: "Keep"))
            return;

        _widgets.RemoveAll(w => files.Contains(w.Page));
        _pages.RemoveAll(p => files.Contains(p.File));
        ForgetWindow(key);
        SaveUnlessEditing();
        Populate();
    }

    /// <summary>A window closed, and everything settings keep about it gone.</summary>
    private void ForgetWindow(string key)
    {
        _settings.Current.PageWindows.Remove(key);
        _settings.Current.ShowingPages.Remove(key);
        _settings.Current.PageRotation.Remove(key);
        _settings.Save();
        _surfaces.CloseWindow(key);
    }

    private static string Plural(int count, string one, string many) => count == 1 ? one : string.Format(many, count);

    /// <summary>Moves a widget to another page — of its screen, from the panel's Page card, or of another, from the
    /// desktop menu's "Send to". On a page that is not on show it leaves the desktop, and the selection with it.</summary>
    public void MoveToPage(DesktopWidgetDefinition definition, string file) => MoveToPage([definition], file);

    /// <summary>Widgets moved to a page together — one step — held on its screen as one, so the distances between them
    /// survive a smaller screen.</summary>
    private void MoveToPage(IReadOnlyList<DesktopWidgetDefinition> widgets, string file)
    {
        var page = _pages.Find(p => p.File == file);
        var moving = widgets.Where(w => w.Page != file).ToList();
        if (page is null || moving.Count == 0) return;

        // Into a window from elsewhere they keep their layout and lose their place on the screen — a window grows to
        // what it holds, and widgets from the middle of a desktop would stretch it across one — and go together where
        // the window has room for them; to its corner while it is closed.
        var to = WidgetSurface.KeyOf(page.Surface);
        var arriving = moving.Where(w => WidgetSurface.KeyOf(w.Surface) != to).ToList();
        if (to is not null && WidgetSurface.IsWindow(to) && arriving.Count > 0)
        {
            var box = arriving.Select(w => new Rect(w.X, w.Y, w.Width, w.Height)).Aggregate(Rect.Union);
            var window = _surfaces.Surfaces.FirstOrDefault(s => s.Key == to);
            var (x, y) = window.Canvas is null ? (0d, 0d) : FreeSpotFor(box.Size, window, arriving);
            foreach (var definition in arriving)
                (definition.X, definition.Y) = (definition.X - box.X + x, definition.Y - box.Y + y);
        }

        foreach (var definition in moving)
        {
            definition.Page = page.File;
            definition.Surface = page.Surface;
        }
        SaveUnlessEditing();
        Step();

        foreach (var definition in moving) RefreshWidget(definition);
        _surfaces.Nudge([.. moving.Select(ElementOf).OfType<UIElement>()], 0, 0);
        KeepSelection(reload: true);
    }

    // --- Pages turning (docs/paginas-passo-1, phase 4) ---

    /// <summary>Each turning screen's timer, by the screen's key: running while its pages turn on their own — never in
    /// an edit session — and started again whenever one of its pages is shown by hand.</summary>
    private readonly Dictionary<string, System.Windows.Threading.DispatcherTimer> _rotations = [];

    /// <summary>The latest turn on each screen, by the screen's key: a fade that ends after a later turn began leaves the
    /// screen to that one. Numbered from one count for all screens, so no number is given twice.</summary>
    private readonly Dictionary<string, int> _turnOf = [];
    private int _turns;

    /// <summary>The screens a page can be turned on — connected, with two pages or more of their own — for the tray's
    /// Next page.</summary>
    public IReadOnlyList<(string Key, string Label)> TurningScreens() =>
        [.. _surfaces.Surfaces.Where(s => PagesOn(s.Key).Count > 1).Select(s => (s.Key, s.Label))];

    /// <summary>Shows a screen's next page, round again after the last — the tray's Next page. In an edit session it is
    /// a tab clicked, at once.</summary>
    public void NextPage(string screenKey) => Next(screenKey, byHand: true);

    private void Next(string screenKey, bool byHand)
    {
        var surface = _surfaces.Surfaces.FirstOrDefault(s => s.Key == screenKey);
        if (surface.Canvas is null || DesktopLayoutService.NextPage(PagesOn(screenKey), ShownOn(screenKey)) is not { } file)
            return;

        if (_snapshot is not null)
        {
            _editedScreen = screenKey;
            ShowPage(file);
            return;
        }

        Turn(surface, file, byHand);
    }

    /// <summary>
    /// Shows another page on a screen, outside an edit session: the page leaving fades out, the one coming in is built
    /// while nothing shows and fades in once laid out, so it is never seen being put together — at Motion's speed each
    /// way, and at once with motion off. Only this screen is drawn again; the others carry on untouched.
    ///
    /// The canvas fades, not each widget: it holds this screen's page and nothing else. And the window is fitted to the
    /// new widgets (#50) while the canvas is clear, so a window moving under widgets on show can never blink.
    ///
    /// A turn by hand is written at once and starts the screen's count again. One the timer made is only remembered,
    /// and reaches the file with the next save of settings: a screen turning every few seconds would otherwise write it
    /// every few seconds, for a page it will leave again shortly anyway.
    /// </summary>
    private void Turn(DesktopSurfaceService.Surface surface, string file, bool byHand)
    {
        _settings.Current.ShowingPages[surface.Key] = file;
        if (byHand)
        {
            _settings.Save();
            Restart(surface.Key);
        }

        if (ShownOn(surface.Key) is { } leaving) _shown.Remove(leaving);
        _shown[file] = surface;
        RetitleWindows();
        ShownChanged?.Invoke();

        var turn = _turnOf[surface.Key] = ++_turns;
        bool Current() => _turnOf.GetValueOrDefault(surface.Key) == turn;

        var canvas = surface.Canvas;
        if (!Motion.Enabled)
        {
            Redraw(surface);
            Motion.To(canvas, UIElement.OpacityProperty, 1);
            return;
        }

        Motion.To(canvas, UIElement.OpacityProperty, 0, arrived: () =>
        {
            if (!Current()) return;
            if (_snapshot is not null)
            {
                Populate();   // an edit session began meanwhile: drawn as it draws, whole
                return;
            }

            Redraw(surface);
            canvas.Dispatcher.BeginInvoke(() =>
            {
                if (Current()) Motion.To(canvas, UIElement.OpacityProperty, 1);
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        });
    }

    /// <summary>One screen drawn again from nothing: its widgets taken down, and those of the page it shows now built.
    /// </summary>
    private void Redraw(DesktopSurfaceService.Surface surface)
    {
        foreach (var element in _byElement.Keys.Where(e => VisualTreeHelper.GetParent(e) == surface.Canvas).ToList())
        {
            surface.Canvas.Children.Remove(element);
            DetachSensor(element);
            _byElement.Remove(element);
        }

        _silent.RemoveWhere(definition => !_shown.ContainsKey(definition.Page));
        var file = ShownOn(surface.Key);
        foreach (var definition in _widgets ?? [])
            if (definition.Page == file) Place(definition, surface);

        ReportSilentWidgets(_aquila.State.Hardware);
    }

    /// <summary>
    /// Sets each screen's timer from settings: running for every connected screen told to turn that has two pages or
    /// more of its own, and for none during an edit session. A timer that would run as it does keeps its count. Asked
    /// whenever what it depends on may have changed: by <see cref="Populate"/>, and as a session begins and ends.
    /// </summary>
    private void ScheduleRotation()
    {
        var wanted = new Dictionary<string, TimeSpan>();
        if (_snapshot is null)
            foreach (var surface in _surfaces.Surfaces)
                if (_settings.Current.PageRotation.GetValueOrDefault(surface.Key) is { Rotate: true } rule
                    && PagesOn(surface.Key).Count > 1)
                    wanted[surface.Key] = rule.Every;

        foreach (var (key, timer) in _rotations.ToList())
        {
            if (wanted.TryGetValue(key, out var every) && every == timer.Interval) continue;
            timer.Stop();
            _rotations.Remove(key);
        }

        foreach (var (key, every) in wanted)
        {
            if (_rotations.ContainsKey(key)) continue;

            // The surface can be turned off without a word to this service; a timer finding it off does nothing.
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = every };
            timer.Tick += (_, _) =>
            {
                if (_surfaces.IsShown && _snapshot is null) Next(key, byHand: false);
            };
            _rotations[key] = timer;
            timer.Start();
        }
    }

    /// <summary>A page shown by hand: that screen's count starts again.</summary>
    private void Restart(string screenKey)
    {
        if (!_rotations.TryGetValue(screenKey, out var timer)) return;
        timer.Stop();
        timer.Start();
    }

    private void ReportAwayPages(int hidden)
    {
        const string key = "pages.away";

        if (hidden == 0)
        {
            _notices.Clear(key);
            return;
        }

        _notices.Set(
            key,
            hidden == 1 ? "A page belongs to a screen that is not connected" : $"{hidden} pages belong to a screen that is not connected",
            (hidden == 1 ? "Its widgets are" : "Their widgets are")
            + " not on the desktop, and they come back on their own when that screen is connected again.",
            Models.StatusKind.Plain);
    }

    /// <summary>The primary screen's surface — never a page window's, whatever its size.</summary>
    private static DesktopSurfaceService.Surface PrimarySurface(IReadOnlyList<DesktopSurfaceService.Surface> surfaces)
    {
        var screens = surfaces.Where(s => !WidgetSurface.IsWindow(s.Key)).ToList();
        var primaryBounds = System.Windows.Forms.Screen.PrimaryScreen?.Bounds;
        var primary = screens.Find(s => s.Bounds == primaryBounds);
        return primary.Canvas is not null ? primary : screens[0];
    }

    /// <summary>
    /// Reads the pages, once: their widgets in one list, page by page, and the pages kept for the save. Says so when a
    /// page file could not be read — its widgets are missing from the desktop, and a log line is not where anyone looks.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(_widgets))]
    private List<DesktopWidgetDefinition> Loaded()
    {
        if (_widgets is not null) return _widgets;

        _pages = _layout.LoadPages();
        ReportUnreadablePages(_layout.Unreadable);
        return _widgets = [.. _pages.OrderBy(p => p.Order).SelectMany(p => p.Widgets)];
    }

    private void ReportUnreadablePages(IReadOnlyList<string> files)
    {
        const string key = "pages.unreadable";

        if (files.Count == 0)
        {
            _notices.Clear(key);
            return;
        }

        _notices.Set(
            key,
            files.Count == 1 ? "A page could not be read" : $"{files.Count} pages could not be read",
            $"{string.Join(", ", files)} — in {AquilaPaths.Pages}. Their widgets are not on the desktop; the files are "
            + "left as they are, and load at the next start once they can be read.",
            Models.StatusKind.Caution);
    }

    /// <summary>Writes the pages, each widget given first to a page of its own screen — a widget added, or sent to
    /// another screen, has none there yet (<see cref="DesktopLayoutService.Paginate"/>).</summary>
    private void SaveLayout()
    {
        if (_widgets is null) return;
        DesktopLayoutService.Paginate(_pages, _widgets, DesktopLayoutService.Taken);
        _layout.SavePages(_pages);
    }

    private List<DesktopWidgetDefinition> LoadOrSeed()
    {
        var saved = Loaded();
        // Someone coming from dashboard mode gets its window (OpenWindows), not desktop widgets they never asked for.
        if (saved.Count > 0 || _settings.Current.DashboardBecame is not null) return saved;

        // A Default page on the primary screen, made by the save below (Paginate).
        saved.AddRange(Starter(WidgetSurface.Screen(PrimarySurface(_surfaces.Surfaces).Key), page: string.Empty));
        SaveLayout();
        return saved;
    }

    /// <summary>
    /// The starter page (<see cref="StarterPage"/>) on a page, made for the room it has. On a screen it fills its
    /// working area — short of the taskbar, a card's gap from the edges, as the dashboard fills its window (João: the
    /// desktop's icons may be covered) — and stands in its middle. A window sized by its user is filled the same way,
    /// all of it. A window sized to its widgets takes them from its corner, never larger than their own size and
    /// fitting the working area less the window's title bar and edges.
    /// </summary>
    private IEnumerable<DesktopWidgetDefinition> StarterOn(WidgetPage page, string preset = "")
    {
        var surface = _surfaces.Surfaces.FirstOrDefault(s => s.Key == WidgetSurface.KeyOf(page.Surface));
        var onScreen = surface.Canvas is not null && !WidgetSurface.IsWindow(surface.Key);
        var sized = surface.Canvas is not null && WidgetSurface.IsWindow(surface.Key)
            && _settings.Current.PageWindows.GetValueOrDefault(surface.Key) is { Fits: false }
            && SizeOf(surface) is { Width: > 0, Height: > 0 };
        var room = onScreen ? Rect.Inflate(WorkingAreaOf(surface), -12, -12)
            : sized ? new Rect(SizeOf(surface))
            : new Rect(0, 0, SystemParameters.WorkArea.Width - 64, SystemParameters.WorkArea.Height - 112);
        var widgets = StarterPage.For(_aquila.State, room.Size, fill: onScreen || sized);
        var (dx, dy) = (onScreen || sized) && widgets.Count > 0
            ? (room.X + Math.Max(0, (room.Width - widgets.Max(w => w.X + w.Width)) / 2),
               room.Y + Math.Max(0, (room.Height - widgets.Max(w => w.Y + w.Height)) / 2))
            : (0.0, 0.0);
        foreach (var widget in widgets)
        {
            (widget.Surface, widget.Page, widget.X, widget.Y) = (page.Surface, page.File, widget.X + dx, widget.Y + dy);
            widget.Preset = preset;
            yield return widget;
        }
    }

    /// <summary>The starter widgets this machine can draw, for a screen — and a page, or none for the save to find one.
    /// </summary>
    private IEnumerable<DesktopWidgetDefinition> Starter(string surface, string page)
    {
        foreach (var (kind, title, lookup, x, y, width, height) in _starter)
        {
            var identifier = lookup(_aquila.State.Hardware)?.Identifier;
            if (string.IsNullOrEmpty(identifier)) continue;

            var widget = new DesktopWidgetDefinition
            {
                Kind = kind,
                Title = title,
                Series = [new WidgetSeries { SensorIdentifier = identifier }],
                Surface = surface,
                Page = page,
                X = x, Y = y, Width = width, Height = height,
            };

            // Made now, as Add widget makes one: the chart with its number in the title, its dot and its states.
            WidgetCatalog.For(kind).MadeNow?.Invoke(widget);
            yield return widget;
        }
    }

    public void Remove(DesktopWidgetDefinition definition)
    {
        if (_widgets is null || !_widgets.Remove(definition)) return;
        SaveUnlessEditing();
        Step();
        Repopulate();
        KeepSelection();
    }

    /// <summary>Rebuilds every widget. Simpler and far less error-prone than patching one element in
    /// place, and these are rare, user-initiated actions where a rebuild is imperceptible.</summary>
    private void Repopulate() => Populate(); // idempotent — clears what it placed before

    private void OnWidgetRightClicked(DesktopSurfaceService.Surface surface, UIElement element)
    {
        if (!_byElement.TryGetValue(element, out var definition)) return;

        // On one of several chosen together, the menu is about them all, as the keys are — but the layer, which is
        // asked of one widget at a time.
        var several = _selection.Count > 1 && _selection.Contains(definition);
        IReadOnlyList<DesktopWidgetDefinition> moving = several ? [.. _selection] : [definition];

        var menu = new ContextMenu();

        var edit = new MenuItem { Header = "Edit widget…" };
        edit.Click += (_, _) => EditWidget(definition);
        menu.Items.Add(edit);

        var remove = new MenuItem { Header = several ? $"Remove {moving.Count} widgets" : "Remove widget" };
        remove.Click += (_, _) =>
        {
            if (several) RemoveSelected();
            else Remove(definition);
        };
        menu.Items.Add(remove);

        // The panel's two layer buttons, by the same rule, so a widget can be brought out from under another
        // without opening anything.
        if (!several)
        {
            var layer = LayerOf(definition);
            menu.Items.Add(new Separator());
            var forward = new MenuItem { Header = "Bring forward", IsEnabled = layer.Behind > 0 };
            forward.Click += (_, _) => ApplyLayer(definition, Restack(definition, forward: true));
            menu.Items.Add(forward);
            var backward = new MenuItem { Header = "Send backward", IsEnabled = layer.InFrontOf > 0 };
            backward.Click += (_, _) => ApplyLayer(definition, Restack(definition, forward: false));
            menu.Items.Add(backward);
        }

        // The other pages of its own screen; another screen's are under its "Send to".
        var mine = PagesOn(surface.Key).Where(p => p.File != definition.Page).ToList();
        if (mine.Count > 0)
        {
            menu.Items.Add(new Separator());
            var move = new MenuItem { Header = "Move to page" };
            foreach (var page in mine)
            {
                var choice = new MenuItem { Header = page.Name };
                choice.Click += (_, _) => MoveToPage(moving, page.File);
                move.Items.Add(choice);
            }
            menu.Items.Add(move);
        }

        var others = _surfaces.Surfaces.Where(s => s.Canvas != surface.Canvas).ToList();
        if (others.Count > 0)
        {
            menu.Items.Add(new Separator());
            foreach (var target in others)
            {
                var item = new MenuItem { Header = $"Send to {target.Label}" };
                // Hovering lights up the actual monitor — a screen's name alone doesn't tell the user
                // which piece of hardware it is.
                item.MouseEnter += (_, _) => _surfaces.ShowScreenIdentify(target);
                item.MouseLeave += (_, _) => _surfaces.HideScreenIdentify();

                // With one page or none there is nothing to choose: it joins what that screen shows — several as one
                // step, held there together. With more, the screen opens onto its pages, the one on show first named
                // as such.
                var pages = PagesOn(target.Key);
                if (pages.Count < 2)
                    item.Click += (_, _) =>
                    {
                        if (several) MoveToPage(moving, PageShownOn(target).File);
                        else _surfaces.SendWidgetToScreen(element, target);
                    };
                else
                {
                    var shown = ShownOn(target.Key);
                    foreach (var page in pages)
                    {
                        var choice = new MenuItem { Header = page.File == shown ? $"{page.Name} (on show)" : page.Name };
                        choice.Click += (_, _) => MoveToPage(moving, page.File);
                        item.Items.Add(choice);
                    }
                }
                menu.Items.Add(item);
            }
        }

        menu.Closed += (_, _) => _surfaces.HideScreenIdentify();
        menu.PlacementTarget = element;
        menu.IsOpen = true;
    }

    /// <summary>Selects a widget for editing — what the desktop context menu's "Edit" does. If edit mode isn't on
    /// there is no session, so this opens one.</summary>
    public void EditWidget(DesktopWidgetDefinition definition)
    {
        BeginEditSession();
        Select(definition);
    }

    /// <summary>One widget chosen on its own, or none.</summary>
    public void Select(DesktopWidgetDefinition? definition) => SetSelection(definition is null ? [] : [definition]);

    /// <summary>
    /// The widgets being edited: drawn as selected on the desktop, and shown in the panel, which exists on screen only
    /// while there are any — one in its three tabs, several in a view of what suits them all. Kept as definitions,
    /// never elements — a rebuild (a change of kind, a monitor plugged in) makes a new element for the same widget, and
    /// the selection has to survive it. Several are always on one screen's page on show: the callers see to it.
    /// </summary>
    private void SetSelection(IReadOnlyList<DesktopWidgetDefinition> widgets)
    {
        _selection.Clear();
        _selection.AddRange(widgets.Distinct());
        ShowSelection();

        // The bar's tabs follow the widgets: they are their screen's pages.
        if (_selection.Count > 0 && ScreenKeyOf(_selection[0]) is { } screen && screen != _editedScreen)
        {
            _editedScreen = screen;
            RefreshBarSoon();
        }

        if (_panel is null) return;

        // A preview stays as it was: it is the edit bar's, and paints the whole desktop, not the widget let go of.
        if (_selection.Count == 0)
        {
            // The keys go to the bar before the panel goes, or they go to no window of ours and Ctrl+Z after a Del
            // reaches whatever was behind.
            _bar?.Activate();
            _panel.Edit(null);
            _panel.Hide();
            _bar?.KeepClearOf(Rect.Empty);
            return;
        }

        if (Single is { } single) _panel.Edit(single);
        else _panel.EditMany(_selection);

        PlacePanel();
        if (!_panel.IsVisible) _panel.Show();
        _panel.TakeKeys();

        // The first tip says to click a widget; once one has been, it has nothing left to teach.
        _bar?.ViewModel.TipSeen();
    }

    /// <summary>The selection once widgets may have gone or left the desktop — deleted, undone, sent to a page not on
    /// show: what is still on show stays chosen. Shown again in the panel when asked, for widgets gone to another
    /// screen, whose name the panel says.</summary>
    private void KeepSelection(bool reload = false)
    {
        var kept = _selection.Where(w => _widgets?.Contains(w) == true && _shown.ContainsKey(w.Page)).ToList();
        if (reload || kept.Count != _selection.Count) SetSelection(kept);
    }

    /// <summary>Whether a widget can be chosen with those chosen already: on the same screen, which shows one page.
    /// </summary>
    private bool JoinsSelection(DesktopWidgetDefinition definition) =>
        _selection.Count == 0 || ScreenKeyOf(_selection[0]) == ScreenKeyOf(definition);

    /// <summary>Draws the selection around whatever elements the selected widgets are drawn by now. Asked again after
    /// every rebuild, since a rebuild makes a new element for the same definition.</summary>
    private void ShowSelection()
    {
        var (accent, onAccent) = AccentColours();
        var keepShape = _panel?.ViewModel.KeepsProportions == true;

        _surfaces.SetSelected([.. _selection.Select(ElementOf).OfType<UIElement>()], accent, onAccent, keepShape);
    }

    /// <summary>The accent the desktop's outlines are drawn in, and the text that reads on it — the theme's, read
    /// as they are drawn, since the theme may have changed since the last time.</summary>
    private static (Brush Accent, Brush OnAccent) AccentColours() =>
        (Application.Current.TryFindResource("Aquila.Chrome.Accent") as Brush ?? Brushes.DodgerBlue,
         Application.Current.TryFindResource("TextOnAccentFillColorPrimaryBrush") as Brush ?? Brushes.White);

    /// <summary>Draws widgets as pointed at from the edit bar's list — one, a folder's, or none — with a label saying
    /// what they are. A widget that draws nothing has nothing to point at; the list is where it is reached.</summary>
    public void Highlight(IReadOnlyList<DesktopWidgetDefinition> definitions, string label)
    {
        var (accent, onAccent) = AccentColours();
        _surfaces.SetHighlighted([.. definitions.Select(ElementOf).OfType<UIElement>()], accent, onAccent, label);
    }

    // --- Folders (docs/selecao-e-pastas, phase 2) ---

    /// <summary>Several widgets chosen together from the edit bar's list — a folder's, all of them.</summary>
    public void SelectTogether(IReadOnlyList<DesktopWidgetDefinition> widgets) => SetSelection(widgets);

    /// <summary>The folders of a widget's page, by name, for the panel's Group field.</summary>
    private IReadOnlyList<string> FoldersOf(DesktopWidgetDefinition definition) =>
        [.. (_widgets ?? []).Where(w => w.Page == definition.Page && w.Group.Length > 0).Select(w => w.Group).Distinct()
            .Order(StringComparer.CurrentCulture)];

    /// <summary>Every widget selected into the folder named — one the page has, or a new one — or into none, for an
    /// empty name. Typed in the panel's Group field, so a name typed is one step once it settles.</summary>
    private void PutInGroup(string name)
    {
        foreach (var definition in _selection) definition.Group = name;
        SaveUnlessEditing();
        RefreshBarSoon();
    }

    /// <summary>Ctrl+G: every widget selected into a new folder, the first free "Group N" of their page — shown in the
    /// panel's Group field at once, to be named there.</summary>
    private void GroupSelected()
    {
        if (_selection.Count == 0 || _widgets is null) return;

        var page = _selection[0].Page;
        PutInGroup(EditMode.Folders.NewName(_widgets.Where(w => w.Page == page).Select(w => w.Group)));
        Step();
        KeepSelection(reload: true);
    }

    /// <summary>Ctrl+Shift+G: every widget selected out of its folder; each stays where it is.</summary>
    private void UngroupSelected()
    {
        if (_selection.All(w => w.Group.Length == 0)) return;

        PutInGroup(string.Empty);
        Step();
        KeepSelection(reload: true);
    }

    /// <summary>
    /// Every widget, with the screen it is drawn on and its box there — what the edit bar lists, and how it works
    /// out which widgets cover which. Null for the screen of one that draws nothing: it has no box anywhere.
    /// </summary>
    public IReadOnlyList<EditMode.WidgetPlace> Places()
    {
        Loaded();
        var state = _aquila.State;
        var surfaces = _surfaces.Surfaces;

        // The pages on show: a widget on another page is not on the desktop to be found, moved or stepped round.
        return [.. _widgets.Where(w => _shown.ContainsKey(w.Page)).Select(definition =>
        {
            var element = ElementOf(definition);
            var surface = surfaces.FirstOrDefault(s => element is not null && s.Canvas.Children.Contains(element));
            return surface.Canvas is null
                ? new EditMode.WidgetPlace(Describe(definition, state), null, Rect.Empty)
                : new EditMode.WidgetPlace(Describe(definition, state), surface.Label,
                    new Rect(definition.X, definition.Y, definition.Width, definition.Height));
        })];
    }

    /// <summary>A widget among the others on its screen, in layout order — what the layer rule
    /// (<see cref="EditMode.Layers"/>) is asked about. Null for one drawn nowhere: it overlaps nothing.</summary>
    private (List<Rect> Boxes, List<int> Layers, int Index)? StackOf(DesktopWidgetDefinition definition)
    {
        var places = Places();
        var mine = places.FirstOrDefault(p => p.Summary.Definition == definition);
        if (mine?.Screen is null) return null;

        var screen = places.Where(p => p.Screen == mine.Screen).ToList();
        return ([.. screen.Select(p => p.Box)], [.. screen.Select(p => p.Summary.Definition.ZIndex)], screen.IndexOf(mine));
    }

    /// <summary>How many widgets this one covers, and how many cover it — the Customize tab's sentence about it.
    /// </summary>
    public (int InFrontOf, int Behind) LayerOf(DesktopWidgetDefinition definition) =>
        StackOf(definition) is var (boxes, layers, index)
            ? (EditMode.Layers.InFrontOf(boxes, layers, index), EditMode.Layers.Behind(boxes, layers, index))
            : (0, 0);

    /// <summary>The layer one step forward or back takes this widget to; its own when nothing is in the way.</summary>
    public int Restack(DesktopWidgetDefinition definition, bool forward) =>
        StackOf(definition) is var (boxes, layers, index)
            ? forward
                ? EditMode.Layers.BringForward(boxes, layers, index)
                : EditMode.Layers.SendBackward(boxes, layers, index)
            : definition.ZIndex;

    /// <summary>Puts a widget on a layer from the desktop's menu, as the panel's buttons do from the panel.</summary>
    private void ApplyLayer(DesktopWidgetDefinition definition, int layer)
    {
        definition.ZIndex = layer;
        RestyleWidget(definition);
        SaveUnlessEditing();
        Step();
        if (_panel?.Target == definition) _panel.ViewModel.SyncGeometry();
    }

    /// <summary>The screens a widget can be shown on, by key and name, for the Customize tab's picker.</summary>
    public IReadOnlyList<ViewModels.Windows.ScreenChoice> Screens() =>
        [.. _surfaces.Surfaces.Select(s => new ViewModels.Windows.ScreenChoice(s.Key, s.Label))];

    /// <summary>The key of the screen a widget is drawn on, or null for one drawn nowhere.</summary>
    private string? ScreenKeyOf(DesktopWidgetDefinition definition)
    {
        var element = ElementOf(definition);
        var surface = _surfaces.Surfaces.FirstOrDefault(s => element is not null && s.Canvas.Children.Contains(element));
        return surface.Canvas is null ? null : surface.Key;
    }

    /// <summary>Sends a widget to another screen from the Customize tab — the desktop menu's "Send to", reported back
    /// the same way (<see cref="OnWidgetScreenChanged"/>).</summary>
    private void MoveToScreen(DesktopWidgetDefinition definition, string key)
    {
        var target = _surfaces.Surfaces.FirstOrDefault(s => s.Key == key);
        if (ElementOf(definition) is { } element && target.Canvas is not null)
            _surfaces.SendWidgetToScreen(element, target);
    }

    /// <summary>Lights up a screen while its name is pointed at in the picker, or none.</summary>
    public void IdentifyScreen(string? key)
    {
        var surface = _surfaces.Surfaces.FirstOrDefault(s => s.Key == key);
        if (surface.Canvas is null) _surfaces.HideScreenIdentify();
        else _surfaces.ShowScreenIdentify(surface);
    }

    /// <summary>Raised by the edit bar's Save (true) or Discard (false). Ending the session can ask questions and
    /// puts the user's windows back, which is the Widgets page's to do; this only says which was pressed.</summary>
    public event Action<bool>? FinishRequested;

    public void Finish(bool save) => FinishRequested?.Invoke(save);

    /// <summary>The editor's lock holds the handles too, so the desktop hears when it is turned.</summary>
    private void OnPanelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewModels.Windows.WidgetEditorViewModel.KeepsProportions)) ShowSelection();
    }

    private UIElement? ElementOf(DesktopWidgetDefinition? definition) =>
        definition is null ? null : _byElement.FirstOrDefault(pair => pair.Value == definition).Key;

    private void NudgeSelected(double dx, double dy) =>
        _surfaces.Nudge([.. _selection.Select(ElementOf).OfType<UIElement>()], dx, dy);

    /// <summary>
    /// A copy of each selected widget, a little down and to the right, and the copies selected in their place. Each
    /// put right after its original in the list, so it draws over it, as a copy laid on top should; held on their
    /// screen as one, the way a nudge holds them, since sixteen DIPs can take a widget at the edge past it — and so the
    /// copies keep the distances the originals had. A folder copied whole makes a folder of its own, "CPU" giving
    /// "CPU 2"; a widget copied out of a folder stays in it.
    /// </summary>
    private void DuplicateSelected()
    {
        if (_selection.Count == 0 || _widgets is null) return;

        var page = _selection[0].Page;
        var taken = _widgets.Where(w => w.Page == page).Select(w => w.Group).ToList();
        var renamed = new Dictionary<string, string>();
        foreach (var name in _selection.Select(w => w.Group).Where(name => name.Length > 0).Distinct())
        {
            if (!_widgets.Where(w => w.Page == page && w.Group == name).All(_selection.Contains)) continue;
            renamed[name] = EditMode.Folders.CopyName(name, taken);
            taken.Add(renamed[name]);
        }

        var copies = new List<DesktopWidgetDefinition>();
        foreach (var original in _widgets.Where(_selection.Contains).ToList())
        {
            var copy = original.Clone();
            copy.X += 16;
            copy.Y += 16;
            copy.Group = renamed.GetValueOrDefault(original.Group, original.Group);
            _widgets.Insert(_widgets.IndexOf(original) + 1, copy);
            copies.Add(copy);
        }
        SaveUnlessEditing();

        foreach (var copy in copies) RefreshWidget(copy);
        _surfaces.Nudge([.. copies.Select(ElementOf).OfType<UIElement>()], 0, 0);
        Step();
        SetSelection(copies);
    }

    /// <summary>Del, or the panel's Remove: every widget selected, as one step. Discard and undo bring them back.
    /// </summary>
    private void RemoveSelected()
    {
        if (_selection.Count == 0 || _widgets is null) return;

        var gone = _selection.ToList();
        Select(null);
        _widgets.RemoveAll(gone.Contains);
        SaveUnlessEditing();
        Step();
        Repopulate();
    }

    /// <summary>One preset worn by every widget selected, from the panel's view of several — one step.</summary>
    private void WearBySelected(Preset preset)
    {
        foreach (var definition in _selection)
        {
            definition.Preset = preset.Id;
            RestyleWidget(definition);
        }
        SaveUnlessEditing();
        Step();
    }

    private void MoveSelectedToPage(string file) => MoveToPage(_selection.ToList(), file);

    /// <summary>
    /// Opens the properties panel for edit mode.
    ///
    /// It replaced a modal dialog, and the reason is the whole point of edit mode: widgets are edited on
    /// the real desktop, over the real wallpaper. A window that had to be dismissed before the widget under
    /// it could be seen turned "does this colour work here" into a guess, and moving to a second widget
    /// meant closing the editor for the first.
    ///
    /// It also drops accept/cancel. Dragging a widget already wrote to disk without asking anyone, so a
    /// colour change waiting for a confirmation would have been the odd one out.
    ///
    /// Private on purpose: a panel open outside a session could write straight to disk, and there
    /// would be nothing for Discard to go back to. <see cref="BeginEditSession"/> is the only way in.
    /// </summary>
    private void ShowEditorPanel()
    {
        // There has to be a surface to edit on. Opening the editor implies wanting to see the result.
        if (!_surfaces.IsShown)
        {
            _surfaces.Show();
            Populate();
        }

        if (_panel is not null)
        {
            if (_panel.IsVisible) _panel.Activate();
            return;
        }

        Loaded();

        _panel = new Views.Windows.WidgetEditorPanel(_aquila.State, _presets, _packs);
        _panel.ViewModel.Changed += OnPanelEdited;
        _panel.ViewModel.PresetRemoved += DropPreset;
        _panel.ViewModel.PropertyChanged += OnPanelPropertyChanged;

        // The panel cannot count them itself: the layout is the service's. Compared as RESOLVED presets,
        // the way RestyleWearing compares them, so a widget naming no preset — or one that has since gone —
        // counts towards the preset it is actually drawn in. Spelled out by hand, the rule missed the
        // second case and compared the default's id case-sensitively.
        _panel.ViewModel.CountWearers = id => _widgets?.Count(w =>
            ReferenceEquals(_presets.For(w.Preset), _presets.For(id))) ?? 0;
        _panel.ViewModel.PollInterval = () => _aquila.Interval;
        _panel.ViewModel.ScreenOf = definition =>
        {
            var element = ElementOf(definition);
            var surface = _surfaces.Surfaces.FirstOrDefault(s => element is not null && s.Canvas.Children.Contains(element));
            return surface.Canvas is null ? null : surface.Label;
        };
        _panel.ViewModel.ScreenKeyOf = ScreenKeyOf;
        _panel.ViewModel.ScreenList = Screens;
        _panel.ViewModel.MoveToScreen = MoveToScreen;
        _panel.ViewModel.IdentifyScreen = IdentifyScreen;
        _panel.ViewModel.PageList = PagesFor;
        _panel.ViewModel.MoveToPage = MoveToPage;
        _panel.ViewModel.LayerOf = LayerOf;
        _panel.ViewModel.Restack = Restack;
        _panel.ViewModel.WearByAll = WearBySelected;
        _panel.ViewModel.MoveAllToPage = MoveSelectedToPage;
        _panel.ViewModel.GroupList = FoldersOf;
        _panel.ViewModel.PutInGroup = PutInGroup;
        _panel.GroupRequested += GroupSelected;
        _panel.UngroupRequested += UngroupSelected;
        _panel.RemoveRequested += RemoveSelected;
        _panel.DuplicateRequested += DuplicateSelected;
        _panel.NudgeRequested += NudgeSelected;
        _panel.CloseRequested += Deselect;
        _panel.Moved += OnPanelMoved;
        _panel.DockRequested += OnPanelDockRequested;
        _panel.WidgetsRequested += OnWidgetsRequested;
        _panel.UndoRequested += Undo;
        _panel.RedoRequested += Redo;

        // Not shown: the panel appears with the first selection (Select), placed then. Its window is made now all
        // the same, so it has a presentation source to convert physical screen bounds with before it is on screen.
        new System.Windows.Interop.WindowInteropHelper(_panel).EnsureHandle();
    }

    private void Deselect() => Select(null);

    /// <summary>
    /// Stands the panel where <see cref="EditMode.PanelPlacement"/> says — where it was dragged to while that screen
    /// exists, otherwise docked on the primary screen, out of the selected widget's way — and tells the bar, so the
    /// two do not stand on each other on a narrow screen.
    ///
    /// Working areas rather than bounds: the panel is an ordinary window and belongs above the taskbar. The widget
    /// canvases use the full bounds because covering the whole screen is the point of them.
    /// </summary>
    private void PlacePanel()
    {
        if (_panel is null || System.Windows.Forms.Screen.PrimaryScreen is not { } primary) return;

        var settings = _settings.Current;
        (Point, Rect)? saved = null;
        if (!double.IsNaN(settings.EditorPanelLeft) && !double.IsNaN(settings.EditorPanelTop)
            && System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s => ScreenIdentity.KeyFor(s) == settings.EditorPanelScreen)
                is { } screen)
            saved = (new Point(settings.EditorPanelLeft, settings.EditorPanelTop), _panel.ToDips(screen.WorkingArea));

        // The widgets' box counts only where a docked panel stands, the primary screen. A screen's canvas is DIPs from
        // its top-left, and the primary screen's top-left is the desktop's origin; a window's canvas is mapped onto the
        // desktop, since a window can stand anywhere on it.
        Rect? widget = null;
        var key = _selection.Count > 0 ? ScreenKeyOf(_selection[0]) : null;
        if (_surfaces.Surfaces.FirstOrDefault(s => s.Key == key) is { Canvas: { } canvas } surface)
        {
            var box = _selection.Select(w => new Rect(w.X, w.Y, w.Width, w.Height)).Aggregate(Rect.Union);
            if (WidgetSurface.IsWindow(surface.Key))
            {
                var (from, till) = (canvas.PointToScreen(box.TopLeft), canvas.PointToScreen(box.BottomRight));
                widget = _panel.ToDips(
                    System.Drawing.Rectangle.FromLTRB((int)from.X, (int)from.Y, (int)till.X, (int)till.Y));
            }
            else if (surface.Key == ScreenIdentity.KeyFor(primary)) widget = box;
        }

        var place = EditMode.PanelPlacement.Choose(_panel.ToDips(primary.WorkingArea), widget, saved, _panel.Width);
        _panel.Place(place);
        _bar?.KeepClearOf(place);
    }

    /// <summary>Dragged by hand: kept there, this session and the next, on whichever screen it was left.</summary>
    private void OnPanelMoved(Point at)
    {
        if (_panel is null) return;

        var centre = _panel.PointToScreen(new Point(_panel.ActualWidth / 2, _panel.ActualHeight / 2));
        var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)centre.X, (int)centre.Y));

        _settings.Current.EditorPanelScreen = ScreenIdentity.KeyFor(screen);
        _settings.Current.EditorPanelLeft = at.X;
        _settings.Current.EditorPanelTop = at.Y;
        _settings.Save();
        _bar?.KeepClearOf(new Rect(at, new Size(_panel.ActualWidth, _panel.ActualHeight)));
    }

    /// <summary>"Widgets" in the panel's path: up a level, to the list of every widget, which the bar holds.</summary>
    private void OnWidgetsRequested()
    {
        Select(null);
        _bar?.OpenWidgetsMenu();
    }

    private void OnPanelDockRequested()
    {
        _settings.Current.EditorPanelScreen = null;
        _settings.Current.EditorPanelLeft = double.NaN;
        _settings.Current.EditorPanelTop = double.NaN;
        _settings.Save();
        PlacePanel();
    }

    /// <summary>
    /// Opens an edit session: the bar appears, and from here until Save or Discard nothing is written to disk.
    /// The snapshot is taken once — re-entering (adding a widget, or the context menu's Edit) must not move the
    /// point Discard returns to.
    /// </summary>
    public void BeginEditSession()
    {
        Loaded();
        if (_snapshot is null)
        {
            _snapshot = [.. _widgets.Select(d => d.Clone())];
            _pagesAtStart = [.. _pages.Select(p => p.Copy())];
            _editedScreen = null;
            _history.Clear();
            _committed = Capture();
            ScheduleRotation();   // pages hold still while they are edited
        }

        ShowEditorPanel();
        ShowBar();
    }

    // --- Undo and redo (the session's steps) ---

    private EditState Capture()
    {
        var widgets = (_widgets ?? []).Select(w => (w, w.Clone())).ToList();
        var pages = _pages.Select(p => p.Copy()).ToList();
        var pagesPrint = DesktopLayoutService.Fingerprint(pages, widgets.Select(pair => pair.Item2));
        var presets = _presets.CaptureSession();
        return new EditState(widgets, pages, pagesPrint, presets,
            DesktopLayoutService.Serialize(widgets.Select(pair => pair.Item2)) + "\n" + pagesPrint + "\n" + presets.Fingerprint);
    }

    /// <summary>A change that goes on — a drag, the wheel, a slider, a field being typed in — is one step once it has
    /// been still for a moment; asked by <see cref="SaveUnlessEditing"/>, which every session edit passes through.</summary>
    private void Settling()
    {
        if (_committed is null) return;

        _settle ??= new System.Windows.Threading.DispatcherTimer { Interval = SettleTime };
        _settle.Tick -= OnSettled;
        _settle.Tick += OnSettled;
        _settle.Stop();
        _settle.Start();
    }

    private void OnSettled(object? sender, EventArgs e) => Step();

    /// <summary>
    /// Takes a step now: the session as it was after the last one goes onto the history, and the state now becomes
    /// the last. A discrete action — add, remove, duplicate, a kind, a reading, a screen, a layer — calls this at
    /// once; a gesture still settling is ended here too, so it is a step of its own. Nothing is pushed when nothing
    /// differs, so a click that changed nothing costs no step.
    /// </summary>
    private void Step()
    {
        _settle?.Stop();
        if (_committed is null) return;

        var now = Capture();
        if (now.Fingerprint == _committed.Fingerprint) return;

        _history.Push(_committed);
        _committed = now;
        RefreshBarSoon();
    }

    public int UndoSteps => _history.Steps;
    public bool CanUndo => _history.CanUndo || _settle?.IsEnabled == true;
    public bool CanRedo => _history.CanRedo;

    public void Undo()
    {
        if (_committed is null) return;

        Step();
        if (!_history.TryUndo(_committed, out var previous)) return;
        Restore(previous, _committed);
        _committed = previous;
        RefreshBarSoon();
    }

    public void Redo()
    {
        if (_committed is null) return;

        Step();
        if (!_history.TryRedo(_committed, out var next)) return;
        Restore(next, _committed);
        _committed = next;
        RefreshBarSoon();
    }

    /// <summary>
    /// Puts the session back as <paramref name="state"/> holds it, without building every widget again. Each widget
    /// takes its values back INTO the same object — the elements, the panel and the selection hold those objects —
    /// and is then rebuilt only if what it draws changed (its kind, its readings, its screen) and otherwise re-dressed
    /// where it stands: a rebuilt chart starts its line from empty, and an undone colour must not cost that.
    /// </summary>
    private void Restore(EditState state, EditState current)
    {
        if (_widgets is null) return;

        var before = _widgets.ToDictionary(w => w, w => w.Clone());

        // The presets first: the widgets re-dressed below ask for theirs again.
        _presets.RestoreSession(state.Presets);
        var presetsChanged = state.Presets.Fingerprint != current.Presets.Fingerprint;

        _widgets.Clear();
        foreach (var (widget, copy) in state.Widgets)
        {
            widget.CopyFrom(copy);
            _widgets.Add(widget);
        }

        // Copied again, so a step taken after this one cannot change the history's own copy.
        _pages = [.. state.Pages.Select(p => p.Copy())];

        // A page made, deleted, renamed or reordered changes which widgets are on show: drawn again, all of them —
        // these are single clicks, and rare.
        if (state.PagesPrint != current.PagesPrint) Populate();
        else
        {
            foreach (var gone in before.Keys.Where(w => !_widgets.Contains(w))) RemoveElementFor(gone);
            foreach (var widget in _widgets)
            {
                if (!before.TryGetValue(widget, out var was)) RefreshWidget(widget);
                else if (was.Kind != widget.Kind || was.Surface != widget.Surface || SeriesDiffer(was, widget))
                    RefreshWidget(widget);
                else if (presetsChanged || DesktopLayoutService.Serialize([was]) != DesktopLayoutService.Serialize([widget]))
                    RestyleWidget(widget);
            }
        }

        // The panel reads the widgets again — their presets are new objects now — and stays in the view it was in.
        var inPreset = _panel?.ViewModel.EditingPreset == true;
        SetSelection([.. _selection.Where(w => _widgets.Contains(w) && _shown.ContainsKey(w.Page))]);
        if (inPreset && Single is not null) _panel?.ViewModel.EditPresetCommand.Execute(null);
    }

    private static bool SeriesDiffer(DesktopWidgetDefinition a, DesktopWidgetDefinition b) =>
        a.Series.Count != b.Series.Count
        || a.Series.Zip(b.Series).Any(pair => pair.First.SensorIdentifier != pair.Second.SensorIdentifier
                                              || pair.First.Ramp != pair.Second.Ramp
                                              || pair.First.Metric != pair.Second.Metric);

    private void ShowBar()
    {
        if (_bar is not null) return;

        _bar = new Views.Windows.EditBar(new ViewModels.Windows.EditBarViewModel(this, _settings));
        _bar.ViewModel.Refresh();
        _bar.Show();
    }

    /// <summary>Closed with the session. Whatever it was previewing stops: a widget left frozen in Critical after
    /// the editor closed would be a monitor that lies.</summary>
    private void CloseBar()
    {
        PreviewRole(null);
        Highlight([], string.Empty);
        _bar?.Close();
        _bar = null;
    }

    /// <summary>The bar says whether anything would be lost, so it hears of every change — after the change has
    /// finished, once however many arrive together: a drag reports at every step, and each answer compares the
    /// whole layout.</summary>
    private void RefreshBarSoon()
    {
        if (_bar is null || _barRefreshPending) return;

        _barRefreshPending = true;
        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            _barRefreshPending = false;
            _bar?.ViewModel.Refresh();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// Closes the session, keeping the changes or throwing them away.
    ///
    /// Discard needs no per-widget merge: Populate already clears every element it placed and re-places the
    /// whole list, so putting the snapshot back and calling it is the entire rollback.
    /// </summary>
    public void EndEditSession(bool save)
    {
        _settle?.Stop();
        _history.Clear();
        _committed = null;

        CloseBar();
        HideEditorPanel();

        var restore = _snapshot;
        if (restore is null)
        {
            // No widget session, so any drafted preset is an orphan of one that ended without either
            // outcome running. Left alone it would be committed by the NEXT save, which is how a preset
            // edited on Monday could fork itself again on Tuesday.
            _presets.Revert();
            _dressed.Clear();
            return;
        }

        // The layout alone, not the wider question: a preset edit is undone by re-dressing, which keeps the
        // charts running, where a full rebuild would restart every line from an empty history.
        var changed = LayoutChanged;       // read while the snapshot is still there
        _snapshot = null;                  // cleared first, so the writes below are no longer gated

        if (save)
        {
            DropEmptyWidgets();

            // A locked preset whose changes the user chose not to keep is put back as it was, leaving the
            // widgets wearing it showing a look that no longer exists. Re-dressed rather than rebuilt:
            // they have the wrong colours, not the wrong thing, and a rebuild restarts every chart empty.
            if (_presets.Commit()) RestyleAll();

            SaveUnlessEditing();
            _dressed.Clear();
        }
        else
        {
            // Read before Revert clears it. A preset-only edit leaves the layout byte-for-byte identical, so
            // the widget comparison on its own would conclude nothing had happened and leave the drafted
            // look sitting on the desktop after the user asked for it to be thrown away.
            var dressed = _presets.Drafts.Count > 0;
            _presets.Revert();
            _dressed.Clear();

            // Always, even with the widgets as they were: a widget sent to a screen and back leaves that screen a page
            // it did not have.
            _pages = _pagesAtStart;

            // A window made during the session has no page now — none was named after it at the start — and would
            // stand empty: the Home's Customize pressed mid-session, a New window given a page.
            foreach (var key in _windowsMadeInSession) ForgetWindow(key);

            // Only when something actually differs. Rebuilding every widget to restore a layout identical
            // to the one on screen is work the user would see as a flicker and nothing else.
            if (changed)
            {
                _widgets = restore;
                Populate();
            }
            else if (dressed) RestyleAll();
        }

        _windowsMadeInSession.Clear();
        ScheduleRotation();   // the pages turn again, each count from the start
    }

    /// <summary>
    /// Puts every widget in one preset — including the ones somebody chose individually.
    ///
    /// Destructive by design and only ever reached from a question that says so. The gentle answer to the
    /// same question is to change the DEFAULT preset, which the widgets naming none already follow; this
    /// is for when someone wants the whole desktop to match and does not mind losing the exceptions.
    ///
    /// The layout is loaded if it has not been: the request was about every widget, and widgets that exist
    /// only in a file are still widgets.
    /// </summary>
    public void WearEverywhere(string presetId)
    {
        Loaded();

        foreach (var widget in _widgets) widget.Preset = presetId;

        RestyleAll();
        SaveUnlessEditing();
    }

    /// <summary>
    /// Removes a preset and puts everything wearing it back on the default.
    ///
    /// Named rather than left dangling. For() already answers a missing id with the base, so the widgets
    /// would draw either way — but a layout naming a preset that does not exist is a file that lies, and
    /// the next person to read it cannot tell a deletion from a typo. Cleared to empty rather than to the
    /// base's id, because "whatever the default is" is exactly what these widgets are now wearing.
    /// </summary>
    public void DropPreset(Preset preset)
    {
        _presets.Delete(preset);

        if (_widgets is not null)
            foreach (var widget in _widgets)
                if (string.Equals(widget.Preset, preset.Id, StringComparison.OrdinalIgnoreCase))
                    widget.Preset = string.Empty;

        RestyleAll();
        SaveUnlessEditing();
        Step();
    }

    /// <summary>The locked presets edited in this session — what the user has to be asked about before
    /// the session closes, because those changes have nowhere of their own to go.</summary>
    public IReadOnlyList<Preset> LockedEdits => _presets.LockedDrafts;

    /// <summary>
    /// Answers "keep my changes to a locked preset" by giving them a preset of their own.
    ///
    /// The widgets that move are the ones the edit was made THROUGH, not everything wearing the original.
    /// A locked preset is shared by definition — it is the one every widget starts on — so moving all of
    /// them is never what someone keeping one widget's changes meant.
    ///
    /// A widget naming no preset is wearing the base, so it moves too when the base is what was edited,
    /// and gains an explicit name doing it: it is no longer wearing whatever the default happens to be.
    /// </summary>
    public void KeepAsNew(Preset locked)
    {
        var variant = _presets.Duplicate(locked);

        foreach (var widget in _dressed)
            if (ReferenceEquals(_presets.For(widget.Preset), locked))
                widget.Preset = variant.Id;
    }

    /// <summary>Whether the layout itself would be written differently. Compared as the serialized layout,
    /// using the same serializer that defines what Save writes — anything it ignores is, by definition, not
    /// a change.</summary>
    private bool LayoutChanged =>
        _snapshot is not null && _widgets is not null &&
        (DesktopLayoutService.Serialize(_widgets) != DesktopLayoutService.Serialize(_snapshot)
         || DesktopLayoutService.Fingerprint(_pages, _widgets) != DesktopLayoutService.Fingerprint(_pagesAtStart, _snapshot));

    /// <summary>
    /// Whether anything at all would be lost by discarding.
    ///
    /// Wider than the layout on purpose: an edit to a preset changes how every widget looks and leaves the
    /// layout byte-for-byte identical, so asking the layout alone would let a whole afternoon of colour work
    /// be thrown away without the confirmation ever appearing. Kept apart from
    /// <see cref="LayoutChanged"/> because they answer different questions — this one decides whether to
    /// ask, that one decides whether a rebuild is needed.
    /// </summary>
    public bool HasUnsavedChanges => LayoutChanged || _presets.Drafts.Count > 0;

    private void HideEditorPanel()
    {
        if (_panel is null) return;

        _panel.ViewModel.Changed -= OnPanelEdited;
        _panel.ViewModel.PresetRemoved -= DropPreset;
        _panel.ViewModel.PropertyChanged -= OnPanelPropertyChanged;
        _panel.GroupRequested -= GroupSelected;
        _panel.UngroupRequested -= UngroupSelected;
        _panel.RemoveRequested -= RemoveSelected;
        _panel.DuplicateRequested -= DuplicateSelected;
        _panel.NudgeRequested -= NudgeSelected;
        _panel.CloseRequested -= Deselect;
        _panel.Moved -= OnPanelMoved;
        _panel.DockRequested -= OnPanelDockRequested;
        _panel.WidgetsRequested -= OnWidgetsRequested;
        _panel.UndoRequested -= Undo;
        _panel.RedoRequested -= Redo;

        // The next session starts with nothing selected; the outline goes with edit mode itself.
        _selection.Clear();

        // Cleared before closing: the panel is closed, not hidden, and a view model still pointing at a
        // definition would keep it alive along with every sensor subscription behind it.
        _panel.ViewModel.Clear();
        _panel.Close();
        _panel = null;
    }

    /// <summary>
    /// Moves every reference when a ramp is renamed.
    ///
    /// A rename that touched only the preset would leave each series naming something that is no longer
    /// there — and RampFor answers PRIMARY for a name a preset does not have, so two lines would quietly
    /// become one colour without anything reporting a problem. Deleting a ramp relies on exactly that
    /// fallback and is right to; renaming must not, because nothing was removed.
    ///
    /// Matched on the RESOLVED preset, not on the stored string: a widget that names none wears the
    /// default, and renaming a ramp in the default would otherwise skip every one of them.
    ///
    /// Done on the spot rather than held until Save, which is safe because the two sessions end together —
    /// Discard restores the widget snapshot and calls PresetService.Revert in the same breath, so a rename
    /// and the references that followed it are undone as one.
    /// </summary>
    private void OnRampRenamed(string presetId, string from, string to)
    {
        if (_widgets is null) return;

        foreach (var widget in _widgets)
        {
            if (!string.Equals(_presets.For(widget.Preset).Id, presetId, StringComparison.OrdinalIgnoreCase))
                continue;

            foreach (var series in widget.Series)
                if (string.Equals(series.Ramp, from, StringComparison.OrdinalIgnoreCase))
                    series.Ramp = to;
        }

        SaveUnlessEditing();
    }

    /// <summary>
    /// Forgets widgets left without a reading. A widget is made with its reading now (Add widget starts from
    /// one), but taking the last one out leaves a widget that draws nothing, and it would otherwise sit in
    /// its page for good — invisible, since a widget with nothing to draw draws nothing.
    ///
    /// Swept when the session is SAVED rather than refused when the reading goes, because "no reading yet" is a
    /// normal state to be in for a few seconds, between taking one out and choosing another; it is only when the
    /// layout is written that it stops being temporary. Discard puts the reading back with the snapshot.
    ///
    /// Only kinds that NEED a reading. A backdrop has none by design, and sweeping by series count alone
    /// would have deleted every one of them the first time a session was saved.
    /// </summary>
    private void DropEmptyWidgets() =>
        _widgets?.RemoveAll(w => w.Series.Count == 0 && WidgetCatalog.For(w.Kind).NeedsReading);

    /// <summary>
    /// Writes the layout, unless an edit session is open. During one, nothing reaches the file until Save —
    /// which is the whole reason Discard has something to go back to.
    ///
    /// Every caller that persists an edit goes through here. The one write that does not is the first-run
    /// seed, which is not an edit: it is the file coming into existence. So during a session this is where the
    /// edit bar hears that something changed.
    /// </summary>
    private void SaveUnlessEditing()
    {
        if (_widgets is null) return;

        if (_snapshot is null) SaveLayout();
        else
        {
            RefreshBarSoon();
            Settling();
        }
    }

    /// <summary>Every edit in the panel lands here — rendered and saved on the spot, doing only as much as
    /// the edit actually disturbed.</summary>
    private void OnPanelEdited(ViewModels.Windows.WidgetChange change)
    {
        if (_panel?.Target is not { } target) return;

        if (change == ViewModels.Windows.WidgetChange.Structure) RefreshWidget(target);
        else if (change == ViewModels.Windows.WidgetChange.Dress)
        {
            // Recorded here rather than when the panel opens: looking at a widget is not editing through it.
            _dressed.Add(target);
            RestyleWearing(target);
        }
        else RestyleWidget(target);

        SaveUnlessEditing();

        // A kind or a reading is one click, a step at once; the rest settles — a slider dragged end to end, a title
        // typed, a colour picked through the wheel, is each one step.
        if (change == ViewModels.Windows.WidgetChange.Structure) Step();
    }

    /// <summary>
    /// Re-dresses the widget already on the canvas instead of building a new one: background, border,
    /// corners, size, layer and title. Nothing here changes WHAT is drawn, so the piece inside is left
    /// running.
    ///
    /// This is the difference between a slider being smooth and a chart being blank. Rebuilding threw away
    /// the LiveCharts series and its Skia paints and started the line from an empty history — on every
    /// notch of every slider, for a change as small as a corner radius.
    /// </summary>
    private void RestyleWidget(DesktopWidgetDefinition definition)
    {
        var element = _byElement.FirstOrDefault(pair => pair.Value == definition).Key;

        // No element yet — a widget that has just been given its first reading has nothing to re-dress.
        if (element is not WidgetPanel border)
        {
            RefreshWidget(definition);
            return;
        }

        var preset = _presets.For(definition.Preset);

        // Asked again on every re-dress, because a resize arrives here as one: the size is the widget's, and the
        // scale follows from it.
        var scale = WidgetScale.Of(definition);

        Frame(border, definition, preset, scale);
        Canvas.SetLeft(border, definition.X);
        Canvas.SetTop(border, definition.Y);
        Panel.SetZIndex(border, definition.ZIndex);

        // The frame and the piece's measurements come from Dress; the colours a reading is drawn in do
        // not, because they are decided per tick from the value. This is what carries a preset change
        // through to them without rebuilding the piece and losing its history.
        if (border.GetValue(RepaintsProperty) is List<Action<Preset>> repaints)
            foreach (var repaint in repaints) repaint(preset);

        if (TileOf(border) is { } tile)
        {
            Dress(tile.Tile, preset, scale);
            Content(tile.Tile, definition, Readings(definition, _aquila.State.Hardware));
            KeepEnoughHistory(definition, ResolveSensors(definition));
        }

        // The adorners are drawn around the widget's bounds, so a resize moves them.
        _surfaces.RefreshEditModeAdorners();
    }

    /// <summary>
    /// Re-dresses every widget wearing the same preset as the one being edited.
    ///
    /// Compared by reference on the RESOLVED preset rather than by id, so a widget that names it and a
    /// widget that names nothing at all count as the same when the base is what changed — the two spellings
    /// of "ember" would otherwise drift apart on screen.
    /// </summary>
    private void RestyleWearing(DesktopWidgetDefinition edited)
    {
        var preset = _presets.For(edited.Preset);

        // Copied, because re-dressing a widget with no element yet falls through to a rebuild, and that
        // writes to the dictionary being walked.
        foreach (var definition in _byElement.Values.ToList())
            if (ReferenceEquals(_presets.For(definition.Preset), preset)) RestyleWidget(definition);
    }

    private void RestyleAll()
    {
        foreach (var definition in _byElement.Values.ToList()) RestyleWidget(definition);
    }

    /// <summary>
    /// Reaching for a widget on the desktop selects what it reaches (<see cref="Reach"/>) — unless it is chosen
    /// already, so that a press on one of several drags them all. With Ctrl that joins those chosen, or the widget
    /// leaves them; one on another screen starts again, since a selection lives on one screen. An element with no
    /// definition behind it is one a rebuild has already replaced, and is ignored: the selection stays on what is
    /// really there.
    /// </summary>
    private void OnWidgetPressed(UIElement element, bool toggle)
    {
        if (_panel is null || !_byElement.TryGetValue(element, out var definition)) return;

        _pressedWasChosen = _selection.Contains(definition);
        if (!toggle)
        {
            if (!_pressedWasChosen) SetSelection(Reach(definition));
        }
        else if (_pressedWasChosen) SetSelection([.. _selection.Where(w => w != definition)]);
        else SetSelection(JoinsSelection(definition) ? [.. _selection, .. Reach(definition)] : Reach(definition));

        // A press on a widget already chosen changes nothing, and still gives the panel the keys back — Ctrl+Z after
        // a drag must not reach whatever window was used last.
        if (_selection.Count > 0) _panel.TakeKeys();
    }

    /// <summary>Whether the widget last pressed was chosen before the press. A click narrows to it only then: the press
    /// that has just chosen a whole folder must not be undone by its own release.</summary>
    private bool _pressedWasChosen;

    /// <summary>
    /// What a press reaches: a widget in a folder brings its whole folder, as Photoshop's auto-select group does (João,
    /// 2026-11-30) — unless one of that folder is chosen already, which means the folder is open, and then
    /// the widget alone. A second click on a chosen widget opens the folder the same way (<see cref="OnWidgetClicked"/>),
    /// and the bar's list still reaches any widget on its own.
    /// </summary>
    private IReadOnlyList<DesktopWidgetDefinition> Reach(DesktopWidgetDefinition definition)
    {
        if (definition.Group.Length == 0 || _widgets is null) return [definition];

        var folder = _widgets.Where(w => w.Page == definition.Page && w.Group == definition.Group).ToList();
        return folder.Any(_selection.Contains) ? [definition] : folder;
    }

    /// <summary>One of several chosen, clicked and let go without moving: it alone, as a file explorer does.</summary>
    private void OnWidgetClicked(UIElement element)
    {
        if (_pressedWasChosen && _selection.Count > 1
            && _byElement.TryGetValue(element, out var definition) && _selection.Contains(definition))
            Select(definition);
    }

    /// <summary>A rectangle drawn on one screen chooses what it touched, or adds it with Ctrl to those chosen there. A
    /// click on an empty spot is a rectangle that touched nothing, and lets go of them all, as in a file explorer
    /// (João, 2026-11-25 — it changed nothing until then); with Ctrl it keeps them.</summary>
    private void OnWidgetsBanded(IReadOnlyList<UIElement> elements, bool add)
    {
        if (_panel is null) return;

        var caught = elements.Select(e => _byElement.GetValueOrDefault(e)).OfType<DesktopWidgetDefinition>().ToList();
        if (caught.Count == 0)
        {
            if (!add) Select(null);
            return;
        }

        SetSelection(add && JoinsSelection(caught[0]) ? [.. _selection, .. caught] : caught);
    }

    /// <summary>
    /// Makes a widget from what is to be seen — a sensor, a list, or nothing for a kind that reads nothing — and
    /// selects it, its panel on Content. It starts from the reading rather than from an empty widget of some kind:
    /// the kind is the thing least often changed, and a widget made empty drew nothing until a reading was found
    /// for it. Placed where it covers nothing, the panel and the bar included.
    /// </summary>
    public void AddWidget(WidgetKindInfo kind, ViewModels.Windows.SensorOption? reading, string title)
    {
        BeginEditSession();

        // BeginEditSession loads the list; the check is for the compiler, which cannot see that it did.
        if (_widgets is null) return;

        var definition = Made(kind, reading?.Identifier, reading?.Metric, title);
        _widgets.Add(definition);
        SaveUnlessEditing();
        RefreshWidget(definition);
        Step();

        // A widget just made is asked first what it reads, whatever tab the last one was left on.
        if (_panel is not null) _panel.ViewModel.SelectedTab = ViewModels.Windows.PanelTab.Content;
        Select(definition);
    }

    /// <summary>What the Add menu offers: every sensor this machine reports with its sets, then the lists.</summary>
    public IReadOnlyList<ViewModels.Windows.SensorOption> AddableReadings() =>
    [
        .. ViewModels.Windows.SensorOption.SensorsAndSetsOf(_aquila.State.Hardware),
        .. ViewModels.Windows.SensorOption.ListsOf(_aquila.State),
    ];

    /// <summary>A number typed in the panel and not yet entered, handed on before the session ends — see
    /// <see cref="Views.Windows.WidgetEditorPanel.TakeTyped"/>.</summary>
    public void TakeTyped() => _panel?.TakeTyped();

    /// <summary>Opens the edit bar's Add widget menu — from the Widgets page's button, which used to make an empty
    /// widget and leave the user to find out what it should read.</summary>
    public void OpenAddMenu()
    {
        BeginEditSession();
        _bar?.OpenAddMenu();
    }

    /// <summary>
    /// Every widget that exists, and whether it can draw.
    ///
    /// The drawability rules live here rather than in the page, because they are the same rules
    /// <see cref="Build"/> follows — a list that worked them out separately would eventually disagree with
    /// what is actually on screen, which is the one thing it exists to report.
    /// </summary>
    public IReadOnlyList<WidgetSummary> Describe()
    {
        Loaded();

        var state = _aquila.State;
        return [.. _widgets.Select(w => Describe(w, state))];
    }

    private static WidgetSummary Describe(DesktopWidgetDefinition definition, AquilaState state)
    {
        var kind = WidgetCatalog.For(definition.Kind);
        var title = string.IsNullOrWhiteSpace(definition.Title) ? kind.Name : definition.Title;

        // A kind that does not need a reading is never broken for want of one.
        if (!kind.NeedsReading && definition.Series.Count == 0)
            return new WidgetSummary(definition, kind.Name, title, null, null);

        if (definition.Series.Count == 0)
            return new WidgetSummary(definition, kind.Name, title, null,
                "No reading chosen — nothing to draw.");

        // A list is looked for among the lists, never among the sensors — and it is there on every machine, so
        // the one thing that can be wrong with it is a name this build does not know.
        if (kind.HasList)
        {
            var named = definition.Series[0].SensorIdentifier;

            return state.Processes.Find(named) is { } list
                ? new WidgetSummary(definition, kind.Name, title,
                    $"{state.Processes.Name} by {list.Name}", null)
                : new WidgetSummary(definition, kind.Name, title, null, $"There is no list called {named}.");
        }

        // A set by its name, and missing only when this machine has none of it.
        var sets = ReadingSets.All(state.Hardware);
        var labels = definition.Series
            .Select(x => ReadingSets.IsSet(x.SensorIdentifier)
                ? sets.FirstOrDefault(set => set.Identifier == x.SensorIdentifier)?.Name
                : SensorCatalog.FindEntry(state.Hardware, x.SensorIdentifier)?.Label)
            .ToList();
        var found = labels.OfType<string>().ToList();

        if (found.Count == 0)
            return new WidgetSummary(definition, kind.Name, title, null,
                $"This machine is not reporting {string.Join(", ", definition.Series.Select(x => x.SensorIdentifier))}.");

        var reads = string.Join(", ", found);
        var missing = labels.Count - found.Count;

        return new WidgetSummary(definition, kind.Name, title, reads,
            missing > 0 ? $"{missing} of its readings are not being reported." : null);
    }

    /// <summary>
    /// Puts a sensor on the desktop straight away — no editor, no edit mode.
    ///
    /// Pinning is "put this where I can see it", not "let me rearrange my desktop". Sweeping every window
    /// aside and opening a properties panel because someone clicked a pin would be startling, and it is the
    /// wrong trade for a one-click action: the widget lands with sensible defaults, and edit mode is one
    /// click away on the Widgets page for anyone who wants to move or dress it.
    ///
    /// Returns the widget's title so the caller can say what happened, or null if the sensor is unknown.
    /// </summary>
    public string? PinWidget(string sensorIdentifier)
    {
        if (string.IsNullOrEmpty(sensorIdentifier)) return null;

        var hardware = _aquila.State.Hardware;
        var sensor = SensorCatalog.FindByIdentifier(hardware, sensorIdentifier);
        if (sensor is null) return null;

        // It has to land somewhere visible, and the surface is where widgets live.
        if (!_surfaces.IsShown)
        {
            _surfaces.Show();
            Populate();
        }

        Loaded();

        // The kind by the same rule Add widget uses; the metric by the catalogue's own key for the sensor, which is
        // what judges it against the limits.
        var metric = SensorCatalog.FindEntry(hardware, sensorIdentifier)?.Key.ToString();
        var definition = Made(WidgetCatalog.SuggestFor(sensor), sensorIdentifier, metric, sensor.Name ?? string.Empty);

        _widgets.Add(definition);
        SaveUnlessEditing();
        RefreshWidget(definition);

        return definition.Title;
    }

    /// <summary>
    /// A widget as a kind starts: its size from the catalogue (nothing goes through the editor's kind picker here, and
    /// a widget left at 0×0 draws nothing), what the kind starts with (<see cref="WidgetKindInfo.MadeNow"/>), behind
    /// the others if it is a plate, its one reading on the ramp a first reading takes — on the page in view, in the
    /// first place where it covers nothing.
    /// </summary>
    private DesktopWidgetDefinition Made(WidgetKindInfo kind, string? sensorIdentifier, string? metric, string title)
    {
        var definition = new DesktopWidgetDefinition
        {
            Kind = kind.Kind,
            Title = title,
            Width = kind.DefaultWidth,
            Height = kind.DefaultHeight,
            ZIndex = kind.SitsBehind ? -1 : 0,
        };

        // On the page in view: in an edit session the screen whose tabs the bar shows, otherwise the primary. With the
        // desktop off there is no screen yet: it is given one, and a page, when the desktop is next drawn.
        var surface = _snapshot is not null ? EditedSurface()
            : _surfaces.Surfaces.Count > 0 ? PrimarySurface(_surfaces.Surfaces) : default;
        if (surface.Canvas is not null) Arrive(definition, surface);
        if (!string.IsNullOrEmpty(sensorIdentifier))
            definition.Series =
            [
                new WidgetSeries
                {
                    SensorIdentifier = sensorIdentifier,
                    Ramp = _presets.For(definition.Preset).RampNameFor(null, 0) ?? Ramp.Primary,
                    Metric = metric ?? string.Empty,
                },
            ];
        kind.MadeNow?.Invoke(definition);

        // Bars of a set take a shape for its size before a spot is found for them.
        if (kind.HasDirection && sensorIdentifier is not null && ReadingSets.IsSet(sensorIdentifier))
            WidgetCatalog.ShapeForSet(definition, ReadingSets.Members(_aquila.State.Hardware, sensorIdentifier).Count);

        (definition.X, definition.Y) = FreeSpotFor(new Size(definition.Width, definition.Height), surface);
        return definition;
    }

    /// <summary>
    /// The first place on a screen where a widget of this size covers nothing: no widget there and, on the primary
    /// screen, not the edit bar, nor the editor panel where it will stand once the new widget is selected — docked on
    /// the left unless dragged elsewhere. A canvas's origin is its screen's top-left, so the working area is taken
    /// from there; the primary's top-left is the desktop's origin, so the bar's and the panel's rectangles need no
    /// shifting.
    /// </summary>
    private (double X, double Y) FreeSpotFor(Size size, DesktopSurfaceService.Surface target,
        IReadOnlyCollection<DesktopWidgetDefinition>? moving = null)
    {
        if (target.Canvas is null) return (32, 150);
        var widgets = Places()
            .Where(p => p.Screen == target.Label && moving?.Contains(p.Summary.Definition) != true)
            .Select(p => p.Box).ToList();

        // A window has no bar or panel standing in it. Sized to its widgets it has room as far as a screen, since it
        // grows to what it holds; sized by hand or maximized it has its own, and a widget past it is out of sight.
        if (WidgetSurface.IsWindow(target.Key))
        {
            var own = _settings.Current.PageWindows.GetValueOrDefault(target.Key) is { } place
                && (!place.Fits || place.Maximized);
            var spot = EditMode.FreeSpot.Find(new Rect(own ? SizeOf(target) : SystemParameters.WorkArea.Size), widgets,
                size, widgets.Count > 0 ? widgets[^1] : null);
            return (spot.X, spot.Y);
        }

        var screen = System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s => s.Bounds == target.Bounds);
        if (screen is null) return (32, 150);

        var toDips = PresentationSource.FromVisual(target.Canvas)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var work = screen.WorkingArea;
        var area = new Rect(
            toDips.Transform(new Point(work.Left - target.Bounds.Left, work.Top - target.Bounds.Top)),
            toDips.Transform(new Point(work.Right - target.Bounds.Left, work.Bottom - target.Bounds.Top)));

        var taken = new List<Rect>(widgets);
        var primary = target.Key == PrimarySurface(_surfaces.Surfaces).Key;
        if (primary && _bar is { IsVisible: true } bar)
            taken.Add(new Rect(bar.Left, bar.Top, bar.ActualWidth, bar.ActualHeight));
        if (primary && _panel is not null)
        {
            var dragged = _settings.Current;
            taken.Add(double.IsNaN(dragged.EditorPanelLeft) || double.IsNaN(dragged.EditorPanelTop)
                ? EditMode.PanelPlacement.Choose(area, null, null, _panel.Width)
                : new Rect(dragged.EditorPanelLeft, dragged.EditorPanelTop, _panel.Width,
                    double.IsNaN(_panel.Height) ? area.Height : _panel.Height));
        }

        var at = EditMode.FreeSpot.Find(area, taken, size, widgets.Count > 0 ? widgets[^1] : null);
        return (at.X, at.Y);
    }

    /// <summary>
    /// Re-renders one definition in place — the whole render path for live editing. Rebuilding just this
    /// widget rather than every one keeps it cheap enough to run on each keystroke.
    /// </summary>
    public void RefreshWidget(DesktopWidgetDefinition definition)
    {
        var surfaces = _surfaces.Surfaces;
        if (surfaces.Count == 0) return;

        RemoveElementFor(definition);

        // A widget on a page no screen is showing has nothing to draw.
        if (!_shown.TryGetValue(definition.Page, out var surface)) return;

        // An incomplete or unresolvable definition simply renders nothing — the editor can be open with no
        // sensor added yet, and that must not throw.
        var element = Build(definition, _aquila.State);
        if (element is null) return;

        Canvas.SetLeft(element, definition.X);
        Canvas.SetTop(element, definition.Y);
        surface.Canvas.Children.Add(element);
        _byElement[element] = definition;

        // A new element: the outlines follow it, and if it is the selected widget, so does the selection.
        ShowSelection();
    }

    private void RemoveElementFor(DesktopWidgetDefinition definition)
    {
        var element = _byElement.FirstOrDefault(pair => pair.Value == definition).Key;
        if (element is null) return;

        (VisualTreeHelper.GetParent(element) as Canvas)?.Children.Remove(element);
        DetachSensor(element);
        _byElement.Remove(element);
    }

    /// <summary>
    /// Asks the sensors behind a chart to keep enough readings to fill its window.
    ///
    /// Sensors keep sixty by default whether anything draws them or not, so a longer trend is requested only
    /// on the ones actually being shown — a machine reporting three hundred sensors should not pay for a
    /// ten-minute buffer on all of them to give it to the two on the desktop.
    ///
    /// Raised, never lowered. Another widget may be showing the same sensor over a longer window, and
    /// shortening one chart must not quietly truncate the other's history.
    /// </summary>
    private static void KeepEnoughHistory(DesktopWidgetDefinition definition, IReadOnlyList<SensorNode> sensors)
    {
        // A chart draws its window; bars holding their peaks look back over theirs.
        var kind = WidgetCatalog.For(definition.Kind);
        if (!kind.HasLine && !(kind.HasDirection && definition.ShowPeak)) return;

        foreach (var sensor in sensors)
            if (sensor.HistoryDepth < definition.PointCount)
                sensor.HistoryDepth = definition.PointCount;
    }

    /// <summary>The live sensors a definition names, in order, skipping any the machine no longer reports.</summary>
    private List<SensorNode> ResolveSensors(DesktopWidgetDefinition definition)
    {
        var hardware = _aquila.State.Hardware;
        var resolved = new List<SensorNode>();

        foreach (var series in Readings(definition, hardware))
            if (SensorCatalog.FindByIdentifier(hardware, series.SensorIdentifier) is { } sensor)
                resolved.Add(sensor);

        return resolved;
    }

    /// <summary>
    /// The readings a widget draws: its own, each set put in its members' place (<see cref="ReadingSets.Expand"/>). Every
    /// reader of what a widget draws asks here — the build, the names, the history kept — so a set is a set everywhere
    /// or nowhere.
    /// </summary>
    private static IEnumerable<WidgetSeries> Readings(DesktopWidgetDefinition definition, HardwareNode hardware) =>
        ReadingSets.Expand(definition.Series, hardware);

    /// <summary>
    /// The handful of things a piece shows that are NOT appearance: the words a caption says, what a clock
    /// is set to. They live on the widget because a preset carrying them would rename every widget wearing
    /// it — and the format's decisive test is that one preset dresses a CPU widget and a network one
    /// without editing.
    /// </summary>
    private static void Content(object? piece, DesktopWidgetDefinition definition, IEnumerable<WidgetSeries> readings)
    {
        if (piece is ICaptionStyle caption) caption.Caption = definition.Text;

        // The rings too: which ones a clock draws is what is on screen, and trying on a preset must not take one
        // away. A clock that has none is the clock it always was.
        if (piece is IClockStyle clock)
        {
            clock.Format = definition.ClockFormat;
            clock.Rings = definition.Rings;
            clock.ShowSeconds = definition.ShowSeconds;
            clock.ShowDate = definition.ShowDate;
            clock.FillRings = definition.FillRings;
        }

        // What is on screen, so it belongs here beside the caption and the clock's format rather than in
        // Dress with the colours. Both used to come from the preset, which meant trying on a preset could
        // silently remove a number you were reading.
        if (piece is IUnitStyle unit) unit.ShowUnit = definition.ShowUnit;
        if (piece is IOrientedBars bars) bars.Direction = definition.BarDirection;
        if (piece is ITurnedFigure turned) turned.Angle = definition.Angle;
        if (piece is IShapeForm shape)
        {
            shape.Form = definition.Form;

            // Read only when it names another file: a drag re-dresses at every step.
            var file = definition.Form == ShapeForm.Drawing ? definition.Image : "";
            if (shape.Drawing.File != file) shape.Drawing = (file, Pictures.Drawing(file));
        }
        if (piece is IPictureForm picture && piece is FrameworkElement element)
        {
            picture.Picture = PictureFor(element, definition, new Size(definition.Width, definition.Height));
            picture.Fit = definition.ImageFit;
            picture.PictureOpacity = definition.ImageOpacity;
            picture.Painted = definition.ImagePainted;
        }
        if (piece is IHideableValue hideable) hideable.ShowValue = definition.ShowValue;

        if (piece is IChartStyle chart)
        {
            chart.PointCount = definition.PointCount;
            chart.Scale = definition.Scale;
            chart.ScaleMin = definition.ScaleMin;
            chart.ScaleMax = definition.ScaleMax;
        }

        // How much of a list is on screen — the list's version of a chart's window — and what each row draws.
        if (piece is IListStyle list)
        {
            list.ItemCount = definition.ItemCount;
            list.ShowBar = definition.ShowBar;
            list.ShowSparkline = definition.ShowSparkline;
            list.ShowTotal = definition.ShowTotal;
        }

        // What a Number draws besides its reading — each a thing to read, as a list's parts are.
        if (piece is INumberParts parts)
        {
            parts.ShowBar = definition.ShowBar;
            parts.ShowMinMax = definition.ShowMinMax;
            parts.ShowTrend = definition.ShowTrend;
        }

        if (piece is ILimitParts limits) limits.ShowLimits = definition.ShowLimits;
        if (piece is IChartParts chartParts)
        {
            chartParts.ShowEnd = definition.ShowEnd;
            chartParts.ColourByReading = definition.ColourByReading;
            chartParts.ShowPeak = definition.ShowPeak;
            chartParts.ShowScaleLabels = definition.ShowScaleLabels;
            chartParts.ReadingsAt = definition.ReadingsAt;
        }

        if (piece is IBarParts barParts)
        {
            barParts.ReadingsAt = definition.ReadingsAt;
            barParts.ColourByReading = definition.ColourByReading;
            barParts.ShowPeak = definition.ShowPeak;
            barParts.PointCount = definition.PointCount;
        }

        // What the widget calls each reading, where the piece writes names — a chart's legend, a bar's label. Words on
        // the screen, as a caption's are, so here and not with the colours.
        if (piece is IReadingNames named)
            named.NameReadings([.. readings.Select(series => (series.SensorIdentifier, series.Label))]);
    }

    /// <summary>What a kind with no panel has round it (<see cref="WidgetKindInfo.Framed"/>).</summary>
    private static readonly PresetBorder NoOutline = new() { Thickness = 0, CornerRadius = 0, Padding = 0 };

    /// <summary>
    /// The panel a widget sits in and the label above it — everything outside the piece itself.
    ///
    /// One method rather than the same assignments in Build and RestyleWidget. Those are the two places a
    /// widget's frame is decided, and a setting added to one and forgotten in the other shows up as a
    /// widget that looks right until the moment someone edits it.
    ///
    /// The frame's sizes are the preset's, so they grow with the widget like the piece's do: a panel twice the
    /// size with the same ten pixels of padding and the same corners is a different shape, not a bigger one.
    /// </summary>
    private static void Frame(WidgetPanel border, DesktopWidgetDefinition definition, Preset preset, double scale)
    {
        // A Backdrop's picture lies over the preset's colour, inside the outline: the background is what WPF draws there.
        // A Picture has no panel, and draws its own (Content).
        var kind = WidgetCatalog.For(definition.Kind);
        var colour = PaintBrush.From(preset.Background.Color, preset.Background.Opacity);
        var inside = Math.Max(0, preset.Border.Thickness * scale * 2);
        var box = new Size(Math.Max(0, definition.Width - inside), Math.Max(0, definition.Height - inside));
        var picture = kind.Framed ? PictureFor(border, definition, box) : null;
        border.Background = picture is null ? colour
            : Pictures.Over(colour, picture, box, definition.ImageFit, definition.ImageOpacity);
        border.Kept = picture is not null;

        // A kind with no panel: the figure alone. Transparent rather than nothing, so its whole box can still be
        // chosen and dragged in edit mode, as every widget's is.
        if (!kind.Framed) border.Background = Brushes.Transparent;
        var outline = kind.Framed ? preset.Border : NoOutline;
        var inner = outline.Inner;
        var doubled = inner.Thickness > 0;
        var titleBar = kind.Framed && preset.Title.Bleed;

        // Two outlines, or an outline and a title bar, lie against each other, so they are drawn in whole pixels, as the
        // kit's windows draw everything: on the desktop each would cover a part of the same one, and the panel would show
        // between them as a hairline. What is there is never rounded away.
        var whole = doubled || titleBar;
        border.ClearValue(FrameworkElement.UseLayoutRoundingProperty);
        border.ClearValue(UIElement.SnapsToDevicePixelsProperty);
        if (whole) border.UseLayoutRounding = border.SnapsToDevicePixels = true;
        double Sized(double size) => size > 0 ? Math.Max(whole ? 1 : 0, size * scale) : 0;

        border.BorderBrush = PaintBrush.From(outline.Color, outline.Opacity);
        border.BorderThickness = new Thickness(Sized(outline.Thickness));
        // At most a half circle, as CSS has it: past half the panel WPF draws an ellipse, which no glow could follow.
        var roundest = (Math.Min(definition.Width, definition.Height) - border.BorderThickness.Left) / 2;
        border.CornerRadius = new CornerRadius(Math.Max(0, Math.Min(outline.CornerRadius * scale, roundest)));
        border.Glow = PaintBrush.From(outline.Glow.Color, outline.Glow.Opacity);
        border.GlowSize = outline.Glow.Size * scale;

        // The inner outline, a gap inside the outer one. Its corners keep the outer one's centre: WPF draws an outline
        // centred on the corner radius, so a line further in has a radius that much smaller.
        var second = (Border)border.Child;
        second.Margin = new Thickness(doubled ? Sized(inner.Gap) : 0);
        second.BorderBrush = PaintBrush.From(inner.Color, inner.Opacity);
        second.BorderThickness = new Thickness(Sized(inner.Thickness));
        second.CornerRadius = new CornerRadius(Math.Max(0, border.CornerRadius.TopLeft
            - border.BorderThickness.Left / 2 - second.Margin.Left - second.BorderThickness.Left / 2));

        // The padding is counted from inside both, as CSS counts it from inside a border. A title bar lies against the
        // outline, so there it is the tile that keeps it, round the content alone.
        var padding = new Thickness(titleBar ? 0 : outline.Padding * scale);
        border.Padding = doubled ? default : padding;
        second.Padding = doubled ? padding : default;

        border.Width = definition.Width;
        border.Height = definition.Height;

        // No font is set here. Inheriting one down the tree reached every piece made of TextBlocks and
        // silently missed the gauge, whose number SkiaSharp painted then rather than laid out. Each role now
        // carries its own face, applied where it is drawn.

        if (TileOf(border) is not { } tile) return;

        tile.Title = definition.Title;
        tile.TitleBrush = PaintBrush.From(preset.Title.Color, 1);

        // Set on the tile so it inherits down to whatever inside does not paint itself — the clock, the
        // words of a caption. Where a reading IS judged, Paint writes the ramp over this, so the colour
        // here only ever shows where nothing has an opinion about the number.
        tile.Foreground = PaintBrush.From(preset.Value.Color, 1);

        tile.TitleFont = preset.Title.FontFamily;
        tile.TitleWeight = preset.Title.Weight;
        tile.TitleSize = preset.Title.Size * scale;
        tile.TitleOpacity = preset.Title.Opacity;
        tile.TitleAlign = preset.Title.Align;
        tile.TitlePlacement = preset.Title.Placement;
        tile.Box(
            PaintBrush.From(preset.Title.Background.Color, preset.Title.Background.Opacity),
            PaintBrush.From(preset.Title.Border.Color, preset.Title.Border.Opacity),
            preset.Title.Border.Thickness, preset.Title.Border.CornerRadius, preset.Title.Border.Padding,
            preset.Title.Gap);

        // The panel's corner on the inside of its outlines, half a stroke tighter than the innermost one's.
        var innermost = doubled ? second : border;
        if (titleBar)
            tile.Edges(outline.Padding, (innermost.CornerRadius.TopLeft - innermost.BorderThickness.Left / 2) / scale);
        else
            tile.NoEdges();

        tile.FigureScale = scale;
    }

    /// <summary>
    /// The widget's picture, read for its box and kept on the element that draws it — the Backdrop's border, the
    /// Picture's piece — read again only when it no longer suits: another file, or a box that has outgrown it or shrunk to
    /// under half of it. A resize re-dresses at every step, and reading a photo at each would stall the drag.
    /// </summary>
    private static System.Windows.Media.Imaging.BitmapSource? PictureFor(FrameworkElement border,
        DesktopWidgetDefinition definition, Size box)
    {
        // Only a kind that takes one: a Backdrop turned into something else keeps its picture for if it is turned back,
        // but does not draw it.
        if (!WidgetCatalog.For(definition.Kind).HasImage || definition.Image.Length == 0 || box.Width <= 0 || box.Height <= 0)
        {
            border.ClearValue(PictureProperty);
            return null;
        }

        var dpi = VisualTreeHelper.GetDpi(border).DpiScaleX;
        if (border.GetValue(PictureProperty) is Pictures.Read kept && kept.Name == definition.Image)
        {
            var width = Pictures.WidthFor(kept.Original, box, definition.ImageFit, dpi);
            if (kept.Picture.PixelWidth >= width && kept.Picture.PixelWidth <= 2 * width) return kept.Picture;
        }

        var read = Pictures.Load(definition.Image, original => Pictures.WidthFor(original, box, definition.ImageFit, dpi));
        border.SetValue(PictureProperty, read);
        return read?.Picture;
    }

    private static readonly DependencyProperty PictureProperty =
        DependencyProperty.RegisterAttached("Picture", typeof(Pictures.Read), typeof(DesktopWidgetService));

    /// <summary>
    /// Dresses a piece from the preset. Each section is matched structurally — a piece that is not a dial
    /// does not implement <see cref="IGaugeStyle"/> and is skipped — so nothing here keeps a list of which
    /// kinds get which settings, and a kind added later cannot be forgotten silently.
    ///
    /// At the widget's scale (<see cref="WidgetScale"/>): every size the preset gives is multiplied here, on its
    /// way in, and nowhere else, which is what makes the preset's numbers mean "at the kind's default size" for
    /// every kind alike. Opacities, smoothness, colours and choices are not sizes and arrive as they are.
    /// </summary>
    private static void Dress(object? piece, Preset preset, double scale)
    {
        // First, and for anything that draws a reading. Kept out of the per-kind blocks below because it
        // is the one setting they all share, and repeating it in each is how the sparkline came to be the
        // only kind it did not reach.
        if (piece is IValueStyle value)
        {
            value.ValueSize = preset.Value.Size * scale;
            value.ValueFont = preset.Value.FontFamily;
            value.ValueWeight = preset.Value.Weight;
        }

        if (piece is IChartStyle line)
        {
            line.LineThickness = preset.Line.Thickness * scale;
            line.Fill = preset.Line.Fill;
            line.FillOpacity = preset.Line.FillOpacity;
            line.Smoothness = preset.Line.Smoothness;
            line.PointSize = preset.Line.PointSize * scale;
        }

        // The dial's arcs and the clock's rings read the same section, so one preset gives both the same
        // thickness, ends and track.
        if (piece is IArcStyle arc)
        {
            arc.ArcThickness = preset.Gauge.Thickness * scale;
            arc.ArcCorner = preset.Gauge.Corner * scale;
            arc.TrackBrush = PaintBrush.From(preset.Gauge.Track.Color, preset.Gauge.Track.Opacity);
        }

        if (piece is IGaugeStyle dial) dial.Sweep = preset.Gauge.Sweep;

        // A clock's rings in the preset's primary ramp. Here and not among the repaints: those carry a READING's
        // colour, judged per tick, and a clock has no reading to judge — its colours change only when the preset
        // does, which is exactly when this runs. Switching preset and editing one both arrive here, through
        // RestyleWidget.
        if (piece is IClockStyle clock) clock.Ramp = preset.RampFor(Ramp.Primary);

        // The Bars, a list's rows and the Number's bar read the same section, as the dial and the rings share theirs
        // — as one look, so a change of preset is one assignment.
        // Its blocks too, at the widget's size as the thickness is: an LED preset is drawn in blocks by every bar it
        // dresses.
        if (piece is IBarStyle bar)
            bar.BarLook = new BarLook(preset.Bar.Thickness * scale, preset.Bar.Corner * scale,
                PaintBrush.From(preset.Gauge.Track.Color, preset.Gauge.Track.Opacity),
                preset.Bar.Block * scale, preset.Bar.BlockGap * scale, preset.Bar.Fill == BarShade.Gradient);

        // The Number's unit, and the notes that comment on its reading — in the title's colour and at its size, since
        // they say something about the reading as the title does. Its bar is the bar block's, above.
        if (piece is INumberStyle number)
        {
            number.UnitSize = preset.Number.UnitSize * scale;
            number.UnitOpacity = preset.Number.UnitOpacity;
        }

        if (piece is INoteStyle note)
        {
            note.NoteBrush = PaintBrush.From(preset.Title.Color, preset.Title.Opacity);
            note.NoteSize = preset.Title.Size * scale;
        }

        // What a chart writes over its lines keeps a halo of the panel's own colour, so a line seems to pass behind
        // a number; and a legend names its readings in the title's face.
        if (piece is IPlotTextStyle plotText)
        {
            plotText.HaloBrush = PaintBrush.First(preset.Background.Color, preset.Background.Opacity);
            plotText.TitleFont = preset.Title.FontFamily;
            plotText.TitleWeight = preset.Title.Weight;
        }

        // A chart's limit lines and a bar's limit marks: the title's colour at half its strength, as the Number's marks
        // are — they comment on the reading and must never be read as one.
        if (piece is ILimitStyle limitStyle)
            limitStyle.LimitBrush = PaintBrush.First(preset.Title.Color, preset.Title.Opacity * 0.5);

        if (piece is ITextStyle text) text.Align = preset.Value.Align;

        if (piece is IPictureStyle picture) picture.Paint = PaintBrush.From(preset.Value.Color, 1);

        if (piece is IShapeStyle shape)
        {
            shape.Stroke = PaintBrush.From(preset.Shape.Stroke.Color, preset.Shape.Stroke.Opacity);
            shape.Fill = PaintBrush.From(preset.Shape.Fill.Color, preset.Shape.Fill.Opacity);
            shape.Thickness = preset.Shape.Thickness * scale;
        }

        // And the sizes the piece fixes in its own drawing, which only the piece knows.
        if (piece is IScaledFigure figure) figure.FigureScale = scale;
    }

    /// <summary>
    /// Clears the Sensor on the piece inside a built widget, so it unhooks itself.
    ///
    /// Matched by interface rather than by a switch over kinds. That switch was the one place a new widget
    /// could break without a compiler error: an unlisted kind simply would not match, and its piece would
    /// keep updating after the widget was gone. Public for whatever else lays out what <see cref="Build"/> makes —
    /// the app's Home.
    /// </summary>
    public static void DetachSensor(UIElement widget)
    {
        if (TileOf(widget) is { Tile: ISensorPiece piece })
            piece.Sensor = null;
    }

    /// <summary>What Build makes of every widget: Border → Border → LabeledTile → piece. The first border is the panel
    /// with its outline, the second the inner outline of a double border.</summary>
    private static LabeledTile? TileOf(UIElement widget) => ((widget as Border)?.Child as Border)?.Child as LabeledTile;

    private void OnWidgetMoved(DesktopSurfaceService.Surface surface, UIElement element, double x, double y)
    {
        if (!_byElement.TryGetValue(element, out var definition)) return;

        definition.X = x;
        definition.Y = y;
        SaveUnlessEditing();

        // The drag and the boxes set the same two numbers, so whichever was used last has to be what both
        // of them show.
        if (_panel?.Target == definition) _panel.ViewModel.SyncGeometry();
    }

    private void OnWidgetResized(UIElement element, double width, double height)
    {
        if (!_byElement.TryGetValue(element, out var definition)) return;

        // Taken as it comes. The desktop already kept the shape where it should: the wheel keeps the one the widget
        // has, and a handle keeps it while the editor's lock is on or Shift is held. Putting the kind's shape back
        // here, as it was once, would undo a freed dial at the first turn of the wheel.
        definition.Width = width;
        definition.Height = height;

        // A new size is a new scale, so the widget is re-dressed at it — a Style change, which leaves the piece
        // and its history where they are. The wheel has already sized the box; this sizes what is drawn in it.
        RestyleWidget(definition);
        SaveUnlessEditing();

        // The wheel and the boxes set the same two numbers, so whichever was used last has to be what both
        // of them show.
        if (_panel?.Target == definition) _panel.ViewModel.SyncGeometry();
    }

    private void OnWidgetScreenChanged(DesktopSurfaceService.Surface surface, UIElement element, double x, double y)
    {
        if (!_byElement.TryGetValue(element, out var definition)) return;

        // A window grows to what it holds, so a widget arriving in one takes its first free spot rather than the place
        // it had on a screen — which could stretch the window across the desktop.
        if (WidgetSurface.IsWindow(surface.Key))
        {
            (x, y) = FreeSpotFor(new Size(definition.Width, definition.Height), surface, [definition]);
            Canvas.SetLeft(element, x);
            Canvas.SetTop(element, y);
        }

        // Sending a widget to a screen is an explicit choice, so this DOES rewrite where it lives — unlike a
        // monitor merely missing, which keeps the original: it joins the page that screen shows.
        Arrive(definition, surface);
        definition.X = x;
        definition.Y = y;
        SaveUnlessEditing();
        Step();

        if (_panel?.Target == definition) _panel.ViewModel.SyncGeometry();

        // The selection is drawn by the screen that holds the widget, and the one it left has let go of it. One of
        // several chosen together leaves them: a selection lives on one screen.
        if (_selection.Count > 1 && _selection.Contains(definition)) SetSelection([.. _selection.Where(w => w != definition)]);
        else if (_selection.Contains(definition)) ShowSelection();
    }

    /// <summary>
    /// Builds one #23 control from a definition's series, using the entry <see cref="WidgetCatalog"/>
    /// holds for that kind. Returns null when nothing can be drawn — a definition whose sensors have all
    /// vanished, a List naming a list there is not, or one the editor has not finished yet.
    ///
    /// Public so the editor shows exactly what will land on the desktop, rather than an approximation
    /// that can drift.
    /// </summary>
    public UIElement? Build(DesktopWidgetDefinition definition, AquilaState state)
    {
        var kind = WidgetCatalog.For(definition.Kind);

        var preset = _presets.For(definition.Preset);

        // A list is its kind's one reading, and is looked for among the lists rather than the sensors. Decided
        // by the name the widget stores and never by what the list holds: its rows arrive a poll or two after
        // the widget appears, because the source reads only a list something is watching.
        if (kind.CreateList is { } createList)
        {
            if (definition.Series.FirstOrDefault() is not { } reads
                || state.Processes.Find(reads.SensorIdentifier) is not { } list) return null;

            // What its rows are judged as, filled in and kept exactly as a sensor's is below.
            if (string.IsNullOrEmpty(reads.Metric) && list.Metric is { } judgedAs)
                reads.Metric = judgedAs.ToString();

            var listPiece = createList(list);
            var repaintRows = new List<Action<Preset>>();

            // One ramp for the whole list — the series', read at dress time for the reason given below.
            if (kind.Accent.Rows is { } paintRows)
            {
                var repaint = PaintRows(listPiece, paintRows(listPiece), preset.RampFor(reads.Ramp, 0),
                    MetricKey.Parse(reads.Metric));

                repaintRows.Add(dressed => repaint(dressed.RampFor(reads.Ramp, 0)));
            }

            // No history to ask for: nothing in a list is drawn as a trend.
            return Wrap(listPiece, definition, preset, repaintRows, definition.Series);
        }

        // Resolved in order, dropping any sensor the machine no longer reports — a definition survives a
        // driver rename, it just draws one line fewer until the sensor comes back.
        var resolved = new List<SensorNode>();
        var ramps = new List<Ramp>();

        // Kept alongside, not indexed back into definition.Series: a sensor that fails to resolve is
        // skipped, so after the first gap the two lists no longer line up.
        var chosen = new List<WidgetSeries>();

        foreach (var series in Readings(definition, state.Hardware).Take(kind.MaxSeries))
        {
            var entry = SensorCatalog.FindEntry(state.Hardware, series.SensorIdentifier);
            if (entry is null) continue;

            resolved.Add(entry.Sensor);

            // A layout written before this existed has no metric stored, and an unjudged reading cannot
            // follow its value at all. Filled in from the catalog, which is the only thing that still knows
            // what kind of part this came from — and written onto the definition, so the next save keeps it,
            // exactly as the screen-key migration does.
            if (string.IsNullOrEmpty(series.Metric)) series.Metric = entry.Key.ToString();

            chosen.Add(series);

            // The ramp a reading is drawn in, by the rule the editor's picker asks too — so the picker
            // shows what is drawn here. A kind whose readings share a ramp asks for the first's.
            ramps.Add(preset.RampFor(ReadingSets.ChosenRamp(series, kind.SharesRamp(definition.ReadingsAt)),
                kind.RampPlace(ramps.Count, definition.ReadingsAt)));
        }

        // A kind that does not need a reading draws anyway — a backdrop has none to lose, and a text is a
        // caption until it is given one. Only the kinds that need a reading and have none are skipped, so a
        // widget whose sensor vanished keeps its definition and comes back if the machine reports it again.
        if (kind.NeedsReading && resolved.Count == 0) return null;

        var piece = kind.Create(resolved);

        // Every reading follows its value now: a fixed colour is a ramp whose four stops are the same, so
        // there is no second path for "do not follow" to take.
        //
        // A reading with no judgeable scale — watts, RPM — never leaves Normal, which is the ramp's resting
        // colour. That is the honest answer: nothing is being claimed about a number we cannot judge.
        var repaints = new List<Action<Preset>>();

        for (var i = 0; i < resolved.Count; i++)
        {
            // The piece is still handed over for its lifetime — the subscriptions below tear down on
            // its Unloaded — while WHERE the colour lands now comes from the kind.
            // A chart coloured by its readings needs each reading's whole ramp, not only the colour of the moment.
            var at = i;
            var repaint = Paint(piece, kind.Accent.For(piece, i), resolved[i], ramps[i],
                MetricKey.Parse(chosen[i].Metric), piece is IReadingRamp ramped ? ramp => ramped.UseRamp(at, ramp) : null);

            // The SERIES is captured — not the ramp, and not its name either.
            //
            // The ramp would freeze the colours to the preset the piece was built under. The NAME was the
            // first fix for that and froze the POINTER instead: renaming a ramp moves every series onto
            // the new name, but a piece still holding the old string asks for something that is no longer
            // there, and RampFor answers primary. That is what turned a widget's colours to primary the
            // moment anything re-dressed it, while rebuilding it — toggling the widgets off and on —
            // brought them back, because a rebuild captures the name again.
            //
            // Reading the series at dress time keeps both ends current: a series that names nothing still
            // follows the new preset's own default, and one that was renamed follows the rename. Its place too: bars
            // moved into a legend take the ramps of their places, and that is a re-dress, not a rebuild.
            var reading = chosen[i];
            var index = i;

            repaints.Add(dressed => repaint(dressed.RampFor(
                ReadingSets.ChosenRamp(reading, kind.SharesRamp(definition.ReadingsAt)),
                kind.RampPlace(index, definition.ReadingsAt))));
        }

        KeepEnoughHistory(definition, resolved);
        return Wrap(piece, definition, preset, repaints, chosen);
    }

    /// <summary>
    /// Everything after the piece is built, for a piece built from sensors and one built from a list alike:
    /// dressed, given its content, framed, and handed what carries a preset change through to its colours.
    /// One tail for both, so a setting added to it reaches every kind.
    /// </summary>
    private static Border Wrap(FrameworkElement piece, DesktopWidgetDefinition definition, Preset preset,
        List<Action<Preset>> repaints, IEnumerable<WidgetSeries> readings)
    {
        var scale = WidgetScale.Of(definition);

        Dress(piece, preset, scale);
        Content(piece, definition, readings);

        // A desktop widget sits on whatever wallpaper the user has, so it can't rely on the app's
        // background for contrast: it carries its own backing panel, which the user can restyle.
        // A piece with something for the title's line — a list's total — hands it over here, once: it stays the
        // piece's to fill and to hide, so a re-dress has nothing to hand over again.
        var tile = new LabeledTile { Tile = piece, Aside = (piece as ITitleAside)?.Aside };
        var widget = new WidgetPanel { Child = new Border { Child = tile } };

        Frame(widget, definition, preset, scale);

        widget.SetValue(RepaintsProperty, repaints);

        // Set here rather than where the widget is added to a canvas, because there are two such places
        // and this is the one both of them go through.
        Panel.SetZIndex(widget, definition.ZIndex);
        return widget;
    }

    /// <summary>
    /// Draws every widget as though its reading were in this state, or null to go back to the truth.
    ///
    /// Tuning the critical colour otherwise means waiting for the machine to actually run hot, which is
    /// both slow and the wrong moment to be fiddling with an editor. It touches nothing real — not the
    /// reading, not the thresholds, not the file — so there is no state to get stuck in beyond the edit
    /// session, whose end puts everything back.
    /// </summary>
    public static void PreviewRole(string? role)
    {
        if (_previewRole == role) return;

        _previewRole = role;
        PreviewChanged?.Invoke();
    }

    private static string? _previewRole;
    private static event Action? PreviewChanged;

    /// <summary>
    /// Paints one reading from its ramp, and keeps painting it.
    ///
    /// The two halves meet here and nowhere else: <see cref="VitalMonitor"/> says WHICH state a reading is
    /// in, the ramp says what that state looks like. Neither knows the other's business, which is why a
    /// preset can be swapped without changing what any number means.
    ///
    /// Re-resolved on every reading rather than bound once, because two different things move it — the
    /// value crossing a limit, and the limits themselves being changed. Torn down on Unloaded rather than
    /// tracked in a list: the element leaves the canvas whenever the widget is rebuilt, so the subscription
    /// ends itself and there is no bookkeeping to fall out of step with what is on screen.
    /// </summary>
    private static Action<Ramp> Paint(FrameworkElement piece, Action<Brush> apply,
        SensorNode sensor, Ramp ramp, MetricKey? metric, Action<Ramp>? whole = null)
    {
        var monitor = VitalMonitor.Current;

        // Held in a variable the closure reads, not captured by value. Editing a ramp mutates the object
        // that was handed in, so those edits arrive on their own — but SWITCHING preset hands over a
        // different object entirely, and a closure holding the old one goes on painting the old colours
        // while the background and the border change around it.
        var current = ramp;
        var hooked = false;

        // Painted now, so the first frame is already in its colour; listening only while on screen, as SensorList
        // does. Subscribing here and letting go on Unloaded kept every piece that was built and dropped before it
        // ever loaded — no Unloaded follows a Loaded that never came — painting for the rest of the session; and
        // a piece sent to another screen let go on the way out and never listened again.
        Repaint();
        piece.Loaded += (_, _) => Hook();
        piece.Unloaded += (_, _) => Unhook();

        void Hook()
        {
            if (hooked) return;
            hooked = true;

            sensor.PropertyChanged += OnSensorChanged;
            PreviewChanged += Repaint;
            if (monitor is not null) monitor.Changed += Repaint;

            // Whatever changed while it was off screen.
            Repaint();
        }

        void Unhook()
        {
            if (!hooked) return;
            hooked = false;

            sensor.PropertyChanged -= OnSensorChanged;
            PreviewChanged -= Repaint;
            if (monitor is not null) monitor.Changed -= Repaint;
        }

        void Repaint()
        {
            apply(HexBrush.From(current[RoleOf(sensor.Value, metric, monitor)], 1));
            whole?.Invoke(current);
        }

        void OnSensorChanged(object? _, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SensorNode.Value)) Repaint();
        }

        return next =>
        {
            current = next;
            Repaint();
        };
    }

    /// <summary>
    /// <see cref="Paint"/> for a reading that is a list: one ramp, and every row judged against it on its own
    /// value. Moved by the same things — a preset, a preview, the limits — less the sensor, which a list does
    /// not have: its rows change on every read, and the piece applies the judge to them as they arrive.
    /// </summary>
    private static Action<Ramp> PaintRows(FrameworkElement piece, Action<Func<float?, Brush>> apply, Ramp ramp,
        MetricKey? metric)
    {
        var monitor = VitalMonitor.Current;

        // Held in a variable the closure reads, for the reason Paint gives: switching preset hands over a
        // different ramp, not an edited one.
        var current = ramp;
        var hooked = false;

        // Painted now, listening only while on screen — for the reasons Paint gives.
        Repaint();
        piece.Loaded += (_, _) => Hook();
        piece.Unloaded += (_, _) => Unhook();

        void Hook()
        {
            if (hooked) return;
            hooked = true;

            PreviewChanged += Repaint;
            if (monitor is not null) monitor.Changed += Repaint;

            Repaint();
        }

        void Unhook()
        {
            if (!hooked) return;
            hooked = false;

            PreviewChanged -= Repaint;
            if (monitor is not null) monitor.Changed -= Repaint;
        }

        void Repaint()
        {
            // The brushes are made here, once a repaint, and the rows only look them up. The judge runs for
            // every row on every read, and a brush made each time would be a new one per row per second, all
            // of them saying the same four things.
            var stops = current;
            var brushes = new Dictionary<string, Brush>();

            apply(value =>
            {
                var role = RoleOf(value, metric, monitor);
                if (!brushes.TryGetValue(role, out var brush)) brushes[role] = brush = HexBrush.From(stops[role], 1);
                return brush;
            });
        }

        return next =>
        {
            current = next;
            Repaint();
        };
    }

    /// <summary>
    /// Which state a reading is drawn in. The forced state wins while it is set, and nothing else knows it
    /// happened. Otherwise the limits judge the value — and no judgeable scale means no state to be in, so it
    /// rests on the ramp's Normal: a watt count measured against the percentage steps would sit at critical
    /// and mean nothing.
    ///
    /// One statement for a single reading and for every row of a list, so the two can never come to disagree
    /// about what the same number has earned.
    /// </summary>
    private static string RoleOf(float? value, MetricKey? metric, VitalMonitor? monitor) =>
        _previewRole
        ?? (value is { } reading && metric is { } key
            ? monitor?.RoleFor(reading, key) ?? "Normal"
            : "Normal");

    /// <summary>
    /// How a placed widget is re-aimed at another preset's ramps.
    ///
    /// An attached property rather than a dictionary beside _byElement: the list then lives and dies with
    /// the element that owns it, so there is no second collection to remember to clear in the three places
    /// elements are removed.
    /// </summary>
    private static readonly DependencyProperty RepaintsProperty =
        DependencyProperty.RegisterAttached("Repaints", typeof(List<Action<Preset>>), typeof(DesktopWidgetService));
}
