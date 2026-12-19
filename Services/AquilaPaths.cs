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

    /// <summary>When Windows last stopped drawing for Aquila (#62): written as the app dies, read and deleted at the
    /// next start, which says so. A file of its own, not a setting: saving settings tells the app they changed, and
    /// nothing should run on the way down.</summary>
    public static string GraphicsLost => Path.Combine(Root, "graphics-lost.txt");

    /// <summary>Pictures pages use, named by file (<see cref="Pictures"/>).</summary>
    public static string Assets   => Path.Combine(Root, "assets");

    /// <summary>Where the user's own presets live, one JSON file each. Themes are not here on purpose:
    /// those ship inside the app, while presets are meant to be copied, edited and shared.</summary>

    /// <summary>The user's own presets, one JSON file each. Same reasoning as profiles, which these
    /// replace: a preset is meant to be copied, edited and sent to someone else.</summary>
    public static string Presets => Path.Combine(Root, "presets");

    /// <summary>Whether a file name is one Windows keeps for a device — CON, NUL, COM1… — whatever follows it: "nul.png"
    /// and "nul .old.png" both open the null device, so no file can be called that.</summary>
    public static bool IsDevice(string fileName) => Devices.Contains(fileName.Split('.')[0].TrimEnd(' '));

    private static readonly HashSet<string> Devices = new(StringComparer.OrdinalIgnoreCase)
    {
        "con", "prn", "aux", "nul",
        "com0", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9", "com¹", "com²", "com³",
        "lpt0", "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9", "lpt¹", "lpt²", "lpt³",
    };
}
