using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Aquila.Helpers;
using Aquila.Models;

namespace Aquila.Controls;

/// <summary>
/// A colour, shown as itself and edited in a flyout: a saturation/brightness field, a hue bar, a hex box
/// and a row of swatches — and, where <see cref="Gradients"/> allows, a gradient: its stops on a strip, linear or
/// radial, an angle and each stop's opacity, the field editing the chosen stop.
///
/// Built rather than borrowed because WPF-UI ships no colour picker, and the alternative on offer was a
/// text box wanting six hexadecimal digits — which is fine for the person writing the app and hopeless for
/// everyone the app is for.
///
/// Both halves are here on purpose. The swatches answer "the same colour as that other thing", which is
/// most of what building a preset actually is; the field answers "a bit warmer than this", which no list of
/// swatches ever can. Neither one alone would do.
///
/// The value is the text a preset stores — a <see cref="Paint"/>, written as CSS — rather than a Color: converting
/// at the edge keeps one representation in the file and one in the UI, with a single crossing between them.
/// </summary>
public partial class ColorField : UserControl
{
    private bool _updating;

    public ColorField()
    {
        InitializeComponent();
        Show();
    }

    public static readonly DependencyProperty ColorProperty =
        DependencyProperty.Register(nameof(Color), typeof(string), typeof(ColorField),
            new FrameworkPropertyMetadata("#000000",
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                (d, _) => ((ColorField)d).Show()));

