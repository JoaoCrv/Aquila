using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Aquila.Models;
using Aquila.Models.Nodes;
using Aquila.Services;
using Xunit;

namespace Aquila.Tests;

/// <summary>
/// What a pack carries (<see cref="PackService"/>): a page or a card another machine can read — readings it can find,
/// the presets it would not have, the pictures — and nothing of the widgets on screen changed by writing it.
/// </summary>
public sealed class PackProperties
{
    private static HardwareNode Machine()
    {
        var hardware = new HardwareNode();
        var cpu = new CpuNode { Name = "CPU" };
        (cpu.Load.Total.Identifier, cpu.Load.Total.Name, cpu.Load.Total.Value) = ("/amdcpu/0/load/0", "CPU Total", 40);
        hardware.Cpus.Add(cpu);
        return hardware;
    }

    private static readonly Preset Mine = new() { Id = "mine", Name = "Mine" };
    private static readonly Preset Shipped = new() { Id = "ember", Name = "Ember", IsBuiltIn = true };
    private static Preset? PresetOf(string id) => id == "mine" ? Mine : id == "ember" ? Shipped : null;
    private static byte[]? PictureOf(string name) => name == "photo.png" ? [1, 2, 3] : null;

    private static DesktopWidgetDefinition Widget(string preset = "", string image = "", double x = 0, double y = 0) => new()
    {
        Kind = DesktopWidgetKind.Chart, X = x, Y = y, Preset = preset, Image = image, Surface = "screen:abc",
        Series = [new WidgetSeries { SensorIdentifier = "/amdcpu/0/load/0" }],
    };

    private static WidgetPage Page(string file) => new() { File = file, Name = "Gaming", Surface = "screen:abc", Order = 3 };

    private static string TextOf(PackService.Entry entry) => Encoding.UTF8.GetString(entry.Bytes);

    [Fact]
    public void A_page_travels_without_its_screen_and_with_readings_another_machine_can_find()
    {
        var widget = Widget();
        var entries = PackService.PageEntries(Page("gaming.json"), [widget], Machine(), PresetOf, PictureOf);

        var page = DesktopLayoutService.ParsePage(TextOf(Assert.Single(entries)));
        Assert.Equal("pages/gaming.json", entries[0].Path);
        Assert.Equal(("Gaming", "", 0), (page.Name, page.Surface, page.Order));
        Assert.True(PortableReading.IsPortable(Assert.Single(page.Widgets).Series[0].SensorIdentifier));

        // The widget on screen keeps this machine's reading and its screen.
        Assert.Equal(("/amdcpu/0/load/0", "screen:abc"), (widget.Series[0].SensorIdentifier, widget.Surface));
    }

    [Fact]
    public void Only_presets_another_machine_lacks_go_and_each_once()
    {
        var entries = PackService.PageEntries(Page("p.json"),
            [Widget("mine"), Widget("mine"), Widget("ember"), Widget("gone"), Widget()], Machine(), PresetOf, PictureOf);

        Assert.Equal(["pages/p.json", "presets/mine.json"], entries.Select(e => e.Path));
        Assert.Equal("mine", JsonDocument.Parse(TextOf(entries[1])).RootElement.GetProperty("Id").GetString());
    }

    [Fact]
    public void Pictures_go_when_they_exist_and_only_by_a_plain_name()
    {
        var entries = PackService.PageEntries(Page("p.json"),
            [Widget(image: "photo.png"), Widget(image: "missing.png"), Widget(image: "../photo.png")], Machine(),
            PresetOf, PictureOf);

        Assert.Equal(["pages/p.json", "assets/photo.png"], entries.Select(e => e.Path));
        Assert.Equal([1, 2, 3], entries[1].Bytes);
    }

    [Fact]
    public void A_card_is_its_folder_measured_from_its_corner()
    {
        var a = Widget(x: 400, y: 300);
        var b = Widget(x: 650, y: 280);
        var entries = PackService.CardEntries("CPU card", [a, b], Machine(), PresetOf, PictureOf);

        var card = DesktopLayoutService.ParsePage(TextOf(Assert.Single(entries)));
        Assert.Equal("cards/cpu-card.json", entries[0].Path);
        Assert.Equal("CPU card", card.Name);
        Assert.Equal([(0.0, 20.0), (250.0, 0.0)], card.Widgets.Select(w => (w.X, w.Y)));
        Assert.Equal((400.0, 300.0), (a.X, a.Y));
    }

    [Fact]
    public void The_zip_holds_the_entries_and_a_manifest_naming_them()
    {
        var entries = PackService.PageEntries(Page("p.json"), [Widget("mine", "photo.png")], Machine(), PresetOf, PictureOf);
        using var buffer = new MemoryStream();
        PackService.Write(buffer, "Gaming", entries);

        using var zip = new ZipArchive(new MemoryStream(buffer.ToArray()), ZipArchiveMode.Read);
        Assert.Equal(["pages/p.json", "presets/mine.json", "assets/photo.png", "manifest.json"], zip.Entries.Select(e => e.FullName));

        using var manifest = JsonDocument.Parse(zip.GetEntry("manifest.json")!.Open());
        Assert.Equal("Gaming", manifest.RootElement.GetProperty("name").GetString());
        Assert.Equal(PackService.CurrentFormat, manifest.RootElement.GetProperty("format").GetInt32());
        Assert.Equal(entries.Select(e => e.Path), manifest.RootElement.GetProperty("files").EnumerateArray().Select(f => f.GetString()));
    }

    [Theory]
    [InlineData("Gaming", "Gaming.zip")]
    [InlineData("CPU / GPU", "CPU - GPU.zip")]
    [InlineData("  ", "pack.zip")]
    [InlineData("end.", "end.zip")]
    public void A_pack_is_offered_under_its_name(string name, string file) =>
        Assert.Equal(file, PackService.FileNameFor(name));
}
