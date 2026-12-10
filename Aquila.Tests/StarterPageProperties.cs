using System.Windows;
using Aquila.Models;
using Aquila.Models.Nodes;
using Aquila.Services;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Xunit;

namespace Aquila.Tests;

/// <summary>
/// The starter page (<see cref="StarterPage"/>) for machines of every shape — with or without a CPU, a network, up to
/// two GPUs, sixteen cores, six drives, four DIMMs and twelve of each board sensor — and any room to lay it out in, from
/// a portrait screen's to a wide one's, filled as a screen is or only shrunk into as a window is.
/// </summary>
public sealed class StarterPageProperties
{
    private sealed record Shape(bool Cpu, int Cores, int Gpus, int Dimms, int Drives, int BoardTemperatures, int Fans,
        bool Network);

    private static Arbitrary<(Shape Machine, Size Room, bool Fill)> Machines() =>
        (from cpu in Gen.Elements(true, false)
         from cores in Gen.Choose(0, 16)
         from gpus in Gen.Choose(0, 2)
         from dimms in Gen.Choose(0, 4)
         from drives in Gen.Choose(0, 6)
         from temperatures in Gen.Choose(0, 12)
         from fans in Gen.Choose(0, 12)
         from network in Gen.Elements(true, false)
         from width in Gen.Choose(300, 4000)
         from height in Gen.Choose(300, 2400)
         from fill in Gen.Elements(true, false)
         select (new Shape(cpu, cores, gpus, dimms, drives, temperatures, fans, network), new Size(width, height), fill))
        .ToArbitrary();

    private static AquilaState Machine(Shape shape)
    {
        var n = 0;
        void Feed(SensorNode sensor, string name, string unit) =>
            (sensor.Identifier, sensor.Name, sensor.Unit, sensor.Value) = ($"/test/{n++}", name, unit, 40);

        var state = new AquilaState();
        var hardware = state.Hardware;
        if (shape.Cpu)
        {
            var cpu = new CpuNode { Name = "CPU" };
            Feed(cpu.Load.Total, "CPU Total", "%");
            Feed(cpu.Temperature.Primary, "Tdie", "°C");
            Feed(cpu.Power.Package, "Package", "W");
            for (var i = 0; i < shape.Cores; i++) Feed(cpu.Load.Cores.GetOrCreate(i), $"CPU Core #{i + 1}", "%");
            hardware.Cpus.Add(cpu);
        }
        for (var i = 0; i < shape.Gpus; i++)
        {
            var gpu = new GpuNode { Name = $"GPU {i}" };
            Feed(gpu.Load.Core, "GPU Core", "%");
            Feed(gpu.Temperature.Primary, "GPU Core", "°C");
            Feed(gpu.Power.Package, "GPU Package", "W");
            hardware.Gpus.Add(gpu);
        }
        for (var i = 0; i < shape.Dimms; i++) Feed(hardware.Memory.GetOrCreateDimm(i).Temperature, "DIMM", "°C");
        for (var i = 0; i < shape.Drives; i++)
        {
            var drive = new StorageNode { Name = "SSD" };
            Feed(drive.Temperature.Primary, "Temperature", "°C");
            Feed(drive.Load.UsedSpace, "Used Space", "%");
            Feed(drive.Throughput.ReadRate, "Read Rate", "B/s");
            hardware.Storages.Add(drive);
        }
        for (var i = 0; i < shape.BoardTemperatures; i++) Feed(hardware.Motherboard.Temperature.GetOrCreate($"T{i}"), $"T{i}", "°C");
        for (var i = 0; i < shape.Fans; i++) Feed(hardware.Motherboard.Control.GetOrCreate($"Fan #{i + 1}"), $"Fan #{i + 1}", "%");
        if (shape.Network)
        {
            var network = new NetworkNode { Name = "Ethernet" };
            Feed(network.Throughput.Download, "Download Speed", "B/s");
            hardware.Networks.Add(network);
        }
        return state;
    }

