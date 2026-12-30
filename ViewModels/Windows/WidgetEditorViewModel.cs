using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using Aquila.Helpers;
using Aquila.Models;
using Aquila.Models.Nodes;
using Aquila.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Aquila.ViewModels.Windows;

/// <summary>The editor panel's tabs, by what they are about: what the widget reads and says (Content), what it
/// wears (Preset), and the rest of how it is drawn and where (Customize) — its kind's options, what is shown of the
/// reading, its place, size and layer.</summary>
public enum PanelTab { Content, Preset, Customize }

/// <summary>One sensor as offered in the picker. Carries the component for grouping and the live node so
/// the list can show current values — picking by name alone is guesswork when a machine reports a dozen
/// similarly-named temperatures.</summary>
/// <summary>
/// How much of a widget an edit actually disturbed.
///
/// Every edit used to mean rebuilding the whole thing — a new piece, new bindings, and for the two
/// LiveCharts-backed kinds a new chart with new Skia paints and an empty line, on every notch of every
/// slider. Saying which of the two happened lets the cheap case stay cheap.
/// </summary>
public enum WidgetChange
{
    /// <summary>Colours, opacity, corners, size, layer, title. The piece inside is untouched.</summary>
    Style,

    /// <summary>The kind, or which readings it draws. The piece has to be built again.</summary>
    Structure,

    /// <summary>The preset. Re-dresses every widget wearing it, not just the one being edited — which is
    /// the reason it is a separate case rather than a wider Style.</summary>
    Dress,
}


/// <summary>One ramp, flattened for display. A record rather than the Ramp itself so the summary cannot
/// accidentally become a second way to edit one.</summary>
/// <summary>
/// One ramp in the editor: four stops, or one when it is fixed.
///
/// "Fixed colour" writes the same colour into all four stops rather than adding a mode. That keeps the
/// format's own rule intact — a colour that never changes IS a ramp that goes nowhere — so nothing
/// downstream needs to know the difference, and turning it back off leaves four stops to spread again.
/// </summary>
public partial class RampRow : ObservableObject
{
    private readonly Action<RampRow> _changed;
    private readonly Action<RampRow> _delete;
    private readonly Func<string, string, bool> _rename;

    /// <summary>The name this row currently answers to. Kept beside Name because a rename arrives as "it
    /// is now X" and the preset has to be told what it was called BEFORE — and because a refused rename
    /// has to be put back.</summary>
    private string _committed;
    private bool _renaming;

    public RampRow(string name, Ramp ramp, Action<RampRow> changed, Action<RampRow> delete,
                   Func<string, string, bool> rename)
    {
        _name = name;
        _committed = name;
        _changed = changed;
        _delete = delete;
        _rename = rename;

        _normal = ramp.Normal;
        _elevated = ramp.Elevated;
        _alert = ramp.Alert;
        _critical = ramp.Critical;

        // Read from the colours themselves rather than stored: four equal stops is what fixed MEANS, so
        // there is no second fact that could disagree with them.
        _fixed = ramp.Normal == ramp.Elevated && ramp.Elevated == ramp.Alert && ramp.Alert == ramp.Critical;
    }

    /// <summary>
    /// The ramp's name, and the key it is stored under — there is no separate label.
    ///
    /// A display name over a stable key was the other way to do this and was not worth it: it puts two
    /// names on one thing, and the one the user reads stops being the one the file holds. A ramp's name
    /// IS how a series points at it, so renaming is renaming an identifier and every reference moves with
    /// it. DesktopWidgetService does the moving.
    /// </summary>
    [ObservableProperty] private string _name;

    /// <summary>Primary is where every fallback ends, so it is the one ramp that cannot be removed — nor
    /// renamed, which would be the same removal with extra steps.</summary>
    public bool CanDelete => !string.Equals(_committed, Ramp.Primary, StringComparison.OrdinalIgnoreCase);

    public bool CanRename => CanDelete;

    /// <summary>
    /// Takes the typed name to the preset, and puts it back if it is refused.
    ///
    /// Blank and already-taken are both ordinary things to be holding for a moment in a text box, so they
    /// are answered by restoring the old name rather than by an error. The guard is what stops that
    /// restore from arriving back here as another rename.
    /// </summary>
    partial void OnNameChanged(string value)
    {
        if (_renaming) return;

        _renaming = true;
        try
        {
            if (_rename(_committed, value)) _committed = value.Trim();
            Name = _committed;
        }
        finally
        {
            _renaming = false;
        }
    }

    [ObservableProperty] private string _normal;
    [ObservableProperty] private string _elevated;
    [ObservableProperty] private string _alert;
    [ObservableProperty] private string _critical;
    [ObservableProperty] private bool _fixed;

    public bool Varies => !Fixed;

    partial void OnNormalChanged(string value)
    {
        if (Fixed) Flatten();
        _changed(this);
    }

    partial void OnElevatedChanged(string value) => _changed(this);
    partial void OnAlertChanged(string value) => _changed(this);
    partial void OnCriticalChanged(string value) => _changed(this);

    partial void OnFixedChanged(bool value)
    {
        OnPropertyChanged(nameof(Varies));
        if (value) Flatten();
        _changed(this);
    }

    private void Flatten()
    {
        Elevated = Normal;
        Alert = Normal;
        Critical = Normal;
    }

    [RelayCommand]
    private void Delete() => _delete(this);
}

public record RampPreview(string Name, string Normal, string Elevated, string Alert, string Critical);

/// <summary>A screen in the Customize tab's picker: its stable key, and the name it goes by.</summary>
public sealed record ScreenChoice(string Key, string Label);

/// <summary>One tile of the type gallery: a kind, and whether it is the widget's now.</summary>
public sealed record KindChoice(WidgetKindInfo Kind, bool IsCurrent);

/// <summary>One of a List's sources, and whether the list ranks by it now.</summary>
public sealed record ListChoice(SensorOption Option, bool IsChosen);

/// <summary>One preset in the Preset tab: its primary ramp as a strip, whether this widget wears it, and how many
/// widgets do — the number that is the reason to hesitate before changing it.</summary>
public sealed record PresetRow(Preset Preset, RampPreview? Strip, bool IsChosen, string Worn)
{
    public bool CanDelete => !Preset.IsBuiltIn;
}

/// <summary>One reading as the picker offers it: a sensor, or — to a List — a list. <paramref name="Metric"/> is
/// what it is judged as ("Cpu.Load"), empty for a reading with no scale to be judged on.</summary>
public record SensorOption(string Component, string Name, string Identifier, SensorNode? Sensor, string Metric)
{
    public string Display => $"{Component} — {Name}";

    /// <summary>How many sensors a set of readings holds (<see cref="ReadingSets"/>); 0 for a sensor or a list.</summary>
    public int Members { get; init; }

    /// <summary>What a widget made from a set is titled: "Drives · Temperature".</summary>
    public string Title { get; init; } = string.Empty;

    public bool IsSet => Members > 0;

    /// <summary>A list has no one node to show a live value from — its value is its rows — so it is the option
    /// with no sensor that is not a set.</summary>
    public bool IsList => Sensor is null && !IsSet;

    /// <summary>Every sensor the machine reports, in the catalogue's order, grouped by the part it belongs to — what
    /// a reading is chosen from, in the panel and in the edit bar's Add widget alike.</summary>
    public static IEnumerable<SensorOption> SensorsOf(HardwareNode hardware) =>
        from component in SensorCatalog.GetComponents(hardware)
        from entry in component.Sensors
        where !string.IsNullOrEmpty(entry.Sensor.Identifier)
        select new SensorOption(component.Name, entry.Label, entry.Sensor.Identifier!, entry.Sensor, entry.Key.ToString());

    /// <summary>A set as an option: under its part — "All drives", or the CPU whose cores it is.</summary>
    public static SensorOption Of(ReadingSets.Set set) =>
        new(set.Part, set.Name, set.Identifier, null, set.Members[0].Entry.Key.ToString())
        {
            Members = set.Members.Count, Title = set.Title,
        };

    /// <summary>
    /// The sensors with the sets of two or more — one is that sensor — each set at the head of the group its first
    /// member is in: a CPU's cores at the top of the CPU, the drives' sets as a group of their own before the first
    /// drive.
    /// </summary>
    public static IEnumerable<SensorOption> SensorsAndSetsOf(HardwareNode hardware)
    {
        var sensors = SensorsOf(hardware).ToList();
        var partOf = sensors.GroupBy(sensor => sensor.Identifier).ToDictionary(group => group.Key, group => group.First().Component);
        var sets = ReadingSets.All(hardware).Where(set => set.Members.Count > 1).ToList();
        var placed = new HashSet<string>();

        foreach (var sensor in sensors)
        {
            foreach (var set in sets)
                if (partOf.GetValueOrDefault(set.Members[0].Entry.Sensor.Identifier!) == sensor.Component
                    && placed.Add(set.Identifier))
                    yield return Of(set);
            yield return sensor;
        }
    }

    /// <summary>The lists, grouped under what they are lists OF, the way a sensor is under its part — so the reading
    /// a List was given reads "Processes — CPU" wherever it is shown.</summary>
    public static IEnumerable<SensorOption> ListsOf(AquilaState state) =>
        state.Processes.All.Select(list => new SensorOption(
            state.Processes.Name, list.Name, list.Identifier, null, list.Metric?.ToString() ?? string.Empty));
}

/// <summary>
/// Backs the add/edit widget dialog. One view model serves all three entry points — adding from scratch,
/// adding with a sensor already chosen (from the Explorer), and editing an existing widget — because they
/// differ only in what's pre-filled, not in what the form does.
///
/// It edits CONTENT and PLACEMENT only. What a widget looks like lives in its preset, which is a file of
/// its own and shared with every widget wearing it — so a colour picker here would be editing something
/// that does not belong to this widget.
/// </summary>
public partial class WidgetEditorViewModel(PresetService presets, PackService packs) : ObservableObject
{
    /// <summary>Straight from the catalog, so a widget added there appears here with no second edit —
    /// this list used to be a copy, and a copy is a list that goes out of date. Only the kinds a widget can be
    /// made: the old two-reading chart is shown as the Chart (<see cref="WidgetCatalog.Shown"/>).</summary>
    public IReadOnlyList<WidgetKindInfo> Kinds { get; } = WidgetCatalog.Listed;

    /// <summary>
    /// Every preset a widget can wear. Straight from the service, so one written into the folder by hand
    /// appears here without a second list to keep in step.
    ///
    /// Copied on the way out, and that copy is load-bearing. Handing back the service list itself gave the
    /// same reference every time, so raising PropertyChanged told WPF nothing had changed and ItemsSource
    /// was never reapplied — a deleted preset stayed in the picker and the button looked broken.
    /// </summary>
    public IReadOnlyList<Preset> Presets => [.. presets.Presets];

    /// <summary>Every sensor this machine reports, as the reading picker offers them — with the sets, to a kind that
    /// takes them; filled on each Load.</summary>
    public IReadOnlyList<SensorOption> SensorOptions => SelectedKind?.TakesSets == true ? _sensorsAndSets : _allSensors;

    /// <summary>What the widget reads already — left out of the picker, since a reading drawn twice is one.</summary>
    public IEnumerable<string> ChosenIdentifiers => Chosen.Select(row => row.Sensor.Identifier);

    /// <summary>
    /// What the widget draws, in the order it was added — the shopping-basket half of the dialog. The list
    /// above picks, this one holds, and each entry can be removed.
    ///
    /// Replaced a fixed "sensor" plus an optional "second sensor". Those were the same thing under two
    /// names, and nothing on screen explained why one could be cleared and the other could not.
    /// </summary>
    public ObservableCollection<SeriesRow> Chosen { get; } = [];

    /// <summary>Which preset dresses this widget. Changing it re-dresses the widget and nothing else —
    /// editing the preset itself is what changes every widget wearing it, and that is deliberate.</summary>
    [ObservableProperty] private Preset? _selectedPreset;

    partial void OnSelectedPresetChanged(Preset? value)
    {
        Read(value);
        Apply();
    }

    /// <summary>Whether the chosen preset can be written over. A built-in never can, which is what
    /// guarantees there is always something to go back to.</summary>
    public bool CanUpdatePreset => SelectedPreset is { IsBuiltIn: false };

    /// <summary>Under the buttons: what pressing one will do, and to how many widgets.</summary>
    public string PresetNote
    {
        get
        {
            if (SelectedPreset is not { } preset) return string.Empty;
            if (preset.IsBuiltIn)
                return "Built-in presets stay as they are. The copy starts identical and only this widget wears it.";

            var count = CountWearers?.Invoke(preset.Id) ?? 0;
            return count > 1
                ? $"Opens the preset. What you change there reaches the {count} widgets wearing {preset.Name}."
                : "Opens the preset. What you change there reaches only this widget.";
        }
    }

    /// <summary>
    /// Whether the panel is showing the preset instead of the widget.
    ///
    /// One panel, two views, because it was doing two jobs at once and saying so with decoration —
    /// headings, then rules, then cards — none of which made the scope unmistakable. Sliding to a view of
    /// its own does: on the left you are editing this widget, on the right you are editing something every
    /// widget wearing it shares. The boundary stops needing to be marked when it becomes the navigation.
    /// </summary>
    [ObservableProperty] private bool _editingPreset;

    /// <summary>Which view is on screen. Both carry HasTarget, because a panel pointed at nothing shows
    /// neither — it is hidden then, and must not flash a form full of controls that change nothing on its way
    /// out.</summary>
    public bool ShowsWidgetView => HasTarget && !EditingPreset;

    public bool ShowsPresetView => HasTarget && EditingPreset;

    partial void OnEditingPresetChanged(bool value) => NotifyView();

    private void NotifyView()
    {
        OnPropertyChanged(nameof(ShowsWidgetView));
        OnPropertyChanged(nameof(ShowsPresetView));
        OnPropertyChanged(nameof(ShowsManyView));
        OnPropertyChanged(nameof(ShowsWidgetHeader));
        OnPropertyChanged(nameof(HasSelection));
        NotifyHeader();
    }

    /// <summary>The header and the footer say what is open and where, so they follow the title, the kind, the
    /// size, the screen and the preset.</summary>
    private void NotifyHeader()
    {
        OnPropertyChanged(nameof(WidgetName));
        OnPropertyChanged(nameof(PanelTitle));
        OnPropertyChanged(nameof(PanelSubtitle));
        OnPropertyChanged(nameof(PresetReach));
        OnPropertyChanged(nameof(Footer));
    }

