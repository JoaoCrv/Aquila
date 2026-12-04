using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Aquila.Models;
using Microsoft.Extensions.Logging;

namespace Aquila.Services;

/// <summary>
/// Loads and saves the desktop's widgets: one file per page in <see cref="AquilaPaths.Pages"/> (docs/paginas-passo-1),
/// kept apart from <see cref="SettingsService"/> on purpose — these are documents a user makes, copies and shares, not
/// preferences.
///
/// Before pages it was one file, <c>widgets.json</c>. That file is read once, to make the first pages — a Default page
/// for each screen its widgets name — and then left exactly as it was: an older Aquila, reinstalled, still finds its
/// widgets there instead of seeding three new ones and writing over them. The folder existing is what says the move
/// was made.
///
/// Failures are never fatal: a page that cannot be read is left as it is and costs only itself, and a bad file can
/// never stop the app from starting.
/// </summary>
public sealed class DesktopLayoutService(ILogger<DesktopLayoutService> logger)
{
    private static readonly JsonSerializerOptions _json = new()
    {
        WriteIndented = true,
        // Enum names rather than numbers: the file stays readable and survives reordering of the enum.
        Converters = { new JsonStringEnumConverter() },
    };

    // A page is a document a user may open and edit by hand, so it is read the way a hand-written file deserves.
    private static readonly JsonDocumentOptions _parse = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>The page files this service read or wrote, so a save can delete the ones whose pages are gone —
    /// and only those: a file it could not read is never one of them.</summary>
    private HashSet<string> _known = [];

    /// <summary>The page files the last <see cref="LoadPages"/> could not read, left as they are.</summary>
    public IReadOnlyList<string> Unreadable { get; private set; } = [];

    /// <summary>
    /// Every page, one file at a time: a file that cannot be read is left exactly as it is and skipped, and the others
    /// load. Its name stays taken (<see cref="Taken"/>), so no new page is ever written over it.
    ///
    /// With no pages folder yet, the pages are made from widgets.json and written at once.
    /// </summary>
    public List<WidgetPage> LoadPages()
    {
        var unreadable = new List<string>();
        Unreadable = unreadable;
        if (!Directory.Exists(AquilaPaths.Pages)) return FirstPages();

        var pages = new List<WidgetPage>();
        foreach (var path in Directory.EnumerateFiles(AquilaPaths.Pages, "*.json").Order(StringComparer.OrdinalIgnoreCase))
        {
            var file = Path.GetFileName(path);
            try
            {
                pages.Add(ParsePage(File.ReadAllText(path), file, (raw, ex) =>
                    logger.LogWarning(ex, "A widget in {File} could not be read; it is kept as it is and written back: {Widget}", file, raw)));
            }
            catch (Exception ex)
            {
                unreadable.Add(file);
                logger.LogWarning(ex, "The page {File} could not be read; it is left as it is", file);
            }
        }

        _known = [.. pages.Select(p => p.File)];
        return pages;
    }

    /// <summary>
    /// The pages, the first time: widgets.json split into a Default page per screen, in the order the widgets had, and
    /// written at once, so the folder exists from then on. widgets.json is not touched. Nothing to move — no file, an
    /// empty one, one that cannot be read — makes no pages, and the caller seeds the starter set as it always has.
    /// </summary>
    private List<WidgetPage> FirstPages()
    {
        if (!File.Exists(AquilaPaths.Widgets)) return [];

        List<WidgetPage> pages;
        try
        {
            var (widgets, unread) = Parse(File.ReadAllText(AquilaPaths.Widgets), (raw, ex) =>
                logger.LogWarning(ex, "A widget could not be read; it is kept as it is and written back: {Widget}", raw));
            pages = FromLayout(widgets, unread);
        }
        catch (Exception ex)
        {
            // Left as it is — nothing will ever write over it now — so nothing needs copying aside.
            logger.LogWarning(ex, "widgets.json could not be read; starting without it, and it is left as it is");
            return [];
        }

        if (pages.Count > 0) SavePages(pages);
        return pages;
    }

