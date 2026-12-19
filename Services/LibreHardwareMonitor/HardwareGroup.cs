using Aquila.Models;
using LibreHardwareMonitor.Hardware;
using System;
using System.Collections.Generic;

namespace Aquila.Services.LibreHardwareMonitor;

/// <summary>
/// A kind of hardware LibreHardwareMonitor can be told to read or leave alone (#66): its switch in Settings,
/// whether it is read when the user never said, and the property of LHM's Computer it turns. One list, so the
/// driver and the Settings page cannot disagree about what there is.
///
/// The first six are what Aquila draws. The last four have no place in Aquila's model yet, so they show only in the
/// sensor explorer, and are off until asked for: a power monitor is found by probing serial ports, and nobody
/// should have that happen to their machine without choosing it.
/// </summary>
public sealed record HardwareGroup(string Key, string Label, string Hint, bool OnByDefault,
    Func<IComputer, bool> IsOn, Action<Computer, bool> Turn)
{
    private const string ExplorerOnly = " In the sensor explorer only, for now.";

    public static readonly IReadOnlyList<HardwareGroup> All =
    [
        new("Cpu", "Processor", "Load, temperatures, clocks and power.", true,
            c => c.IsCpuEnabled, (c, on) => c.IsCpuEnabled = on),
        new("Gpu", "Graphics cards", "Load, temperatures, clocks, memory, power and fans.", true,
            c => c.IsGpuEnabled, (c, on) => c.IsGpuEnabled = on),
        new("Memory", "Memory", "How much is in use, and each module's temperature.", true,
            c => c.IsMemoryEnabled, (c, on) => c.IsMemoryEnabled = on),
        new("Motherboard", "Motherboard", "Fans, temperatures and voltages.", true,
            c => c.IsMotherboardEnabled, (c, on) => c.IsMotherboardEnabled = on),
        new("Storage", "Drives", "Temperature, life, reads and writes. Off lets hard drives sleep, and the Storage page goes with it.", true,
            c => c.IsStorageEnabled, (c, on) => c.IsStorageEnabled = on),
        new("Network", "Network", "Downloads and uploads.", true,
            c => c.IsNetworkEnabled, (c, on) => c.IsNetworkEnabled = on),
        new("Battery", "Battery", "Charge, rate and capacity, on a laptop." + ExplorerOnly, false,
            c => c.IsBatteryEnabled, (c, on) => c.IsBatteryEnabled = on),
        new("Controller", "Fan controllers and coolers", "Aqua Computer, NZXT Kraken and Grid, and others over USB." + ExplorerOnly, false,
            c => c.IsControllerEnabled, (c, on) => c.IsControllerEnabled = on),
        new("Psu", "Power supplies", "Supplies that report over USB." + ExplorerOnly, false,
            c => c.IsPsuEnabled, (c, on) => c.IsPsuEnabled = on),
        new("PowerMonitor", "Power monitors", "Cable meters such as Thermal Grizzly's WireView." + ExplorerOnly, false,
            c => c.IsPowerMonitorEnabled, (c, on) => c.IsPowerMonitorEnabled = on),
    ];

    /// <summary>Whether this group is to be read: the user's choice, else the default.</summary>
    public bool Reads(AppSettings settings) =>
        settings.HardwareRead.TryGetValue(Key, out var on) ? on : OnByDefault;
}
