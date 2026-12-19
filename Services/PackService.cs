using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Aquila.Models;
using Aquila.Models.Nodes;

namespace Aquila.Services;

/// <summary>
/// Shares what the user made, as files (docs/partilha-paginas, #28): a page, a card (one folder of a page) or a preset,
/// each as a pack — a zip laid out as <c>Documents\Aquila</c> is (<c>pages\</c>, <c>cards\</c>, <c>presets\</c>,
/// <c>assets\</c>) with a <c>manifest.json</c>, so whoever prefers can unzip it by hand. One place for the whole format:
/// what goes in, the readings written so another machine finds them (<see cref="PortableReading"/>), the presets and
/// the pictures a page needs.
///
/// A card is a page holding one folder's widgets, from the card's corner; the zip's folder says how it comes in.
/// </summary>
public sealed class PackService(PresetService presets, AquilaService aquila)
{
    /// <summary>The pack's own format, in its manifest: raised as a page's is, when something changes meaning.</summary>
    public const int CurrentFormat = 1;

    public sealed record Entry(string Path, byte[] Bytes);

    /// <summary>What every save and open dialog offers.</summary>
    public const string Filter = "Aquila pack (*.zip)|*.zip";

    /// <summary>The file a pack of that name is offered as: the name itself, any character a file name cannot hold made a
    /// hyphen ("CPU / GPU" → <c>CPU - GPU.zip</c>).</summary>
    public static string FileNameFor(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var stem = string.Concat(name.Select(c => bad.Contains(c) ? '-' : c)).Trim().TrimEnd('.');
        return (stem.Length == 0 ? "pack" : stem) + ".zip";
    }

    public void ExportPage(WidgetPage page, IEnumerable<DesktopWidgetDefinition> widgets, string path) =>
        Write(path, page.Name, PageEntries(page, widgets, aquila.State.Hardware, Preset, Picture));

    public void ExportCard(string folder, IEnumerable<DesktopWidgetDefinition> widgets, string path) =>
        Write(path, folder, CardEntries(folder, widgets, aquila.State.Hardware, Preset, Picture));

    /// <summary>The LIVE preset, so one edited this session exports what is on screen — the only reading of Export that
    /// is not a trap. A built-in arrives elsewhere as an ordinary preset, which is what it is there.</summary>
    public void ExportPreset(Preset preset, string path) =>
        Write(path, preset.Name, [PresetEntry(preset)]);

    // --- Coming in ---

    /// <summary>What every open dialog offers: a pack, or a preset exported before packs existed.</summary>
    public const string OpenFilter = "Aquila pack or preset (*.zip;*.json)|*.zip;*.json";

    /// <summary>A pack as read and checked, before anything is written: its pages and cards as they came, its presets as
    /// text with the name of their file, its pictures by name.</summary>
    public sealed record Pack(string Name, bool Newer, IReadOnlyList<WidgetPage> Pages, IReadOnlyList<WidgetPage> Cards,
        IReadOnlyList<(string Name, string Text)> Presets, IReadOnlyDictionary<string, byte[]> Pictures);

    /// <summary>What came in, ready to be placed: pages and cards reading this machine's sensors and wearing what the
    /// pack brought, under the names those got here.</summary>
    public sealed record Arrived(IReadOnlyList<WidgetPage> Pages, IReadOnlyList<WidgetPage> Cards,
        IReadOnlyList<Preset> Presets, bool Newer);

    /// <summary>The most a pack may hold, counted as it unpacks — never the sizes the zip declares, since a small zip
    /// can unpack to gigabytes.</summary>
    public const int MostEntries = 200;
    public const long MostText = 2L << 20, MostPicture = 20L << 20, MostInAll = 50L << 20;

    /// <summary>A pack from a file — or a lone preset exported before packs, as a pack of one. Null when it is neither,
    /// or holds more than a pack may.</summary>
    public Pack? Read(string path)
    {
        try
        {
            var stem = Path.GetFileNameWithoutExtension(path);
            if (!Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
            {
                using var file = File.OpenRead(path);
                return Read(file, stem);
            }
            return new FileInfo(path).Length > MostText ? null
                : new Pack(stem, false, [], [], [(stem, File.ReadAllText(path))], new Dictionary<string, byte[]>());
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// A pack from a zip, by the rules of docs/paginas-visao: only the four folders and only their own kind of file —
    /// <c>.json</c> under pages, cards and presets, a picture under assets — each named by a bare file name, so nothing
    /// can be written outside them; everything else ignored, executables included; a page or a preset that does not
    /// read is left out, never thrown. Null when nothing in it reads, or when it holds more than a pack may.
    /// </summary>
    public static Pack? Read(Stream stream, string name)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Count > MostEntries) return null;

        var (pages, cards, texts, pictures) = (new List<WidgetPage>(), new List<WidgetPage>(), new List<(string, string)>(),
            new Dictionary<string, byte[]>());
        var newer = false;
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            var parts = entry.FullName.Replace('\\', '/').Split('/');
            var manifest = parts is ["manifest.json"];
            if (!manifest && (parts.Length != 2 || !Allowed(parts[0], parts[1]))) continue;

            var bytes = Bounded(entry, parts[0] == "assets" ? MostPicture : MostText);
            if (bytes is null || (total += bytes.Length) > MostInAll) return null;
            if (parts[0] == "assets") { pictures[parts[1]] = bytes; continue; }

            var text = Decode(bytes);
            try
            {
                if (manifest)
                {
                    using var document = JsonDocument.Parse(text);
                    var root = document.RootElement;
                    if (root.TryGetProperty("name", out var named) && named.GetString() is { Length: > 0 } given) name = given;
                    if (root.TryGetProperty("format", out var format)) newer |= format.GetInt32() > CurrentFormat;
                }
                else if (parts[0] == "presets") texts.Add((Path.GetFileNameWithoutExtension(parts[1]), text));
                else
                {
                    var page = DesktopLayoutService.ParsePage(text, parts[1]);
                    newer |= page.Format > WidgetPage.CurrentFormat;
                    (parts[0] == "pages" ? pages : cards).Add(page);
                }
            }
            catch (Exception)
            {
                // A file somebody else wrote: one that does not read is left out, and the rest still come in.
            }
        }
        return pages.Count + cards.Count + texts.Count == 0 ? null : new Pack(name, newer, pages, cards, texts, pictures);
    }