    private static Rect Box(DesktopWidgetDefinition widget) => new(widget.X, widget.Y, widget.Width, widget.Height);

    /// <summary>The scale each widget is drawn at, the plates left out.</summary>
    private static List<double> Scales(List<DesktopWidgetDefinition> page) =>
        [.. page.Where(w => w.Kind != DesktopWidgetKind.Backdrop).Select(WidgetScale.Of)];

    /// <summary>Each card one plate, in a folder of its own; no two plates touching; every widget on its own plate.</summary>
    [Property(MaxTest = 300)]
    public Property Cards_hold_their_widgets_and_never_overlap() =>
        Prop.ForAll(Machines(), test =>
        {
            var page = StarterPage.For(Machine(test.Machine), test.Room, test.Fill);
            var plates = page.Where(w => w.Kind == DesktopWidgetKind.Backdrop).ToList();
            var separate = plates.All(a => plates.All(b => ReferenceEquals(a, b) || Rect.Intersect(Box(a), Box(b)).IsEmpty));
            var held = page.Where(w => w.Kind != DesktopWidgetKind.Backdrop)
                .All(w => plates.Single(p => p.Group == w.Group) is var plate && Grown(Box(plate)).Contains(Box(w)));
            return plates.Select(p => p.Group).Distinct().Count() == plates.Count && separate && held;
        });

    /// <summary>Every number on the page at one size — the whole page grown or shrunk alike — and in a window never
    /// past the preset's own.</summary>
    [Property(MaxTest = 300)]
    public Property Every_widget_is_drawn_at_one_scale() =>
        Prop.ForAll(Machines(), test =>
        {
            var scales = Scales(StarterPage.For(Machine(test.Machine), test.Room, test.Fill));
            return scales.Count == 0 || (scales.Max() - scales.Min() < 1e-9 && (test.Fill || scales.Max() <= 1 + 1e-9));
        });

    /// <summary>On a screen the page meets its room's sides or its top and bottom, as the dashboard fills its window —
    /// unless it is already as small or as large as a widget can be drawn.</summary>
    [Property(MaxTest = 300)]
    public Property A_screens_page_fills_its_room_one_way() =>
        Prop.ForAll(Machines(), test =>
        {
            var page = StarterPage.For(Machine(test.Machine), test.Room, fill: true);
            var scale = Scales(page).Min();
            return scale <= WidgetScale.Least + 1e-9 || scale >= WidgetScale.Most - 1e-9
                || Math.Abs(page.Max(w => w.X + w.Width) - test.Room.Width) < 1e-6
                || Math.Abs(page.Max(w => w.Y + w.Height) - test.Room.Height) < 1e-6;
        });

    /// <summary>The Home's summary at its widgets' own size for any width — the Viewbox it sits in fits it to the
    /// width — its cards as apart as a page's.</summary>
    [Property(MaxTest = 300)]
    public Property The_home_is_laid_at_its_widgets_own_size() =>
        Prop.ForAll(Machines(), test =>
        {
            var page = StarterPage.Across(Machine(test.Machine), test.Room.Width);
            var plates = page.Where(w => w.Kind == DesktopWidgetKind.Backdrop).ToList();
            return Scales(page).All(scale => Math.Abs(scale - 1) < 1e-9)
                && plates.All(a => plates.All(b => ReferenceEquals(a, b) || Rect.Intersect(Box(a), Box(b)).IsEmpty));
        });

    /// <summary>The dashboard's deck: the cards of a row start together and end together.</summary>
    [Property(MaxTest = 300)]
    public Property A_rows_cards_are_one_height() =>
        Prop.ForAll(Machines(), test =>
            StarterPage.For(Machine(test.Machine), test.Room, test.Fill).Where(w => w.Kind == DesktopWidgetKind.Backdrop)
                .GroupBy(plate => plate.Y).All(row => row.Select(plate => plate.Height).Distinct().Count() == 1));