    /// <summary>
    /// Which of the widget's three tabs is open: what it reads, what it wears, and the rest of how it is drawn and
    /// where. Kept while the selection moves from widget to widget — someone working through the desktop's layers
    /// wants Customize on every one — and Content for a widget just made, whose first question is what it reads.
    /// </summary>
    [ObservableProperty] private PanelTab _selectedTab;

    [RelayCommand]
    private void ShowTab(PanelTab tab) => SelectedTab = tab;

    [RelayCommand]
    private void EditPreset() => EditingPreset = SelectedPreset is not null;

    [RelayCommand]
    private void ClosePreset() => EditingPreset = false;

    /// <summary>How many widgets wear the chosen preset. Supplied by the host, which is the only thing that
    /// knows the layout — and shown BEFORE the preset is opened, because the number is the whole reason to
    /// hesitate before changing one.</summary>
    public Func<string, int>? CountWearers { get; set; }

    /// <summary>How often a reading arrives. Supplied by the host, like <see cref="CountWearers"/>, and asked
    /// each time rather than copied, so the label follows the setting.</summary>
    public Func<TimeSpan>? PollInterval { get; set; }

    public string WornBy => SelectedPreset is not { } preset
        ? string.Empty
        : (CountWearers?.Invoke(preset.Id) ?? 0) switch
        {
            0 => "Worn by nothing yet",
            1 => "Worn by 1 widget",
            var n => $"Worn by {n} widgets",
        };

    /// <summary>Whether this preset is the one new widgets wear. Shown rather than acted on twice: the
    /// menu entry is pointless when it already is.</summary>
    public bool IsDefaultPreset =>
        SelectedPreset is { } preset &&
        string.Equals(preset.Id, presets.DefaultId, StringComparison.OrdinalIgnoreCase);

    [RelayCommand]
    private void SetAsDefault()
    {
        if (SelectedPreset is not { } preset) return;

        presets.SetDefault(preset);
        OnPropertyChanged(nameof(IsDefaultPreset));
        OnPropertyChanged(nameof(PresetNote));
        NotifyPresetActions();
        NotifyHeader();
    }

    /// <summary>The Preset tab's buttons are named after the preset and say whether it is the default.</summary>
    private void NotifyPresetActions()
    {
        OnPropertyChanged(nameof(EditPresetLabel));
        OnPropertyChanged(nameof(DefaultLabel));
        OnPropertyChanged(nameof(CanSetDefault));
    }

    /// <summary>
    /// What a preset contains, at a glance: every ramp, end to end.
    ///
    /// A summary rather than a sample of one colour. A preset IS its ramps — the rest is measurement — so
    /// four swatches per ramp says more about what you are about to wear than any single square could.
    /// </summary>
    public IReadOnlyList<RampPreview> RampPreviews =>
        SelectedPreset is not { } preset
            ? []
            : [.. preset.Ramps.Select(r =>
                new RampPreview(r.Key, r.Value.Normal, r.Value.Elevated, r.Value.Alert, r.Value.Critical))];

    /// <summary>
    /// What the type previews read while the widget has no sensor of its own (<see cref="GalleryReadings"/>):
    /// the CPU's two temperatures.
    ///
    /// One sample for every kind, not one chosen per kind — each takes as many as it can draw, so a gauge
    /// shows the first and the chart draws both, and a new kind needs nothing added here.
    ///
    /// Only two, because that is what the model holds: CpuTemperatureNode has a Primary and a Secondary and
    /// no per-core list, unlike load. So Bars previews as two bars rather than a row — honest, if a smaller
    /// picture of what it is for, and padding the row with loads would put °C and % side by side in one
    /// preview and teach the wrong thing about it.
    ///
    /// Temperature rather than load, and that was learned by looking: at rest a core's load sits at two or
    /// three percent, so every dial came out empty, every bar flat and every sparkline pressed to the floor.
    /// Correct, and demonstrating nothing. A temperature sits somewhere visible and wanders.
    ///
    /// Load is the fallback, not temperature's equal: without administrator rights there ARE no
    /// temperatures, and a picker of blank previews would greet exactly the user who is already seeing less
    /// than everyone else. Readings that were never filled are left out, so no bar in the sample reads "--".
    /// </summary>
    [ObservableProperty] private IReadOnlyList<SensorNode> _previewSensors = [];

    /// <summary>The previews wear the chosen preset's primary colour at rest, so the picker looks like the
    /// widget will rather than like a catalogue in someone else's colours.</summary>
    public Brush? PreviewAccent =>
        RampPreviews.FirstOrDefault() is { } first ? HexBrush.From(first.Normal) : null;

