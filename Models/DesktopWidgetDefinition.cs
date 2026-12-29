using System.Text.Json.Serialization;

namespace Aquila.Models;

/// <summary>
/// The widget shapes the desktop can show. Names are persisted in widgets.json by name, not by number,
/// so entries may be added freely but not renamed without breaking existing layouts.
/// </summary>
/// <summary>Which side of the widget the title sits on.</summary>
public enum TitlePlacement { Top, Bottom, Left, Right }

public enum DesktopWidgetKind
{
    RadialGauge,
    MiniSparkline,
    SensorMeter,
    StatBox,
    SparklineChart,

    /// <summary>Reads nothing and exists to sit behind: the card look, and later the page's background.</summary>
    Backdrop,

    /// <summary>Words. A caption on its own, or a caption with a reading beside it.</summary>
    Text,

    /// <summary>The time or the date, on a clock of its own rather than the hardware poll.</summary>
    Clock,

    /// <summary>A row of vertical bars, one per reading — an equaliser. The only kind whose count the
    /// hardware decides rather than the catalogue.</summary>
    Bars,

    /// <summary>A list the source orders — the applications using the most CPU, largest first — a row per
    /// item. The first kind whose reading is not a sensor: its one series names a list.</summary>
    List,

    /// <summary>
    /// The chart: one to four readings and their history, drawn by the LinePlot, with their numbers in the title, at
    /// the line ends or in a legend (docs/widget-grafico). It took over from the sparkline, which a layout loads as
    /// one (<c>DesktopLayoutService.Migrate</c>), and from the old two-reading chart, which keeps its own name — and
    /// its own reference size — so a widget saved as one opens exactly as large as it was.
    /// </summary>
    Chart,

    /// <summary>
    /// Bars: one to sixteen readings, lying down or standing up, each bar's name and number beside it or above it
    /// (docs/widget-barras). It took over from the meter, which a layout loads as one lying down with its number
    /// beside (<c>DesktopLayoutService.Migrate</c>), and from the old Bars, which keep their own name — and their own
    /// reference size — so a widget saved as one opens exactly as large as it was.
    /// </summary>
    BarChart,

    /// <summary>A vector figure the preset paints — a line, an ellipse, an SVG (docs/cores-e-formas, phase 2). No panel: the
    /// figure is all there is, the way a separator line or a logo sits on a card.</summary>
    Shape,

    /// <summary>A PNG or JPG of the user's (docs/cores-e-formas, phase 2c) — a bitmap, where a Shape is a vector. No
    /// panel; in its own colours or painted in the preset's.</summary>
    Picture,
}

/// <summary>What a Shape draws. Persisted by name, so forms are added at the end.</summary>
public enum ShapeForm
{
    /// <summary>A line along the longer side of the box, through its middle: a separator. Turned, it leans.</summary>
    Line,

    /// <summary>An ellipse filling the box — a circle in a square one.</summary>
    Ellipse,

    /// <summary>A drawing read from an SVG in assets (the widget's <see cref="DesktopWidgetDefinition.Image"/>), whole
    /// inside the box: a logo, an icon.</summary>
    Drawing,
}

/// <summary>
/// Where a chart or a bars widget writes its readings' numbers — and names, where it writes them. One choice for both
/// kinds (docs/widget-grafico, docs/widget-barras), each offering the places it has: a chart its line ends, bars a place
/// beside or above each bar. Persisted by name, so places are added at the end.
/// </summary>
public enum ReadingPlace
{
    /// <summary>Nowhere: the lines or the bars alone.</summary>
    None,

    /// <summary>At the end of the title's line — one reading at the reading's size, several smaller, each in its
    /// own colour.</summary>
    Title,

    /// <summary>Right of each line's end, in its colour, set apart where they would touch. A chart's.</summary>
    LineEnds,

    /// <summary>Under the chart or the bars: each reading's colour, its name and its number.</summary>
    Legend,

    /// <summary>Beside each bar: lying down, the name before it and the number after it, on its line; standing up, the
    /// number under the bar and the name under that. How the meter and the old Bars drew their numbers. Bars'.</summary>
    Beside,

