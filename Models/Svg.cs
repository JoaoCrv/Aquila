using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace Aquila.Models;

/// <summary>
/// A drawing read from an SVG (docs/cores-e-formas, phase 2b): where it is filled, where it is stroked and how — never
/// its colours, which are the preset's. <see cref="Frame"/> is the viewBox, or the width and height when there is
/// none, or null when it says neither and the drawing's own bounds will do.
/// </summary>
public sealed record SvgDrawing(SvgBox? Frame, IReadOnlyList<SvgShape> Shapes);

public readonly record struct SvgBox(double X, double Y, double Width, double Height);

/// <summary>One element as a path: its data with every segment spelt out, the transform that places it, and what is
/// painted — filled (and by which rule), stroked, how thick, how a stroke ends and turns.</summary>
public sealed record SvgShape(string Data, SvgMatrix Matrix, bool Filled, bool EvenOdd, bool Stroked, double StrokeWidth,
    SvgCap Cap, SvgJoin Join);

public enum SvgCap { Butt, Round, Square }

public enum SvgJoin { Miter, Round, Bevel }

/// <summary>SVG's matrix(a b c d e f): the point (x, y) goes to (a·x + c·y + e, b·x + d·y + f).</summary>
public readonly record struct SvgMatrix(double A, double B, double C, double D, double E, double F)
{
    public static readonly SvgMatrix Identity = new(1, 0, 0, 1, 0, 0);

    /// <summary>This one first, then <paramref name="next"/>.</summary>
    public SvgMatrix Then(SvgMatrix next) => new(
        A * next.A + B * next.C, A * next.B + B * next.D,
        C * next.A + D * next.C, C * next.B + D * next.D,
        E * next.A + F * next.C + next.E, E * next.B + F * next.D + next.F);

    /// <summary>How much it scales a length: what a stroke's width is multiplied by.</summary>
    public double Scale => Math.Sqrt(Math.Abs(A * D - B * C));

    public bool IsFinite =>
        double.IsFinite(A) && double.IsFinite(B) && double.IsFinite(C) && double.IsFinite(D) && double.IsFinite(E)
        && double.IsFinite(F);
}

/// <summary>
/// Reads the geometry of an SVG and nothing else. An SVG can carry scripts, styles, fonts and references to other
/// files; this reads no DTD, fetches nothing and runs nothing — only the elements that draw a shape (path, rect,
/// circle, ellipse, line, polyline, polygon), the groups round them, the transforms that place them and the plain rules
/// of a &lt;style&gt; (a tag, classes, an id — what Illustrator and icon sites write). What it does not understand it
/// leaves out, as a browser draws a path up to its first error. Never throws: what is not an SVG is null.
/// </summary>
public static class Svg
{
    /// <summary>Far more than any logo or icon. An SVG with a photo inside can be longer, and the photo is the part this
    /// would not draw.</summary>
    public const int Longest = 4_000_000;

    /// <summary>The most shapes read from one file; the rest are left out.</summary>
    public const int MostShapes = 10_000;

    /// <summary>The most &lt;style&gt; rules read from one file: every element is tried against each.</summary>
    public const int MostRules = 1_000;

    private const string Commands = "MmZzLlHhVvCcSsQqTtAa";

    private static readonly XmlReaderSettings Settings = new()
    {
        DtdProcessing = DtdProcessing.Ignore,
        XmlResolver = null,
        MaxCharactersInDocument = Longest,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        IgnoreWhitespace = true,
    };

    // What an element takes from its parent: where it is, and how it is painted. An opacity only matters at nought,
    // where the paint is not there at all.
    private sealed record Style(SvgMatrix Matrix, bool Fill, double FillOpacity, bool EvenOdd, bool Stroke,
        double StrokeOpacity, double Width, SvgCap Cap, SvgJoin Join);

    // One selector of a <style> rule — a tag, classes and an id, all optional; never a descendant or a state — with what
    // the rule says and its weight: an id outweighs any classes, a class any tag, and the later of two equals wins.
    private sealed record Rule(string? Tag, string[] Classes, string? Id, int Weight, List<(string Name, string Value)> Says)
    {
        public bool Matches(string tag, string[] classes, string? id) =>
            (Tag is null || Tag == tag) && (Id is null || Id == id) && Classes.All(classes.Contains);
    }

