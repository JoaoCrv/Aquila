namespace Aquila.DesktopSurface;

/// <summary>A window holding a surface's widgets: a screen's desktop (<see cref="ScreenCanvasWindow"/>) or a page
/// window (<see cref="PageWindow"/>). What the surface service asks of either.</summary>
internal interface ISurfaceWindow
{
    WidgetCanvas Widgets { get; }

    /// <summary>Where the widgets are, in physical pixels: a screen's bounds, a page window's room.</summary>
    System.Drawing.Rectangle Area { get; }

    string Label { get; }

    /// <summary>The surface's stable key: a monitor's identity, or a page window's own.</summary>
    string Key { get; }

    void SetEditing(bool editing);
}