    /// <summary>Above each bar, which leaves the bar the whole width: lying down, name and number on a line over it;
    /// standing up, the number over the bar. One bar lying down sends its number to the title instead. Bars'.</summary>
    Above,
}

/// <summary>
/// How the area under a chart line is filled. Persisted by name, like <see cref="DesktopWidgetKind"/>.
///
/// Three, not a checkbox: over a busy wallpaper no fill at all reads best, over a plain one a flat block is
/// punchier, and the gradient sits between them. Which one wins depends on the desktop underneath, which is
/// exactly the sort of thing the app cannot guess.
/// </summary>
public enum ChartFill
{
    None,
    Flat,
    Gradient,
}

/// <summary>
/// How far round the dial goes. A preset rather than two free angles, because the start and the sweep have
/// to agree — a 270° arc starting at the top leaves the gap in the wrong place, and letting the user
/// discover that by dragging two sliders against each other is not flexibility, it is homework.
/// </summary>
public enum GaugeSweep
{
    /// <summary>180°, flat side down. Reads as a speedometer.</summary>
    Half,

    /// <summary>270° with the gap at the bottom. The default, and what most dials look like.</summary>
    Dial,

    /// <summary>A closed 360° ring, starting at the top.</summary>
    Ring,
}

/// <summary>
/// How a chart decides the top and bottom of its vertical scale.
///
/// Three, because two of them answer different questions. FromZero says "how much of the whole", which is
/// what makes two widgets comparable to each other. FitToData says "how is it moving", which is what makes
/// a reading that barely varies readable at all.
/// </summary>
public enum ChartScale
{
    /// <summary>Floor at zero; the ceiling fixed for a percentage or a temperature (SensorScale.Fixed) and at
    /// whatever the data reaches otherwise.</summary>
    FromZero,

    /// <summary>Both ends follow the readings on screen. The line uses the full height — at the cost of a
    /// scale that moves, so idle noise looks dramatic and two widgets stop being comparable.</summary>
    FitToData,

    /// <summary>Both ends fixed by the user.</summary>
    Manual,
}

/// <summary>Where a piece of text sits in the space it is given.</summary>
public enum TextAlign { Left, Center, Right }

/// <summary>
/// Which way a row of bars runs.
///
/// On the widget and not in the preset, by the preset's own test: swapping Ember for Sky must never turn
/// an equaliser on its side. It changes nothing about what is on screen, but it is a fact about how THIS
/// widget fits the space it was placed in — the same category as how wide it is.
/// </summary>
public enum BarDirection
{
    /// <summary>Standing up, growing from the bottom. The equaliser.</summary>
    Vertical,

    /// <summary>Lying down, growing from the left. A stack of meters, one per reading.</summary>
    Horizontal,
}

/// <summary>
/// What a clock shows. Presets rather than a pattern, because a pattern is a language and this has to work
/// for someone who has never seen one.
///
/// Each maps to a standard .NET specifier, so the result follows the machine's own locale — 24-hour or
/// 12-hour, day-month or month-day, in the user's language — without a single option to get wrong.
/// </summary>
public enum ClockFormat
{
    /// <summary>Short time: 14:07, or 2:07 PM.</summary>
    Time,

    /// <summary>Long time, with seconds.</summary>
    TimeWithSeconds,

    /// <summary>Short date: 28/08/2026, or 8/28/2026.</summary>
    Date,

    /// <summary>Long date, written out.</summary>
    DateLong,

    /// <summary>Both, short.</summary>
    DateAndTime,
}

/// <summary>
/// Which rings a clock draws round its time, outermost first: the seconds, then the minutes, then the hours.
/// Persisted by name, like <see cref="ClockFormat"/>.
///
/// Cumulative from the outside in rather than three switches. The seconds ring is the one that moves, so it is
/// the one worth having first; a ring of hours with no minutes round it is a combination nobody asked for, and
/// three checkboxes would have offered seven.
/// </summary>
public enum ClockRings
{
    /// <summary>No rings: the time or the date written out, as every clock was before rings existed — and
    /// so what a clock in an older layout reads as.</summary>
    None,

