using System.Text.RegularExpressions;

namespace Aquila.Services.EditMode;

/// <summary>
/// Folders (docs/selecao-e-pastas): a name the widgets of one page share — see
/// <see cref="Models.DesktopWidgetDefinition.Group"/>. Pure: the name a new folder or a copy takes, and the order the
/// edit bar lists them in.
/// </summary>
public static partial class Folders
{
    /// <summary>The name a new folder takes: "Group 1", "Group 2"… — the first the page has not taken.</summary>
    public static string NewName(IEnumerable<string> taken) => Free("Group", 1, taken);

    /// <summary>The name a folder copied whole takes: its own, numbered on — "CPU" gives "CPU 2", "CPU 2" gives "CPU 3".
    /// </summary>
    public static string CopyName(string name, IEnumerable<string> taken)
    {
        var numbered = Numbered().Match(name);
        return Free(numbered.Success ? numbered.Groups[1].Value : name, 2, taken);
    }

    private static string Free(string stem, int from, IEnumerable<string> taken)
    {
        var names = taken.ToHashSet();
        for (var n = from; ; n++)
            if (!names.Contains($"{stem} {n}")) return $"{stem} {n}";
    }

    [GeneratedRegex(@"^(.*\S) \d+$")]
    private static partial Regex Numbered();

    /// <summary>
    /// One page's widgets as the edit bar lists them, given each one's folder ("" for none), front first: every folder
    /// where its frontmost widget stands, holding its widgets in the same order; a widget in no folder by itself. Each
    /// entry is the folder's name — "" for a widget alone — and the positions it holds.
    /// </summary>
    public static IReadOnlyList<(string Folder, IReadOnlyList<int> Widgets)> Listed(IReadOnlyList<string> frontToBack) =>
        [.. Enumerable.Range(0, frontToBack.Count)
            .GroupBy(i => (frontToBack[i], Alone: frontToBack[i].Length == 0 ? i : -1))
            .Select(folder => (folder.Key.Item1, (IReadOnlyList<int>)[.. folder]))];
}
