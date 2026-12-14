using System.Windows;
using Aquila.Controls;
using Aquila.Models;
using Aquila.Models.Nodes;

namespace Aquila.Services;

/// <summary>
/// The starter page (docs/paginas-passo-2, phase 4): what the card dashboard shows, made of widgets. Each card is a
/// Backdrop with its widgets on it, in a folder of its own name, so one click moves it whole. Made from this machine's
/// hardware when it is asked for: a part it lacks makes no card, a reading it lacks no widget, and the cores and the
/// drives are sets, so the page grows with the machine as the cards did.
///
/// A card is the dashboard's, row by row: a chart with the part's name and its number in its title — the dashboard
/// card's header — a row of numbers, then the detail. Two widgets wide (João, 2026-12-07: fewer cards, more in each).
/// The plate has no title of its own: two widgets wide, it is drawn at more than twice its kind's scale, and its title
/// with it (its corners too, rounder in a tall row than a short one). Every widget is laid out at its kind's scale — a
/// widget's size is a scale on its preset and the tighter side decides (<see cref="WidgetScale"/>) — so it is as tall
/// as its kind and wider (a chart, the cores), or as wide and taller (bars, lists), and every number on the page is the
/// preset's own size before the whole page is grown or shrunk to its room. That is also why a card cannot stretch as the dashboard's
/// do, whose chart row takes up whatever the row's tallest card leaves: a chart two widgets wide grown taller grows its
/// text. So where a row's tallest card leaves room under a shorter one, that one takes more of what it has instead — a
/// chart for each drive, more of a GPU's numbers, more DIMMs, the network's two ways charted apart (João: content, not
/// holes) — and a last row that can grow without growing its text takes the rest: charts side by side, bars, lists,
/// which show more applications. Bars only for what has a fixed scale (%, °C); anything else is a number or a chart,
/// where a bar would sit full.
/// </summary>
public static class StarterPage
{
    private const double Wide = 240;                    // a widget's width: the kinds' own
    private const double Between = 8;                   // widget to widget, inside a card
    private const double Inner = 2 * Wide + Between;    // a card's room: two widgets side by side
    private const double Pad = 12;                      // a card's edge to its widgets
    private const double Gap = 12;                      // card to card
    private const double Card = Inner + 2 * Pad;

    /// <summary>A list's row — name, number and bar — in the built-in presets: what a list that much taller shows one
    /// more of. A preset with larger readings shows the last row cut short.</summary>
    private const double ListRow = 36;

    /// <summary>
    /// The page's widgets for this machine, from (0, 0), inside <paramref name="room"/>: the dashboard's deck — the
    /// cards of a row side by side and as tall as the tallest — in the columns that draw it largest, the whole page
    /// grown or shrunk alike until it meets the room's sides or its top and bottom. With <paramref name="fill"/> off
    /// (a window, which its user sizes) it only shrinks. A page cannot scroll as the dashboard does: a portrait screen
    /// 768 wide has two thirds of the room two GPUs and ten fans take at their own size.
    /// </summary>
    public static List<DesktopWidgetDefinition> For(AquilaState state, Size room, bool fill)
    {
        var cards = Shown(state);
        if (cards.Length == 0) return [];

        // MaxBy keeps the first of equals: of the column counts that fit whole at their own size, the fewest.
        var (rows, scale) = Enumerable.Range(1, cards.Length).Select(columns => cards.Chunk(columns).ToArray())
            .Select(rows => (rows, Scale([.. rows.Select(row => row.Select(card => HeightOf(card.Rows)).ToArray())], room,
                fill ? WidgetScale.Most : 1)))
            .MaxBy(fit => fit.Item2);

        var page = Deck(rows);
        foreach (var widget in page)
            (widget.X, widget.Y, widget.Width, widget.Height) = (widget.X * scale, widget.Y * scale, widget.Width * scale, widget.Height * scale);
        return page;
    }

    /// <summary>
    /// The page for a width that scrolls — the app's Home — at its widgets' own size: the dashboard's deck in as many
    /// columns as <paramref name="width"/> holds, counted to the nearest so that fitting it to the width grows or
    /// shrinks it least, and at least one.
    /// </summary>
    public static List<DesktopWidgetDefinition> Across(AquilaState state, double width)
    {
        var cards = Shown(state);
        if (cards.Length == 0) return [];

        var columns = Math.Clamp((int)Math.Round((width + Gap) / (Card + Gap)), 1, cards.Length);
        return Deck([.. cards.Chunk(columns)]);
    }