    /// <summary>The seconds alone, round the time.</summary>
    Seconds,

    /// <summary>The seconds outside, the minutes inside them.</summary>
    MinutesSeconds,

    /// <summary>Seconds, minutes and hours.</summary>
    All,
}

/// <summary>
/// Where the meter wrote its number, when presets said so (<c>bar.layout</c>). Read by nothing since the Bars, whose
/// widget says it (<see cref="ReadingPlace.Beside"/>, <see cref="ReadingPlace.Above"/>); kept so presets written with
/// it still read. Persisted by name.
/// </summary>
public enum BarLayout
{
    Beside,
    Above,
}

/// <summary>How a Backdrop's or a Picture's picture meets its box, in the words Windows uses for a wallpaper. Persisted
/// by name.</summary>
public enum ImageFit
{
    /// <summary>Covers the box, cut at the long sides.</summary>
    Fill,

    /// <summary>Whole, inside the box; the preset's colour shows round it.</summary>
    Fit,

    /// <summary>Pulled to the box's shape.</summary>
    Stretch,
}

/// <summary>
/// One persisted desktop widget (#24): which piece, which sensor, and where it sits. Stored as data
/// rather than code so the layout survives restarts and, later, so the pin-from-Explorer flow can create
/// widgets without touching the widget-building code.
///
/// The sensor is stored as its <see cref="SensorNode.Identifier"/> — resolved back to a live node at
/// startup via <see cref="SensorCatalog.FindByIdentifier"/>. Positions are DIPs within the target
/// screen's canvas.
/// </summary>
public class DesktopWidgetDefinition
{
    public DesktopWidgetKind Kind { get; set; }
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// What this widget draws, in order. One entry for a dial or a number; a chart may have more.
    ///
    /// A list rather than a first sensor with optional extras beside it. That was tried and the editor it
    /// produced was confusing: a "sensor" and a "second sensor" are the same thing wearing different
    /// names, and nothing on screen explained why one of them could be cleared and the other could not.
    /// A list is also how people describe a chart — these readings, in this order.
    /// </summary>
    public List<WidgetSeries> Series { get; set; } = [];

    /// <summary>
    /// Where the widget lives, prefixed — see <see cref="WidgetSurface"/>. Always a monitor
    /// (<c>screen:DEL-A1B2-DP1</c>).
    ///
    /// A monitor is named by a stable identity derived from its EDID manufacturer/product code and
    /// connection, not by index or DeviceName — both shift when monitors are unplugged or rearranged. If
    /// the screen is gone the widget falls back to the primary one rather than disappearing.
    ///
    /// Since pages, the screen is the PAGE's (<see cref="WidgetPage.Surface"/>): copied onto the widget when its page
    /// is read, and not written in a page file. Still a property, so everything that asks a widget where it is still
    /// can; a widget whose screen no longer matches its page's moves to a page of its new screen on the next save.
    /// </summary>
    public string Surface { get; set; } = string.Empty;

