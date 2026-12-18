using System.Text.Json.Nodes;
using Aquila.Models;
using Aquila.Services;
using FsCheck;
using FsCheck.Xunit;
using Xunit;

namespace Aquila.Tests;

/// <summary>
/// Pages (docs/paginas-passo-1): one file each, read and written without losing anything — the widgets, what this build
/// cannot read, the page's own fields it does not know — and the layout from before pages split into them with every
/// widget kept, in its order.
/// </summary>
public sealed class PageProperties
{
    private const string ScreenA = "screen:DEL-A1B2-DP1";
    private const string ScreenB = "screen:SAM-0C3D-HDMI1";

    private static WidgetPage SavedAndRead(WidgetPage page) =>
        DesktopLayoutService.ParsePage(DesktopLayoutService.WritePage(page));

    /// <summary>A page comes back from a save as it went: its fields, its widgets in order, the widgets this build
    /// cannot read and the fields it does not know, untouched.</summary>
    [Fact]
    public void A_page_survives_a_save()
    {
        var page = DesktopLayoutService.ParsePage($$"""
            {
              "Name": "Game", "Surface": "{{ScreenA}}", "Order": 2, "Pinned": true,
              "Widgets": [ { "Kind": "Clock", "X": 10 }, { "Kind": "Hologram", "Shimmer": 3 }, { "Kind": "Text", "Title": "Hi" } ],
              "Rotation": { "Seconds": 30, "Mode": "fade" }
            }
            """);
        var again = SavedAndRead(page);

        Assert.Equal(("Game", ScreenA, 2, true), (again.Name, again.Surface, again.Order, again.Pinned));
        Assert.Equal([DesktopWidgetKind.Clock, DesktopWidgetKind.Text], again.Widgets.Select(w => w.Kind));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{ "Kind": "Hologram", "Shimmer": 3 }"""),
                                        JsonNode.Parse(Assert.Single(again.Unread))));
        var (name, raw) = Assert.Single(again.Extra);
        Assert.Equal("Rotation", name);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{ "Seconds": 30, "Mode": "fade" }"""), JsonNode.Parse(raw)));
    }

    /// <summary>Any page's fields survive a save, whatever they are.</summary>
    [Property(MaxTest = 200)]
    public bool Any_page_s_fields_survive_a_save(string name, int order, bool pinned)
    {
        var page = new WidgetPage { Name = name ?? string.Empty, Surface = ScreenB, Order = order, Pinned = pinned };
        var again = SavedAndRead(page);

        return (again.Name, again.Surface, again.Order, again.Pinned) == (page.Name, page.Surface, page.Order, page.Pinned);
    }

    /// <summary>The screen is the page's: its widgets are written without one, and read back with the page's — so a
    /// widget can never disagree with the page that holds it.</summary>
    [Fact]
    public void A_widget_takes_its_page_s_screen()
    {
        var page = new WidgetPage { Surface = ScreenA, Widgets = [new DesktopWidgetDefinition { Kind = DesktopWidgetKind.Clock, Surface = ScreenB }] };

        var text = DesktopLayoutService.WritePage(page);
        var widget = Assert.Single(SavedAndRead(page).Widgets);

        Assert.DoesNotContain(ScreenB, text);
        Assert.Equal(ScreenA, widget.Surface);
    }

    /// <summary>A page the user never named anything is the Default page, on no screen, first.</summary>
    [Fact]
    public void Absent_fields_are_their_defaults()
    {
        var page = DesktopLayoutService.ParsePage("""{ "Widgets": [] }""");

        Assert.Equal((WidgetPage.DefaultName, "", 0, false), (page.Name, page.Surface, page.Order, page.Pinned));
    }

    /// <summary>A page names its format first; a file from before formats is 1, and a newer one says so when read —
    /// and is written back as this build's, since what it writes is what it understood.</summary>
    [Fact]
    public void A_page_says_its_format_first()
    {
        Assert.Equal(1, DesktopLayoutService.ParsePage("""{ "Widgets": [] }""").Format);
        var newer = DesktopLayoutService.ParsePage("""{ "Format": 7, "Widgets": [] }""");
        Assert.Equal(7, newer.Format);
        Assert.Empty(newer.Extra);

        var text = DesktopLayoutService.WritePage(newer).Replace("\r\n", "\n");
        Assert.StartsWith($"{{\n  \"Format\": {WidgetPage.CurrentFormat},", text);
    }

    /// <summary>A file that is not a page is refused — the caller leaves it as it is and loads the others.</summary>
    [Theory]
    [InlineData("""[ { "Kind": "Clock" } ]""")]
    [InlineData("""{ "Widgets": { "Kind": "Clock" } }""")]
    [InlineData("""{ "Order": "first" }""")]
    [InlineData("""{ "Name": "Game", """)]
    public void Text_that_is_not_a_page_is_refused(string text)
    {
        Assert.ThrowsAny<Exception>(() => DesktopLayoutService.ParsePage(text));
    }

    /// <summary>
    /// The layout from before pages becomes a Default page per screen: every widget kept, each on its own screen's page
    /// and in the order it had; one with no screen on a page of its own, which takes the screen it lands on.
    /// </summary>
    [Fact]
    public void The_old_layout_becomes_a_page_per_screen()
    {
        var (widgets, unread) = DesktopLayoutService.Parse($$"""
            [ { "Kind": "Clock", "Surface": "{{ScreenA}}", "X": 1 },
              { "Kind": "Text",  "Surface": "{{ScreenB}}", "X": 2 },
              { "Kind": "Chart", "Surface": "{{ScreenA}}", "X": 3 },
              { "Kind": "Hologram" },
              { "Kind": "Backdrop", "X": 4 } ]
            """);

        var pages = DesktopLayoutService.FromLayout(widgets, unread);

        Assert.Equal([ScreenA, ScreenB, ""], pages.Select(p => p.Surface));
        Assert.All(pages, p => Assert.Equal(WidgetPage.DefaultName, p.Name));
        Assert.Equal(["default-page.json", "default-page-2.json", "default-page-3.json"], pages.Select(p => p.File));
        Assert.Equal([1d, 3d], pages[0].Widgets.Select(w => w.X));
        Assert.Equal([2d], pages[1].Widgets.Select(w => w.X));
        Assert.Equal([4d], pages[2].Widgets.Select(w => w.X));
        Assert.Single(pages[0].Unread);

        // The widget with no screen lands on one (the desktop puts it on the primary), and its page goes with it.
        pages[2].Widgets[0].Surface = ScreenB;
        DesktopLayoutService.Paginate(pages, pages.SelectMany(p => p.Widgets).ToList(), _ => false);
        Assert.Equal(ScreenB, pages[2].Surface);
        Assert.Equal([4d], pages[2].Widgets.Select(w => w.X));
    }

    /// <summary>Nothing is lost and nothing moves: every widget of the old layout is on exactly one page, and the
    /// pages, read in order, list them as the layout did, screen by screen.</summary>
    [Property(MaxTest = 200)]
    public bool Every_widget_of_the_old_layout_is_on_one_page(byte[] screens)
    {
        var surfaces = new[] { ScreenA, ScreenB, "" };
        var widgets = (screens ?? []).Take(12)
            .Select((s, i) => new DesktopWidgetDefinition { Kind = DesktopWidgetKind.Clock, X = i, Surface = surfaces[s % 3] })
            .ToList();

        var pages = DesktopLayoutService.FromLayout(widgets, []);

        return pages.Sum(p => p.Widgets.Count) == widgets.Count
            && pages.All(p => p.Widgets.All(w => w.Surface == p.Surface && w.Page == p.File))
            && pages.All(p => p.Widgets.Select(w => w.X).SequenceEqual(widgets.Where(w => w.Surface == p.Surface).Select(w => w.X)))
            && pages.Select(p => p.Surface).Distinct().Count() == pages.Count;
    }

    /// <summary>A widget stays on its page while it stays on its screen; sent to another screen it goes to that screen's
    /// first page; added with no page it goes to its screen's first page; a screen with none gets a Default page.</summary>
    [Fact]
    public void Each_widget_goes_to_a_page_of_its_screen()
    {
        var game = new WidgetPage { File = "game.json", Name = "Game", Surface = ScreenA, Order = 1 };
        var main = new WidgetPage { File = "default-page.json", Surface = ScreenA, Order = 0 };
        var pages = new List<WidgetPage> { game, main };

        var stays = new DesktopWidgetDefinition { Surface = ScreenA, Page = "game.json" };
        var added = new DesktopWidgetDefinition { Surface = ScreenA };
        var sent = new DesktopWidgetDefinition { Surface = ScreenB, Page = "game.json" };

        DesktopLayoutService.Paginate(pages, [stays, added, sent], name => name == "default-page-2.json");

        Assert.Equal("game.json", stays.Page);
        Assert.Equal("default-page.json", added.Page);
        Assert.Equal("default-page-3.json", sent.Page);   // -2 is taken by a file this build could not read
        Assert.Equal(ScreenB, pages[2].Surface);
        Assert.Equal([stays], game.Widgets);
        Assert.Equal([added], main.Widgets);
    }

    /// <summary>
    /// Two pages read from their files stay two pages: each widget belongs to the file it was read from, and a save
    /// keeps it there. Found by hand in phase 2 — read without its file, every widget went to the page its screen
    /// showed, and a screen's pages were drawn, then saved, as one.
    /// </summary>
    [Fact]
    public void Pages_read_from_files_stay_apart()
    {
        var page = $$"""{ "Surface": "{{ScreenA}}", "Widgets": [ { "Kind": "Clock" }, { "Kind": "Text" } ] }""";
        var first = DesktopLayoutService.ParsePage(page, "default-page.json");
        var game = DesktopLayoutService.ParsePage(page.Replace("\"Widgets\"", "\"Order\": -1, \"Widgets\""), "game.json");
        List<WidgetPage> pages = [first, game];
        var widgets = pages.SelectMany(p => p.Widgets).ToList();

        Assert.All(first.Widgets, w => Assert.Equal("default-page.json", w.Page));

        DesktopLayoutService.Paginate(pages, widgets, _ => false, _ => "game.json");

        Assert.Equal(2, first.Widgets.Count);
        Assert.Equal(2, game.Widgets.Count);
        Assert.Equal("game.json", DesktopLayoutService.Shown(pages, ["DEL-A1B2-DP1"], "DEL-A1B2-DP1", _ => null)["DEL-A1B2-DP1"]);
    }

    /// <summary>A widget with no page, or sent to another screen, joins the page that screen shows — not its first.</summary>
    [Fact]
    public void An_arriving_widget_joins_the_page_its_screen_shows()
    {
        var first = new WidgetPage { File = "default-page.json", Surface = ScreenA, Order = 0 };
        var game = new WidgetPage { File = "game.json", Surface = ScreenA, Order = 1 };
        var added = new DesktopWidgetDefinition { Surface = ScreenA };

        DesktopLayoutService.Paginate([first, game], [added], _ => false, surface => surface == ScreenA ? "game.json" : null);

        Assert.Equal("game.json", added.Page);
    }

    // --- Which page each screen shows (phase 2) ---

    private static WidgetPage On(string surface, string file, int order = 0) => new() { Surface = surface, File = file, Order = order };
    private static readonly Func<string, string?> Nothing = _ => null;

    /// <summary>Each screen shows one page: the one remembered if it is still its own, else its first by order.</summary>
    [Fact]
    public void Each_screen_shows_one_page()
    {
        List<WidgetPage> pages = [On(ScreenA, "b.json", 1), On(ScreenA, "a.json", 0), On(ScreenB, "c.json")];

        var shown = DesktopLayoutService.Shown(pages, ["DEL-A1B2-DP1", "SAM-0C3D-HDMI1"], "DEL-A1B2-DP1", Nothing);
        Assert.Equal("a.json", shown["DEL-A1B2-DP1"]);
        Assert.Equal("c.json", shown["SAM-0C3D-HDMI1"]);

        var remembered = DesktopLayoutService.Shown(pages, ["DEL-A1B2-DP1"], "DEL-A1B2-DP1",
            screen => screen == "DEL-A1B2-DP1" ? "b.json" : null);
        Assert.Equal("b.json", remembered["DEL-A1B2-DP1"]);

        // A remembered page the screen no longer has falls back to its first.
        var gone = DesktopLayoutService.Shown(pages, ["DEL-A1B2-DP1"], "DEL-A1B2-DP1", _ => "c.json");
        Assert.Equal("a.json", gone["DEL-A1B2-DP1"]);
    }

    /// <summary>The pages of a screen that is not connected are shown nowhere while a screen here has pages of its
    /// own — they do not get in the way of what this screen was given.</summary>
    [Fact]
    public void A_missing_screen_s_pages_are_not_shown()
    {
        List<WidgetPage> pages = [On(ScreenA, "a.json"), On(ScreenB, "b.json")];

        var shown = DesktopLayoutService.Shown(pages, ["DEL-A1B2-DP1"], "DEL-A1B2-DP1", Nothing);

        Assert.Equal(["a.json"], shown.Values);
    }

    /// <summary>But when no screen here has pages of its own — a monitor swapped, a cable moved — the primary shows
    /// them, rather than leave the desktop empty; and a second screen with none shows nothing.</summary>
    [Fact]
    public void With_no_page_here_the_primary_shows_a_missing_screen_s()
    {
        List<WidgetPage> pages = [On(ScreenB, "b.json", 1), On(ScreenB, "c.json", 0)];

        var shown = DesktopLayoutService.Shown(pages, ["NEW-0001-DP1", "NEW-0002-DP2"], "NEW-0001-DP1", Nothing);

        Assert.Equal("c.json", Assert.Single(shown).Value);
        Assert.Equal("NEW-0001-DP1", shown.Keys.Single());
    }

    /// <summary>For any pages and any surfaces here — screens and page windows: each shows at most one page, and only
    /// one of its own — except the primary screen, which shows the screens' pages when no screen here has any. A
    /// window's page is shown in its window or nowhere: a window closed is closed, not lost. No page is shown twice.
    /// </summary>
    [Property(MaxTest = 300)]
    public bool A_surface_shows_one_of_its_own_pages(byte[] layout, byte connected)
    {
        var keys = new[] { "K0", "K1", "K2", WidgetSurface.Window(1), WidgetSurface.Window(2) };
        var pages = (layout ?? []).Take(10)
            .Select((b, i) => On(WidgetSurface.Of(keys[b % 5]), $"p{i}.json", b / 5 % 3)).ToList();
        var here = keys.Where((_, i) => (connected & (1 << i)) != 0).ToList();
        var primary = here.Find(k => !WidgetSurface.IsWindow(k));
        if (primary is null) return true;   // while widgets are on, a screen always is

        var shown = DesktopLayoutService.Shown(pages, here, primary, Nothing);
        var desktop = pages.Where(p => !WidgetSurface.IsWindow(p.Surface)).ToList();
        var noneHere = !desktop.Exists(p => here.Contains(WidgetSurface.KeyOf(p.Surface)!));
        bool Borrows(string key) => noneHere && key == primary && desktop.Count > 0;

        return shown.Values.Distinct().Count() == shown.Count
            && shown.All(pair => pages.Single(p => p.File == pair.Value) is var page
                && (WidgetSurface.KeyOf(page.Surface) == pair.Key
                    || (Borrows(pair.Key) && !WidgetSurface.IsWindow(page.Surface))))
            && here.All(s => shown.ContainsKey(s) == (pages.Any(p => WidgetSurface.KeyOf(p.Surface) == s) || Borrows(s)));
    }

    /// <summary>A surface's key comes back from the surface made of it — a screen's, whatever a monitor calls itself,
    /// and a window's, which is its whole string.</summary>
    [Property(MaxTest = 300)]
    public bool A_key_comes_back_from_its_surface(NonNull<string> key) =>
        WidgetSurface.KeyOf(WidgetSurface.Of(key.Get)) == key.Get;

    [Fact]
    public void A_window_is_told_from_a_screen()
    {
        Assert.Equal("window:3", WidgetSurface.KeyOf(WidgetSurface.Window(3)));
        Assert.Equal(3, WidgetSurface.NumberOf("window:3"));
        Assert.Null(WidgetSurface.NumberOf(ScreenA));
        Assert.Equal("DEL-A1B2-DP1", WidgetSurface.KeyOf(ScreenA));
        Assert.Null(WidgetSurface.KeyOf("elsewhere:1"));
        Assert.False(WidgetSurface.IsWindow(@"MONITOR\DEL41A8\{4d36e96e-e325-11ce-bfc1-08002be10318}\0002"));
    }

    /// <summary>A screen's pages turn in their order and round again; one showing a page not its own starts at its
    /// first; with one page or none there is nothing to turn to.</summary>
    [Fact]
    public void The_next_page_follows_the_order_round_again()
    {
        List<WidgetPage> pages = [On(ScreenA, "c.json", 2), On(ScreenA, "a.json", 0), On(ScreenA, "b.json", 1)];

        Assert.Equal("b.json", DesktopLayoutService.NextPage(pages, "a.json"));
        Assert.Equal("c.json", DesktopLayoutService.NextPage(pages, "b.json"));
        Assert.Equal("a.json", DesktopLayoutService.NextPage(pages, "c.json"));
        Assert.Equal("a.json", DesktopLayoutService.NextPage(pages, "elsewhere.json"));
        Assert.Null(DesktopLayoutService.NextPage([On(ScreenA, "a.json")], "a.json"));
        Assert.Null(DesktopLayoutService.NextPage([], null));
    }

    /// <summary>For any pages, orders repeated or not: turning as many times as there are pages shows each once and
    /// comes back to the first.</summary>
    [Property(MaxTest = 200)]
    public bool Turning_shows_every_page_once(byte[] orders)
    {
        var pages = (orders ?? []).Take(12).Select((b, i) => On(ScreenA, $"p{i}.json", b % 5)).ToList();
        if (pages.Count < 2) return DesktopLayoutService.NextPage(pages, pages.FirstOrDefault()?.File) is null;

        var at = pages[0].File;
        var seen = new List<string>();
        for (var i = 0; i < pages.Count; i++)
        {
            at = DesktopLayoutService.NextPage(pages, at)!;
            seen.Add(at);
        }

        return at == pages[0].File && seen.Distinct().Count() == pages.Count;
    }

    /// <summary>A page's file name: lower case, letters and digits joined by hyphens, never a name Windows keeps for
    /// a device, never empty, and never one already taken.</summary>
    [Theory]
    [InlineData("Default page", "default-page.json")]
    [InlineData("  CPU / GPU — temps!  ", "cpu-gpu-temps.json")]
    [InlineData("Página 2", "página-2.json")]
    [InlineData("???", "page.json")]
    [InlineData("Con", "con-page.json")]
    public void A_page_s_file_name(string name, string expected)
    {
        Assert.Equal(expected, DesktopLayoutService.FileNameFor(name, _ => false));
    }

    [Fact]
    public void Two_pages_of_one_name_get_two_files()
    {
        var taken = new HashSet<string> { "game.json", "game-2.json" };

        Assert.Equal("game-3.json", DesktopLayoutService.FileNameFor("Game", taken.Contains));
    }

    /// <summary>Whatever a page is called, its file name holds nothing a file name may not.</summary>
    [Property(MaxTest = 300)]
    public bool A_file_name_is_always_a_file_name(string name)
    {
        var file = DesktopLayoutService.FileNameFor(name ?? string.Empty, _ => false);

        return file.EndsWith(".json")
            && file.Length > ".json".Length
            && file.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) < 0
            && !file.StartsWith('-');
    }
}
