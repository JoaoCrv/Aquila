namespace Aquila.Models;

/// <summary>
/// Where a page of widgets lives, written as one prefixed string: <c>screen:DEL-A1B2-DP1</c> — a monitor's desktop —
/// or <c>window:2</c> — a page window (docs/paginas-passo-2, phase 3).
///
/// It is the page's (<see cref="WidgetPage.Surface"/>), not the widget's: a widget belongs to the page whose file
/// holds it and takes its surface. Pages were once going to be a prefix here too (<c>page:overview</c>); they became
/// files of their own instead, so one page can be shared without the others.
///
/// Each surface also has a KEY, which is what settings.json names it by (the page it shows, how its pages turn) and
/// what the surface service calls it. A screen's key is its monitor's identity, without the prefix, because settings
/// already named screens that way before windows existed; a window's key is its whole string. The two cannot meet: a
/// monitor's identity is a device path (<c>MONITOR\DEL41A8\…</c> or <c>\\.\DISPLAY1</c>).
/// </summary>
public static class WidgetSurface
{
    private const string ScreenPrefix = "screen:";
    private const string WindowPrefix = "window:";

    /// <summary>The surface string for a monitor, by its stable key.</summary>
    public static string Screen(string key) => ScreenPrefix + key;

    /// <summary>The surface string — and key — of page window number <paramref name="number"/>.</summary>
    public static string Window(int number) => WindowPrefix + number;

    /// <summary>The surface string for a key, a screen's or a window's.</summary>
    public static string Of(string key) => IsWindow(key) ? key : Screen(key);

    /// <summary>The key a surface names — a monitor's identity, or a window's whole string — or null when it names
    /// neither.</summary>
    public static string? KeyOf(string? surface) =>
        surface is null ? null
        : surface.StartsWith(ScreenPrefix, StringComparison.Ordinal) ? surface[ScreenPrefix.Length..]
        : IsWindow(surface) ? surface
        : null;

    /// <summary>Whether a surface or key names a page window.</summary>
    public static bool IsWindow(string? surfaceOrKey) =>
        surfaceOrKey is not null && surfaceOrKey.StartsWith(WindowPrefix, StringComparison.Ordinal);

    /// <summary>A window's number, from its surface or key; none for a screen, or a window not written by us.</summary>
    public static int? NumberOf(string? surfaceOrKey) =>
        IsWindow(surfaceOrKey) && int.TryParse(surfaceOrKey![WindowPrefix.Length..], out var number) ? number : null;
}
