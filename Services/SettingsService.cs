using Aquila.Models;
using Microsoft.Extensions.Logging;
using System.IO;
using System.Text.Json;

namespace Aquila.Services;

public class SettingsService(ILogger<SettingsService> logger)
{
    /// <summary>
    /// How the settings file is written and read — the same both ways. NaN is allowed, as "NaN": a window's place is
    /// NaN until it has one (<see cref="AppSettings.WindowLeft"/> and the rest), and the default options refuse to
    /// write it. On a fresh install that refused EVERY save until a window had been moved — the first run's answers,
    /// the PawnIO question, any setting changed — found on a clean VM (2026-11-13, "Failed to save settings").
    ///
    /// Comments and a comma after the last field are accepted on reading, as in a page file: the file is the user's
    /// to edit, and neither changes what it says.
    /// </summary>
    private static readonly JsonSerializerOptions _json = new()
    {
        WriteIndented = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>The settings as the file holds them.</summary>
    public static string Write(AppSettings settings) => JsonSerializer.Serialize(settings, _json);

    /// <summary>The settings a file holds.</summary>
    public static AppSettings Read(string text) => JsonSerializer.Deserialize<AppSettings>(text, _json) ?? new();

    private readonly ILogger<SettingsService> _logger = logger;

    public AppSettings Current { get; private set; } = new();

    public void Load()
    {
        try
        {
            if (!File.Exists(AquilaPaths.Settings))
            {
                // A fresh install has nothing to migrate — stamp it current so it never tries.
                Current.SettingsVersion = CurrentVersion;
                Save();
                return;
            }

            var text = File.ReadAllText(AquilaPaths.Settings);
            Current = Read(text);

            Migrate(text);
        }
        catch (Exception ex)
        {
            // Defaults for this run, but the file is kept first: the next save writes over it, and a comma missed while
            // editing it by hand would cost every setting it held (2026-11-24).
            var kept = Path.ChangeExtension(AquilaPaths.Settings, ".unreadable.json");
            try { File.Copy(AquilaPaths.Settings, kept, overwrite: true); }
            catch (Exception copy) { _logger.LogWarning(copy, "Could not keep the unreadable settings"); }

            _logger.LogWarning(ex, "Failed to load settings, using defaults; the file is kept as {File}", kept);
            Current = new();
        }
    }

    private const int CurrentVersion = 4;

    /// <summary>
    /// One-time fix-ups, guarded by <see cref="AppSettings.SettingsVersion"/> so each runs exactly once.
    /// The guard is the whole point: a fix-up keyed on the state it repairs cannot tell that state from
    /// a later choice by the user, and would keep undoing it.
    /// </summary>
    private void Migrate(string text)
    {
        if (Current.SettingsVersion >= CurrentVersion) return;

        // What the file says, fields AppSettings no longer has included — read from the raw JSON. Not worth failing a
        // launch over: unread, each fix-up below lands on the defaults.
        var old = default(JsonElement);
        try
        {
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions
                { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            old = document.RootElement.Clone();
        }
        catch (Exception ex) { _logger.LogWarning(ex, "The old settings could not be read for carrying over"); }
        JsonElement? Was(string name) =>
            old.ValueKind == JsonValueKind.Object && old.TryGetProperty(name, out var value) ? value : null;
        var dashboardMode = Was("DashboardMode")?.ValueKind == JsonValueKind.True;

        // v1 — starting hidden used to be implied by dashboard mode rather than stored. Startup now
        // reads StartMinimized alone, so write down what an appliance install was already relying on.
        if (Current.SettingsVersion < 1 && dashboardMode)
            Current.StartMinimized = true;

        // v2 — colour profiles became presets. The ids are the same on both sides (ember, classic, sky,
        // signal), so the choice carries straight over.
        if (Current.SettingsVersion < 2 && Was("ColorProfileId") is { ValueKind: JsonValueKind.String } profile
            && profile.GetString() is { Length: > 0 } id)
            Current.DashboardPresetId = id;

        // v3 — the motion steps were spread out (2026-11-01): Subtle 150 → 300, Smooth 300 → 600, Relaxed
        // 400 → 900. The file stores the step's milliseconds, not its name, so a Smooth chosen in 2.4.0 would
        // come up as the new Subtle. Carried over step by step; a number no step had — written by hand — is
        // left as it is.
        if (Current.SettingsVersion < 3)
            Current.AnimationSpeedMs = Current.AnimationSpeedMs switch
            {
                150 => 300,
                300 => 600,
                400 => 900,
                var other => other,
            };

        // v4 — dashboard mode and its window are gone (docs/paginas-passo-3): a page window can be frameless instead.
        // Where the mode was on, its window opened at every start; it becomes a frameless page window where it
        // stood, given the Home's summary once pages are loaded (DesktopWidgetService) — so the widgets are switched
        // on, since windows of pages are theirs. The three settings the mode turned on stay as they are.
        if (Current.SettingsVersion < 4 && dashboardMode)
        {
            double At(string name, double otherwise) =>
                Was(name) is { ValueKind: JsonValueKind.Number } number ? number.GetDouble() : otherwise;
            var taken = Current.PageWindows.Keys.Select(WidgetSurface.NumberOf).OfType<int>().ToList();
            var key = WidgetSurface.Window(taken.Count == 0 ? 1 : taken.Max() + 1);
            var (left, top) = (At("DashboardWindowLeft", double.NaN), At("DashboardWindowTop", double.NaN));
            Current.PageWindows[key] = new PageWindowPlace
            {
                Left = left, Top = top,
                Width = At("DashboardWindowWidth", 900), Height = At("DashboardWindowHeight", 600),
                // Never placed, it opens in the middle sized to its widgets, as a new window does.
                Fits = !(double.IsFinite(left) && double.IsFinite(top)), Frameless = true,
            };
            Current.DashboardBecame = key;
            Current.DesktopSurfaceEnabled = true;
        }

        Current.SettingsVersion = CurrentVersion;
        Save();
    }

    public event Action? Changed;

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AquilaPaths.Root);
            File.WriteAllText(AquilaPaths.Settings, Write(Current));
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to save settings");
        }
    }
}
