using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Storage;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace Aquila.Services.LibreHardwareMonitor;

public class UpdateVisitor : IVisitor
{
    public void VisitComputer(IComputer computer)
        => computer.Traverse(this);

    public void VisitHardware(IHardware hardware)
    {
        // A sleeping hard drive keeps its last readings: its totals and its space cannot change while it sleeps, its
        // rates were idle when it went to sleep, and its temperature can only fall. Emptied instead, it would drop out
        // of the catalogue, and its widgets would count as missing while it slept.
        if (Asleep(hardware)) return;

        hardware.Update();

        // LHM keeps a day of every sensor's readings for its own app's plots (ValuesTimeWindow, a day by default) and
        // Aquila reads none of them: ~17 MB after six hours, growing to ~70 at a 1 s poll and then trimming from the
        // front of each list on every reading (2026-11-25, overnight). Zero turns it off and empties the list. Asked
        // after every update, because hardware brings sensors in as it first reports them.
        foreach (var sensor in hardware.Sensors)
            sensor.ValuesTimeWindow = TimeSpan.Zero;

        foreach (var sub in hardware.SubHardware)
            sub.Accept(this);
    }

    public void VisitSensor(ISensor sensor) { }
    public void VisitParameter(IParameter parameter) { }

    /// <summary>
    /// A hard drive Windows has spun down (#66). A drive's update asks it for SMART at every poll (DiskInfoToolkit
    /// 1.1.2, read 2026-12-19, never checks first), and a sleeping drive wakes to answer, so it never slept while
    /// Aquila ran. GetDevicePowerState answers without waking it. Hard drives only: an SSD resting in a low-power state
    /// is not asleep in that sense, and its readings go on. Any failure counts as awake — what reading always assumed.
    /// </summary>
    private static bool Asleep(IHardware hardware)
    {
        if (hardware is not StorageDevice { Storage: { IsSSD: false, IsNVMe: false } drive }) return false;

        using var handle = CreateFile(drive.PhysicalPath, 0, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        return !handle.IsInvalid && GetDevicePowerState(handle, out var on) && !on;
    }

    private const uint FileShareReadWrite = 0x1 | 0x2;
    private const uint OpenExisting = 3;

    // No access asked for: a handle to the device is all GetDevicePowerState needs, and opening one sends it nothing.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint mode,
        uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDevicePowerState(SafeFileHandle device, [MarshalAs(UnmanagedType.Bool)] out bool on);
}
