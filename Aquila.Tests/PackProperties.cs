using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Aquila.Models;
using Aquila.Models.Nodes;
using Aquila.Services;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Xunit;

namespace Aquila.Tests;

/// <summary>
/// What a pack carries (<see cref="PackService"/>): a page or a card another machine can read — readings it can find,
/// the presets it would not have, the pictures — and nothing of the widgets on screen changed by writing it. And coming
/// in, the one door through which Aquila reads a zip somebody else made: nothing in it may name a file outside the four
/// folders, nothing may unpack past the limits, and nothing in it may throw.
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
    // --- Coming in ---

    private static byte[] Zip(params (string Path, byte[] Bytes)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, bytes) in entries)
            {
                using var stream = zip.CreateEntry(path).Open();
                stream.Write(bytes);
            }
        return buffer.ToArray();
    }

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);
    private static readonly byte[] APage = Utf8("""{ "Name": "Gaming", "Widgets": [] }""");

    private static PackService.Pack? Read(byte[] zip) => PackService.Read(new MemoryStream(zip), "file");

    [Fact]
    public void Only_the_four_folders_and_their_own_files_come_in()
    {
        var pack = Read(Zip(
            ("pages/a.json", APage), ("cards/c.json", APage), ("presets/p.json", Utf8("""{ "Id": "p" }""")),
            ("assets/x.png", [1]), ("../evil.json", APage), ("pages/../../evil.json", APage), ("pages/sub/b.json", APage),
            ("assets/run.exe", [1]), ("presets/con.json", APage), ("Pages/b.json", APage), ("evil.exe", [1]),
            ("pages/c.txt", APage),
            ("manifest.json", Utf8("""{ "name": "Ember Gaming", "format": 2 }"""))))!;

        Assert.Equal((1, 1, 1), (pack.Pages.Count, pack.Cards.Count, pack.Presets.Count));
        Assert.Equal(["x.png"], pack.Pictures.Keys);
        Assert.Equal(("Ember Gaming", true), (pack.Name, pack.Newer));
        Assert.Equal(("a.json", "c.json"), (pack.Pages[0].File, pack.Cards[0].File));
    }

    private static readonly string[] Segments =
        ["pages", "cards", "presets", "assets", "..", ".", "", "con.json", "lpt1.png", "a.json", "x.png", "x.exe", "C:", "nul", " .json"];

    /// <summary>Any zip, its entries named from the format's own vocabulary and its tricks: whatever comes in is named by a
    /// bare file name in one of the four folders, and reading it never throws.</summary>
    [Property(MaxTest = 300)]
    public Property Nothing_in_a_zip_names_a_file_outside_the_four_folders() =>
        Prop.ForAll(Gen.Elements(Segments).ArrayOf().Select(s => s.Take(4).ToArray())
                .Select(s => string.Join(s.Length % 2 == 0 ? "/" : "\\", s)).ArrayOf().Select(a => a.Take(8).ToArray())
                .ToArbitrary(),
            paths =>
            {
                var entries = paths.Where(p => p.Length > 0).Distinct().Select(p => (p, APage)).ToArray();
                var pack = Read(Zip(entries));
                bool Bare(string name) => name == Path.GetFileName(name) && name.EndsWith(".json") && !AquilaPaths.IsDevice(name);
                return pack is null
                    || (pack.Pictures.Keys.All(Pictures.IsName)
                        && pack.Pages.Concat(pack.Cards).All(p => Bare(p.File))
                        && pack.Presets.All(p => p.Name.Length > 0 && !p.Name.Contains('/') && !p.Name.Contains('\\')));
            });

    [Fact]
    public void A_pack_holding_more_than_a_pack_may_is_refused()
    {
        Assert.Null(Read(Zip(("pages/big.json", new byte[PackService.MostText + 1]))));
        Assert.Null(Read(Zip([.. Enumerable.Range(0, PackService.MostEntries + 1).Select(i => ($"pages/p{i}.json", APage))])));
        Assert.NotNull(Read(Zip(("pages/fits.json", APage), ("assets/a.png", new byte[1 << 20]))));
    }

    [Fact]
    public void What_does_not_read_is_left_out_and_a_pack_of_nothing_is_none()
    {
        var pack = Read(Zip(("pages/broken.json", Utf8("{ not json")), ("pages/fine.json", APage),
            ("manifest.json", Utf8("[ 1, 2 ]"))))!;
        Assert.Equal(["fine.json"], pack.Pages.Select(p => p.File));
        Assert.Equal("file", pack.Name);

        Assert.Null(Read(Zip(("assets/only.png", [1]), ("manifest.json", Utf8("""{ "name": "x" }""")))));
    }

    [Fact]
    public void What_goes_out_comes_back()
    {
        var entries = PackService.PageEntries(Page("gaming.json"), [Widget("mine", "photo.png")], Machine(), PresetOf, PictureOf);
        using var buffer = new MemoryStream();
        PackService.Write(buffer, "Gaming", entries);

        var pack = Read(buffer.ToArray())!;
        var arrived = PackService.Arrive(Assert.Single(pack.Pages), Machine(), new Dictionary<string, string> { ["mine"] = "mine-2" },
            new Dictionary<string, string> { ["photo.png"] = "photo 2.png" });

        var widget = Assert.Single(arrived.Widgets);
        Assert.Equal(("Gaming", "mine-2", "photo 2.png", "/amdcpu/0/load/0"),
            (pack.Name, widget.Preset, widget.Image, widget.Series[0].SensorIdentifier));
        Assert.Equal("mine", Assert.Single(pack.Presets).Name);
        Assert.Equal([1, 2, 3], pack.Pictures["photo.png"]);
    }

    [Fact]
    public void A_reading_this_machine_lacks_is_counted_and_kept()
    {
        var state = new AquilaState();
        state.Hardware.Cpus.Add(Machine().Cpus[0]);
        var page = new WidgetPage
        {
            File = "p.json",
            Widgets =
            [
                new() { Series = [new() { SensorIdentifier = PortableReading.Of("/amdcpu/0/load/0", state.Hardware) },
                                  new() { SensorIdentifier = "/one/Gpu/0/GPU Core" }] },
                new() { Series = [new() { SensorIdentifier = "/processes/cpu" }, new() { SensorIdentifier = "/all/Storage/Temperature" }] },
            ],
        };
        var pack = new PackService.Pack("p", false, [page], [], [], new Dictionary<string, byte[]>());

        Assert.Equal(2, PackService.Missing(pack, state));   // the GPU's, and the drives' set on a machine without drives
        PackService.Arrive(page, state.Hardware, new Dictionary<string, string>(), new Dictionary<string, string>());
        Assert.Equal("/one/Gpu/0/GPU Core", page.Widgets[0].Series[1].SensorIdentifier);
    }

    /// <summary>A page from a larger screen shrinks alike until it fits, from the corner; one that fits stays as it is.</summary>
    [Property(MaxTest = 300)]
    public Property A_page_fits_its_room_and_is_never_grown() =>
        Prop.ForAll((from x in Gen.Choose(0, 3000) from y in Gen.Choose(0, 3000) from w in Gen.Choose(40, 3000)
                     from h in Gen.Choose(40, 3000) select (X: (double)x, Y: (double)y, W: (double)w, H: (double)h))
                .ArrayOf().Select(a => a.Take(6).ToArray()).ToArbitrary(),
            boxes =>
            {
                var widgets = boxes.Select(b => new DesktopWidgetDefinition { X = b.X, Y = b.Y, Width = b.W, Height = b.H }).ToList();
                var room = new System.Windows.Size(1920, 1080);
                PackService.Fit(widgets, room);
                if (widgets.Count == 0) return true;

                var scale = widgets[0].Width / boxes[0].W;
                var fits = widgets.All(w => w.X + w.Width <= room.Width + 1e-6 && w.Y + w.Height <= room.Height + 1e-6);
                var alike = widgets.Zip(boxes).All(p => Math.Abs(p.First.Height - p.Second.H * scale) < 1e-6
                    && Math.Abs(p.First.X - p.Second.X * scale) < 1e-6);
                return scale <= 1 + 1e-9 && alike && (fits || scale == 1 && boxes.All(b => b.X + b.W <= 1920 && b.Y + b.H <= 1080));
            });

    [Fact]
    public void A_preset_from_before_packs_reads_as_a_pack_of_one()
    {
        var path = Path.Combine(Path.GetTempPath(), $"aquila-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """{ "Id": "old" }""");
        try
        {
            var pack = new PackService(null!, null!).Read(path)!;
            Assert.Equal((0, 0), (pack.Pages.Count, pack.Cards.Count));
            Assert.Equal(Path.GetFileNameWithoutExtension(path), Assert.Single(pack.Presets).Name);
        }
        finally { File.Delete(path); }
    }
}