    /// <summary>
    /// Writes every page, each to a file of its own: first to a temporary file that then takes the old one's place,
    /// so a failure halfway never leaves half a page. A page whose text has not changed is not written at all, which
    /// keeps a synchronised Documents folder quiet. The files of pages that are gone are deleted.
    /// </summary>
    public void SavePages(IReadOnlyList<WidgetPage> pages)
    {
        try { Directory.CreateDirectory(AquilaPaths.Pages); }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not create the pages folder; nothing was saved");
            return;
        }

        foreach (var page in pages)
        {
            var path = Path.Combine(AquilaPaths.Pages, page.File);
            try
            {
                var text = WritePage(page);
                if (File.Exists(path) && File.ReadAllText(path) == text) continue;

                File.WriteAllText(path + ".tmp", text);
                File.Move(path + ".tmp", path, overwrite: true);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to save the page {File}", page.File);
            }
        }

        foreach (var gone in _known.Except(pages.Select(p => p.File)))
        {
            try { File.Delete(Path.Combine(AquilaPaths.Pages, gone)); }
            catch (Exception ex) { logger.LogWarning(ex, "Could not delete the page {File}", gone); }
        }

        _known = [.. pages.Select(p => p.File)];
    }

    /// <summary>Whether a file of that name is already in the pages folder — read or not, so a page this build
    /// cannot read is never written over by a new one.</summary>
    public static bool Taken(string file) => File.Exists(Path.Combine(AquilaPaths.Pages, file));

    // --- Pure: no files, so the tests can hold each to its promise ---

    /// <summary>
    /// A page as its file holds it. Its widgets are read one at a time, as the layout always was: a widget this build
    /// cannot read costs only itself and is kept, as it arrived, to be written back (<see cref="WidgetPage.Unread"/>);
    /// so are the page's own fields this build does not know (<see cref="WidgetPage.Extra"/>). Throws when the text is
    /// not a page at all.
    ///
    /// Every widget takes the page's screen AND its file, as the page it belongs to. Without the file a widget belongs
    /// to no page, and the next save gave every one of them to whichever page its screen showed — all of a screen's
    /// pages drawn as one, then saved as one.
    /// </summary>
    public static WidgetPage ParsePage(string text, string file = "", Action<string, Exception>? skipped = null)
    {
        using var document = JsonDocument.Parse(text, _parse);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new JsonException("The page is not an object.");

        var page = new WidgetPage { File = file };
        foreach (var field in document.RootElement.EnumerateObject())
        {
            switch (field.Name)
            {
                case nameof(WidgetPage.Name):    page.Name = field.Value.GetString() ?? page.Name; break;
                case nameof(WidgetPage.Surface): page.Surface = field.Value.GetString() ?? string.Empty; break;
                case nameof(WidgetPage.Order):   page.Order = field.Value.GetInt32(); break;
                case nameof(WidgetPage.Pinned):  page.Pinned = field.Value.GetBoolean(); break;
                case nameof(WidgetPage.Widgets): (page.Widgets, page.Unread) = ParseWidgets(field.Value, skipped); break;
                default:                         page.Extra.Add((field.Name, field.Value.GetRawText())); break;
            }
        }

        foreach (var widget in page.Widgets)
        {
            widget.Surface = page.Surface;
            widget.Page = page.File;
        }
        return page;
    }

    /// <summary>
    /// The text a page is saved as: its fields, its widgets without a screen of their own (it is the page's), then the
    /// unread widgets and the unknown fields as they arrived. The file's name is not in it — it is the file.
    /// </summary>
    public static string WritePage(WidgetPage page)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString(nameof(WidgetPage.Name), page.Name);
            writer.WriteString(nameof(WidgetPage.Surface), page.Surface);
            writer.WriteNumber(nameof(WidgetPage.Order), page.Order);
            if (page.Pinned) writer.WriteBoolean(nameof(WidgetPage.Pinned), true);

            writer.WriteStartArray(nameof(WidgetPage.Widgets));
            foreach (var widget in page.Widgets)
            {
                var node = JsonSerializer.SerializeToNode(widget, _json)!.AsObject();
                node.Remove(nameof(DesktopWidgetDefinition.Surface));
                node.WriteTo(writer);
            }
            foreach (var raw in page.Unread) WriteRaw(writer, raw);
            writer.WriteEndArray();

            foreach (var (name, raw) in page.Extra)
            {
                writer.WritePropertyName(name);
                WriteRaw(writer, raw);
            }
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void WriteRaw(Utf8JsonWriter writer, string raw)
    {
        using var element = JsonDocument.Parse(raw, _parse);
        element.RootElement.WriteTo(writer);
    }

    /// <summary>
    /// The layout from before pages, as pages: a Default page for each screen its widgets name, in the order the
    /// widgets had. What could not be read goes, as it arrived, to the first page — it is not drawn either way, and is
    /// kept for a build that can.
    /// </summary>
    public static List<WidgetPage> FromLayout(List<DesktopWidgetDefinition> widgets, List<string> unread)
    {
        var pages = new List<WidgetPage>();
        Paginate(pages, widgets, _ => false);

        if (unread.Count > 0)
        {
            if (pages.Count == 0) pages.Add(new WidgetPage { File = FileNameFor(WidgetPage.DefaultName, _ => false) });
            pages[0].Unread = unread;
        }
        return pages;
    }

    /// <summary>
    /// Gives every widget to a page of its own screen, and fills each page's <see cref="WidgetPage.Widgets"/> in the
    /// order of <paramref name="widgets"/>. A widget stays on its page while the page is on its screen; one with no
    /// page, or whose screen has changed, goes to the page its screen shows — <paramref name="showing"/> names it by
    /// file, for a screen given as its surface — or else to the screen's first; a screen with none gets a Default page.
    /// A page with no screen (written by hand without one) takes its widgets'. <paramref name="taken"/> says which file
    /// names are used outside these pages.
    /// </summary>
    public static void Paginate(List<WidgetPage> pages, IEnumerable<DesktopWidgetDefinition> widgets, Func<string, bool> taken,
        Func<string, string?>? showing = null)
    {
        foreach (var page in pages) page.Widgets = [];

        foreach (var widget in widgets)
        {
            var page = pages.Find(p => p.File == widget.Page);
            if (page is not null && page.Surface.Length == 0) page.Surface = widget.Surface;

            if (page is null || page.Surface != widget.Surface)
            {
                var own = pages.Where(p => p.Surface == widget.Surface).OrderBy(p => p.Order).ToList();
                var shown = showing?.Invoke(widget.Surface);
                page = own.Find(p => p.File == shown) ?? own.FirstOrDefault();
                if (page is null)
                {
                    page = new WidgetPage
                    {
                        Surface = widget.Surface,
                        File = FileNameFor(WidgetPage.DefaultName, name => taken(name) || pages.Exists(p => p.File == name)),
                    };
                    pages.Add(page);
                }
                widget.Page = page.File;
            }

            page.Widgets.Add(widget);
        }
    }

    /// <summary>
    /// The page each surface shows, as key → page file: the one <paramref name="remembered"/> names, if it is still
    /// the surface's, else its first. <paramref name="screens"/> are the surfaces here — connected screens and open
    /// page windows. The pages of one that is not here are shown nowhere — unless no screen here has a page of its own
    /// (a monitor swapped, a cable moved, and the screen's key with it), when the primary shows the screens' pages
    /// rather than leave the desktop empty. Never a window's: a window closed is closed, not lost.
    /// </summary>
    public static Dictionary<string, string> Shown(IReadOnlyList<WidgetPage> pages, IReadOnlyCollection<string> screens,
        string primary, Func<string, string?> remembered)
    {
        var desktop = pages.Where(p => !WidgetSurface.IsWindow(p.Surface)).ToList();
        var noneHere = !desktop.Exists(p => WidgetSurface.KeyOf(p.Surface) is { } key && screens.Contains(key));

        var shown = new Dictionary<string, string>();
        foreach (var screen in screens)
        {
            var own = pages.Where(p => WidgetSurface.KeyOf(p.Surface) == screen).ToList();
            if (own.Count == 0 && noneHere && screen == primary) own = desktop;

            var page = own.Find(p => p.File == remembered(screen)) ?? own.OrderBy(p => p.Order).FirstOrDefault();
            if (page is not null) shown[screen] = page.File;
        }
        return shown;
    }

    /// <summary>The page after <paramref name="current"/> among one screen's own <paramref name="pages"/>, by their
    /// order and round again — or none, with fewer than two. A screen showing a page not among them starts at its
    /// first.</summary>
    public static string? NextPage(IReadOnlyList<WidgetPage> pages, string? current)
    {
        if (pages.Count < 2) return null;

        var ordered = pages.OrderBy(p => p.Order).ToList();
        return ordered[(ordered.FindIndex(p => p.File == current) + 1) % ordered.Count].File;
    }

    /// <summary>Names Windows keeps for devices, which no file may take, whatever its extension.</summary>
    private static readonly HashSet<string> Reserved =
    [
        "con", "prn", "aux", "nul",
        "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
        "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9",
    ];

    /// <summary>
    /// The file a page of that name is saved as: lower case, letters and digits, a hyphen for anything else
    /// ("Default page" → <c>default-page.json</c>), and a number after it while that name is taken
    /// (<c>default-page-2.json</c>).
    /// </summary>
    public static string FileNameFor(string name, Func<string, bool> taken)
    {
        var slug = new StringBuilder();
        foreach (var c in name.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c)) slug.Append(c);
            else if (slug.Length > 0 && slug[^1] != '-') slug.Append('-');
        }

        var stem = slug.ToString().TrimEnd('-');
        if (stem.Length == 0) stem = "page";
        if (Reserved.Contains(stem)) stem += "-page";

        var file = stem + ".json";
        for (var n = 2; taken(file); n++) file = $"{stem}-{n}.json";
        return file;
    }

    /// <summary>
    /// The widgets the layout from before pages (<c>widgets.json</c>) holds, and — whole, as their raw JSON — the ones
    /// this build cannot read. Throws when the text is not a layout at all.
    /// </summary>
    public static (List<DesktopWidgetDefinition> Widgets, List<string> Unread) Parse(string text,
        Action<string, Exception>? skipped = null)
    {
        using var document = JsonDocument.Parse(text, _parse);
        return ParseWidgets(document.RootElement, skipped);
    }

    /// <summary>
    /// A list of widgets, one at a time.
    ///
    /// Deliberately not a single <c>Deserialize&lt;List&lt;...&gt;&gt;</c>. That throws on the first element it cannot
    /// read and takes the whole list with it, so one widget naming a kind this build no longer has costs the user every
    /// widget they own — which is exactly what happened when the Words kind became Text. Read element by element, an
    /// unreadable widget costs only itself.
    ///
    /// And what it cannot read it KEEPS, as it arrived, to be written back on every save — the presets' rule of loading
    /// as far as understood. Dropped instead, the next save erased it: an older Aquila meeting a newer layout destroyed
    /// every widget of a kind it did not know (it happened in the 2.3.0 rehearsals — five widgets gone).
    /// </summary>
    private static (List<DesktopWidgetDefinition> Widgets, List<string> Unread) ParseWidgets(JsonElement list,
        Action<string, Exception>? skipped)
    {
        if (list.ValueKind != JsonValueKind.Array)
            throw new JsonException("The widgets are not a list.");

        var widgets = new List<DesktopWidgetDefinition>();
        var unread = new List<string>();

        foreach (var element in list.EnumerateArray())
        {
            try
            {
                if (element.Deserialize<DesktopWidgetDefinition>(_json) is { } widget)
                    widgets.Add(Migrate(widget, element));
            }
            catch (Exception ex)
            {
                var raw = element.GetRawText();
                unread.Add(raw);
                skipped?.Invoke(raw, ex);
            }
        }

        return (widgets, unread);
    }

    /// <summary>
    /// Fills in what an older layout spelled differently.
    ///
    /// Read from the raw JSON rather than from the definition, because that is the only place the old names
    /// still exist — the model has no SensorIdentifier or ScreenKey to migrate FROM, which is exactly why
    /// this cannot live with the other one-time fix-ups in SettingsService.
    ///
    /// Guarded on the NEW field being empty rather than on the old one being present, so a widget that has
    /// since been given a reading is never overwritten by the one it was pinned from.
    ///
    /// Not migrated: the old AccentKey. Those named a hardware colour — Aquila.Cpu — in a scheme where a
    /// series now names a ramp and follows its own reading. There is no honest mapping, and the default
    /// (follow the reading in the preset's primary ramp) is what the widget would have been given today.
    /// </summary>
    private static DesktopWidgetDefinition Migrate(DesktopWidgetDefinition widget, JsonElement element)
    {
        if (widget.Series.Count == 0 &&
            element.TryGetProperty("SensorIdentifier", out var sensor) &&
            sensor.GetString() is { Length: > 0 } identifier)
            widget.Series = [new WidgetSeries { SensorIdentifier = identifier }];

        if (string.IsNullOrWhiteSpace(widget.Surface) &&
            element.TryGetProperty("ScreenKey", out var screen) &&
            screen.GetString() is { Length: > 0 } key)
            widget.Surface = WidgetSurface.Screen(key);

        // The sparkline became the Chart (docs/widget-grafico): the same size of reference, and its one number moved
        // from the chart's corner to the title — or nowhere, if it had been turned off. Once: saved, it is a Chart.
        if (widget.Kind == DesktopWidgetKind.MiniSparkline)
        {
            widget.Kind = DesktopWidgetKind.Chart;
            widget.ReadingsAt = widget.ShowValue ? ReadingPlace.Title : ReadingPlace.None;
        }

        // The meter became the Bars (docs/widget-barras): the same size of reference, one bar lying down with its number
        // beside it, as every built-in preset drew it — or none, if it had been turned off. Its limits stay as they
        // were. Once: saved, it is Bars.
        if (widget.Kind == DesktopWidgetKind.SensorMeter)
        {
            widget.Kind = DesktopWidgetKind.BarChart;
            widget.BarDirection = BarDirection.Horizontal;
        }

        // Bars that never said where their numbers go — a meter, just above, or Bars from before the Bars widget — wrote
        // them beside each bar, unless they were turned off. Read from the file, not the field: a layout saying "None"
        // has chosen it.
        if (widget.Kind is DesktopWidgetKind.BarChart or DesktopWidgetKind.Bars &&
            !element.TryGetProperty(nameof(DesktopWidgetDefinition.ReadingsAt), out _))
            widget.ReadingsAt = widget.ShowValue ? ReadingPlace.Beside : ReadingPlace.None;

        return widget;
    }

    /// <summary>The pages as text — each page's own fields, and the page each widget is on — to tell two moments of an
    /// edit session apart, as <see cref="Serialize"/> does for the widgets themselves.</summary>
    public static string Fingerprint(IEnumerable<WidgetPage> pages, IEnumerable<DesktopWidgetDefinition> widgets) =>
        string.Join("\n", pages.OrderBy(p => p.File, StringComparer.Ordinal)
            .Select(p => $"{p.File}|{p.Name}|{p.Surface}|{p.Order}|{p.Pinned}"))
        + "\n" + string.Join("|", widgets.Select(w => w.Page));

    /// <summary>
    /// The widgets as text, the way they are serialized. Exposed so "has anything changed?" can be answered by
    /// comparing two moments as text — anything this serializer ignores is, by definition, not a change worth
    /// prompting about, and no hand-written comparison can drift away from it.
    /// </summary>
    public static string Serialize(IEnumerable<DesktopWidgetDefinition> widgets) =>
        JsonSerializer.Serialize(widgets, _json);
}
