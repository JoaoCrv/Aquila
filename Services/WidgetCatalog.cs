using System.Windows;
using System.Windows.Controls;
using Aquila.Controls;
using Aquila.Models;
using Aquila.Models.Nodes;

namespace Aquila.Services;

/// <summary>
/// One kind of desktop widget, described in one place: what it is called, how big it starts, how to build
/// it from the readings it was given, and where each reading's colour goes.
/// </summary>
/// <param name="Name">Shown in the editor's type picker.</param>
/// <param name="Description">One line telling the user what this is good for.</param>
/// <param name="Create">Builds the piece from the resolved sensors, in the order the user added them.
/// Never called with an empty list. The controls watch each node's INPC, so handing them over is all that
/// is needed — they follow the existing AquilaService tick with no extra timer.</param>
/// <param name="Accent">How many readings this kind draws and where each one's colour goes. A kind
/// cannot accept a reading it has nowhere to colour, so the editor and the builder can never disagree
/// about how many are allowed.</param>
public sealed record WidgetKindInfo(
    DesktopWidgetKind Kind,
    string Name,
    string Description,
    double DefaultWidth,
    double DefaultHeight,
    Func<IReadOnlyList<SensorNode>, FrameworkElement> Create,
    SeriesPaint Accent)
{
    public int MaxSeries => Accent.Max;

    /// <summary>The kind's icon wherever widgets are listed by kind — the edit bar's list, and the type gallery.
    /// </summary>
    public Wpf.Ui.Controls.SymbolRegular Icon { get; init; } = Wpf.Ui.Controls.SymbolRegular.Square24;

    /// <summary>What a widget made this kind NOW starts with, beyond its size: a clock its rings, a list its bars,
    /// trends and total. Only when it is made — a widget written before these existed reads them off, so loading one
    /// never applies this. Asked by the editor when a kind is picked and by Add widget alike.</summary>
    public Action<DesktopWidgetDefinition>? MadeNow { get; init; }

    /// <summary>Whether a widget made this kind starts behind the others — a plate exists to back them. The backdrop
    /// alone: the rule was "reads nothing", which a clock does too, and a clock chosen went behind everything.</summary>
    public bool SitsBehind { get; init; }

    /// <summary>What the kind is, in a few words, under its name in the panel's type row. The
    /// <see cref="Description"/> says what it is good for, and the gallery shows that one.</summary>
    public string Summary { get; init; } = string.Empty;

    /// <summary>
    /// Whether this kind is useless without a reading.
    ///
    /// Not the same question as <see cref="MaxSeries"/>, which is only a ceiling. They coincided for every
    /// kind until Text arrived: it takes one reading and needs none, being a caption on its own and a
    /// caption with a number beside it when given one.
    /// </summary>
    public bool NeedsReading { get; init; } = true;

    /// <summary>Whether this kind shows words the user writes.</summary>
    public bool HasCaption { get; init; }

    /// <summary>Whether this kind shows the time or the date.</summary>
    public bool HasClock { get; init; }

    /// <summary>Whether this kind is drawn as a line, and so has line settings worth showing. Declared here
    /// with everything else about a kind rather than worked out by asking a freshly built piece what
    /// interfaces it implements — the editor needs the answer before it builds anything.</summary>
    public bool HasLine { get; init; }

    /// <summary>Whether this kind is drawn as a dial, and so has dial settings worth showing.</summary>
    public bool HasDial { get; init; }

    /// <summary>Whether this kind is drawn as a bar, and so has bar settings worth showing.</summary>
    public bool HasBar { get; init; }

    /// <summary>Whether this kind can show its reading's limits (<see cref="Controls.ILimitParts"/>) — lines on a chart,
    /// marks on a bar. Every kind drawn as a line or a bar, and only those: the Number marks its own bar always.</summary>
    public bool HasLimits => HasLine || HasBar;

    /// <summary>Whether this kind is just a number, and so has number settings worth showing.</summary>
    public bool HasNumber { get; init; }

    /// <summary>Whether it draws a reading whose size the preset sets. False for the two kinds made of
    /// nothing but shape — a full chart and a backdrop — so the editor does not offer a size for text
    /// they never draw.</summary>
    public bool HasValue { get; init; } = true;

    /// <summary>Whether this kind can be turned on its side — the Bars, lying down or standing up. The meter could
    /// not, its value beside it in a layout that read one way only; it is Bars lying down now.</summary>
    public bool HasDirection { get; init; }

    /// <summary>Whether its reading comes with a unit, and so whether offering to hide one means anything.
    /// False for the clock — it draws a reading and there is no unit a time could carry — and for the two
    /// kinds that draw no reading at all.</summary>
    public bool HasUnit { get; init; } = true;

    /// <summary>
    /// Builds the piece from a list, for a kind whose one reading is a list rather than a sensor — and what the
    /// desktop builds such a kind with. Null for every other kind.
    ///
    /// <see cref="Create"/> still answers for a list kind, drawing the sensors it is handed as fixed rows: that
    /// is the type picker's preview, which must show what the kind looks like without watching a list, since
    /// watching one is what starts its source reading.
    /// </summary>
    public Func<ListNode, FrameworkElement>? CreateList { get; init; }

    /// <summary>Whether this kind draws a list, and so is offered lists rather than sensors and has a number of
    /// rows worth asking about. Derived rather than declared, so the two cannot disagree — the argument
    /// <see cref="SeriesPaint"/> makes about its count and its painter.</summary>
    public bool HasList => CreateList is not null;

    /// <summary>
    /// The size a widget's preset sizes are meant at — see <see cref="WidgetScale"/>. The kind's default, unless the
    /// kind draws a different figure depending on what it shows. Null for every kind that does not.
    ///
    /// The clock is the one that does: a line of text is not a ring, and a clock without rings was 200×70 before
    /// rings existed. Measured against the ringed clock's 200×200, every clock written by 2.3.0 would have been
    /// drawn at a third of its size.
    /// </summary>
    public Func<DesktopWidgetDefinition, (double Width, double Height)>? Reference { get; init; }

    /// <summary>
    /// Whether a widget of this kind draws a figure with a shape of its own, which it is given — its reference's
    /// proportions, see <see cref="WidgetScale.Proportioned"/> — at the moment it becomes one: made a dial, or a
    /// clock given rings, so the figure is not drawn a third of its size in a box made for something else. Null for
    /// every kind that does not.
    ///
    /// Only then. Every resize after it is free, the same for every kind (João, 2026-11-02): a dial in a wide box is a
    /// dial with room beside it, and the editor's lock or Shift keeps whatever shape a widget has.
    ///
    /// A predicate on the widget rather than a flag, for the clock: with rings it is round, without them it is a
    /// line of text, as free as a caption.
    /// </summary>
    public Func<DesktopWidgetDefinition, bool>? HasShape { get; init; }

    /// <summary>Whether this kind's figure can be turned (<see cref="Controls.ITurnedFigure"/>) — a dial's arc, a clock's
    /// rings, a chart's plot, the bars. Declared, like the other flags, because the editor asks before it builds.
    /// </summary>
    public bool Turns { get; init; }

    /// <summary>Whether this kind shows a picture (<see cref="DesktopWidgetDefinition.Image"/>): the Backdrop, over its
    /// background, and the Picture, which is nothing else. A widget that reads something wears its preset's panel.</summary>
    public bool HasImage { get; init; }

    /// <summary>Whether its picture can be painted in the preset's value colour
    /// (<see cref="DesktopWidgetDefinition.ImagePainted"/>): the Picture.</summary>
    public bool Tints { get; init; }

    /// <summary>Whether this kind sits in its preset's panel — background, outline, room inside. Every kind but the Shape,
    /// whose figure is all there is: a separator in a panel of its own would be a box with a line in it.</summary>
    public bool Framed { get; init; } = true;

    /// <summary>Whether this kind draws a form the widget chooses (<see cref="DesktopWidgetDefinition.Form"/>): the
    /// Shape.</summary>
    public bool HasForm { get; init; }

    /// <summary>Whether a set of readings (<see cref="ReadingSets"/>) may be given to this kind: one that draws several
    /// sensors — the bars, a chart. Not a List, whose one reading is a list; not a kind of one reading.</summary>
    public bool TakesSets => MaxSeries > 1 && !HasList;

    /// <summary>Whether a widget can be made this kind — offered in the gallery and the editor. False only for a kind
    /// kept so that widgets saved as it open exactly as they were (the old two-reading chart, the old Bars).</summary>
    public bool Listed { get; init; } = true;

    /// <summary>
    /// Whether every reading takes the same ramp unless it names one — the first, as a reading alone would. True for the
    /// bars: sixteen cores are sixteen of the same thing, and the colour of a bar says its state, not which bar it is;
    /// by position, the third and fourth cores came out in other colours from the rest. A chart's lines are different
    /// readings, and each takes the ramp at its place.
    /// </summary>
    public bool OneRamp { get; init; }

    /// <summary>
    /// The place a reading's ramp is chosen by (<see cref="Preset.RampNameFor"/>): its own, or the first for a kind whose
    /// readings share one — unless the widget writes them in a legend, where a swatch's colour is what tells one
    /// reading from the next, and each takes the ramp of its place again. Asked by the desktop and the editor alike, so
    /// the picker shows what is drawn.
    /// </summary>
    public int RampPlace(int index, ReadingPlace readingsAt) => SharesRamp(readingsAt) ? 0 : index;

    /// <summary>Whether every reading is drawn in one ramp: a kind whose readings share one, out of a legend.</summary>
    public bool SharesRamp(ReadingPlace readingsAt) => OneRamp && readingsAt != ReadingPlace.Legend;
}