    /// <summary>A card: its folder, the rows it always shows, and those it takes where its row leaves room.</summary>
    private sealed record CardRows(string Folder, List<DesktopWidgetDefinition[]> Rows,
        List<DesktopWidgetDefinition[]> Extras);

    /// <summary>The cards this machine fills, with only the widgets it reads.</summary>
    private static CardRows[] Shown(AquilaState state) =>
        [.. Cards(state).Select(card => new CardRows(card.Folder, Present(card.Rows), Present(card.Extras)))
            .Where(card => card.Rows.Count > 0)];

    /// <summary>Rows of cards laid from (0, 0) at their widgets' own size, the cards of a row as tall as its tallest.</summary>
    private static List<DesktopWidgetDefinition> Deck(CardRows[][] rows)
    {
        var page = new List<DesktopWidgetDefinition>();
        var top = 0.0;
        foreach (var row in rows)
        {
            var height = row.Max(card => HeightOf(card.Rows));
            for (var i = 0; i < row.Length; i++)
            {
                var (folder, filled, extras) = row[i];
                var x = i * (Card + Gap);

                // What the row's tallest card leaves under this one: more of its readings while they fit, then longer
                // lists — content where the dashboard's chart would have grown.
                foreach (var extra in extras)
                {
                    if (HeightOf([.. filled, extra]) > height) break;
                    filled.Add(extra);
                }
                Stretch(filled[^1], height - HeightOf(filled));

                page.Add(new DesktopWidgetDefinition
                {
                    Kind = DesktopWidgetKind.Backdrop, Group = folder, ZIndex = -1,
                    X = x, Y = top, Width = Card, Height = height,
                });
                page.AddRange(Lay(filled, folder, x, top));
            }
            top += height + Gap;
        }
        return page;
    }

    /// <summary>The scale at which rows of cards this tall fill the room one way, held between the least a widget is
    /// drawn at and <paramref name="most"/>.</summary>
    private static double Scale(double[][] rows, Size room, double most)
    {
        var width = rows.Max(row => row.Length) * (Card + Gap) - Gap;
        var height = rows.Sum(row => row.Max() + Gap) - Gap;
        return Math.Clamp(Math.Min(room.Width / width, room.Height / height), WidgetScale.Least, most);
    }

    /// <summary>The rows this machine fills: only the widgets it reads.</summary>
    private static List<DesktopWidgetDefinition[]> Present(DesktopWidgetDefinition?[][] rows) =>
        [.. rows.Select(row => row.OfType<DesktopWidgetDefinition>().ToArray()).Where(row => row.Length > 0)];

    /// <summary>A plate's height round these rows.</summary>
    private static double HeightOf(List<DesktopWidgetDefinition[]> rows) =>
        2 * Pad + rows.Sum(row => row.Max(w => w.Height)) + Between * (rows.Count - 1);

    /// <summary>The room left under a card goes to its last row where that row can take it: every widget in it at its
    /// kind's width — charts side by side, bars, lists — so only taller, which keeps its scale. A list shows as many
    /// more applications as it holds.</summary>
    private static void Stretch(DesktopWidgetDefinition[] row, double spare)
    {
        if (spare <= 0 || !row.All(w => w.Width <= WidgetScale.ReferenceOf(w).Width)) return;
        foreach (var widget in row)
        {
            widget.Height += spare;
            if (widget.Kind == DesktopWidgetKind.List)
                widget.ItemCount = Math.Min(ListNode.MaxRows, widget.ItemCount + (int)(spare / ListRow));
        }
    }

    /// <summary>A card's widgets, row under row from its corner at (<paramref name="x"/>, <paramref name="y"/>).</summary>
    private static List<DesktopWidgetDefinition> Lay(List<DesktopWidgetDefinition[]> rows, string folder, double x, double y)
    {
        var widgets = new List<DesktopWidgetDefinition>();
        y += Pad;
        foreach (var row in rows)
        {
            // Side by side, as tall as the tallest: a chart, bars or a list at its kind's width only grows taller, so
            // its scale holds. A number is never stretched — at its kind's height it already is.
            var height = row.Max(w => w.Height);
            var left = x + Pad;
            foreach (var widget in row)
            {
                if (widget.Kind != DesktopWidgetKind.StatBox) widget.Height = height;
                (widget.X, widget.Y, widget.Group) = (left, y, folder);
                left += widget.Width + Between;
            }
            widgets.AddRange(row);
            y += height + Between;
        }
        return widgets;
    }

