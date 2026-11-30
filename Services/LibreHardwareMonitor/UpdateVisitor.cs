using LibreHardwareMonitor.Hardware;

namespace Aquila.Services.LibreHardwareMonitor;

public class UpdateVisitor : IVisitor
{
    public void VisitComputer(IComputer computer)
        => computer.Traverse(this);

    public void VisitHardware(IHardware hardware)
    {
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
}