public static class WidgetCatalog
{
    public static IReadOnlyList<WidgetKindInfo> All { get; } =
    [
        new(DesktopWidgetKind.RadialGauge,
            "Radial gauge",
            "A dial. Best for a percentage, like load.",
            170, 190,
            series => new RadialGauge { Sensor = series[0] },
            SeriesPaint.Properties(RadialGauge.AccentProperty))
            { HasDial = true, HasShape = _ => true, Turns = true, Icon = Wpf.Ui.Controls.SymbolRegular.Gauge24, Summary = "One reading as a dial" },

        // The sparkline and the two-reading chart in one (docs/widget-grafico). A new one starts with its number in the
        // title, a dot on its newest reading and its line in its states' colours; the rest is asked for.
        new(DesktopWidgetKind.Chart,
            ChartName,
            ChartDescription,
            240, 100,
            series => new ChartTile(series),
            ChartPaint)
            {
                HasLine = true, Turns = true, Icon = Wpf.Ui.Controls.SymbolRegular.DataTrending24, Summary = ChartSummary,
                MadeNow = chart => (chart.ReadingsAt, chart.ShowEnd, chart.ColourByReading) = (ReadingPlace.Title, true, true),
            },

        // The meter and the Bars in one (docs/widget-barras). New bars start lying down, their names and numbers above
        // them — one bar's number in the title — painted in the colours of the limits they pass, and holding their
        // peaks; their limits' marks are asked for.
        new(DesktopWidgetKind.BarChart,
            BarsName,
            BarsDescription,
            240, 80,
            series => new BarsTile(series),
            BarsPaint)
            {
                HasBar = true, HasDirection = true, OneRamp = true, Turns = true,
                Icon = Wpf.Ui.Controls.SymbolRegular.DataBarHorizontal24, Summary = BarsSummary,
                MadeNow = bars => (bars.BarDirection, bars.ReadingsAt, bars.ColourByReading, bars.ShowPeak) =
                    (BarDirection.Horizontal, ReadingPlace.Above, true, true),
            },

        // Wider since its notes, which a Number made today starts with: a throughput's "min 0  max 980.4 MB/s" is the
        // widest line it writes, and at 150 it did not fit. A Number from before them keeps the size it was given, and
        // is measured as the number alone it is — the clock's argument about its rings, the list's about its bars. The
        // height is the same either way, so a Number at its starting size keeps its number's size when its notes are
        // turned off or on.
        new(DesktopWidgetKind.StatBox,
            "Number",
            "Just the reading, large, with its unit — and how far into its limits, and its lowest and highest.",
            180, 120,
            series => new NumberTile { Sensor = series[0] },
            SeriesPaint.Properties(NumberTile.AccentProperty))
            {
                HasNumber = true, Icon = Wpf.Ui.Controls.SymbolRegular.NumberSymbol24, Summary = "One reading, large",
                Reference = number => number.ShowMinMax ? (180, 120) : (150, 120),
                MadeNow = number => (number.ShowBar, number.ShowMinMax) = (true, true),
            },

        // The chart as layouts before docs/widget-grafico saved it: the same piece, measured at the 300×160 it always
        // was, so a widget saved as one opens as large as it was. Never offered — the gallery and the editor show it
        // as the Chart (Shown) — and a widget keeps the name it was saved with until its kind is changed.
        new(DesktopWidgetKind.SparklineChart,
            ChartName,
            ChartDescription,
            300, 160,
            series => new ChartTile(series),
            ChartPaint)
            { HasLine = true, Turns = true, Icon = Wpf.Ui.Controls.SymbolRegular.DataTrending24, Summary = ChartSummary, Listed = false },

        // Nowhere to put a colour, so MaxSeries is 0 — the first kind that reads nothing at all. Everything
        // it draws, the widget's own Border already draws: colour, opacity, corners, border, and its picture
        // when it has one (DesktopWidgetService.Frame). The piece is
        // empty on purpose rather than a rectangle of its own, which would be a second one behind the first.
        new(DesktopWidgetKind.Backdrop,
            "Backdrop",
            "A plate to sit behind other widgets. Reads nothing.",
            240, 160,
            _ => new Grid(),
            SeriesPaint.None)
            { NeedsReading = false, HasValue = false, HasUnit = false, SitsBehind = true, HasImage = true, Icon = Wpf.Ui.Controls.SymbolRegular.SelectObject24, Summary = "A plate behind other widgets" },

        // One accent property, so it MAY take a reading; NeedsReading false, so it does not have to. It is
        // the first kind where the ceiling and the requirement differ.
        new(DesktopWidgetKind.Text,
            "Text",
            "Words of your own, alone or beside a reading.",
            200, 60,
            series => new TextTile { Sensor = series.Count > 0 ? series[0] : null },
            SeriesPaint.Properties(TextBlock.ForegroundProperty))
            { NeedsReading = false, HasCaption = true, Icon = Wpf.Ui.Controls.SymbolRegular.TextT24, Summary = "Your own words, with a reading if you like" },

        // Square since the rings, which a clock made today starts with, and large enough for "10:09 AM" to sit
        // inside three of them at the preset's usual size. A clock from before them keeps the size it was given —
        // a layout stores its own.
        new(DesktopWidgetKind.Clock,
            "Clock",
            "The time in rings of seconds, minutes and hours — or the time or the date alone, in this machine's own format.",
            200, 200,
            _ => new ClockTile(),
            SeriesPaint.None)
            {
                NeedsReading = false, HasClock = true, HasUnit = false, Turns = true, Icon = Wpf.Ui.Controls.SymbolRegular.Clock24, Summary = "The time, in rings or as text",
                Reference = clock => clock.Rings == ClockRings.None ? (200, 70) : (200, 200),
                HasShape = clock => clock.Rings != ClockRings.None,
                MadeNow = clock => clock.Rings = ClockRings.All,
            },

        // A figure the preset paints and nothing else — no panel, no room inside — so a line spans its box and sits on
        // a card as a rule does. A line at 240×40 (the least an edit handle allows is 40), an ellipse or a drawing square
        // at 120, given that shape when it becomes one, as a dial is.
        new(DesktopWidgetKind.Shape,
            "Shape",
            "A line, an ellipse or an SVG drawing, painted by the preset — a separator on a card, a ring behind a dial, a logo. Reads nothing.",
            240, 40,
            _ => new ShapeTile(),
            SeriesPaint.None)
            {
                NeedsReading = false, HasValue = false, HasUnit = false, Turns = true, Framed = false, HasForm = true,
                Icon = Wpf.Ui.Controls.SymbolRegular.Shapes24, Summary = "A line, an ellipse or a drawing",
                Reference = shape => shape.Form == ShapeForm.Line ? (240, 40) : (120, 120),
                HasShape = shape => shape.Form != ShapeForm.Line,
            },

        // A bitmap where the Shape is a vector (João, 2026-12-25): no panel either, square at 120 to start, given that
        // shape when it becomes one. It starts whole inside its box, since a logo cut at its sides is a logo damaged.
        new(DesktopWidgetKind.Picture,
            "Picture",
            "A PNG or JPG of your own — a logo, an icon, a photo — in its own colours or painted in the preset's. Reads nothing.",
            120, 120,
            _ => new PictureTile(),
            SeriesPaint.None)
            {
                NeedsReading = false, HasValue = false, HasUnit = false, Turns = true, Framed = false, HasImage = true,
                Tints = true, HasShape = _ => true, Icon = Wpf.Ui.Controls.SymbolRegular.Image24, Summary = "A picture of your own",
                MadeNow = picture => picture.ImageFit = ImageFit.Fit,
            },

        // The Bars as layouts before docs/widget-barras saved them: the same piece, measured at the 260×140 they always
        // were, so a widget saved as one opens as large as it was. Never offered — the gallery and the editor show them
        // as the Bars above (Shown) — and a widget keeps the name it was saved with until its kind is changed. The first
        // kind whose count the hardware decides: sixteen cores make sixteen bars.
        new(DesktopWidgetKind.Bars,
            BarsName,
            BarsDescription,
            260, 140,
            series => new BarsTile(series),
            BarsPaint)
            {
                HasBar = true, HasDirection = true, OneRamp = true, Turns = true, Listed = false,
                Icon = Wpf.Ui.Controls.SymbolRegular.DataBarHorizontal24, Summary = BarsSummary,
            },

        // The first kind whose reading is not a sensor. Its one series names a list, which the SOURCE orders
        // and sizes; how many of its rows are shown is the widget's. One ramp for the whole list, and each row
        // judged on its own figure, so the application at the top can go amber while the rest stay calm.
        //
        // Taller since the bars, which a list made today starts with: the design's card at Ember's sizes — five rows
        // with a bar under each, and the total on the title's line. A list from before them keeps the size it was given, and is
        // measured as the column of text it is — the clock's argument about its rings. The width is the same either
        // way, so at its starting size — or any shape at least as tall for its width — a list keeps the size of its
        // text when the bar is turned off or on. One made wider or shorter than that is scaled by its height, and the
        // two figures need different heights.
        new(DesktopWidgetKind.List,
            "List",
            "The applications using the most CPU, memory or I/O, largest first.",
            240, 230,
            series => new SensorList(series),
            SeriesPaint.PerRow((piece, judge) => ((SensorList)piece).PaintRows(judge)))
            {
                CreateList = list => new SensorList(list),
                MadeNow = list => (list.ShowBar, list.ShowSparkline, list.ShowTotal) = (true, true, true),
                Icon = Wpf.Ui.Controls.SymbolRegular.TextBulletListLtr24, Summary = "The busiest applications, largest first",
                Reference = list => list.ShowBar ? (240, 230) : (240, 170),
            },
    ];

