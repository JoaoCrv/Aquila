namespace Aquila.Models;

/// <summary>
/// A page of widgets: one file in <c>Documents\Aquila\pages</c> (docs/paginas-passo-1). A widget belongs to the page
/// whose file holds it, so a widget in the file carries no page and no screen — both are the page's. In memory each
/// widget names its page by <see cref="DesktopWidgetDefinition.Page"/>, and its screen is copied from the page.
///
/// One file per page so that a page can be shared, or copied in by hand, without touching the others.
/// </summary>
public sealed class WidgetPage
{
    /// <summary>What a screen's first page is called: no screen in the name, since a page can move to another screen
    /// or another PC, and the name would then be wrong.</summary>
    public const string DefaultName = "Default page";

    /// <summary>The page file's format (docs/partilha-paginas): raised when a field is renamed, moved or changes
    /// meaning — not when one is added — as a preset's is. Written first in every file since 2.9; a file without it is
    /// 1, for ever, which is why the default is the literal and not <see cref="CurrentFormat"/>.</summary>
    public const int CurrentFormat = 1;

    public int Format { get; set; } = 1;

    /// <summary>The file's name, without its folder. It is the page's identity: what settings.json will remember
    /// as a screen's active page. Renaming the page does not rename the file. Not in the file itself.</summary>
    public string File { get; set; } = string.Empty;

    public string Name { get; set; } = DefaultName;

    /// <summary>Where the page lives — the same prefixed string a widget used to carry (<see cref="WidgetSurface"/>).
    /// Empty only for a page written by hand without one; the screen it lands on adopts it.</summary>
    public string Surface { get; set; } = string.Empty;

    /// <summary>Its place among the pages of the same screen.</summary>
    public int Order { get; set; }

    /// <summary>Reserved for the widgets shown on every page (docs/paginas-visao): read and written, does nothing yet.</summary>
    public bool Pinned { get; set; }

    public List<DesktopWidgetDefinition> Widgets { get; set; } = [];

    /// <summary>Widgets this build cannot read, as they arrived — written back, so an older Aquila does not destroy
    /// a newer one's widgets.</summary>
    public List<string> Unread { get; set; } = [];

    /// <summary>The page's own fields this build does not know, by name and as they arrived — written back for the
    /// same reason.</summary>
    public List<(string Name, string Raw)> Extra { get; set; } = [];

    /// <summary>A copy, for an edit session to go back to. The lists are shared: nothing edits one in place — a save
    /// gives the page a new list of widgets (<c>DesktopLayoutService.Paginate</c>).</summary>
    public WidgetPage Copy() => (WidgetPage)MemberwiseClone();
}
