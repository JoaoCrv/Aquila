using System.Globalization;

namespace Aquila.Models;

/// <summary>A colour as a paint holds it: red, green, blue and how opaque, each 0 to 255.</summary>
public readonly record struct Rgba(byte R, byte G, byte B, byte A)
{
    /// <summary>"#RRGGBB" when opaque, "#RRGGBBAA" when not — CSS's order, alpha last.</summary>
    public string Hex => A == 255 ? $"#{R:X2}{G:X2}{B:X2}" : $"#{R:X2}{G:X2}{B:X2}{A:X2}";
}

public enum PaintKind { Solid, Linear, Radial }

/// <summary>A colour at a place along a gradient, 0 at its start and 1 at its end.</summary>
public readonly record struct PaintStop(Rgba Colour, double Offset);

/// <summary>
/// A colour or a gradient, as a preset writes it: a piece of CSS (docs/cores-e-formas, phase 1). Read here and
/// nowhere else, written back the same way, and drawn by <c>Helpers.PaintBrush</c>.
///
/// What is understood: <c>#RGB</c>, <c>#RGBA</c>, <c>#RRGGBB</c>, <c>#RRGGBBAA</c> (CSS's order, alpha last),
/// <c>rgb()</c> and <c>rgba()</c> with commas or spaces, <c>linear-gradient()</c> with an angle in <c>deg</c> or
/// <c>turn</c> or a <c>to right</c>, and <c>radial-gradient()</c>, drawn as an ellipse that fills the box (a shape
/// written before the stops — <c>circle</c>, <c>ellipse at center</c> — is read past). A stop with no place is put
/// where CSS puts it. Anything else is not a paint, and the reader says so rather than guess.
///
/// Every <c>#RRGGBB</c> a preset held before is a paint, and draws as it did.
/// </summary>
public sealed class Paint
{
    public PaintKind Kind { get; }

    /// <summary>A linear gradient's direction, in CSS degrees: 0 points up, 90 right, 180 — the default — down.</summary>
    public double Angle { get; }

    /// <summary>One for a solid colour; two or more for a gradient, in order along it.</summary>
    public IReadOnlyList<PaintStop> Stops { get; }

    public Paint(PaintKind kind, double angle, IReadOnlyList<PaintStop> stops)
    {
        Kind = kind;
        Angle = Turned(angle);
        Stops = stops;
    }

    public static Paint Solid(Rgba colour) => new(PaintKind.Solid, 180, [new PaintStop(colour, 0)]);

    /// <summary>The paint a text describes, or null when it describes none.</summary>
    public static Paint? Read(string? text)
    {
        // Far longer than any paint anyone writes; past it, a field holds something else.
        if (string.IsNullOrWhiteSpace(text) || text.Length > 4096) return null;

        var s = text.Trim();
        if (Inside(s, "linear-gradient") is { } linear) return Gradient(PaintKind.Linear, linear);
        if (Inside(s, "radial-gradient") is { } radial) return Gradient(PaintKind.Radial, radial);
        return Colour(s) is { } colour ? Solid(colour) : null;
    }

    /// <summary>The paint as a preset stores it: the shortest CSS that says it, every stop with its place.</summary>
    public string Write()
    {
        if (Kind == PaintKind.Solid) return Stops[0].Colour.Hex;

        var stops = string.Join(", ", Stops.Select(s => $"{s.Colour.Hex} {Number(s.Offset * 100)}%"));
        return Kind == PaintKind.Linear
            ? $"linear-gradient({Number(Turned(Math.Round(Angle, 2)))}deg, {stops})"
            : $"radial-gradient({stops})";
    }

    private static Paint? Gradient(PaintKind kind, string inside)
    {
        if (Split(inside) is not { } parts) return null;

        var angle = 180d;
        var first = 0;
        if (Stop(parts[0]) is null)
        {
            if (kind == PaintKind.Linear && Direction(parts[0]) is { } direction) angle = direction;
            else if (kind != PaintKind.Radial || !parts[0].All(c => char.IsLetter(c) || c is ' ' or '-')) return null;
            first = 1;
        }

        var stops = new List<(Rgba Colour, double? At)>();
        for (var i = first; i < parts.Count; i++)
        {
            if (Stop(parts[i]) is not { } stop) return null;
            stops.Add(stop);
        }

        return stops.Count < 2 ? null : new Paint(kind, angle, Place(stops));
    }

    /// <summary>Where CSS puts a stop that gives no place: the first at the start, the last at the end, the ones
    /// between spread evenly — and none before the one ahead of it.</summary>
    private static PaintStop[] Place(List<(Rgba Colour, double? At)> stops)
    {
        var at = stops.Select(s => s.At).ToArray();
        at[0] ??= 0;
        at[^1] ??= 1;

        var highest = at[0]!.Value;
        for (var i = 1; i < at.Length; i++)
            if (at[i] is { } given) at[i] = highest = Math.Max(highest, given);

        for (var i = 1; i < at.Length; i++)
        {
            if (at[i] is not null) continue;
            var next = i;
            while (at[next] is null) next++;
            double from = at[i - 1]!.Value, to = at[next]!.Value;
            for (var k = i; k < next; k++) at[k] = from + (to - from) * (k - i + 1) / (next - i + 1);
            i = next;
        }

        return [.. stops.Select((s, i) => new PaintStop(s.Colour, at[i]!.Value))];
    }