    private const string ChartName = "Chart";
    private const string ChartSummary = "One to four readings and their history";
    private const string ChartDescription =
        "One to four readings and their recent history — their numbers in the title, at the line ends or in a legend.";

    /// <summary>A property and not a field: <see cref="All"/> is made first, before any field below it would be.
    /// </summary>
    private static SeriesPaint ChartPaint =>
        SeriesPaint.Many(ChartTile.MostReadings, (piece, i, brush) => ((ChartTile)piece).PaintLine(i, brush));

    private const string BarsName = "Bars";
    private const string BarsSummary = "One to sixteen readings as bars";
    private const string BarsDescription =
        "One to sixteen readings as bars, lying down or standing up — each with its name and number beside it or above it.";

    private static SeriesPaint BarsPaint =>
        SeriesPaint.Many(BarsTile.MostReadings, (piece, i, brush) => ((BarsTile)piece).PaintBar(i, brush));

    /// <summary>Falls back to the first kind rather than throwing: the kind comes from widgets.json, which
    /// a user can hand-edit and an older build may have written before a kind was renamed. A sparkline is a
    /// Chart now and a meter is Bars — a layout loads them as such, so this only answers a definition made some other
    /// way.</summary>
    public static WidgetKindInfo For(DesktopWidgetKind kind) =>
        All.FirstOrDefault(k => k.Kind == kind switch
        {
            DesktopWidgetKind.MiniSparkline => DesktopWidgetKind.Chart,
            DesktopWidgetKind.SensorMeter => DesktopWidgetKind.BarChart,
            _ => kind,
        })
        ?? All[0];

