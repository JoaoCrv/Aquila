using System.Collections.ObjectModel;
using Aquila.Models;
using Aquila.Services;
using Aquila.Services.EditMode;
using CommunityToolkit.Mvvm.ComponentModel;
using Wpf.Ui.Controls;

namespace Aquila.ViewModels.Windows;

/// <summary>One widget in the edit bar's list. <paramref name="Aside"/> is its kind, or how many widgets cover it
/// when any do — the one thing about a widget the desktop cannot show. <paramref name="Inside"/> when it is listed
/// in its folder, under it.</summary>
public sealed record WidgetRow(DesktopWidgetDefinition Definition, string Title, string Aside, SymbolRegular Icon,
    string? Problem, string Highlight, bool Inside)
{
    public bool HasProblem => Problem is not null;
}

/// <summary>A folder in the edit bar's list, with its widgets front to back; listed under it while it is open.
/// </summary>
public sealed record FolderRow(string Name, IReadOnlyList<DesktopWidgetDefinition> Members, bool Open)
{
    public string Aside => Members.Count == 1 ? "1 widget" : $"{Members.Count} widgets";
}

/// <summary>A heading of the edit bar's list and what is under it — widget and folder rows: the widgets that need
/// attention, then one per screen. <paramref name="Count"/> counts widgets.</summary>
public sealed record WidgetSection(string Header, int Count, bool First, IReadOnlyList<object> Rows);

/// <summary>
/// The edit bar: what is true of the whole session rather than of one widget — the widgets there are, the state
/// they are previewed in, whether anything would be lost — and the session's ways in and out.
///
/// It works the service directly rather than through events: the bar exists only inside a session the service
/// owns, and every action here is one of its own.
/// </summary>
public sealed partial class EditBarViewModel(DesktopWidgetService widgets, SettingsService settings) : ObservableObject
{
    /// <summary>The first-time tip under the bar: the three gestures nothing on screen announces. Until it is closed
    /// or a widget is first selected, and never again after that.</summary>
    [ObservableProperty] private bool _showsTip = !settings.Current.EditTipSeen;

    public void TipSeen()
    {
        if (!ShowsTip) return;

        ShowsTip = false;
        settings.Current.EditTipSeen = true;
        settings.Save();
    }

    /// <summary>The list as it stands, filtered by <see cref="Search"/>; rebuilt each time the menu opens, since
    /// widgets move, change kind and get covered while it is shut.</summary>
    public ObservableCollection<WidgetSection> Sections { get; } = [];

    [ObservableProperty] private string _search = string.Empty;
    partial void OnSearchChanged(string value) => FillSections();

    [ObservableProperty] private int _widgetCount;
    [ObservableProperty] private bool _needsAttention;
    [ObservableProperty] private string _widgetsTip = string.Empty;

    /// <summary>Whether discarding would lose anything — what the Discard question is still decided by.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private bool _hasChanges;

    /// <summary>The steps there are to undo: the count of unsaved changes. Undone to the start, there are none.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private int _steps;

    [ObservableProperty] private bool _canUndo;
    [ObservableProperty] private bool _canRedo;

    /// <summary>"3 unsaved changes"; "Unsaved changes" when they are older than the steps kept; "No changes yet".
    /// </summary>
    public string StatusText =>
        Steps > 0 ? (Steps == 1 ? "1 unsaved change" : $"{Steps} unsaved changes")
        : HasChanges ? "Unsaved changes"
        : "No changes yet";

    public void Undo() => widgets.Undo();
    public void Redo() => widgets.Redo();

    /// <summary>The state every widget is drawn in, or null for what the sensors read — Live. The bar's, because
    /// it paints the whole desktop, not the widget the panel is about.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewName), nameof(IsPreviewing))]
    private string? _previewRole;

    partial void OnPreviewRoleChanged(string? value) => DesktopWidgetService.PreviewRole(value);

    public string PreviewName => PreviewRole ?? "Live";
    public bool IsPreviewing => PreviewRole is not null;

    // --- The pages of the screen being edited (docs/paginas-passo-1, phase 3) ---

    /// <summary>The tabs: the pages of the screen being edited, in order, the one on show checked.</summary>
    public ObservableCollection<DesktopWidgetService.PageTab> Pages { get; } = [];

    /// <summary>Tabs only with a page to switch to: with one, the bar shows only "+", almost as it was before pages.
    /// </summary>
    [ObservableProperty] private bool _hasManyPages;

