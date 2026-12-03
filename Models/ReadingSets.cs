using System.Text.RegularExpressions;

namespace Aquila.Models;

/// <summary>
/// Readings named as one (docs/paginas-passo-2, phase 2): every sensor of one kind of hardware whose catalogue label is
/// the same once its numbers are taken out — a CPU's "Core #3 Load" is one of "Core # Load", each drive's "Temperature"
/// one of all the drives'. Found, never listed: nothing here names a set, so a drive plugged in joins the drives' sets,
/// and a page made on one machine grows or shrinks to the next.
/// </summary>
public static partial class ReadingSets
{
    /// <summary>What a widget stores for a set, in the field that holds a sensor's identifier — as a List stores its
    /// list: <c>/all/Storage/Temperature</c>.</summary>
    public const string Prefix = "/all/";

    public static bool IsSet(string identifier) => identifier.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>A label without the number it is counted by — LibreHardwareMonitor's "#N" — so "Core #12 Load" is
    /// "Core # Load". Only that number: a model's ("F5-6000J30") is part of a name, and "+12V" is not "+5V".</summary>
    public static string Shape(string label) => Counted().Replace(label, "#");

    public static string IdentifierOf(HardwareKind hardware, string label) => $"{Prefix}{hardware}/{Shape(label)}";

    /// <summary>One member: its sensor's entry, and the name it goes by in the set — its part's when the set spans
    /// several parts, since every drive's sensor is called "Temperature"; none, so the sensor's own, when it does not.
    /// </summary>
    public sealed record Member(SensorEntry Entry, string? Name);

    /// <summary>A set: what it is stored as, the group and the row the picker shows it under, the title a widget made
    /// from it takes, and its members in the catalogue's order.</summary>
    public sealed record Set(string Identifier, string Part, string Name, string Title, IReadOnlyList<Member> Members);

    /// <summary>Every set this machine has, one member or more, in the order the catalogue first meets each.</summary>
    public static IReadOnlyList<Set> All(HardwareNode hardware)
    {
        // Each part by its place in the catalogue, never by its name: two drives of one model are two parts.
        var found = new List<Found>();
        var components = SensorCatalog.GetComponents(hardware);
        for (var at = 0; at < components.Count; at++)
            foreach (var entry in components[at].Sensors)
                if (!string.IsNullOrEmpty(entry.Sensor.Identifier))
                    found.Add(new Found(IdentifierOf(entry.Key.Hardware, entry.Label), at, components[at].Name, entry));

        return [.. found.GroupBy(f => f.Identifier).Select(group => Make(group.Key, [.. group]))];
    }

    private sealed record Found(string Identifier, int At, string Part, SensorEntry Entry);

    private static Set Make(string identifier, List<Found> found)
    {
        var first = found[0];
        var words = Words(Shape(first.Entry.Label));
        var name = $"{words} · all {found.Count}";
        if (found.Select(f => f.At).Distinct().Count() == 1)
            return new Set(identifier, first.Part, name, words, [.. found.Select(f => new Member(f.Entry, null))]);

        // Across parts, each member is its part. Two parts of one name — two drives of one model — are numbered, so a
        // legend never says the same thing twice; and a part with several members adds the sensor's name.
        var seen = new Dictionary<string, int>();
        var members = new List<Member>();
        foreach (var f in found)
        {
            var label = found.Count(g => g.At == f.At) > 1 ? $"{f.Part} {f.Entry.Sensor.Name}" : f.Part;
            seen[label] = seen.GetValueOrDefault(label) + 1;
            members.Add(new Member(f.Entry, seen[label] > 1 ? $"{label} #{seen[label]}" : label));
        }

        var parts = Plural(first.Entry.Key.Hardware);
        return new Set(identifier, $"All {parts}", name, $"{char.ToUpperInvariant(parts[0])}{parts[1..]} · {words}", members);
    }

    /// <summary>The members of the set a widget stores, or none when the name is not a set or this machine has none of
    /// it.</summary>
    public static IReadOnlyList<Member> Members(HardwareNode hardware, string identifier) =>
        IsSet(identifier) ? All(hardware).FirstOrDefault(set => set.Identifier == identifier)?.Members ?? [] : [];

    /// <summary>The readings a widget draws: its own, each set among them put in its members' place, in order. A member
    /// names its set (<see cref="WidgetSeries.From"/>), whose ramp it may take (<see cref="ChosenRamp"/>).</summary>
    public static IEnumerable<WidgetSeries> Expand(IEnumerable<WidgetSeries> series, HardwareNode hardware)
    {
        foreach (var reading in series)
        {
            if (!IsSet(reading.SensorIdentifier))
            {
                yield return reading;
                continue;
            }

            foreach (var member in Members(hardware, reading.SensorIdentifier))
                yield return new WidgetSeries
                {
                    SensorIdentifier = member.Entry.Sensor.Identifier!,
                    Metric = member.Entry.Key.ToString(),
                    Label = member.Name ?? string.Empty,
                    From = reading,
                };
        }
    }

    /// <summary>
    /// The ramp a reading chose: its own; for a set's member, the set's where the kind draws every reading in one
    /// (<paramref name="shared"/>), and none elsewhere — so it takes the ramp of its place, as readings chosen one by one
    /// do, or every line of a chart would be one colour. Asked when the widget is dressed, so a ramp chosen for the set,
    /// or bars moved into a legend, reach the members without a rebuild.
    /// </summary>
    public static string? ChosenRamp(WidgetSeries reading, bool shared) =>
        reading.From is { } set ? (shared ? set.Ramp : null) : reading.Ramp;

    /// <summary>A shape in words: "Core # Load" is "Core Load", "DIMM (#) Temperature" is "DIMM Temperature".</summary>
    private static string Words(string shape) =>
        Spaces().Replace(shape.Replace("(#)", string.Empty).Replace("#", string.Empty), " ").Trim();

    /// <summary>Parts of a kind in a sentence: "All drives", "All GPUs".</summary>
    private static string Plural(HardwareKind hardware) => hardware switch
    {
        HardwareKind.Cpu => "CPUs",
        HardwareKind.Gpu => "GPUs",
        HardwareKind.Storage => "drives",
        HardwareKind.Network => "networks",
        _ => hardware.ToString().ToLowerInvariant(),
    };

    [GeneratedRegex("#[0-9]+")]
    private static partial Regex Counted();

    [GeneratedRegex(" {2,}")]
    private static partial Regex Spaces();
}