    /// <summary>
    /// PreviewAccent is derived from RampPreviews and follows it here, in one place.
    ///
    /// RampPreviews is announced from six different edits — a ramp added, removed, renamed or recoloured,
    /// the preset swapped, a session read. Echoing the second name at each of the six is how the seventh
    /// forgets to, and the previews quietly keep last week's colour.
    /// </summary>
    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        // The tab's list says which preset is worn, how many wear each and what its ramp looks like, so it follows
        // all three — one place, for the reason PreviewAccent is here.
        if (e.PropertyName is nameof(Presets) or nameof(SelectedPreset) or nameof(RampPreviews))
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(PresetRows)));

        if (e.PropertyName == nameof(RampPreviews))
        {
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(PreviewAccent)));

            // What each reading is drawn in follows the ramps too — a preset switched under it, a ramp
            // renamed out from under its name — while nothing about the reading itself changed. After the
            // list's own announcement, so the picker already holds the new list when it is asked to select.
            foreach (var row in Chosen) row.RefreshShown();
        }
    }

    /// <summary>Raised when a preset is removed, so the host can put the widgets wearing it back on the
    /// default — something the panel has no way to reach on its own.</summary>
    public event Action<Preset>? PresetRemoved;

    /// <summary>
    /// Removes a preset from the list.
    ///
    /// Takes the preset as a parameter rather than acting on the selected one, which is the whole reason
    /// the button lives in the list: tidying away an old variant should not require wearing it first, and
    /// a delete button beside the picker would change what the open widget looks like on the way past.
    /// </summary>
    [RelayCommand]
    private void DeletePreset(Preset? preset)
    {
        if (preset is null || preset.IsBuiltIn) return;

        // Deleting some other variant must not re-dress the widget whose panel is open, so what it was
        // wearing is put back afterwards — reapplying ItemsSource can clear the selection on the way past,
        // and a cleared selection would write itself into the widget.
        var keep = ReferenceEquals(preset, SelectedPreset) ? presets.For(null) : SelectedPreset;

        PresetRemoved?.Invoke(preset);

        OnPropertyChanged(nameof(Presets));
        SelectedPreset = keep;
    }

    /// <summary>
    /// Makes a new preset from the one in use and puts this widget in it.
    ///
    /// An action rather than a promise about what Save will do. A tick-box said "this becomes something
    /// else later", so in between the panel claimed you were editing Ember while you were not. Pressing
    /// this, the new preset exists now, is selected now, and everything after goes into it.
    /// </summary>
    [RelayCommand]
    private void NewPreset()
    {
        if (SelectedPreset is not { } source) return;

        // Cloned from the LIVE preset, so whatever has already been changed this session comes along.
        // Someone who spent ten minutes on colours and only then decided to keep them separately should
        // not lose the ten minutes.
        var copy = presets.Duplicate(source);

        // The list first. It gained a member and the picker is bound to a plain list, which cannot say so
        // itself — and re-reading it can clear the selection, so the selection is set after, not before.
        OnPropertyChanged(nameof(Presets));
        SelectedPreset = copy;
    }

    /// <summary>Writes a preset to a file, drafts and all — the one on screen, or any row of the list.</summary>
    public void Export(Preset preset, string path) => packs.ExportPreset(preset, path);

    /// <summary>
    /// Every preset, as the Preset tab lists them: a row each, chosen by a click, which is wearing it. Read from the
    /// service each time, so one written into the folder by hand, imported, copied or deleted is there at the next
    /// notification.
    /// </summary>
    public IReadOnlyList<PresetRow> PresetRows =>
    [
        .. presets.Presets.Select(preset => new PresetRow(
            preset,
            StripOf(preset),
            ReferenceEquals(preset, SelectedPreset),
            (CountWearers?.Invoke(preset.Id) ?? 0) switch { 0 => "Not worn", 1 => "1 widget", var n => $"{n} widgets" })),
    ];

    /// <summary>A preset at a glance: its primary ramp, or its first where it has no ramp of that name.</summary>
    private static RampPreview? StripOf(Preset preset) =>
        (preset.Ramps.TryGetValue(Ramp.Primary, out var primary) ? primary : preset.Ramps.Values.FirstOrDefault())
            is { } ramp
            ? new RampPreview(Ramp.Primary, ramp.Normal, ramp.Elevated, ramp.Alert, ramp.Critical)
            : null;

    [RelayCommand]
    private void ChoosePreset(Preset? preset)
    {
        if (preset is null) return;

        // Several: written into each by the host; here it only marks the row. With one, the preset's own setter writes it.
        if (ShowsManyView) WearByAll?.Invoke(preset);
        SelectedPreset = preset;
        OnPropertyChanged(nameof(PresetRows));
    }

    /// <summary>
    /// A built-in preset is copied before it is changed, rather than edited and asked about at Save — which stays,
    /// as the net under it. The copy starts identical, only this widget wears it, and its preset view opens: changing
    /// a built-in never ends in a dialog, and the widgets on the original are never swept along.
    /// </summary>
    [RelayCommand]
    private void CopyToEdit()
    {
        NewPreset();
        EditPresetCommand.Execute(null);
    }

    /// <summary>"Edit Ember 3" — named after the preset, and not "Customize", which is the next tab's name.</summary>
    public string EditPresetLabel => SelectedPreset is { } preset ? $"Edit {preset.Name}" : "Edit";

    public string DefaultLabel => IsDefaultPreset ? "Default for new widgets" : "Set as default for new widgets";

    public bool CanSetDefault => SelectedPreset is not null && !IsDefaultPreset;

    /// <summary>
    /// Reads a preset in and wears it. False when the file is not a preset.
    ///
    /// Selected afterwards, like a duplicate: importing one is asking to use it, and leaving it sitting
    /// unselected in the list would make the gesture look as though it had failed. The list is announced
    /// first — it gained a member and the picker is bound to a plain list, which cannot say so itself.
    /// </summary>
    public bool Import(string path, out bool newer)
    {
        newer = false;
        if (packs.Read(path) is not { } pack) return false;

        var (arrived, _, later) = packs.ImportPresets(pack);
        newer = later || pack.Newer;
        if (arrived.Count == 0) return false;

        OnPropertyChanged(nameof(Presets));
        SelectedPreset = arrived[0];
        return true;
    }

    /// <summary>What the preset is called. Renaming changes the name alone — the id it is stored under
    /// never moves, because that is what the widgets reference.</summary>
    [ObservableProperty] private string _presetName = string.Empty;

    partial void OnPresetNameChanged(string value)
    {
        Dress();

        // A new name reaches the list's row and the button named after it.
        OnPropertyChanged(nameof(PresetRows));
        OnPropertyChanged(nameof(EditPresetLabel));
    }

    // --- Appearance. These write into the PRESET, so they change every widget wearing it. ---

    /// <summary>
    /// The colours a picker offers first: the ones this preset already uses, then a few neutrals.
    ///
    /// Its own first because most of building a preset is matching what is already in it — a second ramp
    /// that belongs beside the first, a border that picks up the background. A generic rainbow answers a
    /// question nobody asked.
    ///
    /// Rebuilt on demand rather than kept, and raised only when the preset changes rather than on every
    /// edit: a list that reshuffled itself under the pointer while a colour was being dragged would be
    /// worse than one that is a few minutes out of date.
    /// </summary>
    public IReadOnlyList<string> Swatches
    {
        get
        {
            var offered = new List<string>();

            if (SelectedPreset is { } preset)
            {
                foreach (var ramp in preset.Ramps.Values)
                    offered.AddRange([ramp.Normal, ramp.Elevated, ramp.Alert, ramp.Critical]);

                // A gradient offers the colours of its stops: a swatch is one colour.
                foreach (var part in new[] { preset.Background.Color, preset.Border.Color, preset.Border.Inner.Color, preset.Border.Glow.Color,
                             preset.Title.Color, preset.Title.Background.Color, preset.Title.Border.Color, preset.Value.Color,
                             preset.Gauge.Track.Color, preset.Shape.Stroke.Color, preset.Shape.Fill.Color })
                    offered.AddRange(Paint.Read(part)?.Stops.Select(s => (s.Colour with { A = 255 }).Hex) ?? [part]);
            }

            offered.AddRange(Neutrals);
            return [.. offered.Distinct(StringComparer.OrdinalIgnoreCase)];
        }
    }

    private static readonly string[] Neutrals =
        ["#000000", "#1E1E1E", "#2E3B4E", "#8A8886", "#FFFFFF"];

    [ObservableProperty] private string _backgroundColor = "#000000";
    [ObservableProperty] private double _backgroundOpacity = 60;
    [ObservableProperty] private string _borderColor = "#FFFFFF";
    [ObservableProperty] private double _borderOpacity = 25;
    [ObservableProperty] private double _borderThickness;
    [ObservableProperty] private double _cornerRadius = 8;
    [ObservableProperty] private double _padding = 10;
    [ObservableProperty] private string _innerBorderColor = "#FFFFFF";
    [ObservableProperty] private double _innerBorderOpacity = 25;
    [ObservableProperty] private double _innerBorderThickness;
    [ObservableProperty] private double _innerBorderGap = 3;
    [ObservableProperty] private string _glowColor = "#FFFFFF";
    [ObservableProperty] private double _glowOpacity = 50;
    [ObservableProperty] private double _glowSize;

    /// <summary>The gap between the two outlines means something only while there is an inner one.</summary>
    public bool ShowsInnerGap => InnerBorderThickness > 0;

    [ObservableProperty] private string _titleColor = "#FFFFFF";
    [ObservableProperty] private string _valueColor = "#FFFFFF";

    partial void OnBackgroundColorChanged(string value) => Dress();
    partial void OnBackgroundOpacityChanged(double value) => Dress();
    partial void OnBorderColorChanged(string value) => Dress();
    partial void OnBorderOpacityChanged(double value) => Dress();
    partial void OnBorderThicknessChanged(double value) => Dress();
    partial void OnCornerRadiusChanged(double value) => Dress();
    partial void OnPaddingChanged(double value) => Dress();
    partial void OnInnerBorderColorChanged(string value) => Dress();
    partial void OnInnerBorderOpacityChanged(double value) => Dress();
    partial void OnInnerBorderGapChanged(double value) => Dress();
    partial void OnGlowColorChanged(string value) => Dress();
    partial void OnGlowOpacityChanged(double value) => Dress();
    partial void OnGlowSizeChanged(double value) => Dress();

    partial void OnInnerBorderThicknessChanged(double value)
    {
        OnPropertyChanged(nameof(ShowsInnerGap));
        Dress();
    }

    // The title's box — the panel's controls again, for the title's own (see PresetTitle.Background).
    [ObservableProperty] private double _titleGap = 4;
    [ObservableProperty] private string _titleBackgroundColor = "#000000";
    [ObservableProperty] private double _titleBackgroundOpacity;
    [ObservableProperty] private string _titleBorderColor = "#FFFFFF";
    [ObservableProperty] private double _titleBorderOpacity = 25;
    [ObservableProperty] private double _titleBorderThickness;
    [ObservableProperty] private double _titleCornerRadius;
    [ObservableProperty] private double _titlePadding;
    [ObservableProperty] private bool _titleBleed;

    partial void OnTitleBleedChanged(bool value) => Dress();
    partial void OnTitleGapChanged(double value) => Dress();
    partial void OnTitleBackgroundColorChanged(string value) => Dress();
    partial void OnTitleBackgroundOpacityChanged(double value) => Dress();
    partial void OnTitleBorderColorChanged(string value) => Dress();
    partial void OnTitleBorderOpacityChanged(double value) => Dress();
    partial void OnTitleBorderThicknessChanged(double value) => Dress();
    partial void OnTitleCornerRadiusChanged(double value) => Dress();
    partial void OnTitlePaddingChanged(double value) => Dress();

    // Which sections apply. Asked of the CATALOG rather than of the piece, so the editor knows what to
    // show before it has built anything — and a kind that is not a dial simply cannot be given dial
    // settings, which no switch over kinds could promise.
    public bool ShowsDial => SelectedKind?.HasDial == true;

    /// <summary>Whether the dial's arc settings apply — to a dial, and to a clock drawing rings, which takes its
    /// thickness, ends and track from the same section. Only the dial has a sweep: a clock is always a full turn.
    /// </summary>
    public bool ShowsArc => ShowsDial || ShowsRingOptions;

    public bool ShowsLine => SelectedKind?.HasLine == true;
    public bool ShowsBar => SelectedKind?.HasBar == true;

    /// <summary>Whether this kind draws a form — the Shape — and so has a form to choose and a shape section to paint it.</summary>
    public bool ShowsShape => SelectedKind?.HasForm == true;

    /// <summary>Whether this kind sits in a panel, and so whether the panel's settings reach it.</summary>
    public bool ShowsPanel => SelectedKind?.Framed != false;

    /// <summary>Whether the bar section applies — to a meter and to Bars, and to a list or a Number drawing a bar under
    /// a line of text, which takes two thirds of the section's thickness and corners. Only the bar kinds have a layout:
    /// a bar under text is always under it, as only the dial has a sweep.</summary>
    public bool ShowsBarStyle => ShowsBar || ((ShowsList || ShowsNumber) && BarShown);

    public bool ShowsNumber => SelectedKind?.HasNumber == true;

    /// <summary>Whether this kind draws a reading at all, and so whether a size for one means anything.</summary>
    public bool ShowsValue => SelectedKind?.HasValue == true;

    /// <summary>
    /// Whether the reading can be turned off: there has to be a reading, and something has to be left when
    /// it goes. A dial becomes a ring, a bar a bar.
    ///
    /// The Number and the two word kinds are excluded by having no graphic, so hiding the reading would leave an
    /// empty widget — and the Chart and the Bars because they are asked a better question, where their numbers go
    /// (<see cref="ShowsReadingPlace"/>), of which "nowhere" is one answer.
    /// </summary>
    public bool CanHideValue => ShowsValue && ShowsDial;

    /// <summary>Whether this kind writes its readings' numbers in one of several places — the Chart and the Bars, each
    /// offering the places it has (<see cref="ReadingPlaces"/>).</summary>
    public bool ShowsReadingPlace => ShowsLine || ShowsDirection;

    /// <summary>Whether this kind's reading has a unit to hide. The clock draws a reading and has none.
    /// </summary>
    public bool ShowsUnit => SelectedKind?.HasUnit == true;

    /// <summary>Whether Customize has anything to say about what is shown of the reading — so its heading is not
    /// left standing over nothing, as it would be for a backdrop.</summary>
    public bool ShowsDisplay => ShowsUnit || CanHideValue || ShowsReadingPlace || ShowsLimits;

    /// <summary>Whether this kind can show its reading's limits — every kind drawn as a line or a bar.</summary>
    public bool ShowsLimits => SelectedKind?.HasLimits == true;

    /// <summary>Whether this kind can be turned on its side.</summary>
    public bool ShowsDirection => SelectedKind?.HasDirection == true;

    /// <summary>Whether there is more than one reading, and so whether making them match means anything.
    /// </summary>
    public bool CanMatchRamps => Chosen.Count > 1;

    /// <summary>
    /// Gives every reading the first one's ramp.
    ///
    /// A convenience over the data, not a second place to store a ramp. A widget-level "they all share
    /// one" would be a ramp decided in two places — the widget's and each series' — and those two would
    /// have to be kept agreeing forever. This writes the answer into the rows, where a ramp already lives,
    /// and afterwards nothing can disagree because there is still only one copy of it.
    ///
    /// Sixteen bars is where it earns its place: the default gives series N the preset's Nth ramp, so an
    /// equaliser on a two-ramp preset came out with exactly one bar a different colour, which reads as a
    /// fault rather than as a design.
    /// </summary>
    [RelayCommand]
    private void MatchRamps()
    {
        if (Chosen.Count < 2) return;

        // What the first reading is SHOWN in, not what it stored: the button is pressed by someone looking
        // at the picker, and "the ramp of the first one" means the one they can see.
        var ramp = Chosen[0].Shown;
        foreach (var row in Chosen) row.SetRampQuietly(ramp);

        Apply();
    }

    public IReadOnlyList<BarDirection> BarDirections { get; } = Enum.GetValues<BarDirection>();

    // --- Colours. The only part of a preset that carries meaning rather than measurement: four stops
    // from ordinary to critical, and which one shows is decided by the reading, not by the preset. ---

    /// <summary>
    /// Every ramp the preset has, all editable at once.
    ///
    /// A picker showing one at a time hid the thing worth seeing: a preset's ramps are a system, and the
    /// second one is chosen against the first. Side by side you can tell whether they belong together,
    /// which is the whole question being asked.
    /// </summary>
    public ObservableCollection<RampRow> RampRows { get; } = [];

    /// <summary>
    /// Writes a row back into the preset it came from.
    ///
    /// Through the dictionary by name, never through RampFor — that answers with primary for a name the
    /// preset does not have, so writing through it would pour one ramp's colours into another.
    /// </summary>
    private void EditRamp(RampRow row)
    {
        if (_reading || !_loaded || SelectedPreset is not { } chosen) return;

        var preset = presets.Draft(chosen);
        if (!preset.Ramps.TryGetValue(row.Name, out var ramp)) return;

        ramp.Normal = row.Normal;
        ramp.Elevated = row.Elevated;
        ramp.Alert = row.Alert;
        ramp.Critical = row.Critical;

        OnPropertyChanged(nameof(RampPreviews));
        Changed?.Invoke(WidgetChange.Dress);
    }

    /// <summary>Rebuilds the rows from a preset. They are recreated rather than updated: a ramp added or
    /// removed changes how many there are, and a row bound to a name that no longer exists writes into
    /// nothing.</summary>
    private void ReadRamps(Preset preset)
    {
        RampRows.Clear();
        foreach (var (name, ramp) in preset.Ramps)
            RampRows.Add(new RampRow(name, ramp, EditRamp, row => DeleteRamp(row.Name), RenameRamp));
    }

    /// <summary>
    /// Renames a ramp and repoints everything that named it.
    ///
    /// The rows are deliberately NOT rebuilt. A rename arrives from the text box the user is still in, and
    /// clearing the collection underneath it would take the caret with it — so the row keeps itself and
    /// only the things that read a name from elsewhere are refreshed.
    ///
    /// The series pickers in THIS widget are repointed quietly, and before RampPreviews is announced: a
    /// list that changed first would look for the old name, find it missing, and show nothing.
    /// </summary>
    private bool RenameRamp(string from, string to)
    {
        if (_reading || !_loaded || SelectedPreset is not { } chosen) return false;
        if (string.Equals(from, Ramp.Primary, StringComparison.OrdinalIgnoreCase)) return false;

        var preset = presets.Draft(chosen);
        if (!presets.RenameRamp(preset, from, to)) return false;

        var renamed = to.Trim();
        foreach (var row in Chosen)
            if (string.Equals(row.Ramp, from, StringComparison.OrdinalIgnoreCase))
                row.SetRampQuietly(renamed);

        OnPropertyChanged(nameof(RampPreviews));
        Changed?.Invoke(WidgetChange.Dress);
        return true;
    }

    /// <summary>
    /// Adds a ramp, starting from the one on screen.
    ///
    /// A second series usually wants a variation on the first rather than an unrelated colour, and a ramp
    /// that begins as a copy is one edit away from being right — where one that begins as the default blue
    /// is four.
    /// </summary>
    [RelayCommand]
    private void AddRamp()
    {
        if (SelectedPreset is not { } chosen) return;

        var preset = presets.Draft(chosen);
        var name = FreeRampName(preset);

        // From the last one rather than from blue: a second series usually wants a variation on the
        // first, and a ramp that starts as a copy is one edit from right where a default is four.
        var last = preset.Ramps.Values.LastOrDefault() ?? Ramp.Neutral;

        preset.Ramps[name] = new Ramp
        {
            Normal = last.Normal,
            Elevated = last.Elevated,
            Alert = last.Alert,
            Critical = last.Critical,
        };

        ReadRamps(preset);
        OnPropertyChanged(nameof(RampPreviews));
        Changed?.Invoke(WidgetChange.Dress);
    }

    /// <summary>Removes a ramp. Any series naming it draws in primary from the next tick, because that is
    /// what RampFor already answers for a name a preset does not have — so nothing has to be repointed and
    /// no reading is left with nothing to be drawn in.</summary>
    private void DeleteRamp(string name)
    {
        if (SelectedPreset is not { } chosen) return;
        if (string.Equals(name, Ramp.Primary, StringComparison.OrdinalIgnoreCase)) return;

        var preset = presets.Draft(chosen);
        preset.Ramps.Remove(name);

        ReadRamps(preset);
        OnPropertyChanged(nameof(RampPreviews));
        Changed?.Invoke(WidgetChange.Dress);
    }

    private static string FreeRampName(Preset preset)
    {
        if (!preset.Ramps.ContainsKey("secondary")) return "secondary";

        for (var n = 3; ; n++)
            if (!preset.Ramps.ContainsKey($"ramp {n}")) return $"ramp {n}";
    }

    // --- Dial ---

    [ObservableProperty] private double _arcThickness = 14;
    [ObservableProperty] private double _arcCorner;
    [ObservableProperty] private GaugeSweep _sweep = GaugeSweep.Dial;
    [ObservableProperty] private string _trackColor = "#FFFFFF";
    [ObservableProperty] private double _trackOpacity = 8;

    public IReadOnlyList<GaugeSweep> Sweeps { get; } = Enum.GetValues<GaugeSweep>();

    partial void OnArcThicknessChanged(double value) => Dress();
    partial void OnArcCornerChanged(double value) => Dress();
    partial void OnSweepChanged(GaugeSweep value) => Dress();
    partial void OnTrackColorChanged(string value) => Dress();
    partial void OnTrackOpacityChanged(double value) => Dress();

    // --- Shape ---

    [ObservableProperty] private string _shapeStrokeColor = "#FFFFFF";
    [ObservableProperty] private double _shapeStrokeOpacity = 60;
    [ObservableProperty] private string _shapeFillColor = "#FFFFFF";
    [ObservableProperty] private double _shapeFillOpacity = 15;
    [ObservableProperty] private double _shapeThickness = 2;

    partial void OnShapeStrokeColorChanged(string value) => Dress();
    partial void OnShapeStrokeOpacityChanged(double value) => Dress();
    partial void OnShapeFillColorChanged(string value) => Dress();
    partial void OnShapeFillOpacityChanged(double value) => Dress();
    partial void OnShapeThicknessChanged(double value) => Dress();

    // --- Line ---

    [ObservableProperty] private double _lineThickness = 1.5;
    [ObservableProperty] private ChartFill _lineFill = ChartFill.Gradient;
    [ObservableProperty] private double _fillOpacity = 30;
    [ObservableProperty] private double _smoothness = 50;
    [ObservableProperty] private double _pointSize;

    public IReadOnlyList<ChartFill> Fills { get; } = Enum.GetValues<ChartFill>();

    partial void OnLineThicknessChanged(double value) => Dress();
    partial void OnLineFillChanged(ChartFill value) => Dress();
    partial void OnFillOpacityChanged(double value) => Dress();
    partial void OnSmoothnessChanged(double value) => Dress();
    partial void OnPointSizeChanged(double value) => Dress();

    // --- Bar ---

    [ObservableProperty] private double _barThickness = 6;
    [ObservableProperty] private double _barCorner = 3;

    /// <summary>The length of a bar's blocks, an LED meter's; 0 draws it whole.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsBlockGap))]
    private double _barBlock;

    [ObservableProperty] private double _barBlockGap = 2;

    /// <summary>A bar's fill, solid or fading in along it.</summary>
    [ObservableProperty] private BarShade _barFill;

    public IReadOnlyList<BarShade> BarFills { get; } = Enum.GetValues<BarShade>();

    partial void OnBarFillChanged(BarShade value) => Dress();

    /// <summary>The gap between blocks, only when there are blocks to space.</summary>
    public bool ShowsBlockGap => BarBlock > 0;

    // No layout: where a bar's number goes is what is on screen, so the widget says it (docs/widget-barras). A preset
    // that still says "layout" keeps it, unread.

    partial void OnBarThicknessChanged(double value) => Dress();
    partial void OnBarCornerChanged(double value) => Dress();
    partial void OnBarBlockChanged(double value) => Dress();
    partial void OnBarBlockGapChanged(double value) => Dress();

    // --- Number ---

    [ObservableProperty] private double _unitSize = 13;
    /// <summary>A percentage, as every opacity in this form is; the preset keeps it from 0 to 1.</summary>
    [ObservableProperty] private double _unitOpacity = 60;

    partial void OnUnitSizeChanged(double value) => Dress();
    partial void OnUnitOpacityChanged(double value) => Dress();

    // --- Words: the typeface, the label, and the reading ---

    /// <summary>Stands for "whatever the theme uses". A real family name here would override the theme
    /// instead of deferring to it, and the two are not the same answer.</summary>
    public const string ThemeFont = "Theme default";

    public IReadOnlyList<string> FontFamilies { get; } =
        [ThemeFont, .. Fonts.SystemFontFamilies.Select(f => f.Source).Distinct().OrderBy(n => n)];

    [ObservableProperty] private string _titleFont = ThemeFont;
    [ObservableProperty] private TextWeight _titleWeight = TextWeight.Regular;
    [ObservableProperty] private double _titleSize = 11;
    [ObservableProperty] private double _titleOpacity = 60;
    [ObservableProperty] private TitlePlacement _titlePlacement = TitlePlacement.Top;
    [ObservableProperty] private TextAlign _titleAlign = TextAlign.Center;
    [ObservableProperty] private string _valueFont = ThemeFont;
    [ObservableProperty] private TextWeight _valueWeight = TextWeight.Regular;
    [ObservableProperty] private double _valueSize = 18;
    [ObservableProperty] private TextAlign _valueAlign = TextAlign.Center;
    [ObservableProperty] private bool _valueShown = true;
    [ObservableProperty] private bool _unitShown = true;
    [ObservableProperty] private BarDirection _barDirection = BarDirection.Vertical;

    /// <summary>What a Shape draws.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsDrawing))]
    private ShapeForm _shapeForm = ShapeForm.Line;

    /// <summary>A Shape drawing an SVG: its file is chosen beside the choice, kept in <see cref="Image"/> as a
    /// Backdrop's picture is.</summary>
    public bool ShowsDrawing => ShowsShape && ShapeForm == ShapeForm.Drawing;

    public IReadOnlyList<ShapeForm> ShapeForms { get; } = Enum.GetValues<ShapeForm>();

    partial void OnShapeFormChanged(ShapeForm value) => Apply();

    public IReadOnlyList<TitlePlacement> Placements { get; } = Enum.GetValues<TitlePlacement>();
    public IReadOnlyList<TextWeight> Weights { get; } = Enum.GetValues<TextWeight>();
    public IReadOnlyList<TextAlign> Alignments { get; } = Enum.GetValues<TextAlign>();

    partial void OnTitleAlignChanged(TextAlign value) => Dress();
    partial void OnTitleColorChanged(string value) => Dress();
    partial void OnValueColorChanged(string value) => Dress();
    partial void OnTitleFontChanged(string value) => Dress();
    partial void OnTitleWeightChanged(TextWeight value) => Dress();
    partial void OnValueFontChanged(string value) => Dress();
    partial void OnValueWeightChanged(TextWeight value) => Dress();
    partial void OnTitleSizeChanged(double value) => Dress();
    partial void OnTitleOpacityChanged(double value) => Dress();
    partial void OnTitlePlacementChanged(TitlePlacement value) => Dress();
    partial void OnValueSizeChanged(double value) => Dress();
    partial void OnValueAlignChanged(TextAlign value) => Dress();
    partial void OnValueShownChanged(bool value) => Apply();
    partial void OnUnitShownChanged(bool value) => Apply();
    partial void OnBarDirectionChanged(BarDirection value) => Apply();

    /// <summary>True while the form is being filled FROM a preset, so the writes that causes are not read
    /// back as edits. Without it, merely switching preset would mark the new one as edited — it would be
    /// written with its own values, which changes nothing and still ends in being asked to save it.</summary>
    private bool _reading;

    /// <summary>Fills the appearance controls from a preset without touching it.</summary>
    private void Read(Preset? preset)
    {
        OnPropertyChanged(nameof(CanUpdatePreset));
        OnPropertyChanged(nameof(PresetNote));
        OnPropertyChanged(nameof(Swatches));
        OnPropertyChanged(nameof(WornBy));
        OnPropertyChanged(nameof(IsDefaultPreset));
        NotifyPresetActions();
        NotifyHeader();
        OnPropertyChanged(nameof(RampPreviews));

        if (preset is null) return;

        _reading = true;
        try
        {
            PresetName = preset.Name;

            BackgroundColor = preset.Background.Color;
            BackgroundOpacity = preset.Background.Opacity * 100;
            BorderColor = preset.Border.Color;
            Padding = preset.Border.Padding;
            BorderOpacity = preset.Border.Opacity * 100;
            BorderThickness = preset.Border.Thickness;
            CornerRadius = preset.Border.CornerRadius;
            InnerBorderColor = preset.Border.Inner.Color;
            InnerBorderOpacity = preset.Border.Inner.Opacity * 100;
            InnerBorderThickness = preset.Border.Inner.Thickness;
            InnerBorderGap = preset.Border.Inner.Gap;
            GlowColor = preset.Border.Glow.Color;
            GlowOpacity = preset.Border.Glow.Opacity * 100;
            GlowSize = preset.Border.Glow.Size;

            ArcThickness = preset.Gauge.Thickness;
            ArcCorner = preset.Gauge.Corner;
            Sweep = preset.Gauge.Sweep;
            TrackColor = preset.Gauge.Track.Color;
            TrackOpacity = preset.Gauge.Track.Opacity * 100;
            ShapeStrokeColor = preset.Shape.Stroke.Color;
            ShapeStrokeOpacity = preset.Shape.Stroke.Opacity * 100;
            ShapeFillColor = preset.Shape.Fill.Color;
            ShapeFillOpacity = preset.Shape.Fill.Opacity * 100;
            ShapeThickness = preset.Shape.Thickness;

            LineThickness = preset.Line.Thickness;
            LineFill = preset.Line.Fill;
            FillOpacity = preset.Line.FillOpacity * 100;
            Smoothness = preset.Line.Smoothness * 100;
            PointSize = preset.Line.PointSize;

            BarThickness = preset.Bar.Thickness;
            BarCorner = preset.Bar.Corner;
            BarBlock = preset.Bar.Block;
            BarBlockGap = preset.Bar.BlockGap;
            BarFill = preset.Bar.Fill;

            UnitSize = preset.Number.UnitSize;
            UnitOpacity = preset.Number.UnitOpacity * 100;

            ReadRamps(preset);

            TitleColor = preset.Title.Color;
            TitleAlign = preset.Title.Align;
            TitleFont = preset.Title.FontFamily ?? ThemeFont;
            TitleWeight = preset.Title.Weight;
            TitleSize = preset.Title.Size;
            TitleOpacity = preset.Title.Opacity * 100;
            TitlePlacement = preset.Title.Placement;
            TitleGap = preset.Title.Gap;
            TitleBackgroundColor = preset.Title.Background.Color;
            TitleBackgroundOpacity = preset.Title.Background.Opacity * 100;
            TitleBorderColor = preset.Title.Border.Color;
            TitleBorderOpacity = preset.Title.Border.Opacity * 100;
            TitleBorderThickness = preset.Title.Border.Thickness;
            TitleCornerRadius = preset.Title.Border.CornerRadius;
            TitlePadding = preset.Title.Border.Padding;
            TitleBleed = preset.Title.Bleed;
            ValueColor = preset.Value.Color;
            ValueFont = preset.Value.FontFamily ?? ThemeFont;
            ValueWeight = preset.Value.Weight;
            ValueSize = preset.Value.Size;
            ValueAlign = preset.Value.Align;
        }
        finally
        {
            _reading = false;
        }
    }

    /// <summary>
    /// Writes the appearance controls into the preset and asks the host to re-dress everything wearing it.
    ///
    /// Drafting happens here, on the first actual edit, so the preset is only marked as changed by someone
    /// changing it. Opacity is a percentage on screen and a fraction in the file: sliders that read 0-100
    /// are what people expect, and a file that stores 0.6 is what every other colour format does.
    /// </summary>
    private void Dress()
    {
        if (_reading || !_loaded || SelectedPreset is not { } chosen) return;

        var preset = presets.Draft(chosen);

        // Blank is never a name. Cleared, the box would rename the preset to nothing on the way past.
        if (!string.IsNullOrWhiteSpace(PresetName)) preset.Name = PresetName.Trim();

        preset.Background.Color = BackgroundColor;
        preset.Background.Opacity = BackgroundOpacity / 100;
        preset.Border.Color = BorderColor;
        preset.Border.Padding = Padding;
        preset.Border.Opacity = BorderOpacity / 100;
        preset.Border.Thickness = BorderThickness;
        preset.Border.CornerRadius = CornerRadius;
        preset.Border.Inner.Color = InnerBorderColor;
        preset.Border.Inner.Opacity = InnerBorderOpacity / 100;
        preset.Border.Inner.Thickness = InnerBorderThickness;
        preset.Border.Inner.Gap = InnerBorderGap;
        preset.Border.Glow.Color = GlowColor;
        preset.Border.Glow.Opacity = GlowOpacity / 100;
        preset.Border.Glow.Size = GlowSize;

        preset.Gauge.Thickness = ArcThickness;
        preset.Gauge.Corner = ArcCorner;
        preset.Gauge.Sweep = Sweep;
        preset.Gauge.Track.Color = TrackColor;
        preset.Gauge.Track.Opacity = TrackOpacity / 100;
        preset.Shape.Stroke.Color = ShapeStrokeColor;
        preset.Shape.Stroke.Opacity = ShapeStrokeOpacity / 100;
        preset.Shape.Fill.Color = ShapeFillColor;
        preset.Shape.Fill.Opacity = ShapeFillOpacity / 100;
        preset.Shape.Thickness = ShapeThickness;

        preset.Line.Thickness = LineThickness;
        preset.Line.Fill = LineFill;
        preset.Line.FillOpacity = FillOpacity / 100;
        preset.Line.Smoothness = Smoothness / 100;
        preset.Line.PointSize = PointSize;

        preset.Bar.Thickness = BarThickness;
        preset.Bar.Corner = BarCorner;
        preset.Bar.Block = Math.Max(0, BarBlock);
        preset.Bar.BlockGap = Math.Max(0, BarBlockGap);
        preset.Bar.Fill = BarFill;

        preset.Number.UnitSize = UnitSize;
        preset.Number.UnitOpacity = UnitOpacity / 100;

        // Null rather than the label, so a preset that defers to the theme says so in the file instead of
        // freezing today's theme font into itself.
        preset.Title.Color = TitleColor;
        preset.Title.Align = TitleAlign;
        preset.Title.FontFamily = TitleFont == ThemeFont ? null : TitleFont;
        preset.Title.Weight = TitleWeight;
        preset.Title.Size = TitleSize;
        preset.Title.Opacity = TitleOpacity / 100;
        preset.Title.Placement = TitlePlacement;
        preset.Title.Gap = TitleGap;
        preset.Title.Background.Color = TitleBackgroundColor;
        preset.Title.Background.Opacity = TitleBackgroundOpacity / 100;
        preset.Title.Border.Color = TitleBorderColor;
        preset.Title.Border.Opacity = TitleBorderOpacity / 100;
        preset.Title.Border.Thickness = TitleBorderThickness;
        preset.Title.Border.CornerRadius = TitleCornerRadius;
        preset.Title.Border.Padding = TitlePadding;
        preset.Title.Bleed = TitleBleed;
        preset.Value.Color = ValueColor;
        preset.Value.FontFamily = ValueFont == ThemeFont ? null : ValueFont;
        preset.Value.Weight = ValueWeight;
        preset.Value.Size = ValueSize;
        preset.Value.Align = ValueAlign;

        OnPropertyChanged(nameof(PresetNote));
        OnPropertyChanged(nameof(RampPreviews));
        Changed?.Invoke(WidgetChange.Dress);
    }

    partial void OnLayerChanged(double value)
    {
        Apply();
        NotifyLayer();
    }

    /// <summary>Which widget wins where two overlap. A double because a slider bound to it once; the definition
    /// keeps it as the whole number it really is.</summary>
    [ObservableProperty] private double _layer;

    /// <summary>Where the widget sits among the ones it overlaps, and the step forward or back. Supplied by the host,
    /// which knows the other widgets and their screens; the rule is <see cref="Services.EditMode.Layers"/>.</summary>
    public Func<DesktopWidgetDefinition, (int InFrontOf, int Behind)>? LayerOf { get; set; }
    public Func<DesktopWidgetDefinition, bool, int>? Restack { get; set; }

    private (int InFrontOf, int Behind) Stacking =>
        _target is not null && LayerOf is not null ? LayerOf(_target) : (0, 0);

    /// <summary>
    /// What is in front of what, said in words — "Behind 1 widget" — where a slider from −5 to 10 said a number,
    /// and moving it from 0 to 1 could change nothing anyone could see.
    /// </summary>
    public string LayerDescription => Stacking switch
    {
        (0, 0) => "Overlaps nothing right now",
        (var front, 0) => $"In front of {Widgets(front)}",
        (0, var behind) => $"Behind {Widgets(behind)}",
        var (front, behind) => $"In front of {front} · behind {behind}",
    };

    private static string Widgets(int count) => count == 1 ? "1 widget" : $"{count} widgets";

    public bool CanBringForward => Stacking.Behind > 0;
    public bool CanSendBackward => Stacking.InFrontOf > 0;

    [RelayCommand]
    private void BringForward()
    {
        if (_target is not null && Restack is not null) Layer = Restack(_target, true);
    }

    [RelayCommand]
    private void SendBackward()
    {
        if (_target is not null && Restack is not null) Layer = Restack(_target, false);
    }

    private void NotifyLayer()
    {
        OnPropertyChanged(nameof(LayerDescription));
        OnPropertyChanged(nameof(CanBringForward));
        OnPropertyChanged(nameof(CanSendBackward));
    }

    /// <summary>The screens a widget can be shown on, and which holds it — the host's, like the layers.</summary>
    public Func<IReadOnlyList<ScreenChoice>>? ScreenList { get; set; }
    public Func<DesktopWidgetDefinition, string?>? ScreenKeyOf { get; set; }
    public Action<DesktopWidgetDefinition, string>? MoveToScreen { get; set; }

    /// <summary>Lights up the screen a name in the picker means, or none — a name alone does not say which piece of
    /// hardware it is.</summary>
    public Action<string?>? IdentifyScreen { get; set; }

    [ObservableProperty] private IReadOnlyList<ScreenChoice> _screens = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChooseScreen))]
    private ScreenChoice? _selectedScreen;

    /// <summary>A screen chosen sends the widget there, through the same door as the desktop's "Send to".</summary>
    partial void OnSelectedScreenChanged(ScreenChoice? value)
    {
        if (_loaded && _target is not null && value is not null && value.Key != ScreenKeyOf?.Invoke(_target))
            MoveToScreen?.Invoke(_target, value.Key);
    }

    /// <summary>Only a drawn widget has a screen to leave, and only with another screen to go to.</summary>
    public bool CanChooseScreen => SelectedScreen is not null && Screens.Count > 1;

    /// <summary>The pages of the widget's screen, and moving it to one — the host's, like the screens.</summary>
    public Func<DesktopWidgetDefinition, IReadOnlyList<DesktopWidgetService.PageTab>>? PageList { get; set; }
    public Action<DesktopWidgetDefinition, string>? MoveToPage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPages))]
    private IReadOnlyList<DesktopWidgetService.PageTab> _pages = [];

    [ObservableProperty] private DesktopWidgetService.PageTab? _selectedPage;

    /// <summary>A page chosen moves the widget there; on one not on show, it leaves the desktop and the panel with it.
    /// </summary>
    partial void OnSelectedPageChanged(DesktopWidgetService.PageTab? value)
    {
        if (!_loaded || value is null) return;

        if (_target is not null && value.File != _target.Page) MoveToPage?.Invoke(_target, value.File);
        else if (ShowsManyView) MoveAllToPage?.Invoke(value.File);
    }

    /// <summary>The Page card is there only with another page to go to: with one, there is nothing to choose.</summary>
    public bool HasPages => Pages.Count > 1;

    /// <summary>The folders of the widget's page, and putting the widgets chosen in one — the host's, like the pages.
    /// </summary>
    public Func<DesktopWidgetDefinition, IReadOnlyList<string>>? GroupList { get; set; }
    public Action<string>? PutInGroup { get; set; }

    [ObservableProperty] private IReadOnlyList<string> _groupNames = [];

    /// <summary>The folder the widgets chosen are in — empty for none, or for several in different ones. A name picked
    /// or typed puts them all in it: one the page has, or a new one; and with a whole folder chosen, typing renames it.
    /// </summary>
    [ObservableProperty] private string _groupName = string.Empty;

    partial void OnGroupNameChanged(string value)
    {
        if (!_loaded) return;
        PutInGroup?.Invoke(value.Trim());
        CanUngroup = value.Trim().Length > 0;
    }

    /// <summary>Whether any widget chosen is in a folder — what the header's Ungroup has to take them out of.</summary>
    [ObservableProperty] private bool _canUngroup;

    [ObservableProperty] private double _widgetWidth = 170;
    [ObservableProperty] private double _widgetHeight = 190;

    /// <summary>Where the widget sits on its screen's canvas, in DIPs. Editable as numbers as well as by
    /// dragging: it is how a widget stranded off-screen is fetched back, and how someone laying widgets out
    /// deliberately gets them to line up.</summary>
    [ObservableProperty] private double _widgetX;
    [ObservableProperty] private double _widgetY;

    // Style, all four: a new size is a new scale, which re-dresses the widget where it stands. They went missing
    // with the appearance fields in the move to presets, after which the boxes changed nothing until some other
    // edit happened to write them.
    partial void OnWidgetWidthChanged(double oldValue, double newValue)
    {
        OnPropertyChanged(nameof(PanelSubtitle));
        Resized(SizeLead.Width, oldValue);
    }

    partial void OnWidgetHeightChanged(double oldValue, double newValue)
    {
        OnPropertyChanged(nameof(PanelSubtitle));
        Resized(SizeLead.Height, oldValue);
    }

    /// <summary>
    /// The lock between the size boxes: on, typing one box moves the other by the ratio the widget had, and the
    /// desktop's corners keep it too, as Shift does while it is held. Off — the default — every widget resizes freely,
    /// whatever its kind (João, 2026-11-02: two kinds answering the same hand in opposite ways confused more than a
    /// stretched dial ever could). The editor's, for as long as it is open: a way of working, not a widget's.
    /// </summary>
    [ObservableProperty] private bool _keepsProportions;

    // Both sizes being written as a pair — a kind's own, or the lock's — so neither follows the other, and one Apply
    // writes them after.
    private bool _settingSize;

    private void Resized(SizeLead lead, double before)
    {
        if (_settingSize) return;

        if (KeepsProportions && _loaded && before > 0)
        {
            var had = lead == SizeLead.Width ? (before, WidgetHeight) : (WidgetWidth, before);
            _settingSize = true;
            (WidgetWidth, WidgetHeight) = WidgetScale.Proportioned(had, WidgetWidth, WidgetHeight, lead, LeastSize,
                MostSize);
            _settingSize = false;
        }
        Apply();
    }

    /// <summary>The size boxes' range — here rather than in the markup, because the lock holds a widget inside it on
    /// both sides, and a range written in two places would let one box be refused what the other was given. The
    /// least is the desktop's own (<see cref="DesktopSurface.EditGeometry.MinSide"/>), so the wheel and the handles
    /// cannot make a widget smaller than a box can, or the other way round.</summary>
    public double LeastSize => DesktopSurface.EditGeometry.MinSide;
    public double MostSize => 4000;
    partial void OnWidgetXChanged(double value) => Apply();
    partial void OnWidgetYChanged(double value) => Apply();

    [ObservableProperty]
    private WidgetKindInfo? _selectedKind;

    /// <summary>
    /// Whether a reading chosen swaps the one there is instead of joining it — "Change reading".
    ///
    /// A widget that draws a single value has no "add" that means anything once it has one, and leaving the
    /// button dead made changing its sensor a two-step demolition: remove the reading — which blanked the
    /// widget on the desktop, since a widget with nothing to draw draws nothing — then add the new one.
    /// Pointing at another sensor plainly means "that one instead".
    ///
    /// Only at one. A chart holding two readings has no obvious one to replace, so there it stays an add,
    /// and full means full.
    /// </summary>
    public bool ReplacesSeries => SelectedKind is { MaxSeries: 1 } && Chosen.Count == 1;

    /// <summary>Whether this kind reads anything at all. A backdrop does not, and neither will a label —
    /// showing them a sensor list would be offering a choice with nowhere to go.</summary>
    public bool ShowsDataSection => SelectedKind is { MaxSeries: > 0 };

    /// <summary>Whether the widget's readings are sensors, listed one per row — every kind that reads anything
    /// but the List, which ranks applications and is given its source instead (<see cref="RankedChoices"/>).</summary>
    public bool ShowsReadings => ShowsDataSection && !ShowsList;

    /// <summary>How many readings the rows come to: a set counts its members.</summary>
    private int Readings => Chosen.Sum(row => Math.Max(1, row.Sensor.Members));

    /// <summary>"1 of 2", beside the readings' heading — what is drawn, so never more than the kind draws.</summary>
    public string ReadingsCount =>
        SelectedKind is { } kind ? $"{Math.Min(Readings, kind.MaxSeries)} of {kind.MaxSeries}" : string.Empty;

    /// <summary>What the widget says while it has nothing to read — it draws nothing on the desktop then.</summary>
    public bool ShowsNoReadings => Chosen.Count == 0 && SelectedKind is { NeedsReading: true };

    /// <summary>Whether a reading can still be given — a slot is free, or the one reading can be swapped.</summary>
    public bool ShowsReadingButton => SelectedKind is { } kind && (Readings < kind.MaxSeries || ReplacesSeries);

    public string ReadingButtonLabel => ReplacesSeries ? "Change reading" : "Add reading";

    /// <summary>Said where the button would be once every slot of a several-reading kind is taken: there is no one
    /// reading a new one would obviously replace, so the way to swap is to free a slot. With a set past the kind's
    /// readings, which of them are drawn.</summary>
    public string ReadingsFullHint => SelectedKind is { MaxSeries: > 1 } kind && Readings >= kind.MaxSeries
        ? Readings > kind.MaxSeries
            ? $"A {kind.Name.ToLowerInvariant()} draws up to {kind.MaxSeries} readings: the first {kind.MaxSeries} of these {Readings}."
            : $"A {kind.Name.ToLowerInvariant()} draws up to {kind.MaxSeries} readings. Remove one to swap it."
        : string.Empty;

    /// <summary>A reading chosen in the picker: given, or swapped for the one there is.</summary>
    public void AddReading(SensorOption option)
    {
        if (SelectedKind is not { } kind || (!ReplacesSeries && Readings >= kind.MaxSeries)) return;

        // Swapped in place rather than removed and re-added: the widget keeps its colour role and never
        // spends a frame with nothing to draw.
        if (ReplacesSeries) Chosen.Clear();

        Chosen.Add(new SeriesRow(option, DefaultRamp(Chosen.Count), OnSeriesEdited, ShownItem, renamed: OnReadingRenamed));

        // Offered, not imposed: an untitled widget takes the sensor's name the first time it is given one,
        // and keeps whatever it has after that — including nothing, if that is what the user chose.
        if (string.IsNullOrWhiteSpace(Title)) Title = option.IsSet ? option.Title : option.Name;

        OnSeriesEdited();
    }

    /// <summary>A List's sources — CPU, Memory, I/O — each marked when it is the one the list ranks by.</summary>
    public IReadOnlyList<ListChoice> RankedChoices =>
        [.. _allLists.Select(list => new ListChoice(list, Chosen.Any(row => row.Sensor.Identifier == list.Identifier)))];

    /// <summary>Ranks the list by another source. A List has one reading, so this replaces it; its ramp stays.</summary>
    [RelayCommand]
    private void RankBy(SensorOption? list)
    {
        if (list is null || !ShowsList || Chosen.Any(row => row.Sensor.Identifier == list.Identifier)) return;

        var ramp = Chosen.FirstOrDefault()?.Ramp ?? DefaultRamp(0);
        Chosen.Clear();
        Chosen.Add(new SeriesRow(list, ramp, OnSeriesEdited, ShownItem));
        if (string.IsNullOrWhiteSpace(Title)) Title = list.Name;

        OnSeriesEdited();
    }

    /// <summary>
    /// Whether the type gallery is open in the Content tab — every kind drawing itself with this widget's own
    /// readings, in this widget's preset. Closed the rest of the time, and its kinds are then not built at all.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GalleryKinds), nameof(TypeSummary), nameof(Footer), nameof(TypeButtonLabel))]
    private bool _isGalleryOpen;

    partial void OnIsGalleryOpenChanged(bool value) => FocusedKind = SelectedKind;

    [RelayCommand]
    private void ToggleGallery() => IsGalleryOpen = !IsGalleryOpen;

    public string TypeButtonLabel => IsGalleryOpen ? "Close" : "Change";

    public string TypeSummary => IsGalleryOpen ? "Pick another type below" : SelectedKind?.Summary ?? string.Empty;

    private (WidgetKindInfo? Kind, IReadOnlyList<KindChoice> Choices) _gallery;

    /// <summary>The gallery's tiles, the current kind marked. Built when it opens and when the kind changes, never
    /// on any other notification: a tile rebuilt is a preview rebuilt, a chart's line started from empty.</summary>
    public IReadOnlyList<KindChoice> GalleryKinds
    {
        get
        {
            if (!IsGalleryOpen) return [];
            if (_gallery.Choices is null || _gallery.Kind != SelectedKind)
                _gallery = (SelectedKind, [.. Kinds.Select(kind => new KindChoice(kind, kind == SelectedKind))]);
            return _gallery.Choices;
        }
    }

    /// <summary>The tile under the pointer or the keys, which the card below the gallery describes — with what the
    /// change would take away, before it does.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Consequence), nameof(HasConsequence))]
    private WidgetKindInfo? _focusedKind;

    /// <summary>
    /// The readings a change to the focused kind would remove, named — said while the choice is still a question,
    /// by the same rule the change will follow (<see cref="WidgetCatalog.ReadingsKept"/>). It used to happen in
    /// silence, and a chart made a number had lost its second line before anyone could see why.
    /// </summary>
    public string Consequence
    {
        get
        {
            if (FocusedKind is not { } to || to == SelectedKind) return string.Empty;

            var kept = WidgetCatalog.ReadingsKept(to, Chosen, row => row.Sensor.IsList, row => row.Sensor.IsSet);
            var lost = Chosen.Where(row => !kept.Contains(row)).Select(row => row.Sensor.Name).ToList();
            if (lost.Count == 0) return string.Empty;

            var names = string.Join(", ", lost);
            if (to.HasList != ShowsList) return $"A list ranks applications, not sensors. {names} would be removed.";
            return to.MaxSeries == 1
                ? $"Draws one reading. {names} would be removed."
                : $"Draws up to {to.MaxSeries} readings. {names} would be removed.";
        }
    }

    public bool HasConsequence => Consequence.Length > 0;

    /// <summary>A tile chosen: the widget becomes that kind, and the gallery closes.</summary>
    [RelayCommand]
    private void ChooseKind(WidgetKindInfo? kind)
    {
        if (kind is not null && kind != SelectedKind) SelectedKind = kind;
        IsGalleryOpen = false;
    }

    /// <summary>
    /// What the previews read: this widget's own sensors, so the gallery shows this widget as each kind rather than
    /// a catalogue of strangers — or, while it has none, the CPU's temperatures. The same list until the readings
    /// change, so a preview is rebuilt when there is something new to draw and not at every notification.
    /// </summary>
    public IReadOnlyList<SensorNode> GalleryReadings
    {
        get
        {
            IReadOnlyList<SensorNode> own = [.. Chosen.Select(row => row.Sensor.Sensor).OfType<SensorNode>()];
            var now = own.Count > 0 ? own : PreviewSensors;
            if (!now.SequenceEqual(_galleryReadings)) _galleryReadings = now;
            return _galleryReadings;
        }
    }

    private IReadOnlyList<SensorNode> _galleryReadings = [];

    partial void OnCaptionChanged(string value) => Apply();
    partial void OnSelectedClockFormatChanged(ClockFormat value) => Apply();

    // Style, not Structure, even from none to three: the clock puts its rings up and takes them down in place,
    // so nothing has to be built again for it.
    partial void OnSelectedRingsChanged(ClockRings value) => Apply();
    partial void OnSecondsShownChanged(bool value) => Apply();
    partial void OnDateShownChanged(bool value) => Apply();
    partial void OnTextFillsRingsChanged(bool value) => Apply();

    /// <summary>The words a Text widget says. How they are DRAWN is the preset's.</summary>
    [ObservableProperty] private string _caption = string.Empty;
    [ObservableProperty] private ClockFormat _selectedClockFormat = ClockFormat.Time;

    public IReadOnlyList<ClockFormat> ClockFormats { get; } = Enum.GetValues<ClockFormat>();

    /// <summary>The rings round a clock, and the lines written inside them.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsClockFormat), nameof(ShowsRingOptions), nameof(ShowsArc), nameof(ShowsRotation))]
    private ClockRings _selectedRings = ClockRings.None;

    [ObservableProperty] private bool _secondsShown = true;
    [ObservableProperty] private bool _dateShown = true;
    [ObservableProperty] private bool _textFillsRings = true;

    /// <summary>One choice in the rings picker: the setting, and what it is called there. A label of its own
    /// because "MinutesSeconds" is the name of a value, not a phrase.</summary>
    public sealed record RingChoice(ClockRings Value, string Label);

    public IReadOnlyList<RingChoice> RingChoices { get; } =
    [
        new(ClockRings.None, "None"),
        new(ClockRings.Seconds, "Seconds"),
        new(ClockRings.MinutesSeconds, "Minutes and seconds"),
        new(ClockRings.All, "All"),
    ];

    /// <summary>What a clock without rings writes is a choice of formats; with rings, the time is always in the
    /// middle and the question becomes what goes with it. Each set is shown only where it does something.</summary>
    public bool ShowsClockFormat => ShowsClockOptions && SelectedRings == ClockRings.None;
    public bool ShowsRingOptions => ShowsClockOptions && SelectedRings != ClockRings.None;


    public bool ShowsCaptionOptions => SelectedKind?.HasCaption == true;
    public bool ShowsClockOptions => SelectedKind?.HasClock == true;

    /// <summary>Whether this kind draws a trend, and so has a window and a scale worth asking about.</summary>
    public bool ShowsChartData => SelectedKind?.HasLine == true;

    partial void OnPointCountChanged(double value) => Apply();
    partial void OnScaleMinChanged(double value) => Apply();
    partial void OnScaleMaxChanged(double value) => Apply();

    partial void OnSelectedScaleChanged(ChartScale value)
    {
        // Switching to Manual with the scale still at its defaults would put a temperature on a 0-100 axis
        // and leave the user to work out sensible ends from scratch. Seeding from what the sensor has
        // actually been observed to do gives them something to adjust instead of something to invent.
        if (value == ChartScale.Manual && ScaleMin == 0 && ScaleMax == 100 &&
            Chosen.FirstOrDefault()?.Sensor.Sensor is { Min: { } low, Max: { } high } && high > low)
        {
            var headroom = (high - low) * 0.1;
            ScaleMin = Math.Floor(low - headroom);
            ScaleMax = Math.Ceiling(high + headroom);
        }

        Apply();
    }

    /// <summary>How many readings the chart keeps. A double because that is what a Slider binds to. The time
    /// they cover is this times the poll interval — see <see cref="WindowLabel"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowLabel))]
    private double _pointCount = 60;

    /// <summary>
    /// The time the chart covers: its readings times the poll interval.
    ///
    /// It used to print the readings as seconds, true only while the poll was a second — at 2 s a chart
    /// labelled one minute covered two. The chart keeps READINGS, as HWiNFO's do, so changing the poll
    /// changes the time and this says so. Seconds up to two minutes, minutes past that — nobody reads
    /// "600 s" as ten minutes.
    /// </summary>
    public string WindowLabel
    {
        get
        {
            var seconds = PointCount * (PollInterval?.Invoke() ?? TimeSpan.FromSeconds(1)).TotalSeconds;
            return seconds < 120 ? $"{seconds:0.#} s" : $"{seconds / 60:0.#} min";
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScaleIsManual))]
    private ChartScale _selectedScale = ChartScale.FromZero;

    [ObservableProperty] private double _scaleMin;
    [ObservableProperty] private double _scaleMax = 100;

    /// <summary>One choice in the scale picker, named as a phrase — the rings picker's reason: "FromZero" is the
    /// name of a value, and the picker showed it.</summary>
    public sealed record ScaleChoice(ChartScale Value, string Label);

    public IReadOnlyList<ScaleChoice> Scales { get; } =
    [
        new(ChartScale.FromZero, "From zero"),
        new(ChartScale.FitToData, "Fit to data"),
        new(ChartScale.Manual, "Manual"),
    ];

    /// <summary>Only Manual has ends to type in — the other two work them out.</summary>
    public bool ScaleIsManual => SelectedScale == ChartScale.Manual;

    /// <summary>Whether this kind draws a list — and so is offered lists rather than sensors, and has a number
    /// of rows worth asking about.</summary>
    public bool ShowsList => SelectedKind?.HasList == true;

    partial void OnItemCountChanged(double value) => Apply();

    /// <summary>How many rows a list shows. A double because that is what a Slider binds to; the definition
    /// keeps it as the whole number it really is.</summary>
    [ObservableProperty] private double _itemCount = 5;

    /// <summary>The slider's top: as many rows as a list keeps. A double for the same reason, and a property
    /// rather than <c>{x:Static}</c> in the markup — a whole number handed straight to Slider.Maximum is refused
    /// when the panel opens, and nothing checks this panel's markup before then.</summary>
    public double MaxItemCount => ListNode.MaxRows;

    // Style, not Structure: the list puts its bars, trends and total up and takes them down in place, so nothing has
    // to be built again for them — and the rows keep their places and their history.
    partial void OnBarShownChanged(bool value) => Apply();
    partial void OnSparklineShownChanged(bool value) => Apply();
    partial void OnTotalShownChanged(bool value) => Apply();

    /// <summary>What each row of a list draws besides its name and number, and whether the list's total is written on
    /// the title's line — and the bar is a Number's level bar too. With the widget, beside the row count: each changes
    /// what is on the screen, so a preset never carries one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsBarStyle))]
    private bool _barShown;

    [ObservableProperty] private bool _sparklineShown;
    [ObservableProperty] private bool _totalShown;

    // Style, as the list's are: the Number puts its notes and its arrow up and takes them down in place.
    partial void OnMinMaxShownChanged(bool value) => Apply();
    partial void OnTrendShownChanged(bool value) => Apply();

    /// <summary>What a Number draws besides its reading and its bar: the session's lowest and highest, and an arrow
    /// while it rises or falls. With the widget, for the reason the list's parts are.</summary>
    [ObservableProperty] private bool _minMaxShown;
    [ObservableProperty] private bool _trendShown;

    // Style too: the lines and marks go up and come down in place, as do a chart's ends, its scale's labels, its peak
    // and its numbers.
    partial void OnLimitsShownChanged(bool value) => Apply();
    partial void OnEndShownChanged(bool value) => Apply();
    partial void OnColouredByReadingChanged(bool value) => Apply();
    partial void OnScaleLabelsShownChanged(bool value) => Apply();
    partial void OnPeakShownChanged(bool value) => Apply();
    /// <summary>
    /// Bars moved into a legend, or out of one, change the ramp a reading takes when it names none of its own
    /// (<see cref="WidgetKindInfo.RampPlace"/>): in a legend each bar is told apart by its colour. The rows hold what they
    /// were given, so a row still on the old default moves to the new one; a ramp somebody chose stays.
    /// </summary>
    partial void OnReadingsAtChanged(ReadingPlace oldValue, ReadingPlace newValue)
    {
        if (_loaded && SelectedKind is { OneRamp: true } kind && SelectedPreset is { } preset)
            for (var i = 0; i < Chosen.Count; i++)
                if (Chosen[i].Ramp == preset.RampNameFor(null, kind.RampPlace(i, oldValue)))
                    Chosen[i].SetRampQuietly(preset.RampNameFor(null, kind.RampPlace(i, newValue)) ?? Ramp.Primary);

        Apply();
    }

    /// <summary>A dot on each of a chart's lines at its newest reading, pulsing as each one arrives.</summary>
    [ObservableProperty] private bool _endShown;

    /// <summary>Each of a chart's lines in the colour of its reading's state along the way.</summary>
    [ObservableProperty] private bool _colouredByReading;

    /// <summary>The top and bottom of a chart's scale, written at its left edge.</summary>
    [ObservableProperty] private bool _scaleLabelsShown;

    /// <summary>The highest point of a chart's first reading in its window, marked and written — and the highest of
    /// each bar's window, held over the bar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsBarWindow))]
    private bool _peakShown;

    /// <summary>How far the widget's figure is turned, clockwise, in degrees — its words stay upright.</summary>
    [ObservableProperty] private double _figureAngle;

    partial void OnFigureAngleChanged(double value) => Apply();

    /// <summary>Upright again.</summary>
    [RelayCommand]
    private void ResetAngle() => FigureAngle = 0;

    /// <summary>Whether this widget has a figure to turn: a dial, a chart, bars — and a clock only with rings, since
    /// without them it is words.</summary>
    public bool ShowsRotation => SelectedKind?.Turns == true && (!ShowsClockOptions || ShowsRingOptions);

    /// <summary>The time window, for bars: only while they hold a peak, which is all it is for there.</summary>
    public bool ShowsBarWindow => ShowsDirection && PeakShown;

    // --- A Backdrop's picture (docs/paginas-passo-2, phase 1) ---

    /// <summary>The picture's file name in assets, or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImage), nameof(HasFile), nameof(ImageLabel))]
    private string _image = string.Empty;

    partial void OnImageChanged(string value) => Apply();

    [ObservableProperty] private ImageFit _selectedImageFit;

    partial void OnSelectedImageFitChanged(ImageFit value) => Apply();

    public IReadOnlyList<ImageFit> ImageFits { get; } = Enum.GetValues<ImageFit>();

    /// <summary>In percent, as every opacity in the panel.</summary>
    [ObservableProperty] private double _imageOpacity = 100;

    partial void OnImageOpacityChanged(double value) => Apply();

    /// <summary>A Picture painted in the preset's value colour (docs/cores-e-formas, phase 2c).</summary>
    [ObservableProperty] private bool _imagePainted;

    partial void OnImagePaintedChanged(bool value) => Apply();

    public bool ShowsImage => SelectedKind?.HasImage == true;

    /// <summary>Whether this kind's picture can be painted — the Picture — and so whether the preset view offers the
    /// colour it is painted in.</summary>
    public bool ShowsTint => SelectedKind?.Tints == true;

    /// <summary>Whether there is a picture to fit: the Customize section shows only then.</summary>
    public bool HasImage => ShowsImage && Image.Length > 0;

    /// <summary>Whether a file is named at all, picture or drawing: what Remove needs.</summary>
    public bool HasFile => Image.Length > 0;

    /// <summary>What the Image field says: none, the file's name, or that the file is not in assets.</summary>
    public string ImageLabel =>
        Image.Length == 0 ? "None"
        : Pictures.IsName(Image) && File.Exists(Pictures.PathOf(Image)) ? Image
        : $"{Image} (file not found)";

    /// <summary>Brings a chosen file into assets and puts it on the Backdrop. What the file system throws, the caller
    /// reports.</summary>
    public void UseImage(string path) => Image = Pictures.Bring(path);

    [RelayCommand]
    private void RemoveImage() => Image = string.Empty;

    /// <summary>Where a chart writes its readings' numbers — or nowhere.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsReadingNames), nameof(SetsShareRamp))]
    private ReadingPlace _readingsAt;

    /// <summary>Whether a set's members are drawn in the ramp chosen for the set — where every reading shares one.
    /// Elsewhere each takes the ramp of its place (<see cref="ReadingSets.ChosenRamp"/>), so a set's row offers no
    /// ramp to choose.</summary>
    public bool SetsShareRamp => SelectedKind?.SharesRamp(ReadingsAt) == true;

    /// <summary>One choice in the numbers' picker, named as a phrase, as <see cref="ScaleChoice"/> is.</summary>
    public sealed record ReadingPlaceChoice(ReadingPlace Value, string Label);

    /// <summary>The places this kind has: a chart its line ends, bars a place beside or above each bar — the same
    /// choice otherwise, so the two are learnt once.</summary>
    public IReadOnlyList<ReadingPlaceChoice> ReadingPlaces => ShowsDirection ? BarReadingPlaces : ChartReadingPlaces;

    private static readonly IReadOnlyList<ReadingPlaceChoice> ChartReadingPlaces =
    [
        new(ReadingPlace.None, "Off"),
        new(ReadingPlace.Title, "In the title"),
        new(ReadingPlace.LineEnds, "At the line ends"),
        new(ReadingPlace.Legend, "In a legend"),
    ];

    private static readonly IReadOnlyList<ReadingPlaceChoice> BarReadingPlaces =
    [
        new(ReadingPlace.None, "Off"),
        new(ReadingPlace.Title, "In the title"),
        new(ReadingPlace.Beside, "Beside each bar"),
        new(ReadingPlace.Above, "Above each bar"),
        new(ReadingPlace.Legend, "In a legend"),
    ];

    /// <summary>Lines on a chart and marks on a bar where the reading turns elevated and alert. With the widget, as
    /// every part that adds to what is on the screen is.</summary>
    [ObservableProperty] private bool _limitsShown;

    [RelayCommand]
    private void RemoveSeries(SeriesRow? row)
    {
        if (row is null) return;
        Chosen.Remove(row);
        OnSeriesEdited();
    }

    /// <summary>
    /// What a new reading is coloured by before the user says otherwise.
    ///
    /// One reading means one line, so it follows its own value — the same behaviour the dashboard's
    /// temperatures have, and what someone adding a gauge expects without hunting for a setting.
    ///
    /// More than one, and they take separate roles instead. Two lines both following their readings would
    /// be the same colour whenever both were in the same state, and two lines in one colour are one line —
    /// which is the reason this method spread them across roles in the first place. Not for bars, whose
    /// readings share one (<see cref="WidgetKindInfo.OneRamp"/>): a bar's colour says its state.
    /// </summary>
    private string DefaultRamp(int index) =>
        SelectedPreset?.RampNameFor(null, RampPlace(index)) ?? Ramp.Primary;

    /// <summary>The ramp a row is actually drawn in under the chosen preset. Asked of the same rule the
    /// renderer asks, <see cref="Preset.RampNameFor"/>, so the picker shows what the desktop shows — it
    /// used to be a copy of that rule, kept in step by a comment.</summary>
    private string? ShownRamp(SeriesRow row) =>
        SelectedPreset is { } preset
            ? preset.RampNameFor(row.Ramp, RampPlace(Math.Max(0, Chosen.IndexOf(row))))
            : Ramp.Primary;

    private int RampPlace(int index) => SelectedKind?.RampPlace(index, ReadingsAt) ?? index;

    /// <summary>The entry in the picker's own list for what a row is drawn in. Looked up by name in a list
    /// built afresh, which is fine: the picker matches records by value, and this one is equal to its own.</summary>
    private RampPreview? ShownItem(SeriesRow row)
    {
        var name = ShownRamp(row);
        return RampPreviews.FirstOrDefault(p => p.Name == name);
    }

    /// <summary>The colours a given reading may be drawn in. "By reading" is withheld from anything with no
    /// scale to follow — offering a choice that silently does nothing is worse than not offering it.</summary>


    private void OnSeriesEdited()
    {
        NotifySeriesState();
        Apply(WidgetChange.Structure);
    }

    /// <summary>A reading renamed: Style, since the piece writes the new name in place — a chart's line is not started
    /// again for a word in its legend.</summary>
    private void OnReadingRenamed() => Apply();

    /// <summary>Whether this widget writes its readings' names, and so whether each can be given one: in a legend, or
    /// with the bars, beside or above them, when there are two or more — one bar's name is the title. Only then, as a
    /// scale's ends are offered only when Manual — a box that changes nothing on the screen reads as broken.</summary>
    public bool ShowsReadingNames =>
        ShowsReadingPlace && ReadingsAt == ReadingPlace.Legend
        || ShowsDirection && ReadingsAt is ReadingPlace.Beside or ReadingPlace.Above && Chosen.Count > 1;

    /// <summary>
    /// Everything the chosen kind and the series list decide together. Raised from every place that changes
    /// either one, so the button, its label and the hint can never disagree with the list under them — four
    /// separate notifications in three places was how they drifted apart.
    ///
    /// An empty name, which WPF reads as "every property on this object", rather than the eighteen it used
    /// to name one by one. That list was a promise to remember, and it was broken the first time it was
    /// tested: a nineteenth computed property arrived, went unlisted, and its control was evaluated once
    /// against a null kind and never asked again — a checkbox that could not appear, with nothing wrong
    /// where anybody would look for it.
    ///
    /// The cost of asking for all of them is a re-read of the bindings on one panel, and only when the kind
    /// or the series change — a click, never a tick. Cheaper than the class of bug it removes.
    /// </summary>
    private void NotifySeriesState() => OnPropertyChanged(string.Empty);

    [ObservableProperty]
    private string _title = string.Empty;

    /// <summary>
    /// Raised after the form has been written into the definition, so the host can re-render it. There is
    /// no preview inside this dialog on purpose: the definition IS the widget, so editing it updates the
    /// real thing on the real desktop — the only place where its actual size and the way its transparency
    /// reads against the user's own wallpaper are apparent.
    /// </summary>
    public event Action<WidgetChange>? Changed;

    partial void OnSelectedKindChanged(WidgetKindInfo? value)
    {
        // The kind's proportions — a dial roughly square, a chart wide and tall enough to read — declared
        // once in the catalog rather than repeated here.
        //
        // Taken when the USER picks a kind (_loaded), because a size that suited a dial does not suit a
        // chart: a meter is 240x80, and a chart squeezed into 80px of height has no room left to draw a
        // line once the title and the padding have taken theirs. Also taken when a brand new widget has no
        // size at all. NOT taken while the form is being filled from a definition — there the size is being
        // read out of the widget, and the default would overwrite what the user dragged.
        if (value is not null && (_loaded || WidgetWidth <= 0 || WidgetHeight <= 0))
        {
            _settingSize = true;
            (WidgetWidth, WidgetHeight) = (value.DefaultWidth, value.DefaultHeight);
            _settingSize = false;
        }

        // A backdrop exists to sit behind, so it starts behind. Without this it arrives on layer 0 like everything
        // else and, being the most recently added, covers the widgets it was meant to back — which is the first
        // thing anyone would try and the first thing to go wrong.
        if (_loaded && value is { SitsBehind: true } && Layer >= 0) Layer = -1;

        // Switching from a chart to a dial leaves readings the new kind cannot draw, and switching to or from a
        // List all of them — a list is not a sensor. Dropped here rather than quietly ignored at render time, so
        // what is saved is what is on screen; by the rule the gallery warned with before the click.
        if (value is not null)
        {
            var kept = WidgetCatalog.ReadingsKept(value, Chosen, row => row.Sensor.IsList, row => row.Sensor.IsSet);
            for (var i = Chosen.Count - 1; i >= 0; i--)
                if (!kept.Contains(Chosen[i])) Chosen.RemoveAt(i);
        }

        // A list made now ranks by the first source there is, so it draws at once; its source is one click away.
        if (_loaded && value?.HasList == true && Chosen.Count == 0 && _allLists.Count > 0)
            Chosen.Add(new SeriesRow(_allLists[0], DefaultRamp(0), OnSeriesEdited, ShownItem));

        // What the kind starts with when it is made — a clock its rings, a list its bars (WidgetKindInfo.MadeNow, as
        // Add widget does it). Only when the USER picks the kind, like the size above: filling the form from a clock
        // written before rings existed must read its None, not overwrite it. Read from a copy with the writes held,
        // since each option read would otherwise write the rest of the form, still the old kind's, over the copy's;
        // the Structure apply below writes them all at once.
        if (_loaded && value?.MadeNow is { } made && _target is not null)
        {
            var fresh = _target.Clone();
            made(fresh);
            _loaded = false;
            ReadOptions(fresh);
            _loaded = true;
        }

        NotifySeriesState();
        NotifyHeader();
        Apply(WidgetChange.Structure);
    }

    partial void OnTitleChanged(string value)
    {
        NotifyHeader();
        Apply();
    }

    /// <summary>Writes the form into the live definition and tells the host to re-render it. The screen is
    /// never touched — moving a widget between monitors is the desktop context menu's job, because it is
    /// the only place that can show you which monitor you are pointing at.</summary>
    private void Apply(WidgetChange change = WidgetChange.Style)
    {
        if (!_loaded || _target is null) return;

        var shapeBefore = WidgetScale.ShapeOf(_target);
        var kindBefore = _target.Kind;

        // Only a kind the user picked. A chart saved before the Chart took over is SHOWN as one, and writing that back
        // on the first edit — a title typed — would make it one, measured at the Chart's size instead of its own.
        if (SelectedKind is { } kind && kind != WidgetCatalog.Shown(_target.Kind)) _target.Kind = kind.Kind;
        _target.Series = [.. Chosen.Select(row => new WidgetSeries
        {
            SensorIdentifier = row.Sensor.Identifier,
            Ramp = row.Ramp,
            Metric = row.Sensor.Metric,
            Label = row.Label.Trim(),
        })];
        // Written as given, empty included. Clearing it used to bring the sensor's name back, so a widget
        // could never be untitled — which the Text and Clock kinds need, and which a gauge under a Backdrop
        // that already names the group is better off without. The name is offered when a reading is first
        // added instead: a suggestion at the moment it is useful, not a floor the user cannot get below.
        _target.Title = Title.Trim();

        _target.Preset = SelectedPreset?.Id ?? string.Empty;

        _target.Width = WidgetWidth;
        _target.Height = WidgetHeight;
        _target.X = WidgetX;
        _target.Y = WidgetY;
        _target.ZIndex = (int)Layer;

        _target.Text = Caption;
        _target.ClockFormat = SelectedClockFormat;
        _target.Rings = SelectedRings;
        _target.ShowSeconds = SecondsShown;
        _target.ShowDate = DateShown;
        _target.FillRings = TextFillsRings;
        _target.ShowValue = ValueShown;
        _target.ShowUnit = UnitShown;
        _target.BarDirection = BarDirection;
        _target.Form = ShapeForm;
        _target.Angle = FigureAngle;
        _target.Image = Image;
        _target.ImageFit = SelectedImageFit;
        _target.ImageOpacity = ImageOpacity / 100;
        _target.ImagePainted = ImagePainted;

        _target.PointCount = (int)PointCount;
        _target.Scale = SelectedScale;
        _target.ScaleMin = ScaleMin;
        _target.ScaleMax = ScaleMax;
        _target.ItemCount = (int)ItemCount;
        _target.ShowBar = BarShown;
        _target.ShowSparkline = SparklineShown;
        _target.ShowTotal = TotalShown;
        _target.ShowMinMax = MinMaxShown;
        _target.ShowTrend = TrendShown;
        _target.ShowLimits = LimitsShown;
        _target.ShowEnd = EndShown;
        _target.ColourByReading = ColouredByReading;
        _target.ShowScaleLabels = ScaleLabelsShown;
        _target.ShowPeak = PeakShown;
        _target.ReadingsAt = ReadingsAt;

        // A widget that has just started drawing a figure of its own shape (made a dial, or a clock given rings) takes
        // that shape now, led by its width: a 200×70 clock given rings would otherwise draw them a third of the size
        // until someone happened to resize it. Free after that, like every widget. Anything else leaves the size
        // alone, so opening a widget never reshapes it.
        var shape = WidgetScale.ShapeOf(_target);
        if (shape is not null && shape != shapeBefore)
        {
            (_target.Width, _target.Height) = WidgetScale.Proportioned(_target, _target.Width, _target.Height,
                SizeLead.Width, LeastSize, MostSize);

            // The other box has to say what the widget now is.
            SyncGeometry();
        }
        else if (shape is null && shapeBefore is not null && _target.Kind == kindBefore)
        {
            // The other way: the same widget has stopped drawing a figure of fixed shape — a clock whose rings were
            // turned off. It takes the shape of what it draws now, once, keeping its width: left square, a line of
            // text sat in the middle of a box made for rings, scaled to the width and lost in the height (João,
            // 2026-10-21). After that it is free, as a text clock always was.
            var (across, down) = WidgetScale.ReferenceOf(_target);
            if (across > 0 && down > 0)
            {
                _target.Height = Math.Clamp(_target.Width * down / across, LeastSize, MostSize);
                SyncGeometry();
            }
        }

        Changed?.Invoke(change);
    }

    /// <summary>
    /// The widget the panel is pointed at, in the words the widget itself uses.
    ///
    /// The heading used to read "Widget" whatever was open, and the subtitle the same sentence for all of
    /// them — so a panel docked at the edge of a desktop holding six widgets never said which one it was
    /// editing. Falls back to the kind's name, because a title is allowed to be empty and a heading is not.
    /// </summary>
    public string WidgetName =>
        _target is null ? "Widget"
        : !string.IsNullOrWhiteSpace(Title) ? Title.Trim()
        : SelectedKind?.Name ?? "Widget";

    /// <summary>The heading: the widget, or in the preset view the preset — whose name box stands in its place
    /// there, so this is what a built-in, which cannot be renamed, still reads.</summary>
    public string PanelTitle =>
        EditingPreset ? SelectedPreset?.Name ?? "Preset"
        : ShowsManyView ? $"{ManyCount} widgets"
        : WidgetName;

    /// <summary>Where the screen a widget is drawn on is named. Supplied by the host, which owns the screens;
    /// null for a widget drawn nowhere.</summary>
    public Func<DesktopWidgetDefinition, string?>? ScreenOf { get; set; }

    /// <summary>
    /// The line under the title. For a widget, what it is, where and how big — "Chart · Screen 1 · 300 × 160" —
    /// following the drag and the wheel. In the preset view, how far the changes reach, which is the one thing
    /// somebody needs to know before touching anything there.
    /// </summary>
    public string PanelSubtitle =>
        EditingPreset
            ? $"Preset · {WornBy.ToLowerInvariant()}{(IsDefaultPreset ? " · default for new widgets" : string.Empty)}"
        : ShowsManyView ? $"Chosen together · {_manyScreen ?? "Not drawn"}"
        : _target is null ? string.Empty
        : string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{SelectedKind?.Name} · {ScreenOf?.Invoke(_target) ?? "Not drawn"} · {Math.Round(WidgetWidth)} × {Math.Round(WidgetHeight)}");

    /// <summary>The preset view's first words: what an edit there will reach, said before anything is touched.
    /// </summary>
    public string PresetReach
    {
        get
        {
            if (SelectedPreset is not { } preset) return string.Empty;

            var count = CountWearers?.Invoke(preset.Id) ?? 0;
            return count > 1
                ? $"What you change here reaches all {count} widgets wearing {preset.Name}, as you change it."
                : "What you change here reaches only this widget.";
        }
    }

    /// <summary>The keys the panel answers to, at its foot — the only place they are written down.</summary>
    public string Footer =>
        EditingPreset ? $"Esc goes back to {WidgetName}"
        : ShowsManyView ? "Arrows move them all · Del removes them · Ctrl+D duplicates · Esc lets go"
        : IsGalleryOpen ? "Previews use this widget's own readings and preset"
        : "Arrows nudge · Shift+arrows by 10 · Del removes · Esc closes";

    /// <summary>Whether there is anything to edit. The panel is long-lived and spends part of its life
    /// pointed at nothing, and a form full of controls that change nothing reads as broken.</summary>
    public bool HasTarget => _target is not null;

    /// <summary>Points the form at nothing — the selection was cleared, or the widget was removed.</summary>
    /// <summary>
    /// Re-reads position and size from the definition, for when the desktop changed them behind the panel's
    /// back — dragging moves a widget and the wheel resizes it, and boxes still showing the old numbers
    /// would be reporting something untrue about the thing in front of the user.
    ///
    /// Applying is suppressed while they update. The desktop is already drawing this geometry; writing it
    /// back would re-render the widget on every notch of the wheel and every step of the drag, fighting the
    /// gesture that caused it.
    /// </summary>
    public void SyncGeometry()
    {
        if (_target is null) return;

        var loaded = _loaded;
        _loaded = false;
        WidgetWidth = _target.Width;
        WidgetHeight = _target.Height;
        WidgetX = _target.X;
        WidgetY = _target.Y;
        Layer = _target.ZIndex;
        SelectedScreen = Screens.FirstOrDefault(screen => screen.Key == ScreenKeyOf?.Invoke(_target));
        _loaded = loaded;

        // Sent to another screen, a widget may keep its size: the subtitle names the screen too. And moved, it may
        // cover others, or stop covering them.
        OnPropertyChanged(nameof(PanelSubtitle));
        NotifyLayer();
    }

    public void Clear()
    {
        _loaded = false;
        EditingPreset = false;
        _target = null;
        ManyCount = 0;
        Chosen.Clear();
        IsGalleryOpen = false;
        OnPropertyChanged(nameof(HasTarget));
        NotifyView();
    }

    // --- Several widgets chosen together (docs/selecao-e-pastas) ---

    /// <summary>How many widgets the panel is about when it is several; nought otherwise.</summary>
    [ObservableProperty] private int _manyCount;

    partial void OnManyCountChanged(int value) => NotifyView();

    /// <summary>The view of several: what suits them all, and nothing that does not.</summary>
    public bool ShowsManyView => ManyCount > 1;

    /// <summary>Whether the panel is about anything — one widget, its preset, or several.</summary>
    public bool HasSelection => HasTarget || ShowsManyView;

    /// <summary>The header of a widget's view — its path, its name, Duplicate and Remove — which several share.</summary>
    public bool ShowsWidgetHeader => ShowsWidgetView || ShowsManyView;

    /// <summary>The preset worn by them all, and the page they all go to — the host's, which owns the widgets.</summary>
    public Action<Preset>? WearByAll { get; set; }
    public Action<string>? MoveAllToPage { get; set; }

    private string? _manyScreen;

    /// <summary>
    /// Points the panel at several widgets chosen together. Only what suits them all is offered: the preset they wear
    /// — chosen when they all wear one — and the page they are on, beside Duplicate and Remove in the header. Size,
    /// kind, readings and layer are asked of one widget at a time: resizing a set is what #40 put off, perhaps for
    /// ever, since a dial's number is a size in pixels and its arc's thickness the preset's.
    /// </summary>
    public void LoadMany(IReadOnlyList<DesktopWidgetDefinition> widgets)
    {
        Clear();

        var worn = widgets.Select(w => presets.For(w.Preset)).Distinct().ToList();
        SelectedPreset = worn.Count == 1 ? worn[0] : null;
        Pages = PageList?.Invoke(widgets[0]) ?? [];
        SelectedPage = Pages.FirstOrDefault(page => page.File == widgets[0].Page);
        GroupNames = GroupList?.Invoke(widgets[0]) ?? [];
        GroupName = widgets.Select(w => w.Group).Distinct().Count() == 1 ? widgets[0].Group : string.Empty;
        CanUngroup = widgets.Any(w => w.Group.Length > 0);
        _manyScreen = ScreenOf?.Invoke(widgets[0]);
        ManyCount = widgets.Count;
        _loaded = true;
        OnPropertyChanged(nameof(PresetRows));
    }


    private readonly List<SensorOption> _allSensors = [];

    /// <summary>The sensors with the sets of two or more among them, as a kind that takes sets is offered them.</summary>
    private readonly List<SensorOption> _sensorsAndSets = [];

    /// <summary>Every set this machine has, one member or more — what a stored set is matched against. One member is
    /// not offered, being that sensor, but a page made elsewhere may name it ("all the GPUs" on a machine with one),
    /// and a reading matched nowhere is dropped on the next edit.</summary>
    private readonly List<SensorOption> _allSets = [];

    /// <summary>What a List is offered instead of the sensors.</summary>
    private readonly List<SensorOption> _allLists = [];

    private bool _loaded;

    /// <summary>The live definition this form edits — the single source of truth, already in the widget
    /// list and already rendering. There is no copy to reconcile.</summary>
    private DesktopWidgetDefinition? _target;

    public void Load(AquilaState state, DesktopWidgetDefinition target, string? presetSensorIdentifier)
    {
        // Disarmed FIRST, before a single value is assigned.
        //
        // The panel outlives the widget it is pointed at, so on the second and every later Load this flag
        // is still true from the one before. Every setter below would then fire Apply, and Apply writes the
        // WHOLE form into _target — which has already been switched to the new widget while the form still
        // holds the old one's. Clicking a second widget turned it into a copy of the first, and saved it.
        _loaded = false;
        ManyCount = 0;

        var hardware = state.Hardware;

        _allSensors.Clear();
        _allSensors.AddRange(SensorOption.SensorsOf(hardware));
        _sensorsAndSets.Clear();
        _sensorsAndSets.AddRange(SensorOption.SensorsAndSetsOf(hardware));
        _allSets.Clear();
        _allSets.AddRange(ReadingSets.All(hardware).Select(SensorOption.Of));
        _allLists.Clear();
        _allLists.AddRange(SensorOption.ListsOf(state));

        // Set once, on the first Load — every kind in the picker rebuilds its preview when this is assigned,
        // and the hardware tree does not grow cores between one widget and the next.
        if (PreviewSensors.Count == 0 && hardware.Cpus.Count > 0)
        {
            var cpu = hardware.Cpus[0];
            SensorNode[] temperatures = [cpu.Temperature.Primary, cpu.Temperature.Secondary];

            PreviewSensors = cpu.Temperature.Primary.Value is not null
                ? [.. temperatures.Where(s => s.Value is not null)]
                : [.. cpu.Load.Cores.Where(s => s.Value is not null)];
        }

        _target = target;

        // Back to the widget. Reaching for another widget while a preset is open is asking about the
        // widget, and leaving the panel on the shared asset would answer a question nobody asked. The type
        // gallery likewise belongs to the widget it was opened for.
        EditingPreset = false;
        IsGalleryOpen = false;

        // Before the rows, which offer this preset's ramps. Set after them and every row would be listing
        // the ramps of whichever widget was open before.
        SelectedPreset = presets.For(target.Preset);

        // Size before kind: choosing a kind adopts its default proportions only when there is no size yet,
        // so the handler has to be able to see whether this widget already has one.
        WidgetWidth = target.Width;
        WidgetHeight = target.Height;
        WidgetX = target.X;
        WidgetY = target.Y;

        // Read like the rest. It never was: the panel kept the layer of the widget open before, and the next edit to
        // this one wrote it here — a backdrop selected, then a title typed on a gauge, put the gauge behind everything.
        Layer = target.ZIndex;
        Screens = ScreenList?.Invoke() ?? [];
        SelectedScreen = Screens.FirstOrDefault(screen => screen.Key == ScreenKeyOf?.Invoke(target));
        Pages = PageList?.Invoke(target) ?? [];
        SelectedPage = Pages.FirstOrDefault(page => page.File == target.Page);
        GroupNames = GroupList?.Invoke(target) ?? [];
        GroupName = target.Group;
        CanUngroup = target.Group.Length > 0;

        // The form is filled from the definition itself, so "default" is defined in exactly one place. As the kind it is
        // shown as: an old chart is the Chart here, which before fell through to the first kind, the dial.
        SelectedKind = WidgetCatalog.Shown(target.Kind);

        Title = target.Title;

        Chosen.Clear();
        foreach (var series in target.Series)
        {
            // Matched against both. A List's reading is found among the lists, and must be: a stored reading
            // matched nowhere is dropped here, written back as nothing on the next edit, and the widget then
            // swept away as empty when the session is saved.
            var sensor = _allSensors.Concat(_allLists).Concat(_allSets)
                .FirstOrDefault(s => s.Identifier == series.SensorIdentifier);
            if (sensor is null) continue;   // the machine no longer reports it

            // The stored name as it is, even when this preset lacks it. Replacing it with a default here
            // was a second door to the same loss: opening the widget in the editor quietly rewrote its
            // choice, and the next save kept the rewrite. What the picker SHOWS is ShownRamp's business.
            Chosen.Add(new SeriesRow(sensor, series.Ramp, OnSeriesEdited, ShownItem, series.Label, OnReadingRenamed));
        }

        // Pinned from the Explorer: the sensor is already decided, so add it rather than making the user
        // find it again in a list of two hundred.
        if (Chosen.Count == 0 && !string.IsNullOrEmpty(presetSensorIdentifier))
        {
            var pinned = _allSensors.FirstOrDefault(s => s.Identifier == presetSensorIdentifier);
            if (pinned is not null)
                Chosen.Add(new SeriesRow(pinned, DefaultRamp(0), OnSeriesEdited, ShownItem, renamed: OnReadingRenamed));
        }

        ReadOptions(target);

        // The setters above each fire a rebuild; letting them run only after this point means one preview
        // on open instead of a dozen. The first one is raised by the window once it has subscribed.
        _loaded = true;

        // The form is gated on this: the panel spends part of its life pointed at nothing, and everything
        // below the header is hidden until it is pointed at something.
        OnPropertyChanged(nameof(HasTarget));
        NotifyView();

        // Chosen is refilled above, after the kind was set, so anything reading both is out of date by now.
        NotifySeriesState();
    }

    /// <summary>The form's options read from a definition — on Load, and from a fresh copy when a kind is picked.
    /// </summary>
    private void ReadOptions(DesktopWidgetDefinition source)
    {
        Caption = source.Text;
        SelectedClockFormat = source.ClockFormat;
        SelectedRings = source.Rings;
        SecondsShown = source.ShowSeconds;
        DateShown = source.ShowDate;
        TextFillsRings = source.FillRings;
        ValueShown = source.ShowValue;
        UnitShown = source.ShowUnit;
        BarDirection = source.BarDirection;
        ShapeForm = source.Form;
        FigureAngle = source.Angle;
        Image = source.Image;
        SelectedImageFit = source.ImageFit;
        ImageOpacity = source.ImageOpacity * 100;
        ImagePainted = source.ImagePainted;

        PointCount = source.PointCount;
        SelectedScale = source.Scale;
        ScaleMin = source.ScaleMin;
        ScaleMax = source.ScaleMax;
        ItemCount = source.ItemCount;
        BarShown = source.ShowBar;
        SparklineShown = source.ShowSparkline;
        TotalShown = source.ShowTotal;
        MinMaxShown = source.ShowMinMax;
        TrendShown = source.ShowTrend;
        LimitsShown = source.ShowLimits;
        EndShown = source.ShowEnd;
        ColouredByReading = source.ColourByReading;
        ScaleLabelsShown = source.ShowScaleLabels;
        PeakShown = source.ShowPeak;
        ReadingsAt = source.ReadingsAt;
    }
}