    /// <summary>Which screen's pages the tabs are — said, and changeable, only while there is more than one.</summary>
    [ObservableProperty] private bool _hasManyScreens;
    [ObservableProperty] private string _screenName = string.Empty;

    public IReadOnlyList<ScreenChoice> Screens() => widgets.Screens();
    public void EditScreen(ScreenChoice screen) => widgets.EditScreen(screen.Key);
    public void IdentifyScreen(ScreenChoice? screen) => widgets.IdentifyScreen(screen?.Key);

    public void ShowPage(DesktopWidgetService.PageTab page) => widgets.ShowPage(page.File);
    public void AddPage() => widgets.AddPage();
    public void RenamePage(DesktopWidgetService.PageTab page, string name) => widgets.RenamePage(page.File, name);
    public void DuplicatePage(DesktopWidgetService.PageTab page)
    {
        if (widgets.DuplicatePage(page.File) is { } copy) widgets.ShowPage(copy);
    }
    public void MovePage(DesktopWidgetService.PageTab page, int step) => widgets.MovePage(page.File, step);
    public Task DeletePage(DesktopWidgetService.PageTab page) => widgets.DeletePage(page.File);

    /// <summary>Asked again after every change the session makes; cheap enough, and coalesced by the caller.
    /// </summary>
    public void Refresh()
    {
        // Filled again only when they differ, so a tab's open menu is not pulled from under the pointer.
        var tabs = widgets.PageTabs();
        if (!tabs.SequenceEqual(Pages))
        {
            Pages.Clear();
            foreach (var tab in tabs) Pages.Add(tab);
        }
        HasManyPages = tabs.Count > 1;
        HasManyScreens = widgets.Screens().Count > 1;
        ScreenName = widgets.EditedScreenName;

        var places = widgets.Places();
        var attention = places.Count(p => p.Summary.HasProblem);

        WidgetCount = places.Count;
        NeedsAttention = attention > 0;
        WidgetsTip = attention > 0
            ? $"{Plural(places.Count, "widget")}, {attention} {(attention == 1 ? "needs" : "need")} attention"
            : Plural(places.Count, "widget");
        HasChanges = widgets.HasUnsavedChanges || widgets.UndoSteps > 0;
        Steps = widgets.UndoSteps;
        CanUndo = widgets.CanUndo;
        CanRedo = widgets.CanRedo;
    }

    /// <summary>
    /// Fills the list: first what needs attention, then each screen's widgets from the front to the back — the
    /// order the canvas draws them, which makes the list the way to reach a widget hidden behind another. A folder
    /// stands where its frontmost widget does, its widgets under it (<see cref="Folders.Listed"/>). A widget that
    /// needs attention is listed there alone, so the screens count what can be seen.
    /// </summary>
    public void FillSections()
    {
        Sections.Clear();
        var places = widgets.Places();
        var search = Search.Trim();

        bool Found(string text) => text.Contains(search, StringComparison.CurrentCultureIgnoreCase);
        bool Shown(WidgetPlace place) => search.Length == 0 || Found(place.Summary.Title)
            || Found(WidgetCatalog.For(place.Summary.Definition.Kind).Name);

        var attention = places.Where(p => p.Summary.HasProblem && Shown(p)).ToList();
        if (attention.Count > 0)
            Add("Needs attention", attention.Count, [.. attention.Select(p => Row(p, p.Summary.Kind, 0, inside: false))]);

        foreach (var screen in places.Where(p => !p.Summary.HasProblem)
                     .GroupBy(p => p.Screen ?? "Not on a screen")
                     .OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var onIt = screen.ToList();
            var boxes = onIt.Select(p => p.Box).ToList();
            var layers = onIt.Select(p => p.Summary.Definition.ZIndex).ToList();
            var front = Layers.FrontToBack(layers);

            var rows = new List<object>();
            var count = 0;
            foreach (var (folder, at) in Folders.Listed([.. front.Select(i => onIt[i].Summary.Definition.Group)]))
            {
                var members = at.Select(k => front[k]).ToList();
                var shown = members.Where(i => Shown(onIt[i]) || (folder.Length > 0 && Found(folder))).ToList();
                if (shown.Count == 0) continue;
                count += shown.Count;

                if (folder.Length > 0)
                {
                    // A search opens every folder, so what it found can be seen.
                    var definitions = members.Select(i => onIt[i].Summary.Definition).ToList();
                    var open = search.Length > 0 || !_shut.Contains(FolderKey(definitions[0].Page, folder));
                    rows.Add(new FolderRow(folder, definitions, open));
                    if (!open) continue;
                }

                rows.AddRange(shown.Select(i =>
                {
                    var behind = Layers.Behind(boxes, layers, i);
                    return Row(onIt[i], behind > 0 ? $"Behind {Plural(behind, "widget")}" : onIt[i].Summary.Kind, behind,
                        inside: folder.Length > 0);
                }));
            }
            Add(screen.Key, count, rows);
        }

        void Add(string header, int count, List<object> rows)
        {
            if (rows.Count > 0) Sections.Add(new WidgetSection(header, count, Sections.Count == 0, rows));
        }
    }