    /// <summary>The page inside its room, unless it is already drawn as small as a widget can be.</summary>
    [Property(MaxTest = 300)]
    public Property The_page_fits_its_room() =>
        Prop.ForAll(Machines(), test =>
        {
            var page = StarterPage.For(Machine(test.Machine), test.Room, test.Fill);
            return page.Count == 0 || Scales(page).Min() <= WidgetScale.Least + 1e-9
                || Grown(new Rect(test.Room)).Contains(new Rect(0, 0, page.Max(w => w.X + w.Width), page.Max(w => w.Y + w.Height)));
        });

    /// <summary>In the columns that draw it largest — a machine with two GPUs and ten fans, filling a 2560×1440 screen
    /// (three columns, at 125%) and a portrait one 768 wide (two, at 72%), and in a window on the wide one at its own
    /// size, the fewest columns that hold it whole.</summary>
    [Theory]
    [InlineData(2536, 1368, true, 1.25)]
    [InlineData(744, 1342, true, 0.72)]
    [InlineData(2496, 1328, false, 1.0)]
    public void Drawn_in_the_columns_that_draw_it_largest(double width, double height, bool fill, double scale)
    {
        var shape = new Shape(true, 16, 2, 2, 2, 4, 10, true);
        Assert.Equal(scale, Scales(StarterPage.For(Machine(shape), new Size(width, height), fill)).Min(), 2);
    }

    /// <summary>A card takes more of what it has where its row leaves room under it: the drives, beside the System card
    /// the ten fans make tall, are charted one each, and the network's download has a chart of its own, grown to the
    /// card's foot.</summary>
    [Fact]
    public void Room_left_under_a_card_takes_more_of_its_readings()
    {
        var page = StarterPage.For(Machine(new Shape(true, 16, 2, 2, 2, 4, 10, true)), new Size(2536, 1368), fill: true);
        Assert.Equal(2, page.Count(w => w.Group == "Drives" && w.Kind == DesktopWidgetKind.Chart));
        var network = page.Where(w => w.Group == "Network").ToList();
        var plate = network.Single(w => w.Kind == DesktopWidgetKind.Backdrop);
        Assert.Equal(2, network.Count(w => w.Kind == DesktopWidgetKind.Chart));
        Assert.Equal(plate.Y + plate.Height, network.Where(w => w != plate).Max(w => w.Y + w.Height) + 12 * Scales(page).Min(), 6);
    }

    /// <summary>A box a hair larger: a position and a size each scaled may add up a bit past their sum scaled.</summary>
    private static Rect Grown(Rect box) => new(box.X - 1e-6, box.Y - 1e-6, box.Width + 2e-6, box.Height + 2e-6);

    /// <summary>Nothing the machine does not have: every reading is one of its sensors, a set it has members of, or a
    /// list of its applications.</summary>
    [Property(MaxTest = 300)]
    public Property Every_reading_is_on_the_machine() =>
        Prop.ForAll(Machines(), test =>
        {
            var state = Machine(test.Machine);
            return StarterPage.For(state, test.Room, test.Fill).SelectMany(w => w.Series).All(reading =>
                ReadingSets.IsSet(reading.SensorIdentifier)
                    ? ReadingSets.Members(state.Hardware, reading.SensorIdentifier).Count > 0
                    : SensorCatalog.FindByIdentifier(state.Hardware, reading.SensorIdentifier) is not null
                      || state.Processes.Find(reading.SensorIdentifier) is not null);
        });

    /// <summary>A machine with no sensor to read still has its applications: their card, and nothing else.</summary>
    [Fact]
    public void A_machine_with_nothing_to_read_has_only_its_applications() =>
        Assert.Equal(["Top apps"], StarterPage.For(new AquilaState(), new Size(1600, 1000), fill: true).Select(w => w.Group).Distinct());
}
