using Aquila.Models;
using Aquila.Models.Nodes;
using Aquila.Services.Mock;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Xunit;

namespace Aquila.Tests;

/// <summary>
/// Readings written so another machine can find them (<see cref="PortableReading"/>): on the machine that wrote them
/// they come back as the very sensor, and elsewhere as the same reading of the nearest part that has it.
/// </summary>
public sealed class PortableReadingProperties
{
    /// <summary>A CPU, and a drive of each name given, every sensor reading.</summary>
    private static HardwareNode Machine(int cores, string[] drives, string prefix = "")
    {
        var hardware = new HardwareNode();
        var cpu = new CpuNode { Name = "CPU" };
        Feed(cpu.Load.Total, $"{prefix}/cpu/load", "CPU Total");
        for (var i = 0; i < cores; i++) Feed(cpu.Load.Cores.GetOrCreate(i), $"{prefix}/cpu/load/{i + 1}", $"CPU Core #{i + 1}");
        hardware.Cpus.Add(cpu);

        for (var d = 0; d < drives.Length; d++)
        {
            var drive = new StorageNode { Name = drives[d] };
            Feed(drive.Temperature.Primary, $"{prefix}/drive/{d}/temperature", "Temperature");
            Feed(drive.Load.UsedSpace, $"{prefix}/drive/{d}/used", "Used Space");
            hardware.Storages.Add(drive);
        }
        return hardware;
    }

    private static void Feed(SensorNode sensor, string identifier, string name) =>
        (sensor.Identifier, sensor.Name, sensor.Value) = (identifier, name, 40);

    private static Arbitrary<(int Cores, string[] Drives)> Machines() =>
        Gen.Choose(0, 16).SelectMany(cores => Gen.Elements("SSD", "SSD", "NVMe", "HDD").ArrayOf()
            .Select(drives => (cores, drives.Take(6).ToArray()))).ToArbitrary();

    private static IEnumerable<string> Identifiers(HardwareNode hardware) =>
        SensorCatalog.GetComponents(hardware).SelectMany(c => c.Sensors).Select(e => e.Sensor.Identifier!);

    /// <summary>On the machine that wrote it, every reading comes back as itself.</summary>
    [Property(MaxTest = 200)]
    public Property A_reading_comes_home_as_itself() =>
        Prop.ForAll(Machines(), machine =>
        {
            var hardware = Machine(machine.Cores, machine.Drives);
            return Identifiers(hardware).All(id =>
                PortableReading.IsPortable(PortableReading.Of(id, hardware))
                && PortableReading.Resolve(PortableReading.Of(id, hardware), hardware) == id);
        });

    /// <summary>The app's own mock machine, every part of it: no label repeats within a part, or a reading written
    /// from one sensor would come back as another.</summary>
    [Fact]
    public void Every_sensor_of_a_whole_machine_comes_home()
    {
        var state = new AquilaState();
        new MockDriver().Apply(state);
        var n = 0;
        foreach (var entry in SensorCatalog.GetComponents(state.Hardware).SelectMany(c => c.Sensors))
            entry.Sensor.Identifier ??= $"/mock/{n++}";

        foreach (var id in Identifiers(state.Hardware))
            Assert.Equal(id, PortableReading.Resolve(PortableReading.Of(id, state.Hardware), state.Hardware));
    }

    /// <summary>Elsewhere, the same part if it has one — the third drive's temperature is the third drive's — and
    /// otherwise the first part of that kind with that reading.</summary>
    [Property(MaxTest = 200)]
    public Property Elsewhere_the_nearest_part_answers() =>
        Prop.ForAll(Gen.Choose(1, 6).ToArbitrary(), Gen.Choose(1, 6).ToArbitrary(), (written, read) =>
        {
            var there = Machine(4, [.. Enumerable.Repeat("SSD", written)]);
            var here = Machine(8, [.. Enumerable.Repeat("NVMe", read)], "/here");
            var last = PortableReading.Of($"/drive/{written - 1}/temperature", there);
            var expected = written <= read ? $"/here/drive/{written - 1}/temperature" : "/here/drive/0/temperature";
            return PortableReading.Resolve(last, here) == expected;
        });

    [Theory]
    [InlineData("/one/Storage/0/Temperature")]   // no drive here
    [InlineData("/one/Cpu/0/No Such Reading")]
    [InlineData("/one/Nowhere/0/Temperature")]
    [InlineData("/one/Cpu/first/CPU Total")]
    [InlineData("/one/Cpu")]
    public void What_this_machine_lacks_resolves_to_nothing(string portable) =>
        Assert.Null(PortableReading.Resolve(portable, Machine(2, [])));

    /// <summary>A set, a list, and a sensor this machine does not report pass through both ways untouched.</summary>
    [Theory]
    [InlineData("/all/Cpu/Core # Load")]
    [InlineData("/processes/cpu")]
    [InlineData("/gpu-amd/0/temperature/0")]
    public void What_already_travels_is_left_alone(string identifier)
    {
        var hardware = Machine(2, ["SSD"]);
        Assert.Equal(identifier, PortableReading.Of(identifier, hardware));
        Assert.Equal(identifier, PortableReading.Resolve(identifier, hardware));
    }
}