    /// <summary>
    /// The page this widget belongs to, by the page's file name (<see cref="WidgetPage.File"/>) — in memory only. A
    /// widget belongs to the page whose file holds it, so the file needs no such field; empty for a widget not yet
    /// given to a page, which the next save does (<c>DesktopLayoutService.Paginate</c>).
    /// </summary>
    [JsonIgnore]
    public string Page { get; set; } = string.Empty;

    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }

    /// <summary>Which widget draws on top where two overlap — higher is nearer the front. Without it the
    /// order is whatever the layout file happens to list, which the user has no way to change.</summary>
    public int ZIndex { get; set; }

    /// <summary>
    /// Which preset dresses this widget, by id. Empty means the default — which is what a widget that has
    /// never been dressed says, and what keeps a fresh layout from naming a preset it does not care about.
    ///
    /// A reference, never a copy. Every appearance value used to live here — around thirty of them per
    /// widget, near-identical across a layout — and changing a look meant editing each one. The reference
    /// is what makes "edit the preset, every widget follows" possible at all.
    /// </summary>
    public string Preset { get; set; } = string.Empty;

    /// <summary>
    /// The folder this widget is in, by name, among the widgets of its page — empty for none (docs/selecao-e-pastas).
    /// A folder is the set of widgets carrying its name and nothing more: no place, size, layer or settings of its own,
    /// so it can never disagree with its widgets, and the file stays a flat list a bad folder cannot take widgets down
    /// with. The third of the idiom, after <see cref="Surface"/> (which screen) and <see cref="Preset"/> (which clothes).
    /// </summary>
    public string Group { get; set; } = string.Empty;

    // --- Content the preset must never hold ---
    //
    // Appearance is shared and travels; these do not. A preset that carried the words would rename every
    // widget wearing it, and the decisive test — the same preset dressing a CPU widget and a network one
    // without editing — would fail on the first caption.

    /// <summary>What a Text widget says. Shown alone, or before the reading when one is chosen — the value
    /// and its unit are formatted by the app, so nobody has to learn a format string to write "CPU".</summary>
    /// <summary>
    /// Whether the reading is drawn at all. Only the kinds whose graphic stands on its own can be asked —
    /// a dial or a bar — and the editor offers it nowhere else.
    ///
    /// Here rather than in the preset, where it started. A preset has to be safe to try on: changing from
    /// one to another should change how things are read, never what is on the screen to read. And the
    /// decision is per widget by nature — two dials side by side, one you read and one that is decoration,
    /// needed two presets differing by a boolean, which is the duplication presets exist to prevent.
    /// </summary>
    public bool ShowValue { get; set; } = true;

    /// <summary>Whether the reading carries its unit. Same reasoning as <see cref="ShowValue"/>: the unit
    /// is information, and whether it is worth repeating depends on what the title above already says —
    /// which is a fact about this widget, not about a palette.</summary>
    public bool ShowUnit { get; set; } = true;

    /// <summary>Which way a bars widget runs. Meaningless to every other kind, which is why the catalogue
    /// declares who can be asked.</summary>
    public BarDirection BarDirection { get; set; } = BarDirection.Vertical;

    /// <summary>What a Shape draws. What is on screen, so the widget's — the preset only paints it.</summary>
    public ShapeForm Form { get; set; } = ShapeForm.Line;

    /// <summary>
    /// How far a widget's figure is turned, in degrees clockwise — a dial's arc, a clock's rings, a chart's plot, the
    /// bars — so designs can lean (João, 2026-11-10: arcs set round a clock). Never its words: the title, its numbers
    /// and a legend stay upright. The widget's box does not turn, so selecting and resizing it are as they were. On the
    /// widget, like <see cref="BarDirection"/>: it is how this widget fits its place. 0 when absent.
    /// </summary>
    public double Angle { get; set; }

    public string Text { get; set; } = string.Empty;

    /// <summary>A Backdrop's or a Picture's picture, or a Shape's drawing: a file name in <c>Documents\Aquila\assets</c>,
    /// never a path, so a page copied to another computer with its assets finds it, and nothing a page says can point
    /// elsewhere. Empty when absent.</summary>
    public string Image { get; set; } = string.Empty;

    public ImageFit ImageFit { get; set; }

    /// <summary>How much of what is behind shows through the picture — on a Backdrop, the preset's colour.</summary>
    public double ImageOpacity { get; set; } = 1;

    /// <summary>A Picture painted in the preset's value colour, at each pixel's lightness, its transparency kept — an icon
    /// of one colour made any, a photo made shades of it (<see cref="Helpers.Pour"/>). The widget's and not the preset's:
    /// a preset that painted every picture would turn the photos on the same page into monochromes. False when absent.
    /// </summary>
    public bool ImagePainted { get; set; }

    /// <summary>What a Clock widget shows. Which of time or date is content; how big it is drawn is not.</summary>
    public ClockFormat ClockFormat { get; set; } = ClockFormat.Time;

    /// <summary>
    /// The rings round a clock. None by default, because that is what every layout written before them says by
    /// saying nothing — those clocks load exactly as they were. A clock made in the editor starts with all three:
    /// the editor sets it when the kind is chosen, not here.
    ///
    /// On the widget rather than in the preset, by the preset's own test: trying one on must never take away a
    /// ring someone was reading the seconds from. The preset says what the rings look like.
    /// </summary>
    public ClockRings Rings { get; set; } = ClockRings.None;

    /// <summary>Whether a clock with rings writes the seconds under the time. Ignored without rings, where
    /// <see cref="ClockFormat"/> already says whether there are seconds.</summary>
    public bool ShowSeconds { get; set; } = true;

    /// <summary>Whether a clock with rings writes the date above the time. Ignored without rings, like
    /// <see cref="ShowSeconds"/>.</summary>
    public bool ShowDate { get; set; } = true;

    /// <summary>Whether a clock with rings sizes its text to fill the middle of them — date, time and seconds
    /// together, as the design it came from does — rather than at the preset's reading size. On by default; off
    /// gives the size back to the preset, for whoever wants to set it there. Ignored without rings.</summary>
    public bool FillRings { get; set; } = true;

    /// <summary>How many readings a chart shows. Readings, not seconds: the time they cover is this times
    /// the poll interval, which the user can change. How much data to show is a question about the data,
    /// not about how it looks.</summary>
    public int PointCount { get; set; } = 60;

    /// <summary>How many rows a list shows. About the data for the same reason <see cref="PointCount"/> is:
    /// how much of a list is on screen is not how it looks. Held between one and
    /// <see cref="Nodes.ListNode.MaxRows"/> by the piece rather than here, since this file is edited by hand.</summary>
    public int ItemCount { get; set; } = 5;

    /// <summary>
    /// Whether each row of a list has a bar under it — and whether a Number has one under its reading, filling as the
    /// reading goes into its limits. Off by default, because that is what every list and Number written before their
    /// bars says by saying nothing — those load exactly as they were, the precedent of <see cref="Rings"/>. One made in
    /// the editor starts with it on (<see cref="Services.WidgetKindInfo.MadeNow"/>), not here.
    ///
    /// On the widget rather than in the preset, by the preset's own test: trying one on must never take away a bar
    /// someone was reading. The preset says what the bar looks like.
    /// </summary>
    public bool ShowBar { get; set; }

    /// <summary>Whether a Number writes the lowest and highest readings of this session under its reading. Off by
    /// default, for the reason <see cref="ShowBar"/> gives; a Number made now starts with it on.</summary>
    public bool ShowMinMax { get; set; }

    /// <summary>Whether a Number draws an arrow beside its reading while it is rising or falling. Off by default, and
    /// off in a Number made now too: an arrow is a second thing moving beside a number, and is asked for.</summary>
    public bool ShowTrend { get; set; }

    /// <summary>Whether a chart draws fine dashed lines, and a Meter or Bars marks across its bars, where the reading
    /// turns elevated and alert — only where a reading has limits. Off when absent, so a widget made before it is drawn
    /// as it was.</summary>
    public bool ShowLimits { get; set; }

    /// <summary>Whether a chart draws a dot on its newest reading, pulsing as each one arrives. Off when absent.
    /// </summary>
    public bool ShowEnd { get; set; }

    /// <summary>Whether a chart's line takes the colour of each reading's state along the way — amber where it was
    /// elevated, red where it was critical — rather than the newest reading's colour throughout; and whether a bar is
    /// painted in the colour of each limit it has passed, a VU meter's. Off when absent.
    /// </summary>
    public bool ColourByReading { get; set; }

    /// <summary>Where a chart or a bars widget writes its readings' numbers, and their names. None when absent — the old
    /// two-reading chart wrote none; a sparkline wrote its one in a corner, and a layout loads it with
    /// <see cref="ReadingPlace.Title"/> unless it had turned it off; a meter or old Bars wrote theirs beside each bar,
    /// and a layout loads them with <see cref="ReadingPlace.Beside"/> unless they had turned it off. It is what is on
    /// screen, so the widget's — the preset once said where the meter's number went (<c>bar.layout</c>).</summary>
    public ReadingPlace ReadingsAt { get; set; }

    /// <summary>Whether a chart writes the top and the bottom of its scale at its left edge. Off when absent.</summary>
    public bool ShowScaleLabels { get; set; }

    /// <summary>Whether a chart rings its first reading's highest point in the window and writes it — and whether each
    /// bar holds its reading's highest of the last <see cref="PointCount"/> readings, letting it fall when that reading
    /// leaves the window. Off when absent.</summary>
    public bool ShowPeak { get; set; }

    /// <summary>Whether each row of a list draws its recent history beside its number. Off by default, for the reason
    /// <see cref="ShowBar"/> gives.</summary>
    public bool ShowSparkline { get; set; }

    /// <summary>Whether a list writes the whole of its source's figure at the end of its title line — every process,
    /// not only the rows shown. Off by default, for the reason <see cref="ShowBar"/> gives.</summary>
    public bool ShowTotal { get; set; }

    /// <summary>How a chart's vertical scale is decided, and its ends when the user decides them. Also
    /// about the data: the same preset should dress a chart pinned to 30–90 and one fitted to its own
    /// readings without knowing the difference.</summary>
    public ChartScale Scale { get; set; } = ChartScale.FromZero;
    public double ScaleMin { get; set; }
    public double ScaleMax { get; set; } = 100;

    public DesktopWidgetDefinition Clone()
    {
        var copy = (DesktopWidgetDefinition)MemberwiseClone();
        copy.Series = Series.Select(s => s.Clone()).ToList();
        return copy;
    }

    /// <summary>
    /// Takes every value of <paramref name="source"/> into THIS object — <see cref="Clone"/> the other way round.
    /// The editor's undo puts a widget back this way rather than swapping in a copy: the element on the desktop, the
    /// panel and the selection all hold this object, and they stay right. Every property, so one added later is
    /// carried without anyone remembering to add it here.
    /// </summary>
    public void CopyFrom(DesktopWidgetDefinition source)
    {
        foreach (var property in typeof(DesktopWidgetDefinition).GetProperties())
            if (property.CanRead && property.CanWrite) property.SetValue(this, property.GetValue(source));
        Series = source.Series.Select(s => s.Clone()).ToList();
    }
}