    private static WidgetRow Row(WidgetPlace place, string aside, int behind, bool inside)
    {
        var summary = place.Summary;
        var highlight = behind > 0 ? $"{summary.Title} · behind {Plural(behind, "widget")}" : summary.Title;
        var icon = summary.HasProblem ? SymbolRegular.Warning24 : WidgetCatalog.For(summary.Definition.Kind).Icon;
        return new WidgetRow(summary.Definition, summary.Title, aside, icon, summary.Problem, highlight, inside);
    }

    private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

    /// <summary>The folders closed in the list, by page and name — for the session, as the list is.</summary>
    private readonly HashSet<string> _shut = [];

    private static string FolderKey(string page, string folder) => $"{page}\n{folder}";

    public void Toggle(FolderRow folder)
    {
        var key = FolderKey(folder.Members[0].Page, folder.Name);
        if (!_shut.Remove(key)) _shut.Add(key);
        FillSections();
    }

    /// <summary>A row clicked: its widget chosen, or every widget of its folder.</summary>
    public void Select(object row)
    {
        if (row is WidgetRow widget) widgets.Select(widget.Definition);
        else if (row is FolderRow folder) widgets.SelectTogether(folder.Members);
    }

    /// <summary>A row pointed at: its widget found on the desktop, or every widget of its folder; none for null.
    /// </summary>
    public void Highlight(object? row)
    {
        if (row is WidgetRow widget) widgets.Highlight([widget.Definition], widget.Highlight);
        else if (row is FolderRow folder) widgets.Highlight(folder.Members, $"{folder.Name} · {folder.Aside}");
        else widgets.Highlight([], string.Empty);
    }

    /// <summary>The kinds that read nothing — Text, Clock, Backdrop — made straight from a tile in the Add menu.
    /// Asked of the catalogue, so a kind added there that reads nothing arrives here too; a plate last, as it is
    /// the one made to go behind the others.</summary>
    public IReadOnlyList<WidgetKindInfo> Unread { get; } =
        [.. WidgetCatalog.Listed.Where(kind => !kind.NeedsReading).OrderBy(kind => kind.SitsBehind)];

    /// <summary>What a widget can be made from: every sensor, then the lists.</summary>
    public IReadOnlyList<SensorOption> Readings() => widgets.AddableReadings();

    /// <summary>The kind a reading starts as: a list as a List, a set as bars — a bar for each member, the most a kind
    /// draws — and a sensor by <see cref="WidgetCatalog.SuggestFor"/>.</summary>
    private static WidgetKindInfo KindFor(SensorOption reading) =>
        reading.Sensor is { } sensor ? WidgetCatalog.SuggestFor(sensor)
        : WidgetCatalog.For(reading.IsSet ? DesktopWidgetKind.BarChart : DesktopWidgetKind.List);

    /// <summary>Written beside each row of the Add menu: the kind it would start as.</summary>
    public string Starts(SensorOption reading) => KindFor(reading).Name;

    /// <summary>A list is offered as what it shows — "Top applications by CPU" — rather than by its bare name.
    /// </summary>
    public string LabelOf(SensorOption reading) =>
        reading.IsList ? $"Top applications by {By(reading)}" : reading.Name;

    /// <summary>"CPU", "memory", "I/O": a list's name in a sentence — lowered, unless it is an abbreviation.</summary>
    private static string By(SensorOption list) =>
        list.Name.Any(char.IsLower) ? list.Name.ToLowerInvariant() : list.Name;

    /// <summary>A widget made from a reading: the kind it starts as, titled after it — a list "Top CPU".</summary>
    public void Create(SensorOption reading) =>
        widgets.AddWidget(KindFor(reading), reading,
            reading.IsList ? $"Top {By(reading)}" : reading.IsSet ? reading.Title : reading.Name);

    /// <summary>A widget of a kind that reads nothing, untitled.</summary>
    public void Create(WidgetKindInfo kind) => widgets.AddWidget(kind, null, string.Empty);

    public void Finish(bool save) => widgets.Finish(save);
}
