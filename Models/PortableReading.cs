using System;
using System.Collections.Generic;
using Aquila.Models.Nodes;

namespace Aquila.Models;

/// <summary>
/// A reading as another machine can find it (docs/partilha-paginas, #28). A widget stores the identifier
/// LibreHardwareMonitor gives a sensor on THIS machine — <c>/gpu-amd/0/temperature/0</c> — which another machine calls
/// something else. Written in a shared page instead: <c>/one/Gpu/0/GPU Core Temperature</c>, the kind of part, its place
/// among the parts of that kind, and the catalogue's label — what the catalogue knows of every sensor, in the idiom of
/// a set (<see cref="ReadingSets"/>, <c>/all/{Hardware}/{Label}</c>).
///
/// Only at the edges: a page is written portable when it is exported, and resolved when it is imported. The pages on
/// disk keep this machine's identifiers, so an older Aquila still reads them.
/// </summary>
public static class PortableReading
{
    public const string Prefix = "/one/";

    public static bool IsPortable(string identifier) => identifier.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>The portable form of a sensor this machine reads — or the identifier as it is when it is not one: a
    /// set and a list already travel, and a sensor this machine does not report has nothing to be written as.</summary>
    public static string Of(string identifier, HardwareNode hardware)
    {
        foreach (var (kind, at, entry) in Entries(hardware))
            if (entry.Sensor.Identifier == identifier) return $"{Prefix}{kind}/{at}/{entry.Label}";
        return identifier;
    }

    /// <summary>
    /// This machine's identifier for a portable reading: the same part with the same label, or else the first part of
    /// that kind with that label — a page made beside an integrated GPU finds the graphics card's temperature on a
    /// machine with only the card. Null when no part has it. Anything that is not portable comes back as it is.
    /// </summary>
    public static string? Resolve(string identifier, HardwareNode hardware)
    {
        if (!IsPortable(identifier)) return identifier;
        var parts = identifier[Prefix.Length..].Split('/', 3);
        if (parts.Length != 3 || !Enum.TryParse<HardwareKind>(parts[0], out var kind) || !int.TryParse(parts[1], out var place))
            return null;

        string? first = null;
        foreach (var (k, at, entry) in Entries(hardware))
        {
            if (k != kind || entry.Label != parts[2]) continue;
            if (at == place) return entry.Sensor.Identifier;
            first ??= entry.Sensor.Identifier;
        }
        return first;
    }

    /// <summary>Every sensor the catalogue lists with an identifier, with its part's kind and that part's place among
    /// the parts of the same kind — counted, never named: two drives of one model are two parts.</summary>
    private static IEnumerable<(HardwareKind Kind, int At, SensorEntry Entry)> Entries(HardwareNode hardware)
    {
        var counted = new Dictionary<HardwareKind, int>();
        foreach (var component in SensorCatalog.GetComponents(hardware))
        {
            if (component.Sensors.Count == 0) continue;
            var kind = component.Sensors[0].Key.Hardware;
            var at = counted.GetValueOrDefault(kind);
            counted[kind] = at + 1;
            foreach (var entry in component.Sensors)
                if (!string.IsNullOrEmpty(entry.Sensor.Identifier)) yield return (kind, at, entry);
        }
    }
}
