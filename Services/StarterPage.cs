using Aquila.Controls;
using Aquila.Models;
using Aquila.Models.Nodes;

namespace Aquila.Services;

/// <summary>
/// The starter page (docs/paginas-passo-2, phase 4): what the card dashboard shows, made of widgets. Each card is a
/// Backdrop with its widgets on it, in a folder of its own name, so one click moves it whole. Made from this machine's
/// hardware when it is asked for: a part it lacks makes no card, a reading it lacks no line, and the cores and the
/// drives are sets, so the page grows with the machine as the cards did.
///
/// Every widget is as wide as its kind is drawn at, and only taller. A widget's size is a scale on its preset, and the
/// tighter side decides (<see cref="WidgetScale"/>), so at that width every number on the page is the preset's own size.
/// Bars and dials only for what has a fixed scale (%, °C); a reading that has none is a chart, which fits its line to
/// it, where a bar would sit full.
/// </summary>
public static class StarterPage
{
    private const double Wide = 240;     // every widget: the width the kinds are drawn at
    private const double Pad = 12;       // a card's edge to its widgets
    private const double Head = 36;      // a card's title, above its widgets
    private const double Between = 8;    // widget to widget, inside a card
    private const double Gap = 12;       // card to card
    private const double Card = Wide + 2 * Pad;

    /// <summary>A plate no shorter than its width's share of its kind's shape: drawn at the scale of its tighter side,
    /// a short card's title would come out smaller than a tall one's.</summary>
    private static readonly double Least = Card * WidgetCatalog.For(DesktopWidgetKind.Backdrop).DefaultHeight
        / WidgetCatalog.For(DesktopWidgetKind.Backdrop).DefaultWidth;

    /// <summary>The page's widgets for this machine, from (0, 0): its cards in as many columns as fit in
    /// <paramref name="room"/>, four at most, each card under the shortest column, as the dashboard's deck stacks them.
    /// </summary>
    public static List<DesktopWidgetDefinition> For(HardwareNode hardware, double room)
    {
        var page = new List<DesktopWidgetDefinition>();
        var columns = new double[Math.Clamp((int)((room + Gap) / (Card + Gap)), 1, 4)];
        foreach (var (folder, title, made) in Cards(hardware))
        {
            var widgets = made.OfType<DesktopWidgetDefinition>().ToList();
            if (widgets.Count == 0) continue;

            var column = Array.IndexOf(columns, columns.Min());
            var (x, top) = (column * (Card + Gap), columns[column]);
            var y = top + Head;
            foreach (var widget in widgets)
            {
                (widget.X, widget.Y, widget.Group) = (x + Pad, y, folder);
                y += widget.Height + Between;
            }

            var bottom = Math.Max(y - Between + Pad, top + Least);
            page.Add(new DesktopWidgetDefinition
            {
                Kind = DesktopWidgetKind.Backdrop, Title = title, Group = folder, ZIndex = -1,
                X = x, Y = top, Width = Card, Height = bottom - top,
            });
            page.AddRange(widgets);
            columns[column] = bottom + Gap;
        }
        return page;
    }

    /// <summary>The dashboard's cards, in its order: each a folder, the title on its plate and its widgets top to
    /// bottom — null where this machine has nothing to read.</summary>
    private static IEnumerable<(string Folder, string Title, DesktopWidgetDefinition?[] Widgets)> Cards(HardwareNode hw)
    {
        if (hw.Cpus.Count > 0)
        {
            var cpu = hw.Cpus[0];
            yield return ("CPU", cpu.Name ?? "CPU",
            [
                Chart("Load", ("", cpu.Load.Total)),
                Standing("Cores", hw, HardwareKind.Cpu, "Core #1 Load"),
                Chart("Temperature", ("", cpu.Temperature.Primary)),
            ]);
        }

        for (var i = 0; i < Math.Min(hw.Gpus.Count, 2); i++)
        {
            var gpu = hw.Gpus[i];
            yield return (i == 0 ? "GPU" : $"GPU {i + 1}", gpu.Name ?? "GPU",
            [
                Chart("Load", ("", gpu.Load.Core)),
                Lying("Temperature", ("Core", gpu.Temperature.Primary), ("Hot spot", gpu.Temperature.Secondary)),
                Lying("Memory", ("", gpu.Load.Memory)),
            ]);
        }

        var memory = hw.Memory;
        yield return ("Memory", "Memory",
        [
            Chart("Load", ("", memory.Load.Total)),
            Number("Used", memory.Data.Used),
            Lying("Temperature", [.. memory.Dimms.Select((dimm, i) => ($"DIMM {i + 1}", (SensorNode?)dimm.Temperature))]),
        ]);

        if (hw.Networks.Count > 0)
        {
            var network = hw.Networks[0];
            yield return ("Network", network.Name ?? "Network",
            [
                Chart("Throughput", ("Download", network.Throughput.Download), ("Upload", network.Throughput.Upload)),
            ]);
        }

        var drive = hw.Storages.Count > 0 ? hw.Storages[0] : null;
        yield return ("Drives", "Drives",
        [
            Lying("Used space", hw, HardwareKind.Storage, "Used Space"),
            Lying("Temperature", hw, HardwareKind.Storage, "Temperature"),
            Chart(drive?.Name ?? "Activity", ("Read", drive?.Throughput.ReadRate), ("Write", drive?.Throughput.WriteRate)),
        ]);

        yield return ("Temperatures", "Temperatures",
        [
            Lying(hw.Motherboard.Name ?? "Motherboard", [.. hw.Motherboard.Temperature.Select(s => (s.Name ?? "", (SensorNode?)s))]),
        ]);

        yield return ("Fans", "Fans",
        [
            Lying("Duty", [.. hw.Motherboard.Control.Select(s => (s.Name ?? "", (SensorNode?)s))]),
            Chart("CPU fan", ("", hw.Motherboard.CpuFan)),
        ]);

        yield return ("Power", "Power",
        [
            Chart("Power", ("Total", hw.TotalPower), ("CPU", hw.Cpus.FirstOrDefault()?.Power.Package),
                ("GPU", hw.Gpus.ElementAtOrDefault(0)?.Power.Package), ("GPU 2", hw.Gpus.ElementAtOrDefault(1)?.Power.Package)),
        ]);
    }