    /// <summary>The cards: each a folder, the rows it always has, top to bottom, and the rows it takes only where the
    /// row of cards it stands in leaves room under it.</summary>
    private static IEnumerable<(string Folder, DesktopWidgetDefinition?[][] Rows, DesktopWidgetDefinition?[][] Extras)> Cards(
        AquilaState state)
    {
        var hw = state.Hardware;
        if (hw.Cpus.Count > 0)
        {
            var cpu = hw.Cpus[0];
            yield return ("CPU",
            [
                [Across(Chart(cpu.Name ?? "CPU", ("", cpu.Load.Total)))],
                Numbers(("Temperature", cpu.Temperature.Primary), ("Clock", cpu.Clock.CoresAverage), ("Power", cpu.Power.Package)),
                [Across(Standing("Cores", hw, HardwareKind.Cpu, "Core #1 Load"))],
            ], []);
        }

        if (hw.Gpus.Count > 0) yield return Gpu(hw.Gpus[0], "GPU");

        var memory = hw.Memory;
        var dimms = NumberRows([.. memory.Dimms.Select((dimm, i) => ($"DIMM {i + 1}", (SensorNode?)dimm.Temperature))]);
        yield return ("Memory",
        [
            [Across(Chart("Memory", ("", memory.Load.Total)))],
            Numbers(("Used", memory.Data.Used), ("Available", memory.Data.Available), ("Virtual", memory.Virtual.Load)),
            .. dimms.Take(1),
        ], [.. dimms.Skip(1)]);

        // A chart for each drive: the first always, the others where there is room.
        var activity = hw.Storages
            .Select(drive => new[] { Across(Chart(drive.Name ?? "Drive", ("Read", drive.Throughput.ReadRate), ("Write", drive.Throughput.WriteRate))) })
            .ToArray();
        yield return ("Drives",
        [
            [Lying("Drives · used space", hw, HardwareKind.Storage, "Used Space"),
             Lying("Drives · temperature", hw, HardwareKind.Storage, "Temperature")],
            .. activity.Take(1),
        ], [.. activity.Skip(1)]);

        if (hw.Networks.Count > 0)
        {
            var network = hw.Networks[0];
            yield return ("Network",
            [
                [Across(Chart(network.Name ?? "Network", ("Download", network.Throughput.Download), ("Upload", network.Throughput.Upload)))],
                Numbers(("Received", network.Data.Downloaded), ("Sent", network.Data.Uploaded)),
            ],
            // Where there is room, each way on a scale of its own: beside a download, an upload is a flat line.
            [[Chart("Download", ("", network.Throughput.Download)), Chart("Upload", ("", network.Throughput.Upload))]]);
        }

        var board = hw.Motherboard;
        yield return ("System",
        [
            [Across(Chart("Power", ("Total", hw.TotalPower), ("CPU", hw.Cpus.FirstOrDefault()?.Power.Package),
                ("GPU", hw.Gpus.ElementAtOrDefault(0)?.Power.Package), ("GPU 2", hw.Gpus.ElementAtOrDefault(1)?.Power.Package)))],
            [Lying("Temperatures", [.. board.Temperature.Select(s => (s.Name ?? "", (SensorNode?)s))]),
             Lying("Fans", [.. board.Control.Select(s => (s.Name ?? "", (SensorNode?)s))])],
        ], []);

        if (hw.Gpus.Count > 1) yield return Gpu(hw.Gpus[1], "GPU 2");

        var processes = state.Processes;
        yield return ("Top apps",
        [
            [List("Apps · CPU", processes.Cpu), List("Apps · memory", processes.Memory)],
        ], []);
    }

    /// <summary>A GPU's card: its chart, then its numbers three to a row — two rows always, more where there is room —
    /// of whatever it reports, in this order. An integrated one has no hot spot, VRAM or fan, and shows what it has
    /// instead — but not its SoC clock and power, which an AMD iGPU reports in some sessions and not in others: two
    /// windows made while it did held two widgets that drew nothing the next day, each a notice.</summary>
    private static (string, DesktopWidgetDefinition?[][], DesktopWidgetDefinition?[][]) Gpu(GpuNode gpu, string folder)
    {
        var numbers = NumberRows(("Temperature", gpu.Temperature.Primary), ("Clock", gpu.Clock.Core),
            ("Power", gpu.Power.Package), ("Hot spot", gpu.Temperature.Secondary), ("VRAM", gpu.Load.Memory),
            ("Fan", gpu.Fan.Primary), ("Memory used", gpu.Data.Used), ("Memory clock", gpu.Clock.Memory),
            ("Shared memory", gpu.Data.SharedUsed));
        return (folder, [[Across(Chart(gpu.Name ?? folder, ("", gpu.Load.Core)))], .. numbers.Take(2)], [.. numbers.Skip(2)]);
    }