    private static readonly Regex Selector = new(@"^(\*|[A-Za-z][\w-]*)?((?:[.#][\w-]+)*)$");

    public static SvgDrawing? Read(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > Longest) return null;

        try
        {
            using var reader = XmlReader.Create(new StringReader(text), Settings);
            if (reader.MoveToContent() != XmlNodeType.Element || reader.LocalName != "svg") return null;

            var rules = new List<Rule>();
            var root = Attributes(reader, rules);
            var shapes = new List<SvgShape>();
            var drawing = new SvgDrawing(Frame(root), shapes);
            if (reader.IsEmptyElement) return drawing;

            // A stack rather than recursion, so no file is deep enough to run out of it. Null: inside something that is
            // left out, with everything in it.
            var parents = new Stack<Style?>();
            parents.Push(Take(new Style(SvgMatrix.Identity, true, 1, false, false, 1, 1, SvgCap.Butt, SvgJoin.Miter), root));

            // A <style>'s rules reach the elements after it, wherever it is — inside <defs> too. Every file seen puts it
            // first.
            var inStyle = false;
            while (reader.Read() && parents.Count > 0)
            {
                if (reader.NodeType == XmlNodeType.EndElement)
                {
                    parents.Pop();
                    inStyle = false;
                }
                if (inStyle && reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) Css(reader.Value, rules);
                if (reader.NodeType != XmlNodeType.Element) continue;

                var (name, empty) = (reader.LocalName, reader.IsEmptyElement);
                inStyle = name == "style" && !empty;
                var style = parents.Peek() is { } parent ? Visit(name, Attributes(reader, rules), parent, shapes) : null;
                if (!empty) parents.Push(style);
            }
            return drawing;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    // A group passes its style on; a shape is added; anything else — defs, text, images, scripts, styles — is left out
    // with everything inside it, as is whatever is hidden or wholly transparent.
    private static Style? Visit(string name, Dictionary<string, string> a, Style parent, List<SvgShape> shapes)
    {
        if (Get(a, "display") == "none" || Number(Get(a, "opacity")) <= 0) return null;

        var style = Take(parent, a);
        if (name is "g" or "svg" or "a" or "switch") return style;

        var data = name switch
        {
            "path" => Path(Get(a, "d") ?? ""),
            "rect" => Rect(a),
            "circle" => Ellipse(Length(a, "cx"), Length(a, "cy"), Length(a, "r"), Length(a, "r")),
            "ellipse" => Ellipse(Length(a, "cx"), Length(a, "cy"), Length(a, "rx"), Length(a, "ry")),
            "line" => $"M{F(Length(a, "x1"))} {F(Length(a, "y1"))} L{F(Length(a, "x2"))} {F(Length(a, "y2"))}",
            "polyline" => Points(Get(a, "points") ?? "", closed: false),
            "polygon" => Points(Get(a, "points") ?? "", closed: true),
            _ => "",
        };

        // A line has no inside to fill.
        var filled = style.Fill && style.FillOpacity > 0 && name != "line";
        var stroked = style.Stroke && style.StrokeOpacity > 0 && style.Width > 0;
        if (data.Length > 0 && (filled || stroked) && style.Matrix.IsFinite && shapes.Count < MostShapes)
            shapes.Add(new SvgShape(data, style.Matrix, filled, style.EvenOdd, stroked, style.Width, style.Cap, style.Join));
        return null;
    }

    // The parent's style with what this element says over it. A transform here comes before the parent's.
    private static Style Take(Style parent, Dictionary<string, string> a)
    {
        var style = parent with { Matrix = Transform(Get(a, "transform")).Then(parent.Matrix) };
        if (Get(a, "fill") is { } fill) style = style with { Fill = Painted(fill) };
        if (Get(a, "stroke") is { } stroke) style = style with { Stroke = Painted(stroke) };
        if (Number(Get(a, "fill-opacity")) is double fillOpacity) style = style with { FillOpacity = fillOpacity };
        if (Number(Get(a, "stroke-opacity")) is double strokeOpacity) style = style with { StrokeOpacity = strokeOpacity };
        if (Number(Get(a, "stroke-width")) is double width && width >= 0) style = style with { Width = width };
        if (Get(a, "fill-rule") is { } rule) style = style with { EvenOdd = rule == "evenodd" };
        if (Get(a, "stroke-linecap") is { } cap)
            style = style with { Cap = cap switch { "round" => SvgCap.Round, "square" => SvgCap.Square, _ => SvgCap.Butt } };
        if (Get(a, "stroke-linejoin") is { } join)
            style = style with { Join = join switch { "round" => SvgJoin.Round, "bevel" => SvgJoin.Bevel, _ => SvgJoin.Miter } };
        return style;
    }

    // Any colour, a gradient or currentColor is painted — in the preset's colour, not its own.
    private static bool Painted(string value) => value is not ("none" or "transparent");

    // An element's attributes, with the <style> rules that match it written over them, the weightier later, and its
    // style="" over those — as CSS ranks the three.
    private static Dictionary<string, string> Attributes(XmlReader reader, List<Rule> rules)
    {
        var tag = reader.LocalName;
        var a = new Dictionary<string, string>(StringComparer.Ordinal);
        if (reader.MoveToFirstAttribute())
        {
            do a[reader.LocalName] = reader.Value;
            while (reader.MoveToNextAttribute());
            reader.MoveToElement();
        }

        if (rules.Count > 0)
        {
            var classes = a.TryGetValue("class", out var c) ? c.Split(' ', StringSplitOptions.RemoveEmptyEntries) : [];
            var id = a.GetValueOrDefault("id");
            foreach (var rule in rules.Where(r => r.Matches(tag, classes, id)).OrderBy(r => r.Weight))
                foreach (var (name, value) in rule.Says) a[name] = value;
        }

        if (a.TryGetValue("style", out var style))
            foreach (var (name, value) in Declarations(style)) a[name] = value;
        return a;
    }

    // "name: value; name: value", as a style="" and a rule's body write it.
    private static IEnumerable<(string Name, string Value)> Declarations(string text)
    {
        foreach (var declaration in text.Split(';'))
            if (declaration.IndexOf(':') is var colon && colon > 0)
                yield return (declaration[..colon].Trim(), declaration[(colon + 1)..].Trim());
    }

    // The rules in a <style>'s text, comments out. Scanned by hand, never by a pattern over the whole text, which a long
    // enough file could keep busy. A rule inside another (@media) is read as if alone; an at-rule itself is not a
    // selector and is left out.
    private static void Css(string text, List<Rule> rules)
    {
        var css = new StringBuilder();
        for (var i = 0; i < text.Length;)
        {
            var open = text.IndexOf("/*", i, StringComparison.Ordinal);
            css.Append(text, i, (open < 0 ? text.Length : open) - i);
            var close = open < 0 ? -1 : text.IndexOf("*/", open + 2, StringComparison.Ordinal);
            i = close < 0 ? text.Length : close + 2;
        }

        var all = css.ToString();
        for (var i = 0; i < all.Length;)
        {
            var open = all.IndexOf('{', i);
            var close = open < 0 ? -1 : all.IndexOf('}', open);
            if (close < 0) return;

            var says = Declarations(all[(open + 1)..close]).ToList();
            foreach (var selector in all[i..open].Split(','))
                if (rules.Count < MostRules && Selector.Match(selector.Trim()) is { Success: true, Length: > 0 } m)
                {
                    var tag = m.Groups[1].Value is "" or "*" ? null : m.Groups[1].Value;
                    var (classes, ids) = (new List<string>(), new List<string>());
                    foreach (Match part in Regex.Matches(m.Groups[2].Value, @"([.#])([\w-]+)"))
                        (part.Groups[1].Value == "." ? classes : ids).Add(part.Groups[2].Value);

                    // An element has one id, so a selector naming two matches nothing.
                    if (ids.Count <= 1)
                        rules.Add(new Rule(tag, [.. classes], ids.FirstOrDefault(),
                            ids.Count * 100 + classes.Count * 10 + (tag is null ? 0 : 1), says));
                }
            i = close + 1;
        }
    }

    // A value, or null where there is none — "inherit" included, which is what saying nothing already does.
    private static string? Get(Dictionary<string, string> a, string name) =>
        a.TryGetValue(name, out var value) && value.Trim() is { Length: > 0 } v && v != "inherit" ? v : null;

    private static SvgBox? Frame(Dictionary<string, string> a)
    {
        if (Get(a, "viewBox") is { } box && Numbers(box) is [var x, var y, var w, var h] && w > 0 && h > 0)
            return new SvgBox(x, y, w, h);

        return Number(Get(a, "width")) is double width && width > 0 && Number(Get(a, "height")) is double height && height > 0
            ? new SvgBox(0, 0, width, height)
            : null;
    }

    // A length as an attribute writes it: a number, perhaps in px. Other units (%, em, cm) are not read.
    private static double? Number(string? text)
    {
        if (text is null) return null;
        if (text.EndsWith("px", StringComparison.Ordinal)) text = text[..^2];
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n)
            ? n
            : null;
    }

