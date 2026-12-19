using System.Collections.ObjectModel;
using System.Windows;
using Aquila.Models;
using Aquila.Services;
using Aquila.Services.EditMode;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Aquila.ViewModels.Pages;

/// <summary>A screen's or a window's card at the top of the Widgets page. A window is "connected" while it is open.
/// </summary>
public sealed record ScreenCard(string Key, string Label, string Detail, bool Connected, bool Chosen, bool IsWindow = false);

/// <summary>The "New window" tile after the screens and windows.</summary>
public sealed record NewWindowTile;

/// <summary>A page's thumbnail: the screen's shape with a block for each widget, drawn from the definitions alone, so a
/// page not on show is never built to be pictured.</summary>
public sealed record PageCard(string File, string Name, string Detail, bool Showing, bool ShowsBadge, bool Chosen,
    double Width, double Height, IReadOnlyList<Rect> Blocks);

/// <summary>The "New page" tile after the thumbnails, as large as one.</summary>
public sealed record NewPageTile(double Width, double Height);

/// <summary>A widget in the chosen page's list.</summary>
public sealed record WidgetLine(WidgetSummary Summary);

/// <summary>
/// A folder in the chosen page's list, its widgets under it, open or shut. Open is what the user left it at, kept by the
/// view model across rebuilds — the list is built again whenever the desktop turns a page.
/// </summary>
public sealed class FolderGroup(string name, string count, IReadOnlyList<WidgetLine> widgets, bool open, Action<bool> keep)
{
    public string Name => name;
    public string Count => count;
    public IReadOnlyList<WidgetLine> Widgets => widgets;
    public bool HasProblem => widgets.Any(w => w.Summary.HasProblem);

    public bool IsOpen
    {
        get => open;
        set { open = value; keep(value); }
    }
}

/// <summary>A choice of how often a screen's pages turn.</summary>
public sealed record TurnInterval(int Seconds, string Label);