    /// <summary>The kinds a widget can be made — the gallery's and the editor's — without the ones kept only so that
    /// widgets saved as them open as they were.</summary>
    public static IReadOnlyList<WidgetKindInfo> Listed { get; } = [.. All.Where(kind => kind.Listed)];

    /// <summary>The kind a widget is shown as, in the gallery and the editor: the Chart for a chart saved before it
    /// took over, the Bars for bars saved before theirs did, every other kind as itself.</summary>
    public static WidgetKindInfo Shown(DesktopWidgetKind kind) => For(kind switch
    {
        DesktopWidgetKind.SparklineChart => DesktopWidgetKind.Chart,
        DesktopWidgetKind.Bars => DesktopWidgetKind.BarChart,
        _ => kind,
    });

    /// <summary>
    /// The kind a widget made from one sensor starts as — pinned from the Explorer, or added from the edit bar.
    /// A percentage is a share of a whole, which is what a dial draws; every other reading — temperature included,
    /// although it has a fixed scale too — starts as its trend, the same for all of them, which reads honestly
    /// whatever the units are (João, 2026-10-07: consistency across pins). A different shape is one click away.
    /// </summary>
    public static WidgetKindInfo SuggestFor(SensorNode sensor) =>
        For(sensor.Unit == "%" ? DesktopWidgetKind.RadialGauge : DesktopWidgetKind.Chart);

