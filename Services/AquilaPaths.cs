using System.IO;

namespace Aquila.Services;

public static class AquilaPaths
{
    public static string Root     => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Aquila");

    public static string Settings => Path.Combine(Root, "settings.json");
    /// <summary>The layout before pages: read once, to make the first pages, and never written again.</summary>
    public static string Widgets  => Path.Combine(Root, "widgets.json");

    /// <summary>The desktop's widgets, one JSON file per page (<see cref="Models.WidgetPage"/>).</summary>
    public static string Pages    => Path.Combine(Root, "pages");
    public static string Logs     => Path.Combine(Root, "logs");

    /// <summary>Pictures pages use, named by file (<see cref="Pictures"/>).</summary>
    public static string Assets   => Path.Combine(Root, "assets");

    /// <summary>Where the user's own presets live, one JSON file each. Themes are not here on purpose:
    /// those ship inside the app, while presets are meant to be copied, edited and shared.</summary>

    /// <summary>The user's own presets, one JSON file each. Same reasoning as profiles, which these
    /// replace: a preset is meant to be copied, edited and sent to someone else.</summary>
    public static string Presets => Path.Combine(Root, "presets");
}