    private static bool Allowed(string folder, string name) => folder switch
    {
        "pages" or "cards" or "presets" => name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            && name == Path.GetFileName(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
            && !AquilaPaths.IsDevice(name),
        "assets" => Pictures.IsName(name),
        _ => false,
    };

    /// <summary>An entry's bytes, or null past the most it may hold — counted as it unpacks.</summary>
    private static byte[]? Bounded(ZipArchiveEntry entry, long most)
    {
        using var source = entry.Open();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        for (int read; (read = source.Read(chunk)) > 0;)
        {
            if (buffer.Length + read > most) return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private static string Decode(byte[] bytes) =>
        new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true).ReadToEnd();

    /// <summary>
    /// Brings a pack in: its presets the way an import always has — never over one you have; a taken id gets a free one
    /// — written at once outside an edit session and kept with the session inside one; its pictures into assets, never
    /// over another; and its pages and cards pointed at the names those got and at this machine's sensors. Placing the
    /// pages and cards is the caller's.
    /// </summary>
    public Arrived Import(Pack pack, bool inSession)
    {
        var (arrived, ids, newer) = ImportPresets(pack);
        if (!inSession) presets.Commit();

        var names = pack.Pictures.ToDictionary(p => p.Key, p => Pictures.Bring(p.Key, p.Value));
        var hardware = aquila.State.Hardware;
        return new([.. pack.Pages.Select(p => Arrive(p, hardware, ids, names))],
            [.. pack.Cards.Select(c => Arrive(c, hardware, ids, names))], arrived, pack.Newer || newer);
    }

    /// <summary>A pack's presets alone, into the session — the editor's Import — with the id each asked for and the one
    /// it got.</summary>
    public (IReadOnlyList<Preset> Presets, Dictionary<string, string> Ids, bool Newer) ImportPresets(Pack pack)
    {
        var (arrived, ids, newer) = (new List<Preset>(), new Dictionary<string, string>(), false);
        foreach (var (name, text) in pack.Presets)
        {
            if (presets.Import(text, name, out var later, out var asked) is not { } preset) continue;
            arrived.Add(preset);
            if (asked.Length > 0) ids[asked] = preset.Id;
            newer |= later;
        }
        return (arrived, ids, newer);
    }

    /// <summary>How many of the pack's readings this machine does not have — said before anything is written.</summary>
    public int Missing(Pack pack) => Missing(pack, aquila.State);

    public static int Missing(Pack pack, AquilaState state) =>
        pack.Pages.Concat(pack.Cards).SelectMany(p => p.Widgets).SelectMany(w => w.Series)
            .Select(s => s.SensorIdentifier).Where(id => !string.IsNullOrEmpty(id))
            .Count(id => PortableReading.Resolve(id, state.Hardware) is not { } here
                || (ReadingSets.IsSet(here) ? ReadingSets.Members(state.Hardware, here).Count == 0
                    : state.Processes.Find(here) is null && SensorCatalog.FindByIdentifier(state.Hardware, here) is null));

    /// <summary>A page or card pointed at what it arrived to: the presets and pictures under the names they got here,
    /// each reading at this machine's sensor — or kept as it came, so its widget waits for it.</summary>
    public static WidgetPage Arrive(WidgetPage page, HardwareNode hardware, IReadOnlyDictionary<string, string> presets,
        IReadOnlyDictionary<string, string> pictures)
    {
        foreach (var widget in page.Widgets)
        {
            if (presets.TryGetValue(widget.Preset, out var id)) widget.Preset = id;
            if (pictures.TryGetValue(widget.Image, out var picture)) widget.Image = picture;
            foreach (var series in widget.Series)
                series.SensorIdentifier = PortableReading.Resolve(series.SensorIdentifier, hardware) ?? series.SensorIdentifier;
        }
        return page;
    }

    /// <summary>Widgets shrunk alike until they fit the room, measured from its corner; never grown. A widget's text
    /// grows with it, so shrinking all of them alike keeps the look — the starter page's rule.</summary>
    public static void Fit(IReadOnlyList<DesktopWidgetDefinition> widgets, System.Windows.Size room)
    {
        if (widgets.Count == 0) return;
        var scale = Math.Min(room.Width / widgets.Max(w => w.X + w.Width), room.Height / widgets.Max(w => w.Y + w.Height));
        if (!(scale > 0 && scale < 1)) return;
        foreach (var widget in widgets)
            (widget.X, widget.Y, widget.Width, widget.Height) =
                (widget.X * scale, widget.Y * scale, widget.Width * scale, widget.Height * scale);
    }

    // --- What goes in: pure, so the tests hold it to its rules ---

    /// <summary>A page, as another machine reads it: no screen (it is the importer's), first among its pages, its
    /// readings portable; and the presets and pictures it wears.</summary>
    public static IReadOnlyList<Entry> PageEntries(WidgetPage page, IEnumerable<DesktopWidgetDefinition> widgets,
        HardwareNode hardware, Func<string, Preset?> preset, Func<string, byte[]?> picture)
    {
        var shared = page.Copy();
        (shared.Surface, shared.Order, shared.Widgets) = ("", 0, [.. widgets.Select(w => Portable(w, hardware))]);
        return [new($"pages/{page.File}", Text(DesktopLayoutService.WritePage(shared))), .. Worn(shared.Widgets, preset, picture)];
    }

    /// <summary>A folder, as a page of its own named after it, its widgets measured from the card's corner — it lands
    /// wherever there is room on the page it joins.</summary>
    public static IReadOnlyList<Entry> CardEntries(string folder, IEnumerable<DesktopWidgetDefinition> widgets,
        HardwareNode hardware, Func<string, Preset?> preset, Func<string, byte[]?> picture)
    {
        var members = widgets.Select(w => Portable(w, hardware)).ToList();
        if (members.Count > 0)
        {
            var (left, top) = (members.Min(w => w.X), members.Min(w => w.Y));
            foreach (var member in members) (member.X, member.Y) = (member.X - left, member.Y - top);
        }
        var card = new WidgetPage { Name = folder, Widgets = members };
        var file = DesktopLayoutService.FileNameFor(folder, _ => false);
        return [new($"cards/{file}", Text(DesktopLayoutService.WritePage(card))), .. Worn(members, preset, picture)];
    }

    /// <summary>A copy of the widget whose readings another machine can find; the widget itself is not touched.</summary>
    private static DesktopWidgetDefinition Portable(DesktopWidgetDefinition widget, HardwareNode hardware)
    {
        var copy = widget.Clone();
        foreach (var series in copy.Series)
            series.SensorIdentifier = PortableReading.Of(series.SensorIdentifier, hardware);
        return copy;
    }

    /// <summary>The presets the widgets wear that another machine would not have — every one that is not a built-in
    /// as shipped, a built-in the user changed included — and the pictures their Backdrops show.</summary>
    private static IEnumerable<Entry> Worn(IReadOnlyList<DesktopWidgetDefinition> widgets, Func<string, Preset?> preset,
        Func<string, byte[]?> picture)
    {
        foreach (var id in widgets.Select(w => w.Preset).Where(id => !string.IsNullOrEmpty(id)).Distinct())
            if (preset(id) is { IsBuiltIn: false } own) yield return PresetEntry(own);

        foreach (var name in widgets.Select(w => w.Image).Where(Pictures.IsName).Distinct())
            if (picture(name) is { } bytes) yield return new($"assets/{name}", bytes);
    }

    private static Entry PresetEntry(Preset preset) =>
        new($"presets/{DesktopLayoutService.FileNameFor(preset.Id, _ => false)}", Text(PresetService.Text(preset)));

    private static byte[] Text(string text) => Encoding.UTF8.GetBytes(text);

    /// <summary>The zip: the entries, then the manifest naming them.</summary>
    public static void Write(Stream to, string name, IReadOnlyList<Entry> entries)
    {
        using var zip = new ZipArchive(to, ZipArchiveMode.Create, leaveOpen: true);
        foreach (var entry in entries)
        {
            using var stream = zip.CreateEntry(entry.Path, CompressionLevel.Optimal).Open();
            stream.Write(entry.Bytes);
        }
        var manifest = new { name, format = CurrentFormat, files = entries.Select(e => e.Path) };
        using var writer = zip.CreateEntry("manifest.json").Open();
        JsonSerializer.Serialize(writer, manifest, new JsonSerializerOptions { WriteIndented = true });
    }

    private static void Write(string path, string name, IReadOnlyList<Entry> entries)
    {
        using var file = File.Create(path);
        Write(file, name, entries);
    }

    private Preset? Preset(string id) => presets.Presets.FirstOrDefault(p => p.Id == id);

    private static byte[]? Picture(string name)
    {
        var path = Pictures.PathOf(name);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }
}
