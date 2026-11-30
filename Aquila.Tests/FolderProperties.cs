using Aquila.Models;
using Aquila.Services;
using Aquila.Services.EditMode;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Xunit;

namespace Aquila.Tests;

/// <summary>
/// Folders (<see cref="Folders"/>): the names they are given and where the edit bar lists them. A folder is only a
/// name its widgets share, so a name given twice would merge two folders without a word.
/// </summary>
public sealed class FolderProperties
{
    /// <summary>Names a page may already hold: folders numbered as the app numbers them, and anything typed.</summary>
    private static Gen<string[]> Taken() =>
        Gen.OneOf(
            Gen.Choose(1, 8).Select(n => $"Group {n}"),
            Gen.Choose(2, 5).Select(n => $"CPU {n}"),
            Gen.Elements("CPU", "Group", "Group 0", "", "Card"))
        .ArrayOf();

    /// <summary>A new folder takes "Group N" with the smallest N the page has not taken.</summary>
    [Property(MaxTest = 300)]
    public Property A_new_folder_takes_the_first_free_number() =>
        Prop.ForAll(Taken().ToArbitrary(), taken =>
        {
            var name = Folders.NewName(taken);
            var n = int.Parse(name["Group ".Length..]);
            return !taken.Contains(name) && Enumerable.Range(1, n - 1).All(k => taken.Contains($"Group {k}"));
        });

    /// <summary>A folder copied whole is a folder of its own, named after the first: never a name the page holds.</summary>
    [Property(MaxTest = 300)]
    public Property A_copy_takes_a_name_of_its_own() =>
        Prop.ForAll(Taken().ToArbitrary(), Gen.Elements("CPU", "CPU 2", "Group 1", "Card").ToArbitrary(), (taken, name) =>
        {
            var copy = Folders.CopyName(name, [.. taken, name]);
            var stem = name.Split(' ')[0];
            return !taken.Contains(copy) && copy != name && copy.StartsWith(stem + " ", StringComparison.Ordinal);
        });

    [Theory]
    [InlineData("CPU", "CPU 2")]
    [InlineData("CPU 2", "CPU 3")]
    [InlineData("Group 1", "Group 2")]
    public void A_copy_is_numbered_on(string name, string expected) =>
        Assert.Equal(expected, Folders.CopyName(name, [name]));

    /// <summary>
    /// The list holds every widget once; a folder stands where its frontmost widget does and holds all of its widgets in
    /// their order; a widget in no folder is listed alone — so with no folders the list is the order it always was.
    /// </summary>
    [Property(MaxTest = 300)]
    public Property Each_folder_stands_where_its_frontmost_widget_does() =>
        Prop.ForAll(Gen.Elements("", "", "A", "B", "C").ArrayOf().ToArbitrary(), groups =>
        {
            var listed = Folders.Listed(groups);
            var flat = listed.SelectMany(entry => entry.Widgets).ToList();

            var once = flat.Order().SequenceEqual(Enumerable.Range(0, groups.Length));
            var ordered = listed.Select(entry => entry.Widgets[0]).SequenceEqual(listed.Select(entry => entry.Widgets[0]).Order())
                          && listed.All(entry => entry.Widgets.SequenceEqual(entry.Widgets.Order()));
            var whole = listed.All(entry => entry.Folder.Length == 0
                ? entry.Widgets.Count == 1 && groups[entry.Widgets[0]].Length == 0
                : entry.Widgets.SequenceEqual(Enumerable.Range(0, groups.Length).Where(i => groups[i] == entry.Folder)));
            var plain = groups.Any(g => g.Length > 0) || flat.SequenceEqual(Enumerable.Range(0, groups.Length));
            return once && ordered && whole && plain;
        });

    /// <summary>A folder's name is kept through a save, and a widget written before folders existed is in none.</summary>
    [Fact]
    public void A_folder_survives_a_save()
    {
        var page = new WidgetPage
        {
            Widgets = [new DesktopWidgetDefinition { Kind = DesktopWidgetKind.Clock, Group = "CPU" }, new() { Kind = DesktopWidgetKind.Clock }],
        };
        var again = DesktopLayoutService.ParsePage(DesktopLayoutService.WritePage(page));
        Assert.Equal(["CPU", ""], again.Widgets.Select(w => w.Group));

        var (old, _) = DesktopLayoutService.Parse("""[ { "Kind": "Clock", "X": 3 } ]""");
        Assert.Equal("", Assert.Single(old).Group);
    }
}