    /// <summary>The paint, as the CSS a preset stores: "#C8E632", or a gradient where one is allowed.</summary>
    public string Color
    {
        get => (string)GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    public static readonly DependencyProperty GradientsProperty =
        DependencyProperty.Register(nameof(Gradients), typeof(bool), typeof(ColorField), new PropertyMetadata(false));

    /// <summary>Whether this colour may be a gradient: a part of the panel, which represents nothing. Never a ramp's
    /// stop — a ramp is the states of a reading, one colour each.</summary>
    public bool Gradients
    {
        get => (bool)GetValue(GradientsProperty);
        set => SetValue(GradientsProperty, value);
    }

    public static readonly DependencyProperty SwatchesProperty =
        DependencyProperty.Register(nameof(Swatches), typeof(IEnumerable), typeof(ColorField),
            new PropertyMetadata(null, (d, e) => ((ColorField)d).SwatchList.ItemsSource = (IEnumerable?)e.NewValue));

    /// <summary>Colours worth offering. Fed the preset's own where it is used, so the swatches are the ones
    /// this design already contains rather than a generic rainbow.</summary>
    public IEnumerable? Swatches
    {
        get => (IEnumerable?)GetValue(SwatchesProperty);
        set => SetValue(SwatchesProperty, value);
    }

    // The paint while the flyout edits it: a solid colour is one stop. Stops are objects so the chosen one, and the one
    // being dragged, stay the same stop while the order changes under them.
    private sealed class Stop
    {
        public Rgba Colour;
        public double Offset;
    }

    private readonly List<Stop> _stops = [];
    private Stop _chosen = new() { Colour = new Rgba(0, 0, 0, 255) };
    private Stop? _dragging;
    private PaintKind _kind = PaintKind.Solid;
    private double _angle = 90;

    // The hue is kept apart from the colour rather than read back from it. Black and white have no hue to
    // read, so a field driven by the value alone jumps back to red the moment the brightness reaches zero.
    private double _hue;
    private double _saturation;
    private double _value = 1;

    /// <summary>
    /// Opens the flyout on the button coming back UP, not going down.
    ///
    /// A popup with StaysOpen false takes the mouse when it opens, so one opened on the press reads the
    /// release that follows as a click outside itself and shuts again — leaving a control that only stays
    /// open if you hold the button and drag onto it.
    /// </summary>
    private void OnOpen(object sender, MouseButtonEventArgs e)
    {
        Load();
        Picker.IsOpen = true;
        e.Handled = true;
    }

    /// <summary>Fills the flyout from the value: its stops, its kind and angle, the first stop chosen.</summary>
    private void Load()
    {
        var paint = Paint.Read(Color) ?? Paint.Solid(new Rgba(0, 0, 0, 255));
        _kind = Gradients ? paint.Kind : PaintKind.Solid;
        _angle = paint.Kind == PaintKind.Linear ? paint.Angle : 90;

        _stops.Clear();
        foreach (var stop in _kind == PaintKind.Solid ? paint.Stops.Take(1) : paint.Stops)
            _stops.Add(new Stop { Colour = stop.Colour, Offset = stop.Offset });

        ShowModes();
        Choose(_stops[0]);
    }

    /// <summary>The closed state: the paint itself.</summary>
    private void Show() => Swatch.Background = PaintBrush.From(Color);

    private void Choose(Stop stop)
    {
        _chosen = stop;
        (_hue, _saturation, _value) = ToHsv(stop.Colour);
        ShowChosen();
    }

    /// <summary>The flyout's view of the chosen stop. Guarded, because the hex box is one of the things it writes to
    /// and must not read its own writing back.</summary>
    private void ShowChosen()
    {
        _updating = true;
        try
        {
            Hex.Text = (_chosen.Colour with { A = 255 }).Hex;
        }
        finally
        {
            _updating = false;
        }

        StopOpacity.Value = Math.Round(_chosen.Colour.A / 2.55);
        AngleField.Value = _angle;
        Place();
        ShowStrip();
    }

    private void ShowModes()
    {
        var gradient = _kind != PaintKind.Solid;
        Modes.Visibility = Gradients ? Visibility.Visible : Visibility.Collapsed;
        SolidMode.IsChecked = !gradient;
        GradientMode.IsChecked = gradient;
        GradientPart.Visibility = gradient ? Visibility.Visible : Visibility.Collapsed;
        LinearMode.IsChecked = _kind == PaintKind.Linear;
        RadialMode.IsChecked = _kind == PaintKind.Radial;
        AngleLabel.Visibility = AngleField.Visibility =
            _kind == PaintKind.Linear ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The strip and its stops, a handle under each — the chosen one ringed in the accent.</summary>
    private void ShowStrip()
    {
        if (_kind == PaintKind.Solid) return;

        var ordered = Ordered();
        Strip.Background = new LinearGradientBrush(
            new GradientStopCollection(ordered.Select(s => new GradientStop(ToColor(s.Colour), s.Offset))),
            new Point(0, 0.5), new Point(1, 0.5));

        Handles.Children.Clear();
        var width = Handles.ActualWidth > 0 ? Handles.ActualWidth : 212;
        foreach (var stop in ordered)
        {
            var handle = new Border
            {
                Width = 10, Height = 16, CornerRadius = new CornerRadius(2), Cursor = Cursors.SizeWE, Tag = stop,
                BorderThickness = new Thickness(stop == _chosen ? 2 : 1.5),
                BorderBrush = stop == _chosen
                    ? TryFindResource("Aquila.Chrome.Accent") as Brush ?? Brushes.White
                    : new SolidColorBrush(System.Windows.Media.Color.FromArgb(0xCC, 0, 0, 0)),
                // A light ring inside the dark one, so a stop shows on either theme whatever its colour.
                Child = new Border
                {
                    BorderThickness = new Thickness(1), BorderBrush = Brushes.White, CornerRadius = new CornerRadius(1),
                    Background = new SolidColorBrush(ToColor(stop.Colour with { A = 255 })),
                },
            };
            handle.MouseLeftButtonDown += OnHandleDown;
            Canvas.SetLeft(handle, stop.Offset * width - 5);
            Handles.Children.Add(handle);
        }

        RemoveStop.IsEnabled = _stops.Count > 2;
    }

    /// <summary>Writes the paint as the preset stores it.</summary>
    private void Commit()
    {
        var paint = _kind == PaintKind.Solid
            ? Paint.Solid(_chosen.Colour)
            : new Paint(_kind, _angle, [.. Ordered().Select(s => new PaintStop(s.Colour, s.Offset))]);
        Color = paint.Write();
        ShowChosen();
    }

    /// <summary>The field's colour on the chosen stop, keeping how opaque it was.</summary>
    private void CommitField()
    {
        var c = FromHsv(_hue, _saturation, _value);
        _chosen.Colour = new Rgba(c.R, c.G, c.B, _chosen.Colour.A);
        Commit();
    }

    private List<Stop> Ordered() => [.. _stops.OrderBy(s => s.Offset)];

    /// <summary>Moves the two markers and repaints the field's hue. Only meaningful once the popup has been
    /// laid out, which is why it is called on open rather than on every value change.</summary>
    private void Place()
    {
        FieldHue.Background = new LinearGradientBrush(
            Colors.White, FromHsv(_hue, 1, 1), new Point(0, 0), new Point(1, 0));

        var w = Field.ActualWidth > 0 ? Field.ActualWidth : 188;
        var h = Field.ActualHeight > 0 ? Field.ActualHeight : 120;

        // Half the marker's own size, so the middle of it lands on the value it reports.
        Canvas.SetLeft(Crosshair, _saturation * w - 7);
        Canvas.SetTop(Crosshair, (1 - _value) * h - 7);
        Canvas.SetLeft(HueMark, _hue / 360 * (Hue.ActualWidth > 0 ? Hue.ActualWidth : 188) - 3);
    }

    // ── Solid or gradient ────────────────────────────────────────────────────────────────────────

    /// <summary>A gradient becomes its chosen colour.</summary>
    private void OnSolid(object sender, RoutedEventArgs e)
    {
        if (_kind != PaintKind.Solid)
        {
            var only = new Stop { Colour = _chosen.Colour };
            _stops.Clear();
            _stops.Add(only);
            _kind = PaintKind.Solid;
            _chosen = only;
        }

        ShowModes();
        Commit();
    }

    /// <summary>A colour becomes a fade of itself, left to right — a gradient on screen at once, ready to be given a
    /// second colour.</summary>
    private void OnGradient(object sender, RoutedEventArgs e)
    {
        if (_kind == PaintKind.Solid)
        {
            var colour = _stops[0].Colour;
            _stops.Clear();
            _stops.Add(new Stop { Colour = colour, Offset = 0 });
            _stops.Add(new Stop { Colour = colour with { A = 0 }, Offset = 1 });
            _kind = PaintKind.Linear;
            _angle = 90;
            _chosen = _stops[0];
        }

        ShowModes();
        Commit();
    }

    private void OnLinear(object sender, RoutedEventArgs e)
    {
        _kind = PaintKind.Linear;
        ShowModes();
        Commit();
    }

    private void OnRadial(object sender, RoutedEventArgs e)
    {
        _kind = PaintKind.Radial;
        ShowModes();
        Commit();
    }

    private void OnAngle(object? sender, EventArgs e)
    {
        _angle = AngleField.Value;
        Commit();
    }

    private void OnStopOpacity(object? sender, EventArgs e)
    {
        _chosen.Colour = _chosen.Colour with { A = (byte)Math.Round(StopOpacity.Value * 2.55) };
        Commit();
    }

    // ── The stops ────────────────────────────────────────────────────────────────────────────────

    /// <summary>A click on the strip adds a stop there, in the colour the gradient already has at that point.</summary>
    private void OnStripDown(object sender, MouseButtonEventArgs e)
    {
        var at = Math.Round(Math.Clamp(e.GetPosition(Strip).X / Strip.ActualWidth, 0, 1), 4);
        var stop = new Stop { Colour = ColourAt(at), Offset = at };
        _stops.Add(stop);
        _chosen = stop;
        (_hue, _saturation, _value) = ToHsv(stop.Colour);
        Commit();
    }

    /// <summary>A press on a stop chooses it and starts a drag. The canvas takes the mouse rather than the handle,
    /// because choosing redraws the handles and the pressed one is gone by the time the mouse moves.</summary>
    private void OnHandleDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: Stop stop }) return;

