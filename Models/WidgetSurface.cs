namespace Aquila.Models;

/// <summary>
/// Where a page of widgets lives, written as one prefixed string: <c>screen:DEL-A1B2-DP1</c> — a monitor's desktop.
/// A window (docs/paginas-visao, step 2) will be another prefix, so the string can grow a namespace without a
/// second field beside it.
///
/// It is the page's (<see cref="WidgetPage.Surface"/>), not the widget's: a widget belongs to the page whose file
/// holds it and takes its screen. Pages were once going to be a prefix here too (<c>page:overview</c>); they became
/// files of their own instead, so one page can be shared without the others.
///
/// Only the screen half is here because only screens exist. A surface with any other prefix simply is not a
/// screen, which is all the resolver needs to know until there is something else to resolve.
/// </summary>
public static class WidgetSurface
{
    private const string ScreenPrefix = "screen:";

    /// <summary>The surface string for a monitor, by its stable key.</summary>
    public static string Screen(string key) => ScreenPrefix + key;

    /// <summary>The monitor key a surface names, or null when it names something else.</summary>
    public static string? ScreenKeyOf(string? surface) =>
        surface is not null && surface.StartsWith(ScreenPrefix, StringComparison.Ordinal)
            ? surface[ScreenPrefix.Length..]
            : null;
}