/// <summary>
/// One chosen reading in the editor, with its colour. Observable because the colour combo edits it in
/// place; the callback is how a change reaches the widget on the desktop without the row needing to know
/// what a widget is.
/// </summary>
public partial class SeriesRow : ObservableObject
{
    private readonly Action _changed;

    /// <summary>True while a caller is changing every row at once. The picker still updates — this is not
    /// a way to write a value nobody sees — but the rebuild is left to the caller, which does it once at
    /// the end instead of once per row.</summary>
    private bool _bulk;

    public void SetRampQuietly(string ramp)
    {
        _bulk = true;
        Ramp = ramp;
        _bulk = false;
    }

    private readonly Func<SeriesRow, RampPreview?> _shown;

    public SeriesRow(SensorOption sensor, string ramp, Action changed, Func<SeriesRow, RampPreview?> shown,
        string label = "", Action? renamed = null)
    {
        Sensor = sensor;
        _ramp = ramp;
        _changed = changed;
        _shown = shown;
        _label = label;
        _renamed = renamed;
    }

    private readonly Action? _renamed;
    private string _label;

    /// <summary>What the widget calls this reading — empty for the sensor's own name. Typed, so told on every key: the
    /// edit session's settle makes the word one step to undo.</summary>
    public string Label
    {
        get => _label;
        set
        {
            if (SetProperty(ref _label, value ?? string.Empty)) _renamed?.Invoke();
        }
    }

