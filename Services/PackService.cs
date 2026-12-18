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
