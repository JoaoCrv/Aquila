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
/// two GPUs, sixteen cores, six drives, four DIMMs and six of each board sensor — and any room to lay it out in.
/// </summary>
public sealed class StarterPageProperties
{
    private sealed record Shape(bool Cpu, int Cores, int Gpus, int Dimms, int Drives, int BoardTemperatures, int Fans,
        bool Network);

    private static Arbitrary<(Shape Machine, double Room)> Machines() =>
        (from cpu in Gen.Elements(true, false)
         from cores in Gen.Choose(0, 16)
         from gpus in Gen.Choose(0, 2)
         from dimms in Gen.Choose(0, 4)
         from drives in Gen.Choose(0, 6)
         from temperatures in Gen.Choose(0, 6)
         from fans in Gen.Choose(0, 6)
         from network in Gen.Elements(true, false)
         from room in Gen.Choose(100, 4000)
         select (new Shape(cpu, cores, gpus, dimms, drives, temperatures, fans, network), (double)room)).ToArbitrary();

    private static HardwareNode Machine(Shape shape)
    {
        var n = 0;
        void Feed(SensorNode sensor, string name, string unit) =>
            (sensor.Identifier, sensor.Name, sensor.Unit, sensor.Value) = ($"/test/{n++}", name, unit, 40);

        var hardware = new HardwareNode();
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
        return hardware;
    }

    private static Rect Box(DesktopWidgetDefinition widget) => new(widget.X, widget.Y, widget.Width, widget.Height);

    /// <summary>Each card one plate, in a folder of its own; no two plates touching; every widget on its own plate.</summary>
    [Property(MaxTest = 300)]
    public Property Cards_hold_their_widgets_and_never_overlap() =>
        Prop.ForAll(Machines(), test =>
        {
            var page = StarterPage.For(Machine(test.Machine), test.Room);
            var plates = page.Where(w => w.Kind == DesktopWidgetKind.Backdrop).ToList();
            var separate = plates.All(a => plates.All(b => ReferenceEquals(a, b) || Rect.Intersect(Box(a), Box(b)).IsEmpty));
            var held = page.Where(w => w.Kind != DesktopWidgetKind.Backdrop)
                .All(w => plates.Single(p => p.Group == w.Group) is var plate && Box(plate).Contains(Box(w)));
            return plates.Select(p => p.Group).Distinct().Count() == plates.Count && separate && held;
        });

    /// <summary>Every number on the page at the preset's own size: each widget drawn at its kind's scale, and every
    /// plate at one scale, so a short card's title is the size of a tall one's.</summary>
    [Property(MaxTest = 300)]
    public Property Every_widget_is_drawn_at_one_size() =>
        Prop.ForAll(Machines(), test =>
        {
            var page = StarterPage.For(Machine(test.Machine), test.Room);
            var plates = page.Where(w => w.Kind == DesktopWidgetKind.Backdrop).Select(WidgetScale.Of).Distinct().Count();
            return page.Where(w => w.Kind != DesktopWidgetKind.Backdrop).All(w => Math.Abs(WidgetScale.Of(w) - 1) < 1e-9)
                && plates <= 1;
        });

    /// <summary>The page no wider than its room, unless one card is already wider.</summary>
    [Property(MaxTest = 300)]
    public Property The_page_fits_its_room() =>
        Prop.ForAll(Machines(), test =>
        {
            var page = StarterPage.For(Machine(test.Machine), test.Room);
            return page.Count == 0 || page.Max(w => w.X + w.Width) <= Math.Max(test.Room, page.Max(w => w.Width));
        });

    /// <summary>Nothing the machine does not have: every reading is one of its sensors, or a set it has members of.
    /// </summary>
    [Property(MaxTest = 300)]
    public Property Every_reading_is_on_the_machine() =>
        Prop.ForAll(Machines(), test =>
        {
            var hardware = Machine(test.Machine);
            return StarterPage.For(hardware, test.Room).SelectMany(w => w.Series).All(reading =>
                ReadingSets.IsSet(reading.SensorIdentifier)
                    ? ReadingSets.Members(hardware, reading.SensorIdentifier).Count > 0
                    : SensorCatalog.FindByIdentifier(hardware, reading.SensorIdentifier) is not null);
        });

    [Fact]
    public void A_machine_with_nothing_to_read_has_an_empty_page() =>
        Assert.Empty(StarterPage.For(new HardwareNode(), 1200));
}