    public SensorOption Sensor { get; }

    // No list of ramps here. It used to be handed in at construction, which made it a photograph: adding a
    // ramp left every existing row still offering the names that existed when it was built. The row's
    // picker reads the view model's list directly instead.

    private string _ramp;

    /// <summary>
    /// The ramp this reading CHOSE, by name — what is stored on the widget.
    ///
    /// Kept even under a preset that has no ramp of that name, because a preset must be safe to try on:
    /// switching to it and back must not cost the reading its choice. What the picker shows is
    /// <see cref="ShownItem"/>, which is a different question.
    /// </summary>
    public string Ramp
    {
        get => _ramp;
        set
        {
            if (value is null) return;

            if (SetProperty(ref _ramp, value))
            {
                RefreshShown();
                if (!_bulk) _changed();
            }
        }
    }

    /// <summary>
    /// The ramp this reading is ACTUALLY drawn in under the preset now chosen — what the picker shows.
    ///
    /// Separate from <see cref="Ramp"/> because "what was chosen" and "what is on the screen" differ exactly
    /// when the chosen name is missing from this preset. Bound to the stored name, the picker came up EMPTY
    /// there while the widget beside it was plainly drawing in the primary. It shows the truth now, and the
    /// choice underneath is still there for the next preset that has it. Setting it is the user picking a
    /// ramp, which is a real choice and is stored.
    ///
    /// AN ITEM, NOT A NAME — and that is what finally made the picker follow a preset switch, after two
    /// fixes that did not. Bound by name, the picker's value was "primary" before the switch and "primary"
    /// after it. Swapping its list drops the selection, but its SelectedValue is still "primary", so when
    /// the binding said "primary" again WPF saw no change and never looked the item up in the new list: a
    /// value with nothing selected, an empty box. Found by logging every read and write (the binding WAS
    /// told "primary", three times) and then reproduced in isolation — with SelectedValue="primary" and
    /// SelectedItem=null side by side. Bound to the record, the value does change: Ember's primary and Sky's
    /// are different records, because their colours differ, so the picker looks it up again.
    ///
    /// REFUSES NULL. The list swap makes the picker push null down this two-way binding; nothing in the
    /// code assigns null, so a null can only be that lost selection. It is ignored, and the item announced
    /// again once the new list has settled. Without this the null reached the widget and the reading's
    /// choice was wiped on every preset switch.
    /// </summary>
    public RampPreview? ShownItem
    {
        get => _shown(this);
        set
        {
            if (value is null)
            {
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
                    () => OnPropertyChanged(nameof(ShownItem)),
                    System.Windows.Threading.DispatcherPriority.Background);
                return;
            }

            Ramp = value.Name;
        }
    }

    /// <summary>The shown ramp's name — what "Same ramp for all" copies, since it is pressed by someone
    /// looking at the picker.</summary>
    public string Shown => ShownItem?.Name ?? _ramp;

    /// <summary>Called when the preset or its ramps change, which changes what this row is drawn in
    /// without anything about the row itself having changed.</summary>
    public void RefreshShown()
    {
        OnPropertyChanged(nameof(ShownItem));
        OnPropertyChanged(nameof(Shown));
    }
}