    /// <summary>A chart: one reading's number in its title, several named in a legend.</summary>
    private static DesktopWidgetDefinition? Chart(string title, params (string Label, SensorNode? Sensor)[] readings)
    {
        var series = Series(readings);
        if (series.Count == 0) return null;

        var chart = Made(DesktopWidgetKind.Chart, title, series.Count == 1 ? 100 : 120, series);
        if (series.Count > 1) chart.ReadingsAt = ReadingPlace.Legend;
        return chart;
    }

    /// <summary>Bars lying down, each named beside its bar.</summary>
    private static DesktopWidgetDefinition? Lying(string title, params (string Label, SensorNode? Sensor)[] readings)
    {
        var series = Series(readings);
        return series.Count == 0 ? null : Lying(title, series, series.Count);
    }

    /// <summary>Bars lying down for a set — every drive's, say — tall enough for the members it has today.</summary>
    private static DesktopWidgetDefinition? Lying(string title, HardwareNode hw, HardwareKind kind, string label)
    {
        var (set, members) = Set(hw, kind, label);
        return members == 0 ? null : Lying(title, set, members);
    }

    /// <summary>One bar has its number beside it; several, their names and numbers above each, where a drive's whole
    /// name fits — beside, names get a third of the width.</summary>
    private static DesktopWidgetDefinition Lying(string title, List<WidgetSeries> series, int rows)
    {
        rows = Math.Min(rows, BarsTile.MostReadings);
        var bars = Made(DesktopWidgetKind.BarChart, title, Math.Max(80, 44 + 30 * rows), series);
        bars.ReadingsAt = rows == 1 ? ReadingPlace.Beside : ReadingPlace.Above;
        return bars;
    }

    /// <summary>Bars standing for a set, as the CPU card draws its cores.</summary>
    private static DesktopWidgetDefinition? Standing(string title, HardwareNode hw, HardwareKind kind, string label)
    {
        var (set, members) = Set(hw, kind, label);
        if (members == 0) return null;

        var bars = Made(DesktopWidgetKind.BarChart, title, 100, set);
        bars.BarDirection = BarDirection.Vertical;
        return bars;
    }

    private static DesktopWidgetDefinition? Number(string title, SensorNode? sensor)
    {
        var series = Series([("", sensor)]);
        return series.Count == 0 ? null : Made(DesktopWidgetKind.StatBox, title, 120, series);
    }

    /// <summary>A set named by one of its members' labels, and how many members this machine has.</summary>
    private static (List<WidgetSeries> Set, int Members) Set(HardwareNode hw, HardwareKind kind, string label)
    {
        var identifier = ReadingSets.IdentifierOf(kind, label);
        return ([new WidgetSeries { SensorIdentifier = identifier }], ReadingSets.Members(hw, identifier).Count);
    }

    /// <summary>The readings this machine has, each with the name it goes by on the page.</summary>
    private static List<WidgetSeries> Series((string Label, SensorNode? Sensor)[] readings) =>
        [.. readings
            .Where(r => r.Sensor is { Value: not null, Identifier.Length: > 0 })
            .Select(r => new WidgetSeries { SensorIdentifier = r.Sensor!.Identifier!, Label = r.Label })];

    /// <summary>A widget as Add widget makes one of its kind (<see cref="WidgetKindInfo.MadeNow"/>), at the width the
    /// kinds are drawn at.</summary>
    private static DesktopWidgetDefinition Made(DesktopWidgetKind kind, string title, double height, List<WidgetSeries> series)
    {
        var widget = new DesktopWidgetDefinition { Kind = kind, Title = title, Width = Wide, Height = height, Series = series };
        WidgetCatalog.For(kind).MadeNow?.Invoke(widget);
        return widget;
    }
}