    private static double Length(Dictionary<string, string> a, string name) => Number(Get(a, name)) ?? 0;

    private static string Rect(Dictionary<string, string> a)
    {
        var (x, y, w, h) = (Length(a, "x"), Length(a, "y"), Length(a, "width"), Length(a, "height"));
        if (w <= 0 || h <= 0) return "";

        // One radius given stands for both, as SVG says.
        var (rx, ry) = (Number(Get(a, "rx")), Number(Get(a, "ry")));
        var (r, s) = (Math.Clamp(rx ?? ry ?? 0, 0, w / 2), Math.Clamp(ry ?? rx ?? 0, 0, h / 2));
        if (r <= 0 || s <= 0) return $"M{F(x)} {F(y)} H{F(x + w)} V{F(y + h)} H{F(x)} Z";

        var corner = $"A{F(r)} {F(s)} 0 0 1";
        return $"M{F(x + r)} {F(y)} H{F(x + w - r)} {corner} {F(x + w)} {F(y + s)} V{F(y + h - s)} "
            + $"{corner} {F(x + w - r)} {F(y + h)} H{F(x + r)} {corner} {F(x)} {F(y + h - s)} V{F(y + s)} "
            + $"{corner} {F(x + r)} {F(y)} Z";
    }

    private static string Ellipse(double cx, double cy, double rx, double ry)
    {
        if (rx <= 0 || ry <= 0) return "";
        var half = $"A{F(rx)} {F(ry)} 0 1 0";
        return $"M{F(cx - rx)} {F(cy)} {half} {F(cx + rx)} {F(cy)} {half} {F(cx - rx)} {F(cy)} Z";
    }