/// <summary>One reading inside a widget: which sensor, and the colour role it is drawn in.</summary>
public class WidgetSeries
{
    /// <summary>The sensor this reads — or, for a List, the list (<c>/processes/cpu</c>). One field for both:
    /// either way it names what the widget reads, and a second field would be one that is always empty.</summary>
    public string SensorIdentifier { get; set; } = string.Empty;

    /// <summary>
    /// Which ramp in the preset draws this reading. Empty takes the preset's primary.
    ///
    /// A name, not a colour, and no longer a choice between "fixed" and "follows the value" — every reading
    /// follows, and a fixed colour is a ramp whose four stops are the same. One mechanism, no bypass.
    /// </summary>
    public string Ramp { get; set; } = string.Empty;

    /// <summary>What this reading IS — "Cpu.Temperature" — so it can be judged. Stored rather than worked
    /// out at render time: the sensor alone cannot say whether 62 °C is a die or a drive, and the catalog
    /// that CAN say is only consulted while listing sensors.</summary>
    public string Metric { get; set; } = string.Empty;

    /// <summary>What the widget calls this reading where it writes its name — a chart's legend. Empty is the sensor's
    /// own name, which does not always say whose it is: two NVMe drives are both "Composite Temperature".</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>The set this reading is a member of, for a reading made by putting a set in its members' place
    /// (<see cref="ReadingSets.Expand"/>) — never stored. Kept as the set's own object, so a ramp chosen for the set
    /// reaches its members when the widget is next dressed, with no rebuild.</summary>
    [JsonIgnore]
    public WidgetSeries? From { get; init; }

    public WidgetSeries Clone() => (WidgetSeries)MemberwiseClone();
}