/// <summary>
/// The Widgets page (docs/paginas-passo-1, phase 5): each screen's pages of widgets — which shows, which turn and how
/// often, and what is on each — with the switch for the desktop surface (#24) above them. Until 2.7.0 it was one list
/// of widgets and their problems, which is now the chosen page's; 2.7.0 called it Pages, and it took back the name
/// Widgets (2026-12-11): the word people know for what Aquila puts on a desktop, pages being how they are arranged. The
/// page windows (docs/paginas-passo-2, phase 3) are listed after the screens, and made with the tile after them.
/// </summary>
public partial class WidgetsViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly DesktopSurface.DesktopSurfaceService _surface;
    private readonly DesktopWidgetService _widgets;
    private readonly MainWindowService _mainWindow;
    private readonly PackService _packs;
    private bool _initialized;

    /// <summary>What the page is about: a screen, by its key, and one of its pages, by its file.</summary>
    private string? _chosenScreen;
    private string? _chosenPage;

    /// <summary>While the page is on show — the desktop turning a page then has the "Showing" mark move.</summary>
    private bool _visible;

    /// <summary>While the form is being filled, so the rotation fields write nothing back.</summary>
    private bool _filling;

    /// <summary>The folders opened or shut by hand, by page and name. Shut by default on a long page.</summary>
    private readonly Dictionary<string, bool> _openFolders = [];

    /// <summary>The page whose name the title field holds — filled again only for another page, so the desktop turning a
    /// page while a name is being typed does not take the typing away.</summary>
    private string? _namedPage;

    public WidgetsViewModel(SettingsService settings,
        DesktopSurface.DesktopSurfaceService surface, DesktopWidgetService widgets, MainWindowService mainWindow,
        PackService packs)
    {
        _packs = packs;
        _settings = settings;
        _surface = surface;
        _widgets = widgets;
        _mainWindow = mainWindow;

        ShowOnDesktop = _settings.Current.DesktopSurfaceEnabled;
        _initialized = true;

        // The edit bar is the only way out of edit mode once the window is minimized.
        //
        // Started and not awaited, which an event handler cannot do anyway. Nothing follows it here, so
        // the sequence inside StopEditing is the whole of the ordering that matters.
        _widgets.FinishRequested += save => _ = StopEditing(save);
        _widgets.ShownChanged += () =>
        {
            if (_visible) Refresh();
        };
    }

    public ObservableCollection<object> Screens { get; } = [];
    public ObservableCollection<object> PageCards { get; } = [];

    /// <summary>
    /// The chosen page's widgets, and what is wrong with each — in folders, front to back.
    ///
    /// A widget that cannot draw is invisible, and invisible looks exactly like deleted. Without this the
    /// only way to tell a broken widget from a removed one was to open the page's file.
    /// </summary>
    public ObservableCollection<object> Widgets { get; } = [];

    [ObservableProperty] private bool _hasScreens;
    [ObservableProperty] private bool _noScreens;
    [ObservableProperty] private bool _isPageEmpty;
    [ObservableProperty] private bool _showsIdentify;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanShow))] private PageCard? _chosen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanShow))] private bool _isChosenConnected;
    [ObservableProperty] private bool _isScreenEmpty;
    [ObservableProperty] private bool _canRotate;
    [ObservableProperty] private bool _showsOnePageHint;
    [ObservableProperty] private string _pageName = string.Empty;

    /// <summary>The chosen page as a pack (docs/partilha-paginas): its widgets, the presets they wear and their
    /// pictures. Throws what the file system throws — the page's Export says it.</summary>
    public void ExportPage(string path)
    {
        if (_chosenPage is not null && _widgets.PageToShare(_chosenPage) is var (page, widgets))
            _packs.ExportPage(page, widgets, path);
    }

    /// <summary>One folder of the chosen page as a card.</summary>
    public void ExportFolder(FolderGroup folder, string path) =>
        _packs.ExportCard(folder.Name, folder.Widgets.Select(line => line.Summary.Definition), path);

    /// <summary>A pack read from a file, checked, nothing written yet — or null when the file is not one.</summary>
    public PackService.Pack? ReadPack(string path) => _packs.Read(path);

    /// <summary>What a pack brings and where it goes, said before anything is written: the one moment the readings
    /// this machine lacks, and a newer Aquila having made it, matter.</summary>
    public string Describe(PackService.Pack pack)
    {
        static string Count(int n, string thing) => n == 1 ? $"1 {thing}" : $"{n} {thing}s";
        static string Listed(List<string> parts) =>
            parts.Count < 2 ? string.Concat(parts) : $"{string.Join(", ", parts[..^1])} and {parts[^1]}";

        var parts = new List<string>();
        if (pack.Pages.Count > 0) parts.Add(Count(pack.Pages.Count, "page"));
        if (pack.Cards.Count > 0) parts.Add(Count(pack.Cards.Count, "card"));
        if (pack.Presets.Count > 0) parts.Add(Count(pack.Presets.Count, "preset"));
        if (pack.Pictures.Count > 0) parts.Add(Count(pack.Pictures.Count, "picture"));
        var text = $"“{pack.Name}” brings {Listed(parts)}.";

        var place = Screens.OfType<ScreenCard>().FirstOrDefault(s => s.Key == _chosenScreen)?.Label ?? "this screen";
        if (pack.Pages.Count > 0) text += $" {(pack.Pages.Count == 1 ? "The page goes" : "The pages go")} to {place}.";
        if (pack.Cards.Count > 0)
            text += Chosen is { } page ? $" {(pack.Cards.Count == 1 ? "The card goes" : "The cards go")} onto “{page.Name}”."
                : $" {(pack.Cards.Count == 1 ? "The card becomes a page" : "The cards become pages")} on {place}.";

        var missing = _packs.Missing(pack);
        if (missing > 0)
            text += missing == 1 ? " One of its readings is not on this machine; its widget waits for it."
                : $" {missing} of its readings are not on this machine; their widgets wait for them.";
        if (pack.Newer) text += " It was made by a newer Aquila, and what this version does not know is left out.";
        return text + " Nothing you have is replaced.";
    }

    /// <summary>Brings a pack in: its pages to the chosen screen or window, its cards onto the chosen page — or as pages
    /// of their own when no page is chosen — its presets to the list; then the first page that came in is chosen.
    /// Throws what the file system throws.</summary>
    public void Import(PackService.Pack pack)
    {
        var arrived = _packs.Import(pack, _widgets.IsEditing);
        var pages = arrived.Pages.ToList();
        if (_chosenPage is { } chosen) foreach (var card in arrived.Cards) _widgets.AddCard(card, chosen);
        else pages.AddRange(arrived.Cards);

        if (_chosenScreen is { } screen && pages.Count > 0 && _widgets.AddPages(pages, screen) is { } first)
            _chosenPage = first;
        Refresh();
    }
    [ObservableProperty] private bool _rotate;
    [ObservableProperty] private IReadOnlyList<TurnInterval> _intervals = [];
    [ObservableProperty] private TurnInterval? _interval;
    [ObservableProperty] private bool _isWindowChosen;
    [ObservableProperty] private bool _canFitWindow;
    [ObservableProperty] private bool _frameless;
    [ObservableProperty] private string _windowName = string.Empty;
    [ObservableProperty] private string _windowHint = string.Empty;
    [ObservableProperty] private string _openWindowLabel = string.Empty;
    [ObservableProperty] private string _startHint = string.Empty;

    /// <summary>What editing does, said under the page until the edit bar's first-time tip has been seen.</summary>
    [ObservableProperty] private bool _showsEditHint;

    public void Shown()
    {
        _visible = true;
        _namedPage = null;   // a page may have been renamed in the edit bar meanwhile
        Refresh();
    }

    public void Hidden() => _visible = false;

    /// <summary>
    /// Builds the page again from the service, keeping the screen and the page chosen while they exist. Asked when the
    /// page is shown — the sensors are not populated when this view model is constructed, so a list built once would
    /// report every reading as missing — after anything done here, and when the desktop changes under it.
    /// </summary>
    public void Refresh()
    {
        _filling = true;
        var screens = _widgets.PagesByScreen();
        var summaries = _widgets.Describe();

        var screen = screens.FirstOrDefault(s => s.Key == _chosenScreen)
            ?? screens.FirstOrDefault(s => s.Primary) ?? screens.FirstOrDefault();
        _chosenScreen = screen?.Key;
        var page = screen?.Pages.FirstOrDefault(p => p.File == _chosenPage)
            ?? screen?.Pages.FirstOrDefault(p => p.Showing) ?? screen?.Pages.FirstOrDefault();
        _chosenPage = page?.File;

        HasScreens = screen is not null;
        NoScreens = !HasScreens;
        ShowsIdentify = screens.Count(s => s.Connected && !s.IsWindow) > 1;
        Screens.Clear();
        foreach (var s in screens)
            Screens.Add(new ScreenCard(s.Key, s.Label,
                Plural(s.Pages.Count, "page") + (s is { IsWindow: true, Connected: false } ? " · closed" : ""),
                s.Connected, s == screen, s.IsWindow));
        if (screens.Count > 0) Screens.Add(new NewWindowTile());

        IsWindowChosen = screen?.IsWindow == true;
        CanFitWindow = screen is { IsWindow: true, Connected: true, Fits: false };
        Frameless = screen?.Frameless == true;
        WindowName = screen?.Label ?? string.Empty;
        OpenWindowLabel = screen?.Connected == true ? "Bring to front" : "Open";
        WindowHint = screen switch
        {
            { Connected: false } => "Closed. Its pages wait here until it is opened again.",
            { Fits: true } => "Sized to its widgets. Drag an edge to give it a size of its own.",
            _ => "A size of its own: widgets stay inside it.",
        };
        StartHint = "A page holds widgets. The starter page has a card for each part of this machine, as the dashboard "
            + "does — or start empty and add your own. "
            + (IsWindowChosen ? "It shows in this window." : "It shows on the desktop, behind your windows.");

        PageCards.Clear();
        Chosen = null;
        foreach (var tab in screen?.Pages ?? [])
        {
            var card = Card(tab, screen!, summaries.Where(w => w.Definition.Page == tab.File).Select(w => w.Definition).ToList());
            PageCards.Add(card);
            if (card.Chosen) Chosen = card;
        }
        if (screen is { Connected: true } && PageCards.LastOrDefault() is PageCard last)
            PageCards.Add(new NewPageTile(last.Width, last.Height));

        IsChosenConnected = screen?.Connected == true;
        IsScreenEmpty = screen is { Connected: true, Pages.Count: 0 };
        CanRotate = screen is { Connected: true, Pages.Count: > 1 };
        ShowsOnePageHint = screen is { Connected: true, Pages.Count: 1 };
        if (_namedPage != _chosenPage)
        {
            PageName = Chosen?.Name ?? string.Empty;
            _namedPage = _chosenPage;
        }

        var rule = screen is null ? new ScreenRotation() : _widgets.RotationOf(screen.Key);
        var seconds = (int)rule.Every.TotalSeconds;
        Intervals = [.. Choices.Union([seconds]).Order().Select(s => new TurnInterval(s, Words(s)))];
        Interval = Intervals.First(i => i.Seconds == seconds);
        Rotate = rule.Rotate;

        FillWidgets(summaries.Where(w => w.Definition.Page == _chosenPage).ToList());
        ShowsEditHint = !_settings.Current.EditTipSeen;
        _filling = false;
    }

    /// <summary>The thumbnail fitted into 176 × 112, each widget a block where it stands, back to front.</summary>
    private PageCard Card(DesktopWidgetService.PageTab tab, DesktopWidgetService.ScreenPages screen,
        List<DesktopWidgetDefinition> widgets)
    {
        var scale = Math.Min(176 / screen.Size.Width, 112 / screen.Size.Height);
        var blocks = widgets.OrderBy(w => w.ZIndex)
            .Select(w => new Rect(w.X * scale, w.Y * scale, Math.Max(2, w.Width * scale), Math.Max(2, w.Height * scale)))
            .ToList();
        return new PageCard(tab.File, tab.Name, Plural(widgets.Count, "widget"), tab.Showing,
            tab.Showing && screen.Pages.Count > 1, tab.File == _chosenPage,
            screen.Size.Width * scale, screen.Size.Height * scale, blocks);
    }

    /// <summary>Each folder where its frontmost widget stands, its widgets under it — the edit bar's order. On a long
    /// page the folders start shut, except one holding a widget that cannot draw.</summary>
    private void FillWidgets(List<WidgetSummary> onPage)
    {
        Widgets.Clear();
        var shut = onPage.Count > 12;
        var front = Layers.FrontToBack([.. onPage.Select(w => w.Definition.ZIndex)]);
        foreach (var (folder, at) in Folders.Listed([.. front.Select(i => onPage[i].Definition.Group)]))
        {
            var lines = at.Select(k => new WidgetLine(onPage[front[k]])).ToList();
            if (folder.Length == 0)
            {
                foreach (var line in lines) Widgets.Add(line);
                continue;
            }

            var key = $"{_chosenPage}/{folder}";
            var open = _openFolders.GetValueOrDefault(key, !shut || lines.Any(l => l.Summary.HasProblem));
            Widgets.Add(new FolderGroup(folder, Plural(at.Count, "widget"), lines, open, kept => _openFolders[key] = kept));
        }
        IsPageEmpty = onPage.Count == 0;
    }

    private static readonly int[] Choices = [5, 10, 15, 30, 60, 120, 300, 600, 1800, 3600];

    private static string Words(int seconds) =>
        seconds == 3600 ? "1 h" : seconds % 60 == 0 ? $"{seconds / 60} min" : $"{seconds} s";

    private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

    partial void OnRotateChanged(bool value) => WriteRotation();

    partial void OnFramelessChanged(bool value)
    {
        if (!_filling && _chosenScreen is { } key) _widgets.SetFrameless(key, value);
    }

    partial void OnIntervalChanged(TurnInterval? value) => WriteRotation();

    private void WriteRotation()
    {
        if (!_filling && _chosenScreen is { } key && Interval is { } every)
            _widgets.SetRotation(key, Rotate, every.Seconds);
    }

    /// <summary>The page's name, written when the field is left or Enter is pressed — not at every key, which would
    /// write the page's file at every key.</summary>
    public void Rename()
    {
        if (_chosenPage is null) return;
        _widgets.RenamePage(_chosenPage, PageName);
        _namedPage = null;   // the name as kept: trimmed, or the old one back for an empty field
        Refresh();
    }

    [RelayCommand]
    private void ChooseScreen(ScreenCard? card)
    {
        if (card is null || card.Key == _chosenScreen) return;
        _chosenScreen = card.Key;
        _chosenPage = null;
        Refresh();
    }

    [RelayCommand]
    private void ChoosePage(PageCard? card)
    {
        if (card is null) return;
        _chosenPage = card.File;
        Refresh();
    }

    [RelayCommand]
    private void NewPage()
    {
        if (_chosenScreen is null || !IsChosenConnected) return;
        _chosenPage = _widgets.CreatePage(_chosenScreen);
        Refresh();
    }

    /// <summary>A screen with no pages: the starter widgets on its first page, or an empty one to fill at once.</summary>
    [RelayCommand]
    private void StartPage(string? starter)
    {
        if (_chosenScreen is null) return;
        _chosenPage = _widgets.CreatePage(_chosenScreen, starter == "starter");
        Refresh();
        if (starter != "starter") EditPage();
    }

    /// <summary>An empty page filled with the starter page.</summary>
    [RelayCommand]
    private void UseStarter()
    {
        if (_chosenPage is null) return;
        _widgets.UseStarter(_chosenPage);
        Refresh();
    }

    public bool CanShow => Chosen is { Showing: false } && IsChosenConnected;

    [RelayCommand]
    private void ShowPage()
    {
        if (_chosenPage is null) return;
        _widgets.ShowPage(_chosenPage);
        Refresh();
    }

    public bool CanMoveLeft => Chosen is { } card && PageCards.IndexOf(card) > 0;
    public bool CanMoveRight => Chosen is { } card && PageCards.OfType<PageCard>().LastOrDefault() != card;

    [RelayCommand]
    private void MovePage(string? step)
    {
        if (_chosenPage is null || !int.TryParse(step, out var by)) return;
        _widgets.MovePage(_chosenPage, by);
        Refresh();
    }

    [RelayCommand]
    private void DuplicatePage()
    {
        if (_chosenPage is null) return;
        _chosenPage = _widgets.DuplicatePage(_chosenPage) ?? _chosenPage;
        Refresh();
    }

    /// <summary>The connected screens and open windows the chosen page could move to — every one but its own.</summary>
    public IReadOnlyList<ScreenCard> MoveTargets =>
        [.. Screens.OfType<ScreenCard>().Where(s => s.Connected && s.Key != _chosenScreen)];

    [RelayCommand]
    private void MovePageTo(ScreenCard? screen)
    {
        if (_chosenPage is null || screen is null) return;
        _widgets.MovePageTo(_chosenPage, screen.Key);
        _chosenScreen = screen.Key;
        Refresh();
    }

    /// <summary>Deletes a page — the one whose thumbnail's corner was clicked, or the chosen one, from its menu.
    /// </summary>
    [RelayCommand]
    private async Task DeletePage(PageCard? card)
    {
        if ((card?.File ?? _chosenPage) is not { } file) return;
        await _widgets.DeletePage(file);
        Refresh();
    }

    /// <summary>A new window, open and in front — and chosen here, where its empty state offers the starter page.
    /// </summary>
    [RelayCommand]
    private void NewWindow()
    {
        _chosenScreen = _widgets.CreateWindow();
        _chosenPage = null;
        Refresh();
    }

    [RelayCommand]
    private void OpenWindow()
    {
        if (_chosenScreen is { } key) _widgets.OpenPageWindow(key);
        Refresh();
    }

    [RelayCommand]
    private void FitWindow()
    {
        if (_chosenScreen is { } key) _widgets.FitWindow(key);
        Refresh();
    }

    [RelayCommand]
    private async Task RemoveWindow()
    {
        if (_chosenScreen is not { } key) return;
        await _widgets.RemoveWindow(key);
        if (!_widgets.PagesByScreen().Any(s => s.Key == key)) _chosenScreen = null;
        Refresh();
    }

    /// <summary>A widget in the list, clicked: edit mode on its page with it chosen — the way to reach one that draws
    /// nothing.</summary>
    [RelayCommand]
    private void EditWidget(WidgetLine? line)
    {
        if (line is null || !IsChosenConnected) return;
        if (!ShowOnDesktop) ShowOnDesktop = true;

        EditPage();
        _widgets.Select(line.Summary.Definition);
    }

    /// <summary>Forgets a widget, from the list rather than from the desktop — the way to reach one that
    /// cannot be seen because it does not draw.</summary>
    [RelayCommand]
    private void RemoveWidget(WidgetLine? line)
    {
        if (line is null) return;

        _widgets.Remove(line.Summary.Definition);
        Refresh();
    }

    [ObservableProperty]
    private bool _showOnDesktop;

    /// <summary>Desktop edit mode: drag, change, remove, and send widgets between screens. "Edit" rather
    /// than "arrange" because arranging describes only the dragging part — and the same word is used
    /// throughout the code (SetEditing, BeginEditSession, EditModeAdorner) so the UI and the code can be
    /// searched for with the same term.</summary>
    [ObservableProperty]
    private bool _isEditingOnDesktop;

    partial void OnShowOnDesktopChanged(bool value)
    {
        if (!_initialized) return;

        _settings.Current.DesktopSurfaceEnabled = value;
        _settings.Save();

        if (value)
        {
            _surface.Show();
            _widgets.Populate();
        }
        else
        {
            // Turning the surface off mid-edit keeps the work: the user asked to hide the widgets, not to
            // throw away what they had just done to them.
            //
            // Hiding has to wait for the session to close, because closing it can ASK — a built-in preset
            // edited during the session puts up a question, and hiding the surface underneath it would
            // take the widgets away while the user was still deciding what to do with them. A property
            // callback cannot await, so the order is held inside a method that can.
            if (IsEditingOnDesktop) _ = StopEditingThenHide();
            else _surface.Hide();
        }
        Refresh();
    }

    /// <summary>Closes the edit session and only then hides the surface. Exists because the two cannot be
    /// written in order anywhere else: the caller is a property-changed callback, which returns void.</summary>
    private async Task StopEditingThenHide()
    {
        await StopEditing(save: true);
        _surface.Hide();
        Refresh();
    }

    /// <summary>Flashes a number on each monitor, like Windows' own Identify button — a momentary answer
    /// to "which screen is which", not a label left permanently on the desktop.</summary>
    [RelayCommand]
    private void IdentifyScreens() => _surface.IdentifyScreens();

    /// <summary>
    /// Takes the user to the desktop to add a widget to the chosen page: edit mode on it, with the edit bar's Add widget
    /// menu open — the same menu, starting from what is to be seen. Adding one means going to the desktop to place and
    /// dress it anyway, and the widget is made once something is chosen, not before.
    /// </summary>
    [RelayCommand]
    private void AddWidget()
    {
        // The surface first, because there has to be somewhere to put the widget; then the session, because
        // a widget added outside one would be written to disk immediately and Discard could not take it
        // back. Populate is idempotent, so turning the surface on twice is harmless.
        if (!ShowOnDesktop) ShowOnDesktop = true;

        EditPage();
        _widgets.OpenAddMenu();
    }

    /// <summary>The Home's Customize: its summary copied into a new window, and edit mode on it at once — the button
    /// promises editing, not a window. A session already open moves to it; the copy is made before, so Discard keeps
    /// it.</summary>
    public void CustomizeHome()
    {
        if (!ShowOnDesktop) ShowOnDesktop = true;
        (_chosenScreen, _chosenPage) = _widgets.CustomizeHome();
        Refresh();
        EditPage();
    }

    /// <summary>Edit mode on the chosen page: shown on its screen, whose pages the bar's tabs then are.</summary>
    [RelayCommand]
    private void EditPage()
    {
        StartEditing();
        if (_chosenScreen is null || !IsChosenConnected) return;
        _widgets.EditScreen(_chosenScreen);
        if (_chosenPage is not null) _widgets.ShowPage(_chosenPage);
    }

    /// <summary>
    /// Enters desktop edit mode and gets the app out of the way — you can't edit a desktop you can't see.
    /// The edit bar (owned by the widget service, for the session) is what brings it back, so minimizing
    /// can't strand the user.
    /// </summary>
    [RelayCommand]
    private void StartEditing()
    {
        if (!ShowOnDesktop || IsEditingOnDesktop) return;

        IsEditingOnDesktop = true;

        // The surfaces first: a window of pages loses its minimize box there, which is what keeps the sweep
        // below off it — its widgets are what is being edited.
        _surface.SetEditing(true);

        // Everything else out of the way, then our own window, then the edit bar. It is the only way
        // back out of edit mode, so it must not be standing when the screen is swept — and our own minimize
        // stays explicit rather than trusting the shell to have obliged.
        DesktopSurface.DesktopReveal.MinimizeAll();

        // Only if it has been opened: edit mode reached from the tray before that has no window to move, and
        // must not build one just to minimise it.
        if (_mainWindow.Window is { } window)
            window.WindowState = WindowState.Minimized;

        _widgets.BeginEditSession();

        // On the screen or window chosen here, however the session was opened — the tray's too. A window whose pages
        // were all deleted has no page to edit, and its first widget went to the primary screen, behind it.
        if (_chosenScreen is not null) _widgets.EditScreen(_chosenScreen);
    }

    /// <summary>Leaves edit mode, keeping the session's changes or throwing them away. Nothing was written
    /// while it was open, so this is the one moment either outcome is decided.</summary>
    private async Task StopEditing(bool save)
    {
        if (!IsEditingOnDesktop) return;

        // First, so that a number typed in the panel counts — as a change to ask about, and as one to save.
        _widgets.TakeTyped();

        // Asked only when there is something to lose. A confirmation that appears when nothing changed
        // teaches the user to dismiss it without reading, which is when it stops protecting anything.
        //
        // The buttons name the outcomes rather than saying Yes and No. "Discard" and "Keep editing" can be
        // read without the sentence above them, which matters most here: this is the one dialog in the app
        // where pressing the wrong button costs the user their work.
        if (!save && _widgets.HasUnsavedChanges &&
            !await Dialogs.Ask(
                "Discard changes",
                "Every change made since edit mode was entered will be thrown away.",
                yes: "Discard",
                no: "Keep editing"))
            return;

        // A locked preset cannot be written over, so changes made to one have nowhere to go unless the
        // user says where. Asked per preset, and only for the locked ones — a preset of their own is
        // simply saved, the way editing anything of your own works everywhere else.
        if (save)
            foreach (var locked in _widgets.LockedEdits)
                if (await Dialogs.Ask(
                        "Built-in preset",
                        $"“{locked.Name}” is a built-in preset and cannot be changed.",
                        yes: "Save as a copy",
                        no: "Put it back"))
                    _widgets.KeepAsNew(locked);

        IsEditingOnDesktop = false;
        _surface.SetEditing(false);
        _widgets.EndEditSession(save);
        _namedPage = null;
        Refresh();

        // Put back what entering edit mode swept aside. Wanting to see the desktop for twenty seconds is
        // not a reason to have to rebuild a whole workspace afterwards.
        DesktopSurface.DesktopReveal.RestoreAll();

        if (_mainWindow.Window is { } window)
        {
            window.WindowState = WindowState.Normal;
            window.Activate();
        }
    }
}