    private static string Points(string text, bool closed)
    {
        var n = Numbers(text);
        if (n.Count < 4) return "";

        var o = new StringBuilder($"M{F(n[0])} {F(n[1])}");
        for (var i = 2; i + 1 < n.Count; i += 2) o.Append($" L{F(n[i])} {F(n[i + 1])}");
        if (closed) o.Append(" Z");
        return o.ToString();
    }

    /// <summary>
    /// Path data with nothing left to guess: every segment under its own letter (pairs after a move are lines, as SVG
    /// says), every number written out and an arc's flags apart — "1.5.5" is two numbers and "a1 1 0 01 2 2" has two
    /// flags, which WPF's path language would read otherwise. Up to the first error, as SVG draws a path; empty when it
    /// does not begin with a move.
    /// </summary>
    public static string Path(string d)
    {
        var o = new StringBuilder();
        var i = 0;
        var command = '\0';
        while (true)
        {
            while (i < d.Length && char.IsWhiteSpace(d[i])) i++;
            if (i >= d.Length) break;

            if (char.IsAsciiLetter(d[i]))
            {
                var letter = d[i++];
                if (!Commands.Contains(letter) || (command == '\0' && letter is not ('M' or 'm'))) break;
                command = letter;
                if (command is 'Z' or 'z')
                {
                    o.Append(" Z");
                    continue;
                }
            }
            else if (command is '\0' or 'Z' or 'z') break;

            var mark = o.Length;
            o.Append(' ').Append(command);
            for (var k = 0; k < Arguments(command); k++)
            {
                var n = command is 'A' or 'a' && k is 3 or 4 ? Flag(d, ref i) : Next(d, ref i);
                if (n is null)
                {
                    o.Length = mark;
                    return o.ToString().Trim();
                }
                o.Append(' ').Append(F(n.Value));
            }

            if (command == 'M') command = 'L';
            else if (command == 'm') command = 'l';
        }
        return o.ToString().Trim();
    }