        Choose(stop);
        _dragging = stop;
        Handles.CaptureMouse();
        e.Handled = true;
    }

    private void OnHandlesMove(object sender, MouseEventArgs e)
    {
        if (_dragging is null || !Handles.IsMouseCaptured || Handles.ActualWidth <= 0) return;

        _dragging.Offset = Math.Round(Math.Clamp(e.GetPosition(Handles).X / Handles.ActualWidth, 0, 1), 4);
        Commit();
    }

    private void OnHandlesUp(object sender, MouseButtonEventArgs e)
    {
        _dragging = null;
        Handles.ReleaseMouseCapture();
    }

    /// <summary>Two stops are the least a gradient has; past that, the chosen one goes and the first is chosen.</summary>
    private void OnRemoveStop(object sender, RoutedEventArgs e)
    {
        if (_stops.Count <= 2) return;

        _stops.Remove(_chosen);
        _chosen = Ordered()[0];
        (_hue, _saturation, _value) = ToHsv(_chosen.Colour);
        Commit();
    }

    /// <summary>The gradient's colour at a point: between the stops either side of it, as WPF draws it.</summary>
    private Rgba ColourAt(double at)
    {
        var ordered = Ordered();
        var before = ordered.LastOrDefault(s => s.Offset <= at) ?? ordered[0];
        var after = ordered.FirstOrDefault(s => s.Offset >= at) ?? ordered[^1];
        if (after.Offset <= before.Offset) return before.Colour;

        var t = (at - before.Offset) / (after.Offset - before.Offset);
        byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * t);
        return new Rgba(Mix(before.Colour.R, after.Colour.R), Mix(before.Colour.G, after.Colour.G),
            Mix(before.Colour.B, after.Colour.B), Mix(before.Colour.A, after.Colour.A));
    }

    // ── The field, the hue bar, the hex box and the swatches: all on the chosen stop ─────────────

    private void OnFieldDown(object sender, MouseButtonEventArgs e)
    {
        Field.CaptureMouse();
        Pick(e.GetPosition(Field));
    }

    private void OnFieldMove(object sender, MouseEventArgs e)
    {
        if (Field.IsMouseCaptured) Pick(e.GetPosition(Field));
    }

    private void Pick(Point at)
    {
        _saturation = Math.Clamp(at.X / Field.ActualWidth, 0, 1);
        _value = Math.Clamp(1 - at.Y / Field.ActualHeight, 0, 1);
        CommitField();
    }

    private void OnHueDown(object sender, MouseButtonEventArgs e)
    {
        Hue.CaptureMouse();
        PickHue(e.GetPosition(Hue));
    }

    private void OnHueMove(object sender, MouseEventArgs e)
    {
        if (Hue.IsMouseCaptured) PickHue(e.GetPosition(Hue));
    }

    private void PickHue(Point at)
    {
        _hue = Math.Clamp(at.X / Hue.ActualWidth, 0, 1) * 360;
        CommitField();
    }

    private void OnRelease(object sender, MouseButtonEventArgs e)
    {
        Field.ReleaseMouseCapture();
        Hue.ReleaseMouseCapture();
    }

    /// <summary>A swatch is a colour; on a gradient's stop it keeps that stop's opacity.</summary>
    private void OnSwatchPicked(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: string hex } || Paint.Read(hex) is not { } picked) return;

        _chosen.Colour = picked.Stops[0].Colour with { A = _chosen.Colour.A };
        (_hue, _saturation, _value) = ToHsv(_chosen.Colour);
        Commit();
    }

    private void OnHexKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        OnHexCommitted(sender, e);
        e.Handled = true;
    }

    /// <summary>Takes what was typed if it reads as a colour, and quietly puts the old value back if it does not —
    /// there is no state a half-typed colour could usefully be left in. Six digits keep the stop's opacity; eight
    /// give it one.</summary>
    private void OnHexCommitted(object sender, RoutedEventArgs e)
    {
        if (_updating) return;

        var text = Hex.Text.Trim();
        if (!text.StartsWith('#')) text = "#" + text;

        if (Paint.Read(text) is { Kind: PaintKind.Solid } typed)
        {
            var colour = typed.Stops[0].Colour;
            _chosen.Colour = text.Length <= 7 ? colour with { A = _chosen.Colour.A } : colour;
            (_hue, _saturation, _value) = ToHsv(_chosen.Colour);
            Commit();
        }
        else
        {
            ShowChosen();
        }
    }

    private static System.Windows.Media.Color ToColor(Rgba c) => System.Windows.Media.Color.FromArgb(c.A, c.R, c.G, c.B);

    private static (double H, double S, double V) ToHsv(Rgba c)
    {
        double r = c.R / 255d, g = c.G / 255d, b = c.B / 255d;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var span = max - min;

        var h = span == 0 ? 0
            : max == r ? 60 * (((g - b) / span + 6) % 6)
            : max == g ? 60 * ((b - r) / span + 2)
            : 60 * ((r - g) / span + 4);

        return (h, max == 0 ? 0 : span / max, max);
    }

    private static System.Windows.Media.Color FromHsv(double h, double s, double v)
    {
        var c = v * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = v - c;

        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x),
        };

        return System.Windows.Media.Color.FromRgb(
            (byte)Math.Round((r + m) * 255),
            (byte)Math.Round((g + m) * 255),
            (byte)Math.Round((b + m) * 255));
    }
}