    private static (Rgba Colour, double? At)? Stop(string part)
    {
        var colour = part;
        double? at = null;

        var space = LastSpace(part);
        if (part.EndsWith('%') && space > 0)
        {
            if (Number(part[(space + 1)..^1]) is not { } percent) return null;
            at = Math.Clamp(percent / 100, 0, 1);
            colour = part[..space];
        }

        return Colour(colour) is { } c ? (c, at) : null;
    }

    private static double? Direction(string part)
    {
        var p = part.Trim().ToLowerInvariant();
        if (p.EndsWith("deg")) return Number(p[..^3]);
        if (p.EndsWith("turn")) return Number(p[..^4]) * 360;

        return string.Join(' ', p.Split(' ', StringSplitOptions.RemoveEmptyEntries)) switch
        {
            "to top" => 0,
            "to top right" or "to right top" => 45,
            "to right" => 90,
            "to bottom right" or "to right bottom" => 135,
            "to bottom" => 180,
            "to bottom left" or "to left bottom" => 225,
            "to left" => 270,
            "to top left" or "to left top" => 315,
            _ => null,
        };
    }

    private static Rgba? Colour(string text)
    {
        var s = text.Trim();
        if (s.StartsWith('#')) return Hex(s[1..]);
        if ((Inside(s, "rgb") ?? Inside(s, "rgba")) is not { } inside) return null;

        // "255, 136, 0", "255 136 0 / 50%" and "255,136,0,0.5" alike.
        var values = inside.Split([',', ' ', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (values.Length is not (3 or 4)) return null;

        byte? Channel(string v, double whole, double scale) =>
            (v.EndsWith('%') ? Number(v[..^1]) * whole / 100 : Number(v)) is { } n
                ? (byte)Math.Round(Math.Clamp(n, 0, whole) * scale)
                : null;

        var (r, g, b) = (Channel(values[0], 255, 1), Channel(values[1], 255, 1), Channel(values[2], 255, 1));
        var a = values.Length == 4 ? Channel(values[3], 1, 255) : 255;
        return r is null || g is null || b is null || a is null ? null : new Rgba(r.Value, g.Value, b.Value, a.Value);
    }

    private static Rgba? Hex(string h)
    {
        if (!h.All(Uri.IsHexDigit)) return null;

        byte Two(int i) => Convert.ToByte(h.Substring(i, 2), 16);
        byte One(int i) => (byte)(Convert.ToByte(h.Substring(i, 1), 16) * 17);

        return h.Length switch
        {
            3 => new Rgba(One(0), One(1), One(2), 255),
            4 => new Rgba(One(0), One(1), One(2), One(3)),
            6 => new Rgba(Two(0), Two(2), Two(4), 255),
            8 => new Rgba(Two(0), Two(2), Two(4), Two(6)),
            _ => null,
        };
    }

    /// <summary>What lies inside <c>name( … )</c>, or null when the text is not that.</summary>
    private static string? Inside(string s, string name) =>
        s.Length > name.Length + 1 && s.StartsWith(name + "(", StringComparison.OrdinalIgnoreCase) && s.EndsWith(')')
            ? s[(name.Length + 1)..^1]
            : null;

    /// <summary>The parts between the commas that are not inside brackets: a gradient's direction and stops, each
    /// stop's own <c>rgba( , , , )</c> kept whole. Null for unbalanced brackets or an empty part.</summary>
    private static List<string>? Split(string s)
    {
        var parts = new List<string>();
        var (depth, start) = (0, 0);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '(') depth++;
            else if (s[i] == ')' && --depth < 0) return null;
            else if (s[i] == ',' && depth == 0)
            {
                parts.Add(s[start..i].Trim());
                start = i + 1;
            }
        }

        parts.Add(s[start..].Trim());
        return depth != 0 || parts.Any(p => p.Length == 0) ? null : parts;
    }

    /// <summary>The last space outside brackets — what separates a stop's colour from its place.</summary>
    private static int LastSpace(string s)
    {
        var depth = 0;
        for (var i = s.Length - 1; i >= 0; i--)
        {
            if (s[i] == ')') depth++;
            else if (s[i] == '(') depth--;
            else if (s[i] == ' ' && depth == 0) return i;
        }

        return -1;
    }

    private static double? Number(string text) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n)
            ? n
            : null;

    private static string Number(double n) => Math.Round(n, 2).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>An angle brought into 0 to 360.</summary>
    private static double Turned(double degrees)
    {
        var a = degrees % 360;
        if (a < 0) a += 360;
        return a >= 360 || !double.IsFinite(a) ? 0 : a;
    }
}