    /// <summary>Numbers three to a row, of the readings this machine has, in order.</summary>
    private static DesktopWidgetDefinition?[][] NumberRows(params (string Title, SensorNode? Sensor)[] readings) =>
        [.. readings.Where(r => Reads(r.Sensor)).Chunk(3).Select(Numbers)];

    /// <summary>A widget across the card: a chart or the cores, as tall as their kind and wider.</summary>
    private static DesktopWidgetDefinition? Across(DesktopWidgetDefinition? widget)
    {
        if (widget is not null) widget.Width = Inner;
        return widget;
    }

    /// <summary>A row of numbers, the dashboard's stat boxes: up to three across the card, at their kind's height, each
    /// with the bar of how far into its limits it is, where it has limits.</summary>
    private static DesktopWidgetDefinition?[] Numbers(params (string Title, SensorNode? Sensor)[] readings)
    {
        var made = readings.Where(r => Reads(r.Sensor)).Take(3)
            .Select(r => Made(DesktopWidgetKind.StatBox, r.Title, 120, [new WidgetSeries { SensorIdentifier = r.Sensor!.Identifier! }]))
            .ToArray();
        foreach (var number in made)
        {
            number.ShowMinMax = false;   // its notes want 180 of width; three across have 157
            number.Width = made.Length == 1 ? Wide : (Inner - Between * (made.Length - 1)) / made.Length;
        }
        return made;
    }

    /// <summary>A chart: one reading's number in its title, several named in a legend.</summary>
    private static DesktopWidgetDefinition? Chart(string title, params (string Label, SensorNode? Sensor)[] readings)
    {
        var series = Series(readings);
        if (series.Count == 0) return null;

        var chart = Made(DesktopWidgetKind.Chart, title, 100, series);
        if (series.Count > 1) chart.ReadingsAt = ReadingPlace.Legend;
        return chart;
    }

    /// <summary>Bars lying down, names and numbers above each — where a drive's whole name fits.</summary>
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

        var bars = Made(DesktopWidgetKind.BarChart, title, 80, set);
        (bars.BarDirection, bars.ReadingsAt) = (BarDirection.Vertical, ReadingPlace.None);   // numbers over 16 cores leave no bar
        return bars;
    }

    /// <summary>The applications using the most of something, with their bars and trends.</summary>
    private static DesktopWidgetDefinition List(string title, ListNode list) =>
        Made(DesktopWidgetKind.List, title, 230, [new WidgetSeries { SensorIdentifier = list.Identifier }]);

    /// <summary>A set named by one of its members' labels, and how many members this machine has.</summary>
    private static (List<WidgetSeries> Set, int Members) Set(HardwareNode hw, HardwareKind kind, string label)
    {
        var identifier = ReadingSets.IdentifierOf(kind, label);
        return ([new WidgetSeries { SensorIdentifier = identifier }], ReadingSets.Members(hw, identifier).Count);
    }

    private static bool Reads(SensorNode? sensor) => sensor is { Value: not null, Identifier.Length: > 0 };

    /// <summary>The readings this machine has, each with the name it goes by on the page.</summary>
    private static List<WidgetSeries> Series((string Label, SensorNode? Sensor)[] readings) =>
        [.. readings.Where(r => Reads(r.Sensor)).Select(r => new WidgetSeries { SensorIdentifier = r.Sensor!.Identifier!, Label = r.Label })];

    /// <summary>A widget as Add widget makes one of its kind (<see cref="WidgetKindInfo.MadeNow"/>), at the width the
    /// kinds are drawn at.</summary>
    private static DesktopWidgetDefinition Made(DesktopWidgetKind kind, string title, double height, List<WidgetSeries> series)
    {
        var widget = new DesktopWidgetDefinition { Kind = kind, Title = title, Width = Wide, Height = height, Series = series };
        WidgetCatalog.For(kind).MadeNow?.Invoke(widget);
        return widget;
    }
}
