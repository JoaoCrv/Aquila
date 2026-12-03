using Aquila.Models;
using Aquila.Models.Nodes;
using Aquila.Services;
using Aquila.ViewModels.Windows;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Xunit;

namespace Aquila.Tests;

/// <summary>
/// Sets of readings (<see cref="ReadingSets"/>): found by their labels, never listed — so these build machines of any
/// number of cores and drives, two drives of one model among them, and hold the sets to what the machine has.
/// </summary>
public sealed class ReadingSetProperties
{
    private const string Cores = "/all/Cpu/Core # Load";
    private const string Temperatures = "/all/Storage/Temperature";

    /// <summary>One CPU of <paramref name="cores"/> cores, and a drive of each name given, every sensor reading.</summary>
    private static HardwareNode Machine(int cores, string[] drives)
    {
        var hardware = new HardwareNode();
        var cpu = new CpuNode { Name = "CPU" };
        Feed(cpu.Load.Total, "/cpu/load", "CPU Total");
        for (var i = 0; i < cores; i++) Feed(cpu.Load.Cores.GetOrCreate(i), $"/cpu/load/{i + 1}", $"CPU Core #{i + 1}");
        hardware.Cpus.Add(cpu);

        for (var d = 0; d < drives.Length; d++)
        {
            var drive = new StorageNode { Name = drives[d] };
            Feed(drive.Temperature.Primary, $"/drive/{d}/temperature", "Temperature");
            Feed(drive.Load.UsedSpace, $"/drive/{d}/used", "Used Space");
            hardware.Storages.Add(drive);
        }
        return hardware;
    }

    private static void Feed(SensorNode sensor, string identifier, string name) =>
        (sensor.Identifier, sensor.Name, sensor.Value) = (identifier, name, 40);

    private static Arbitrary<(int Cores, string[] Drives)> Machines() =>
        Gen.Choose(0, 16).SelectMany(cores => Gen.Elements("SSD", "SSD", "NVMe", "HDD").ArrayOf()
            .Select(drives => (cores, drives.Take(6).ToArray()))).ToArbitrary();

    [Theory]
    [InlineData("Core #12 Load", "Core # Load")]
    [InlineData("Temperature", "Temperature")]
    [InlineData("DIMM #1 Temperature", "DIMM # Temperature")]
    [InlineData("F5-6000J3038F16G (#2) Temperature", "F5-6000J3038F16G (#) Temperature")]
    [InlineData("+12V Voltage", "+12V Voltage")]
    public void A_label_without_its_numbers_is_its_shape(string label, string shape) =>
        Assert.Equal(shape, ReadingSets.Shape(label));

    /// <summary>A set holds every sensor of its shape on the machine, in the catalogue's order, and no other.</summary>
    [Property(MaxTest = 300)]
    public Property A_set_holds_what_the_machine_has() =>
        Prop.ForAll(Machines(), machine =>
        {
            var hardware = Machine(machine.Cores, machine.Drives);
            var cores = ReadingSets.Members(hardware, Cores).Select(m => m.Entry.Sensor.Identifier);
            var drives = ReadingSets.Members(hardware, Temperatures).Select(m => m.Entry.Sensor.Identifier);
            return cores.SequenceEqual(Enumerable.Range(1, machine.Cores).Select(i => $"/cpu/load/{i}"))
                   && drives.SequenceEqual(machine.Drives.Select((_, d) => $"/drive/{d}/temperature"));
        });

    /// <summary>Members of one part keep their sensors' names; members across parts are named by their part, never two
    /// alike — two drives of one model included.</summary>
    [Property(MaxTest = 300)]
    public Property Members_are_named_apart() =>
        Prop.ForAll(Machines(), machine =>
        {
            var hardware = Machine(machine.Cores, machine.Drives);
            var cores = ReadingSets.Members(hardware, Cores);
            var drives = ReadingSets.Members(hardware, Temperatures);
            var names = drives.Select(m => m.Name).ToList();
            return cores.All(m => m.Name is null)
                   && (drives.Count < 2 || (names.Distinct().Count() == names.Count
                       && drives.Select((m, d) => m.Name!.StartsWith(machine.Drives[d], StringComparison.Ordinal)).All(x => x)));
        });

