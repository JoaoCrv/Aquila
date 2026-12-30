using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aquila.Helpers;
using Aquila.Models;
using Microsoft.Extensions.Logging;

namespace Aquila.Services;

/// <summary>
/// Loads and saves presets — the visual half of a widget, one JSON file each.
///
/// Built-ins embedded in the assembly, the user's own in <c>Documents\Aquila\presets</c>, and a matching
/// id overriding a built-in so one of ours can be customised.
///
/// Resolution is PER WIDGET, because each may wear a different preset. The one exception is
/// <see cref="Publish"/>, which puts a preset's colours onto the Aquila.Scheme.* keys for the app's own
/// surfaces — those are a single surface sharing one preset, and publishing is simply how a static XAML
/// subtree gets dressed without every element resolving a preset in code.
///
/// Failures are never fatal. A missing or malformed preset costs that preset, not the app's ability to draw
/// — and <see cref="Fallback"/> means a widget always has something to wear.
/// </summary>
public sealed class PresetService(ILogger<PresetService> logger, SettingsService settings,
    NoticeService notices)
{
    /// <summary>The preset that carries the app's own identity. Shipped, never editable, never deleted:
    /// duplicating it is how variation starts, and it is the last thing left to fall back to.</summary>
    public const string BaseId = "ember";

    /// <summary>
    /// The preset a widget wears when it names none.
    ///
    /// A setting rather than <see cref="BaseId"/> directly, because "everything I make should look like
    /// this one" is a reasonable thing to want and there is nothing in the format standing in its way. The
    /// shipped one remains the floor: a default naming something that no longer exists resolves back to it
    /// rather than leaving widgets undressed.
    /// </summary>
    public string DefaultId
    {
        get
        {
            var wanted = settings.Current.DefaultPresetId;
            return !string.IsNullOrWhiteSpace(wanted) && _presets.Any(p =>
                string.Equals(p.Id, wanted, StringComparison.OrdinalIgnoreCase)) ? wanted : BaseId;
        }
    }

    public void SetDefault(Preset preset)
    {
        settings.Current.DefaultPresetId = preset.Id;
        settings.Save();
    }

    private static readonly JsonSerializerOptions _read = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // A choice is said by its name: a number is read as one whatever it is, and may stand for none of them.
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false), new DrawableNumber() },
    };

    /// <summary>
    /// Every number in a preset is a size or an opacity, and a preset is a file anyone can write. WPF throws at one below
    /// nought or past any screen as the first widget wearing it is drawn, which closes the app — at every start, once
    /// that widget is saved. So all of them are held, where they are read, to what can be drawn.
    /// </summary>
    private sealed class DrawableNumber : JsonConverter<double>
    {
        public override double Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            Math.Clamp(reader.GetDouble(), 0, 1000);

        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);
    }

    private static readonly JsonSerializerOptions _write = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly List<Preset> _presets = [];

    public IReadOnlyList<Preset> Presets => _presets;

    /// <summary>Never null, so a caller never has to decide what to do without one.</summary>
    public static Preset Fallback { get; } = new()
    {
        Id = "fallback",
        Name = "Fallback",
        Ramps = { [Ramp.Primary] = Ramp.Neutral },
    };

    public void Load()
    {
        _presets.Clear();
        _unreadable.Clear();
        _newer.Clear();

        foreach (var preset in ReadEmbedded()) Register(preset);
        foreach (var preset in ReadUserFolder()) Register(preset);

        if (_presets.Count == 0)
        {
            logger.LogWarning("No preset could be loaded; using the built-in fallback");
            _presets.Add(Fallback);
        }

        Sort();
        ReportUnreadable();
    }

    /// <summary>Files in the presets folder written by a newer Aquila than this one.</summary>
    private readonly List<string> _newer = [];

    /// <summary>
    /// Says which presets in the folder were made by a newer Aquila.
    ///
    /// They load — whatever this version understands of them is still a usable preset — but not whole,
    /// and the part missing is invisible: a field this version has never heard of is simply not there.
    /// Plain rather than a caution, because nothing is wrong with this machine; it is a fact about some
    /// files, worth knowing before saving over one of them.
    /// </summary>
    private void ReportNewer()
    {
        const string key = "presets.newer";

        if (_newer.Count == 0)
        {
            notices.Clear(key);
            return;
        }

        notices.Set(
            key,
            _newer.Count == 1
                ? "A preset was made by a newer Aquila"
                : $"{_newer.Count} presets were made by a newer Aquila",
            $"{string.Join(", ", _newer)} — shown as far as this version understands them. Saving one here "
            + "would leave out whatever this version does not.",
            Models.StatusKind.Plain);
    }

    /// <summary>Files in the presets folder that would not parse on the last Load. Collected rather than
    /// reported one by one: several broken files is one thing to say, and one line per file would be the
    /// panel repeating itself.</summary>
    private readonly List<string> _unreadable = [];

    /// <summary>
    /// Says which preset files could not be read, and stops saying it when they can.
    ///
    /// This was a log line and nothing else, which is to say it was nothing: somebody who edited a preset
    /// by hand and left a comma out lost the preset from the list with no account of where it went. A file
    /// that fails to parse is invisible in exactly the way a file that was deleted is.
    ///
    /// Recomputed whole on every Load, so fixing the file withdraws the notice. Unlike the widgets, the
    /// folder is only read at startup, so in practice that means the next run — the condition is honest
    /// either way, it just has fewer chances to clear.
    /// </summary>
    private void ReportUnreadable()
    {
        ReportNewer();

        const string key = "presets.unreadable";

        if (_unreadable.Count == 0)
        {
            notices.Clear(key);
            return;
        }

        notices.Set(
            key,
            _unreadable.Count == 1
                ? "A preset file could not be read"
                : $"{_unreadable.Count} preset files could not be read",
            $"{string.Join(", ", _unreadable)} — in {AquilaPaths.Presets}. Until the file parses, the "
            + "presets inside it are not in the list.",
            Models.StatusKind.Caution);
    }

    private void Sort() =>
        _presets.Sort((a, b) => Helpers.NaturalOrder.Names.Compare(a.Name, b.Name));

    /// <summary>
    /// The preset a widget wears, by id — falling back to the base rather than to nothing.
    ///
    /// An empty id means "whatever the default is", which is what a widget that has never been dressed
    /// says. A NAMED id that is missing means the preset was deleted or came with a layout from another
    /// machine; both land on the base, because a widget drawn in the house colours is better than a widget
    /// not drawn.
    /// </summary>
    /// <summary>
    /// Whether a preset by this id is really installed.
    ///
    /// <see cref="For"/> cannot answer it: it exists never to return null, so it walks its fallbacks and
    /// hands back the base for a name nobody has. That is right for dressing a widget and useless for
    /// deciding whether to offer something — a theme suggesting a preset the user does not have should
    /// ask nothing at all.
    /// </summary>
    public bool Has(string? id) =>
        !string.IsNullOrWhiteSpace(id) &&
        _presets.Any(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    public Preset For(string? id) =>
        (string.IsNullOrWhiteSpace(id)
            ? null
            : _presets.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)))
        ?? _presets.FirstOrDefault(p => string.Equals(p.Id, DefaultId, StringComparison.OrdinalIgnoreCase))
        ?? _presets.FirstOrDefault()
        ?? Fallback;

    // --- Edit sessions ---
    //
    // The same shape as DesktopWidgetService's snapshot, and for the same reason: what is kept aside is the
    // ORIGINAL, while the live object stays the one being edited. Every widget already resolves to that live
    // object, so an edit reaches all of them without anything being repointed — which is the whole benefit of
    // a preset over thirty fields per widget, and it would be lost if editing happened on a copy off to one
    // side. Non-empty IS a session, so there is no second flag to disagree with it.

    private readonly Dictionary<string, Preset> _originals = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _created = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Preset> _deleted = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Puts a preset's colours onto the <c>Aquila.Scheme.*</c> keys the app's own surfaces bind to.
    ///
    /// This is the one place a preset is published globally, and it is not a contradiction of resolving
    /// them per widget: a widget is dressed individually because each one may wear a different preset,
    /// while the app's own surfaces — the pages, the pills — are a SINGLE surface and share one.
    /// Publishing is simply how a static XAML subtree gets dressed without every element resolving a
    /// preset in code.
    ///
    /// Series1 is the preset's first ramp, by the rule a widget's own lines follow
    /// (<see cref="Preset.RampNameFor"/>). Series2 and Series3 went with the old dashboard's cards, the
    /// only surfaces that drew a second and third line.
    ///
    /// WPF's resources are hierarchical, so a second surface with a preset of its own would publish the
    /// same keys into its own scope and override these for everything inside it. Nothing here has to
    /// change for that to work; there is simply only one surface today.
    /// </summary>
    public void Publish(string? id)
    {
        var preset = For(id);
        var resources = Application.Current?.Resources;
        if (resources is null) return;

        var primary = preset.RampFor(Ramp.Primary);

        resources["Aquila.Scheme.Normal"] = HexBrush.From(primary.Normal);
        resources["Aquila.Scheme.Elevated"] = HexBrush.From(primary.Elevated);
        resources["Aquila.Scheme.Alert"] = HexBrush.From(primary.Alert);
        resources["Aquila.Scheme.Critical"] = HexBrush.From(primary.Critical);

        resources["Aquila.Scheme.Series1"] = HexBrush.From(preset.RampFor(null, 0).Normal);

        // A reading at rest, which is what an unjudged value shows.
        resources["Aquila.Scheme.Accent"] = HexBrush.From(primary.Normal);
        resources["Aquila.Scheme.Track"] = PaintBrush.From(preset.Gauge.Track.Color, preset.Gauge.Track.Opacity);
    }

    /// <summary>The locked presets edited in this session — the ones whose changes have nowhere to go
    /// unless the user is asked. Empty is the normal case, and nothing is asked then.</summary>
    public IReadOnlyList<Preset> LockedDrafts =>
        [.. _presets.Where(p => p.IsBuiltIn && _originals.ContainsKey(p.Id))];

    /// <summary>The presets edited since the session began.</summary>
    public IReadOnlyList<Preset> Drafts => [.. _presets.Where(p => _originals.ContainsKey(p.Id))];

    /// <summary>
    /// Marks a preset as being edited and hands back the object to write into.
    ///
    /// Called on the first edit and never on selection: picking a preset to look at must not count as
    /// changing it, or simply reading down the list would end in being asked to save four of them.
    /// </summary>
    public Preset Draft(Preset preset)
    {
        if (!_originals.ContainsKey(preset.Id)) _originals[preset.Id] = Clone(preset);
        return preset;
    }

    /// <summary>
    /// Raised after a ramp is renamed: the preset's id, the old name, the new one.
    ///
    /// A series names its ramp with a string, so the references have to move with it — and this service is
    /// not the one to move them. It knows nothing about widgets and is the better for it; whoever owns the
    /// definitions listens instead.
    /// </summary>
    public event Action<string, string, string>? RampRenamed;

    /// <summary>Renames a ramp on a draft of the preset. False when the name is blank or already taken.</summary>
    public bool RenameRamp(Preset preset, string from, string to)
    {
        if (!Draft(preset).RenameRamp(from, to)) return false;

        RampRenamed?.Invoke(preset.Id, from, to.Trim());
        return true;
    }

    /// <summary>
    /// The presets' part of an edit session at one moment, for the editor's undo: every preset as a copy, and what
    /// the session has drafted, made and deleted so far. <paramref name="Fingerprint"/> is all of it as text, so two
    /// moments can be told apart without walking a preset's every field.
    /// </summary>
    public sealed record Session(
        IReadOnlyList<Preset> Presets,
        IReadOnlyDictionary<string, Preset> Originals,
        IReadOnlyList<string> Created,
        IReadOnlyDictionary<string, Preset> Deleted,
        string Fingerprint);

    /// <summary>The presets' part of the session as it stands. Copies: what is edited next must not reach it.</summary>
    public Session CaptureSession()
    {
        var copies = new List<Preset>(_presets.Count);
        var text = new System.Text.StringBuilder();
        foreach (var preset in _presets)
        {
            var json = Text(preset);
            var copy = JsonSerializer.Deserialize<Preset>(json, _read) ?? Fallback;
            copy.IsBuiltIn = preset.IsBuiltIn;
            copies.Add(copy);
            text.Append(json).Append('\n');
        }
        text.Append('|').AppendJoin(',', _originals.Keys.Order(StringComparer.OrdinalIgnoreCase))
            .Append('|').AppendJoin(',', _created.Order(StringComparer.OrdinalIgnoreCase))
            .Append('|').AppendJoin(',', _deleted.Keys.Order(StringComparer.OrdinalIgnoreCase));

        return new Session(copies,
            new Dictionary<string, Preset>(_originals, StringComparer.OrdinalIgnoreCase),
            [.. _created],
            new Dictionary<string, Preset>(_deleted, StringComparer.OrdinalIgnoreCase),
            text.ToString());
    }

    /// <summary>
    /// Puts the presets' part of the session back as <paramref name="session"/> holds it. Copies again, so the moment
    /// kept for another undo is never edited through. The presets are new objects afterwards: whoever held one asks
    /// <see cref="For"/> again — the widgets do on every re-dress, the panel when it reloads.
    /// </summary>
    public void RestoreSession(Session session)
    {
        _presets.Clear();
        _presets.AddRange(session.Presets.Select(Clone));

        _originals.Clear();
        foreach (var (id, original) in session.Originals) _originals[id] = original;
        _created.Clear();
        _created.UnionWith(session.Created);
        _deleted.Clear();
        foreach (var (id, deleted) in session.Deleted) _deleted[id] = deleted;
    }

    /// <summary>Puts every edited preset back as it was and ends the session.</summary>
    public void Revert()
    {
        // Nothing was written for these, so forgetting them is the whole of undoing them.
        foreach (var id in _created) _presets.RemoveAll(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
        _created.Clear();

        // These still have their files; putting them back in the list is all that was taken away.
        foreach (var preset in _deleted.Values) Register(preset);
        _deleted.Clear();
        Sort();

        if (_originals.Count == 0) return;

        foreach (var original in _originals.Values) Register(original);

        _originals.Clear();
        Sort();
    }

    /// <summary>
    /// Keeps the session's work: every edited preset is written, and every preset created during it.
    ///
    /// It no longer decides anything. Creating a variant is an action the user takes while editing, and a
    /// locked preset they edited without taking it has already been asked about by the time this runs —
    /// so all that is left here is carrying out what happened. Deciding here is what produced ember-copy2
    /// beside ember-copy: a fork on every save, because nobody had been asked.
    ///
    /// A locked preset still holding edits is put back as it was. That is the "discard" answer, and it is
    /// also the safe reading of any answer that never arrived.
    ///
    /// Returns true when something was put back, so the caller knows the widgets still wearing it are
    /// showing a look that no longer exists.
    /// </summary>
    public bool Commit()
    {
        var reverted = false;

        foreach (var (id, original) in _originals)
        {
            var draft = _presets.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
            if (draft is null) continue;

            if (original.IsBuiltIn)
            {
                Register(original);
                reverted = true;
                continue;
            }

            Save(draft);
        }

        foreach (var id in _deleted.Keys) Erase(id);
        _deleted.Clear();

        // Born this session, so they exist only in memory until now.
        foreach (var id in _created)
            if (_presets.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) is { } born)
                Save(born);

        _originals.Clear();
        _created.Clear();
        Sort();

        return reverted;
    }

    /// <summary>
    /// A new preset from an existing one, in memory.
    ///
    /// The way every preset is born. Starting from something that already works beats starting from a blank
    /// file, and the original is left intact to go back to — which is the whole of what "locked" protects.
    ///
    /// Not written to disk here. A preset created and then thrown away with the session should leave
    /// nothing behind, so the file appears when the session is kept and never otherwise.
    /// </summary>
    public Preset Duplicate(Preset source)
    {
        var copy = Clone(source);

        copy.Name = NextName(source.Name);
        copy.Id = FreeId(Slug(copy.Name, source.Id));
        copy.IsBuiltIn = false;

        Register(copy);
        _created.Add(copy.Id);
        Sort();

        return copy;
    }

    /// <summary>
    /// "Ember" becomes "Ember 2", and "Ember 2" becomes "Ember 3".
    ///
    /// Counting rather than "(copy)", and "(copy) (copy)" is why: a name that grows a suffix every time is
    /// unreadable by the third one, where a number stays the same length forever.
    /// </summary>
    private string NextName(string name)
    {
        var stem = name.TrimEnd(' ', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9').Trim();
        if (stem.Length == 0) stem = name.Trim();

        for (var n = 2; ; n++)
        {
            var candidate = $"{stem} {n}";
            if (!_presets.Any(p => string.Equals(p.Name, candidate, StringComparison.CurrentCultureIgnoreCase)))
                return candidate;
        }
    }

    /// <summary>Writes a preset to the user folder. A built-in is never written over — the caller should
    /// have duplicated it, and silently editing one of ours would take away the thing to go back to.</summary>
    public void Save(Preset preset)
    {
        if (preset.IsBuiltIn)
        {
            logger.LogWarning("Refusing to overwrite the built-in preset {Id}", preset.Id);
            return;
        }

        try
        {
            Directory.CreateDirectory(AquilaPaths.Presets);
            File.WriteAllText(PathFor(preset.Id), Text(preset));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Preset {Id} could not be saved", preset.Id);
        }
    }

    /// <summary>
    /// Removes a preset from the list now and from disk when the session is kept.
    ///
    /// Deferred for the same reason a new preset is not written until then: an edit session is undoable in
    /// one gesture, and a deletion that had already happened would be the one thing Discard could not put
    /// back. Gone from the list immediately regardless, because a picker still offering something the user
    /// just removed is a picker arguing with them.
    ///
    /// Any edits it was carrying go with it, and so does its place in the created set — a preset both made
    /// and dropped inside one session should leave nothing behind at all, not a file written on the way out.
    /// </summary>
    public void Delete(Preset preset)
    {
        // A built-in has no file of ours to remove and is what everything falls back TO.
        if (preset.IsBuiltIn) return;

        _presets.RemoveAll(p => string.Equals(p.Id, preset.Id, StringComparison.OrdinalIgnoreCase));
        _originals.Remove(preset.Id);

        // Born this session and never written, so forgetting it is the whole of removing it.
        if (_created.Remove(preset.Id)) return;

        _deleted[preset.Id] = preset;
    }

    private void Erase(string id)
    {
        try
        {
            var path = PathFor(id);
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Preset {Id} could not be deleted", id);
        }
    }

    /// <summary>
    /// A preset as its file says it — what a pack carries (<see cref="PackService"/>), which is where Export went.
    ///
    /// IsBuiltIn is [JsonIgnore] and does not travel. An exported built-in therefore arrives elsewhere as
    /// an ordinary preset, which is exactly what it is there: nothing on that machine is protecting it.
    /// </summary>
    public static string Text(Preset preset) => JsonSerializer.Serialize(preset, _write);

    /// <summary>
    /// Reads a preset — a file's text, as a pack carries it (<see cref="PackService"/>) — and adds it to the
    /// session. Null when the text is not one. <paramref name="name"/> is what the sender called the file, the
    /// name a preset arriving without one takes.
    ///
    /// IT NEVER OVERWRITES. A preset arriving with an id you already have takes a free one and the next
    /// name up, exactly as Duplicate does. Someone sending you their Ember must not be able to replace
    /// yours, and of everything in this editor an import is the one gesture whose damage you could not
    /// see happening.
    ///
    /// That holds for built-ins too, although a user file with a matching id is normally how a built-in
    /// gets customised. The difference is that the folder is a place you put things deliberately; an
    /// import is a file from somebody else, and silently replacing Ember with their Ember is not what
    /// anybody meant by "import".
    ///
    /// Registered the way a duplicate is, so it belongs to the session: Save writes the file and Discard
    /// leaves nothing behind (outside an edit session, the pack's import commits it at once).
    ///
    /// Says whether the text came from a newer Aquila — something only the importer can tell the user at the
    /// moment it matters, because once read the preset holds only what this version understood — and which
    /// id it asked for: the one the widgets of the same pack name, to be pointed at the id it got.
    /// </summary>
    public Preset? Import(string text, string name, out bool newer, out string asked)
    {
        newer = false;
        asked = string.Empty;
        Preset? read;

        try
        {
            read = JsonSerializer.Deserialize<Preset>(text, _read);
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Preset import failed: {Name}", name);
            return null;
        }

        if (read is null) return null;
        asked = string.IsNullOrWhiteSpace(read.Id) ? string.Empty : read.Id;

        // A preset arriving without one is named after the file it came in, which is at least what the
        // sender called it.
        if (string.IsNullOrWhiteSpace(read.Name)) read.Name = name;

        read.IsBuiltIn = false;

        if (string.IsNullOrWhiteSpace(read.Id) || Has(read.Id))
        {
            read.Name = NextName(read.Name);
            read.Id = FreeId(Slug(read.Name, read.Id));
        }

        // Read BEFORE Accept, which brings the number down to what this version holds.
        newer = read.Format > Preset.CurrentFormat;

        // The same repair every preset read from disk gets. Import skipped it at first, so an imported
        // preset kept the case-sensitive dictionary the reader builds, and one naming "Primary" missed the
        // ramp it was asking for; one with no ramps at all arrived with nothing to draw in.
        if (!Accept(read, name)) return null;

        Register(read);
        _created.Add(read.Id);
        Sort();

        logger.LogInformation("Preset imported as {Id} from {Name}", read.Id, name);
        return read;
    }

    /// <summary>A deep copy, through the serializer rather than by hand. A copy written field by field is a
    /// list that silently falls behind the format — which is exactly how a duplicated preset would start
    /// losing whatever was added last.</summary>
    public static Preset Clone(Preset source)
    {
        var copy = JsonSerializer.Deserialize<Preset>(Text(source), _read);
        if (copy is null) return Fallback;

        // [JsonIgnore], so it does not survive the round trip — and a copy that had forgotten it came from
        // a built-in would be writable straight over the file it was copied from.
        copy.IsBuiltIn = source.IsBuiltIn;
        return copy;
    }

    private static string PathFor(string id) => Path.Combine(AquilaPaths.Presets, $"{id}.json");

    /// <summary>
    /// A file-name stem from a preset's name: "My Dark Ember" becomes "my-dark-ember".
    ///
    /// So the folder is browsable — the whole point of presets being files people can send each other is
    /// that the file is recognisable when it arrives. Falls back to the source preset's id when a name has
    /// nothing usable in it, which a name written in a non-Latin script otherwise would not.
    /// </summary>
    private static string Slug(string name, string fallback)
    {
        var slug = new string([.. name.ToLowerInvariant()
            .Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')]).Trim('-');

        while (slug.Contains("--", StringComparison.Ordinal))
            slug = slug.Replace("--", "-", StringComparison.Ordinal);

        return slug.Length > 0 ? slug : $"{fallback}-copy";
    }

    private string FreeId(string wanted)
    {
        var id = wanted;
        var suffix = 2;

        while (_presets.Any(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))
               || File.Exists(PathFor(id)))
            id = $"{wanted}{suffix++}";

        return id;
    }

    /// <summary>Adds a preset, replacing any earlier one with the same id — which is how a user file
    /// customises a built-in without the built-in having to be writable.</summary>
    private void Register(Preset preset)
    {
        _presets.RemoveAll(p => string.Equals(p.Id, preset.Id, StringComparison.OrdinalIgnoreCase));
        _presets.Add(preset);
    }

    private IEnumerable<Preset> ReadEmbedded()
    {
        var assembly = typeof(PresetService).Assembly;

        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith("Aquila.Presets.", StringComparison.Ordinal) ||
                !name.EndsWith(".json", StringComparison.Ordinal))
                continue;

            Preset? preset = null;
            try
            {
                using var stream = assembly.GetManifestResourceStream(name);
                if (stream is not null) preset = JsonSerializer.Deserialize<Preset>(stream, _read);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Built-in preset {Resource} could not be read", name);
            }

            if (preset is null) continue;
            preset.IsBuiltIn = true;

            if (Accept(preset, name)) yield return preset;
        }
    }

    private IEnumerable<Preset> ReadUserFolder()
    {
        if (!Directory.Exists(AquilaPaths.Presets)) yield break;

        foreach (var file in Directory.EnumerateFiles(AquilaPaths.Presets, "*.json"))
        {
            Preset? preset = null;
            try
            {
                preset = JsonSerializer.Deserialize<Preset>(File.ReadAllText(file), _read);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Preset {File} could not be read", file);
                _unreadable.Add(Path.GetFileName(file));
            }

            if (preset is null) continue;

            // Before Accept, which brings the number down to what this version holds.
            if (preset.Format > Preset.CurrentFormat) _newer.Add(Path.GetFileName(file));

            // The file name stands in for a missing id, so dropping a preset into the folder and naming it
            // sensibly is enough to make it appear.
            if (string.IsNullOrWhiteSpace(preset.Id))
                preset.Id = Path.GetFileNameWithoutExtension(file);

            if (Accept(preset, file)) yield return preset;
        }
    }

    /// <summary>
    /// Checks a preset is usable and fills in what it left out.
    ///
    /// Repaired rather than rejected wherever repair is honest: a preset with no name takes its id, and one
    /// with no ramps gets a neutral primary. The smallest useful preset really is four colours, and someone
    /// trying a palette they generated online should not have to learn the rest of the format first.
    /// </summary>
    private bool Accept(Preset preset, string source)
    {
        if (string.IsNullOrWhiteSpace(preset.Id))
        {
            logger.LogWarning("Preset {Source} has no id and was skipped", source);
            return false;
        }

        if (string.IsNullOrWhiteSpace(preset.Name)) preset.Name = preset.Id;

        // System.Text.Json builds its own dictionary and discards the comparer, so a preset asking for
        // "Primary" would miss a ramp stored as "primary". Rebuilt here, once — entry by entry, because that
        // case-sensitive dictionary can hold "primary" AND "Primary", and the copying constructor throws on the
        // second. The first one written wins. A ramp written as null is dropped, as if it had never been written,
        // and "ramps": null is no ramps at all.
        var ramps = new Dictionary<string, Ramp>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, ramp) in preset.Ramps ?? new Dictionary<string, Ramp>())
            if (ramp is not null) ramps.TryAdd(name, ramp);
        preset.Ramps = ramps;

        // A section written as null says as much as one left out, and gets the same defaults. Found by the
        // property test in Aquila.Tests: a file holding "background": null was ACCEPTED, and the first widget
        // dressed in it would have thrown — a preset someone shared, taking the desktop down.
        preset.Background ??= new();
        preset.Border ??= new();
        preset.Border.Inner ??= new();
        preset.Border.Glow ??= new();
        preset.Gauge ??= new();
        preset.Gauge.Track ??= new PresetGauge().Track;
        preset.Line ??= new();
        preset.Bar ??= new();
        preset.Number ??= new();
        preset.Title ??= new();
        preset.Title.Background ??= new PresetTitle().Background;
        preset.Title.Border ??= new();
        preset.Value ??= new();
        preset.Shape ??= new();
        preset.Shape.Stroke ??= new PresetShape().Stroke;
        preset.Shape.Fill ??= new PresetShape().Fill;

        // And a letter has some size, or WPF will not draw it.
        preset.Title.Size = Math.Max(1, preset.Title.Size);
        preset.Value.Size = Math.Max(1, preset.Value.Size);
        preset.Number.UnitSize = Math.Max(1, preset.Number.UnitSize);

        if (preset.Ramps.Count == 0)
        {
            logger.LogWarning("Preset {Source} declares no ramps; giving it a neutral one", source);
            preset.Ramps[Ramp.Primary] = Ramp.Neutral;
        }

        // An older file is carried up to the current format; a NEWER one is kept as far as it is
        // understood — the fields this version does not know were already dropped by the reader, and there
        // is nothing to do about them here except say so, which the callers do.
        if (preset.Format > Preset.CurrentFormat)
            logger.LogWarning("Preset {Source} is format {Format}, newer than this version reads ({Current})",
                source, preset.Format, Preset.CurrentFormat);
        else if (preset.Format < Preset.CurrentFormat)
            Upgrade(preset, preset.Format);

        // From here the object holds what THIS code understands, so it says so — which is also what makes
        // every save and export stamp the format they actually wrote, with no stamping step to forget.
        preset.Format = Preset.CurrentFormat;

        return true;
    }

    /// <summary>
    /// Carries a preset written in an older format up to the current one, a step at a time.
    ///
    /// Empty while there is only format 1: this is the hook, not a migration. A future step reads
    /// <c>if (from &lt; 2) { …rename or reshape… }</c>, and the steps run in order, so a format-1 file reaching
    /// a format-3 Aquila passes through both. The same shape as SettingsService.Migrate, and for the same
    /// reason — keyed on the number the file carries, never on guessing from what the fields look like.
    /// </summary>
    private static void Upgrade(Preset preset, int from)
    {
    }
}