    private static int Arguments(char command) => char.ToUpperInvariant(command) switch
    {
        'H' or 'V' => 1,
        'M' or 'L' or 'T' => 2,
        'S' or 'Q' => 4,
        'C' => 6,
        _ => 7,
    };

    // A transform list as SVG writes it: in "translate(10 20) rotate(45)" the turn comes first. One that does not
    // read is no transform at all.
    private static SvgMatrix Transform(string? text)
    {
        var m = SvgMatrix.Identity;
        if (text is null) return m;

        var i = 0;
        while (true)
        {
            while (i < text.Length && (char.IsWhiteSpace(text[i]) || text[i] == ',')) i++;
            if (i >= text.Length) return m;

            var start = i;
            while (i < text.Length && char.IsAsciiLetter(text[i])) i++;
            var name = text[start..i];
            var open = text.IndexOf('(', i);
            var close = open < 0 ? -1 : text.IndexOf(')', open);
            if (close < 0 || text[i..open].Trim().Length > 0) return SvgMatrix.Identity;

            if (Function(name, Numbers(text[(open + 1)..close])) is not { } step) return SvgMatrix.Identity;
            m = step.Then(m);
            i = close + 1;
        }
    }

    private static SvgMatrix? Function(string name, List<double> n) => (name, n.Count) switch
    {
        ("matrix", 6) => new SvgMatrix(n[0], n[1], n[2], n[3], n[4], n[5]),
        ("translate", 1) => Move(n[0], 0),
        ("translate", 2) => Move(n[0], n[1]),
        ("scale", 1) => new SvgMatrix(n[0], 0, 0, n[0], 0, 0),
        ("scale", 2) => new SvgMatrix(n[0], 0, 0, n[1], 0, 0),
        ("rotate", 1) => Turn(n[0]),
        ("rotate", 3) => Move(-n[1], -n[2]).Then(Turn(n[0])).Then(Move(n[1], n[2])),
        ("skewX", 1) => new SvgMatrix(1, 0, Math.Tan(n[0] * Math.PI / 180), 1, 0, 0),
        ("skewY", 1) => new SvgMatrix(1, Math.Tan(n[0] * Math.PI / 180), 0, 1, 0, 0),
        _ => null,
    };

    private static SvgMatrix Move(double x, double y) => new(1, 0, 0, 1, x, y);

    private static SvgMatrix Turn(double degrees)
    {
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        return new SvgMatrix(cos, sin, -sin, cos, 0, 0);
    }

    // Every number in a list, up to the first thing that is not one.
    private static List<double> Numbers(string text)
    {
        var list = new List<double>();
        var i = 0;
        while (Next(text, ref i) is { } n) list.Add(n);
        return list;
    }

    // Spaces, and at most one comma, between two numbers.
    private static void Gap(string s, ref int i)
    {
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        if (i < s.Length && s[i] == ',') i++;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
    }

    // One number in SVG's grammar, where "10-5" and "1.5.5" are two each — or null, leaving the place where it stopped.
    private static double? Next(string s, ref int i)
    {
        var before = i;
        Gap(s, ref i);
        var start = i;
        if (i < s.Length && s[i] is '+' or '-') i++;

        var digits = 0;
        while (i < s.Length && char.IsAsciiDigit(s[i])) (i, digits) = (i + 1, digits + 1);
        if (i < s.Length && s[i] == '.')
            for (i++; i < s.Length && char.IsAsciiDigit(s[i]); i++) digits++;

        if (digits > 0 && i < s.Length && s[i] is 'e' or 'E')
        {
            // "2em" is a number and a unit, not an exponent.
            var e = i + 1;
            if (e < s.Length && s[e] is '+' or '-') e++;
            if (e < s.Length && char.IsAsciiDigit(s[e]))
                for (i = e; i < s.Length && char.IsAsciiDigit(s[i]); i++) { }
        }

        if (digits > 0 && double.TryParse(s.AsSpan(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture,
                out var n) && double.IsFinite(n))
            return n;

        i = before;
        return null;
    }

    // An arc's flag: one character, 0 or 1, with no space needed after it.
    private static double? Flag(string s, ref int i)
    {
        Gap(s, ref i);
        if (i >= s.Length || s[i] is not ('0' or '1')) return null;
        return s[i++] - '0';
    }

    private static string F(double n) => n.ToString("0.######", CultureInfo.InvariantCulture);
}