    /// <summary>
    /// Bars made from a set (<see cref="ReadingSets"/>) take a shape for how many it holds: lying, each named beside its
    /// bar, while four rows fit; standing past that, as the CPU card draws its cores — sixteen bars lying in the 80
    /// pixels the kind is made at are a smear.
    /// </summary>
    public static void ShapeForSet(DesktopWidgetDefinition bars, int members)
    {
        if (members > 4)
            (bars.BarDirection, bars.ReadingsAt, bars.Width, bars.Height) = (BarDirection.Vertical, ReadingPlace.Above, 260, 140);
        else
            (bars.BarDirection, bars.ReadingsAt, bars.Height) = (BarDirection.Horizontal, ReadingPlace.Beside, 130);
    }

    /// <summary>
    /// The readings a widget keeps when it becomes <paramref name="to"/>, in their order: those of the sort it draws
    /// — a list, or sensors, and a set only where it <see cref="WidgetKindInfo.TakesSets"/> — and of those as many as it
    /// draws. The one statement of the rule, asked by the change
    /// itself and by the gallery beforehand, so the warning that names what would go and what then goes are the same.
    /// It was written inside the change, which cut in silence.
    /// </summary>
    public static IReadOnlyList<T> ReadingsKept<T>(WidgetKindInfo to, IEnumerable<T> readings, Func<T, bool> isList,
        Func<T, bool>? isSet = null) =>
        [.. readings.Where(reading => isList(reading) == to.HasList && (to.TakesSets || isSet?.Invoke(reading) != true))
            .Take(to.MaxSeries)];
}