    /// <summary>A widget's readings with each set in its members' place: the rest as they are, in their order; each
    /// member naming the set it came from; a set this machine lacks, nothing.</summary>
    [Property(MaxTest = 300)]
    public Property A_set_is_put_in_its_members_place() =>
        Prop.ForAll(Machines(), machine =>
        {
            var hardware = Machine(machine.Cores, machine.Drives);
            var plain = new WidgetSeries { SensorIdentifier = "/cpu/load", Ramp = "secondary" };
            var cores = new WidgetSeries { SensorIdentifier = Cores, Ramp = "alert" };
            var gone = new WidgetSeries { SensorIdentifier = "/all/Gpu/Core Load" };
            var drives = new WidgetSeries { SensorIdentifier = Temperatures };

            var drawn = ReadingSets.Expand([plain, cores, gone, drives], hardware).ToList();
            return drawn[0] == plain
                   && drawn.Skip(1).Take(machine.Cores).All(m => m.From == cores)
                   && drawn.Skip(1 + machine.Cores).All(m => m.From == drives)
                   && drawn.Count == 1 + machine.Cores + machine.Drives.Length;
        });

    /// <summary>A member takes its set's ramp only where every reading shares one; a reading of its own keeps its own.
    /// </summary>
    [Fact]
    public void A_member_takes_its_sets_ramp_only_where_ramps_are_shared()
    {
        var set = new WidgetSeries { SensorIdentifier = Cores, Ramp = "alert" };
        var member = Assert.Single(ReadingSets.Expand([set], Machine(1, [])));
        var own = new WidgetSeries { SensorIdentifier = "/cpu/load", Ramp = "secondary" };

        Assert.Equal(("alert", null, "secondary", "secondary"),
            (ReadingSets.ChosenRamp(member, shared: true), ReadingSets.ChosenRamp(member, shared: false),
             ReadingSets.ChosenRamp(own, shared: true), ReadingSets.ChosenRamp(own, shared: false)));
    }

    /// <summary>A set goes only to a kind that draws several sensors — the bars, a chart — and survives no change to
    /// a kind of one reading.</summary>
    [Fact]
    public void Only_bars_and_charts_take_sets()
    {
        var taking = WidgetCatalog.All.Where(kind => kind.TakesSets).Select(kind => kind.Kind).ToHashSet();
        Assert.Contains(DesktopWidgetKind.BarChart, taking);
        Assert.Contains(DesktopWidgetKind.Chart, taking);
        Assert.DoesNotContain(DesktopWidgetKind.RadialGauge, taking);
        Assert.DoesNotContain(DesktopWidgetKind.StatBox, taking);
        Assert.DoesNotContain(DesktopWidgetKind.List, taking);

        var readings = new[] { (Id: "/cpu/load", Set: false), (Id: Cores, Set: true) };
        var kept = WidgetCatalog.ReadingsKept(WidgetCatalog.For(DesktopWidgetKind.RadialGauge), readings, _ => false, r => r.Set);
        Assert.Equal(["/cpu/load"], kept.Select(r => r.Id));
    }

    /// <summary>The picker offers every sensor once, in order, and each set of two or more once, before its first
    /// member; a set of one is that sensor, and is not offered.</summary>
    [Property(MaxTest = 200)]
    public Property The_picker_offers_each_set_before_its_members() =>
        Prop.ForAll(Machines(), machine =>
        {
            var hardware = Machine(machine.Cores, machine.Drives);
            var offered = SensorOption.SensorsAndSetsOf(hardware).ToList();
            var sensors = offered.Where(o => !o.IsSet).Select(o => o.Identifier);
            var sets = offered.Where(o => o.IsSet).ToList();

            var once = sensors.SequenceEqual(SensorOption.SensorsOf(hardware).Select(o => o.Identifier))
                       && sets.Select(s => s.Identifier).Distinct().Count() == sets.Count;
            var counted = sets.All(s => s.Members > 1 && s.Members == ReadingSets.Members(hardware, s.Identifier).Count);
            var before = sets.All(s => offered.IndexOf(s)
                < offered.FindIndex(o => o.Identifier == ReadingSets.Members(hardware, s.Identifier)[0].Entry.Sensor.Identifier));
            return once && counted && before;
        });
}
