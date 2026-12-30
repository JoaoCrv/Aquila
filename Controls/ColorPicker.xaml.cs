using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Aquila.Helpers;
using Aquila.Models;

namespace Aquila.Controls;

/// <summary>
/// The window a <see cref="ColorField"/> opens. Three ways to a colour, in the order they are reached for: one to start
/// from, on the board; one that belongs, among those of the preset and those that go with its main colour; and "a bit
/// more than this", on the sliders — with a box for the hex somebody was given and a dropper for a colour that is
/// somewhere on the screen. Where <see cref="ColorField.Gradients"/> allows, a gradient too: its stops on a strip,
/// linear or radial, and everything below on the stop that is chosen.
///
/// The sliders are <see cref="Oklch"/>'s, so each does the one thing it says: along Hue a colour stays as light and as
/// strong as it was. Everything taken is written at once, for the widget on the desktop to be judged by.
///
/// Made when it opens and dropped when it closes: a preset has a couple of dozen colours, and one is open at a time.
/// </summary>
public partial class ColorPicker : UserControl
{
    // A colour to take, as the lists draw it. Round for the ones that go with the main colour, square for its tones.
    internal sealed record Cell(Rgba Colour, bool Round = false)
    {
        public Brush Fill { get; } = HexBrush.From(Colour.Hex);
        public string Name { get; } = $"{Named(Colour)} · {Colour.Hex}";
    }

    // The paint while it is edited: a solid colour is one stop. Stops are objects so the chosen one, and the one being
    // dragged, stay the same stop while the order changes under them.
    private sealed class Stop
    {
        public Rgba Colour;
        public double Offset;
    }

    // Where the hue's track starts: at red, as the board does.
    private const double FirstHue = 10;

    private static readonly List<Cell> Base = [.. Palette.Base.Select(c => new Cell(c))];
    private static readonly Brush Hues = Track(at => new Oklch(0.75, 0.15, FirstHue + 360 * at).ToRgba());

    private readonly string _before;
    private readonly bool _gradients;

    private readonly List<Stop> _stops = [];
    private Stop _chosen = new();
    private Stop? _dragging;
    private PaintKind _kind;
    private double _angle;

    // Kept apart from the colour rather than read back from it: a grey has no hue to read, and black no saturation
    // either, so sliders driven by the colour alone would jump the moment they reached one.
    private double _hue = FirstHue;
    private double _saturation;
    private double _lightness;

    private bool _showing;

    /// <param name="paint">The paint to edit, as a preset stores it.</param>
    /// <param name="gradients">Whether it may be a gradient.</param>
    /// <param name="preset">The colours the preset has, its main one first.</param>
    public ColorPicker(string paint, bool gradients, IEnumerable<string> preset)
    {
        InitializeComponent();
        _before = paint;
        _gradients = gradients;

        var own = preset.Append(paint).Select(Paint.Read).OfType<Paint>()
            .Select(p => p.Stops[0].Colour with { A = 255 }).Distinct().ToList();
        var main = own.FirstOrDefault();

        GoesWith.Text = $"Goes with {Palette.Name(main)}";
        Before.Background = PaintBrush.From(paint);
        HueBar.Background = Hues;
        Board.ItemsSource = Base;
        Own.ItemsSource = own.Select(c => new Cell(c)).ToList();
        Matches.ItemsSource = Palette.TonesOf(main).Distinct().Select(c => new Cell(c))
            .Concat(Palette.GoesWith(main).Distinct().Select(c => new Cell(c, Round: true))).ToList();

        Load(paint);
    }

    /// <summary>The paint as it stands, written as a preset stores it.</summary>
    public string Written { get; private set; } = "";

    /// <summary>Raised each time the paint is changed here.</summary>
    public event Action? Picked;

    /// <summary>Shows a paint, the first of its stops chosen.</summary>
    public void Load(string text)
    {
        var paint = Paint.Read(text) ?? Paint.Solid(new Rgba(0, 0, 0, 255));
        Written = text;
        _kind = _gradients ? paint.Kind : PaintKind.Solid;
        _angle = paint.Kind == PaintKind.Linear ? paint.Angle : 90;

        _stops.Clear();
        foreach (var stop in _kind == PaintKind.Solid ? paint.Stops.Take(1) : paint.Stops)
            _stops.Add(new Stop { Colour = stop.Colour, Offset = stop.Offset });

        Choose(_stops[0]);
        Show();
    }

    /// <summary>Takes the chosen stop out. Two are the least a gradient has.</summary>
    public void RemoveChosen()
    {
        if (_stops.Count <= 2) return;

        _stops.Remove(_chosen);
        Choose(Ordered()[0]);
        Commit();
    }

    /// <summary>Puts a stop, and the colour it has, under everything below the strip. A grey has no hue to say, so the
    /// one there was stays.</summary>
    private void Choose(Stop stop)
    {
        _chosen = stop;
        var c = Oklch.From(stop.Colour);
        (_lightness, _saturation) = (c.Lightness, c.Vividness);
        if (_saturation > 0.02) _hue = c.Hue;
    }

    /// <summary>Everything the window says, from the paint and its chosen stop. Guarded, because the sliders, the lists
    /// and the box it writes to all report being changed.</summary>
    private void Show()
    {
        _showing = true;

        var gradient = _kind != PaintKind.Solid;
        var colour = _chosen.Colour with { A = 255 };
        var fill = HexBrush.From(colour.Hex);

        Modes.Visibility = Shown(_gradients);
        GradientPart.Visibility = OpacityPart.Visibility = Shown(gradient);
        AnglePart.Visibility = Shown(_kind == PaintKind.Linear);
        (SolidMode.IsChecked, GradientMode.IsChecked) = (!gradient, gradient);
        (LinearMode.IsChecked, RadialMode.IsChecked) = (_kind == PaintKind.Linear, _kind == PaintKind.Radial);
        AngleBar.Value = _angle;
        AngleLabel.Text = $"{_angle:F0}°";
        RemoveStop.IsEnabled = _stops.Count > 2;
        if (gradient) ShowStrip();

        Now.Background = HexBrush.From(colour.Hex, _chosen.Colour.A / 255d);
        Called.Text = Named(colour);
        Hex.Text = colour.Hex;

        HueBar.Value = Oklch.Turned(_hue - FirstHue);
        SaturationBar.Value = _saturation;
        LightnessBar.Value = _lightness;
        OpacityBar.Value = _chosen.Colour.A / 255d;
        HueBar.Foreground = HexBrush.From(new Oklch(0.75, 0.15, _hue).ToRgba().Hex);
        SaturationBar.Foreground = LightnessBar.Foreground = OpacityBar.Foreground = fill;
        // In light enough to see by: a near-black's own would be black from end to end.
        SaturationBar.Background = Track(at => Tuned(_hue, at, Math.Clamp(_lightness, 0.45, 0.85)));
        LightnessBar.Background = Track(at => Tuned(_hue, _saturation, at));
        OpacityBar.Background = Track(at => colour with { A = (byte)(255 * at) });

        foreach (var list in new[] { Board, Matches, Own })
            list.SelectedIndex = ((List<Cell>)list.ItemsSource).FindIndex(c => c.Colour == colour);

        _showing = false;
    }

    /// <summary>The strip, and on it a handle for each stop, the chosen one ringed in the accent.</summary>
    private void ShowStrip()
    {
        var ordered = Ordered();
        Strip.Background = new LinearGradientBrush(
            new GradientStopCollection(ordered.Select(s => new GradientStop(ToColor(s.Colour), s.Offset))), 0);

        Handles.Children.Clear();
        var width = Handles.ActualWidth > 0 ? Handles.ActualWidth : 299;
        foreach (var stop in ordered)
        {
            var handle = new Border
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Cursor = Cursors.SizeWE, Tag = stop,
                Background = Brushes.White,
                BorderThickness = new Thickness(stop == _chosen ? 2 : 1),
                BorderBrush = stop == _chosen
                    ? TryFindResource("Aquila.Chrome.Accent") as Brush ?? Brushes.Black
                    : new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)),
                Child = new Border
                {
                    Margin = new Thickness(stop == _chosen ? 2 : 3), CornerRadius = new CornerRadius(8),
                    Background = HexBrush.From((stop.Colour with { A = 255 }).Hex),
                },
            };
            handle.MouseLeftButtonDown += OnHandleDown;
            Canvas.SetLeft(handle, stop.Offset * width - 10);
            Canvas.SetTop(handle, 2);
            Handles.Children.Add(handle);
        }
    }

    /// <summary>Writes the paint and says so.</summary>
    private void Commit()
    {
        var paint = _kind == PaintKind.Solid
            ? Paint.Solid(_chosen.Colour)
            : new Paint(_kind, _angle, [.. Ordered().Select(s => new PaintStop(s.Colour, s.Offset))]);
        Written = paint.Write();
        Show();
        Picked?.Invoke();
    }

    /// <summary>A colour taken whole, from a list, the box or the screen. It keeps how opaque the stop was.</summary>
    private void Take(Rgba colour)
    {
        _chosen.Colour = colour with { A = _chosen.Colour.A };
        Choose(_chosen);
        Commit();
    }

    private void OnBefore(object sender, MouseButtonEventArgs e)
    {
        Load(_before);
        Picked?.Invoke();
    }

    // ── The sliders, the lists and the box: all on the chosen stop ───────────────────────────────

    private void OnTuned(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_showing) return;

        if (sender == HueBar) _hue = HueBar.Value + FirstHue;
        else if (sender == SaturationBar) _saturation = SaturationBar.Value;
        else _lightness = LightnessBar.Value;

        // Black, white and the greys have no hue to turn. Asked for one they are given some colour, and the light to see
        // it by: a slider that moves and changes nothing reads as broken.
        if (sender == HueBar && _saturation < 0.05) _saturation = 0.7;
        if (sender != LightnessBar && _lightness is < 0.1 or > 0.98) _lightness = _lightness < 0.1 ? 0.3 : 0.9;

        _chosen.Colour = Tuned(_hue, _saturation, _lightness) with { A = _chosen.Colour.A };
        Commit();
    }

    private void OnOpacity(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_showing) return;
        _chosen.Colour = _chosen.Colour with { A = (byte)Math.Round(255 * OpacityBar.Value) };
        Commit();
    }

    private void OnCell(object sender, SelectionChangedEventArgs e)
    {
        if (!_showing && e.AddedItems is [Cell cell]) Take(cell.Colour);
    }

    private void OnHexKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        TakeTyped();
        e.Handled = true;
    }

    private void OnHexLeft(object sender, RoutedEventArgs e) => TakeTyped();

    /// <summary>Takes what was typed or pasted if it reads as a paint, and quietly puts the colour back if it does not. A
    /// hex does without its #, and a gradient copied from a web page is taken whole where one may go. A colour keeps the
    /// stop's opacity unless it comes with one.</summary>
    public void TakeTyped()
    {
        if (Hex.Text == (_chosen.Colour with { A = 255 }).Hex) return;

        switch (Paint.Read(Hex.Text) ?? Paint.Read("#" + Hex.Text.Trim()))
        {
            case { Kind: PaintKind.Solid } typed:
                if (typed.Stops[0].Colour.A < 255) _chosen.Colour = typed.Stops[0].Colour;
                Take(typed.Stops[0].Colour);
                break;
            case { } gradient when _gradients:
                Load(gradient.Write());
                Picked?.Invoke();
                break;
            default:
                Show();
                break;
        }
    }

    // ── The dropper: held down, it takes whatever colour the mouse is over, anywhere on the screen ──

    private void OnDropperDown(object sender, MouseButtonEventArgs e)
    {
        Dropper.CaptureMouse();
        e.Handled = true;
    }

    private void OnDropperMove(object sender, MouseEventArgs e)
    {
        if (!Dropper.IsMouseCaptured || new Rect(Dropper.RenderSize).Contains(e.GetPosition(Dropper))) return;

        using var pixel = new System.Drawing.Bitmap(1, 1);
        using (var screen = System.Drawing.Graphics.FromImage(pixel))
            screen.CopyFromScreen(System.Windows.Forms.Cursor.Position, default, pixel.Size);
        var c = pixel.GetPixel(0, 0);
        Take(new Rgba(c.R, c.G, c.B, 255));
    }

    /// <summary>Clicked rather than held, it says how it works.</summary>
    private void OnDropperUp(object sender, MouseButtonEventArgs e)
    {
        Dropper.ReleaseMouseCapture();
        if (new Rect(Dropper.RenderSize).Contains(e.GetPosition(Dropper))) Called.Text = "Hold and drag to any colour";
        e.Handled = true;
    }

    // ── Solid or gradient ────────────────────────────────────────────────────────────────────────

    /// <summary>A gradient becomes its chosen colour.</summary>
    private void OnSolid(object sender, RoutedEventArgs e)
    {
        _kind = PaintKind.Solid;
        _stops.RemoveAll(s => s != _chosen);
        Commit();
    }

    /// <summary>A colour becomes a fade of itself, left to right — a gradient on screen at once, ready to be given a
    /// second colour.</summary>
    private void OnGradient(object sender, RoutedEventArgs e)
    {
        if (_kind == PaintKind.Solid)
        {
            (_kind, _angle, _chosen.Offset) = (PaintKind.Linear, 90, 0);
            _stops.Add(new Stop { Colour = _chosen.Colour with { A = 0 }, Offset = 1 });
        }

        Commit();
    }

    private void OnLinear(object sender, RoutedEventArgs e)
    {
        _kind = PaintKind.Linear;
        Commit();
    }

    private void OnRadial(object sender, RoutedEventArgs e)
    {
        _kind = PaintKind.Radial;
        Commit();
    }

    private void OnAngle(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_showing) return;
        _angle = AngleBar.Value;
        Commit();
    }

    // ── The stops ────────────────────────────────────────────────────────────────────────────────

    /// <summary>A press on the strip adds a stop there, in the colour the gradient already has at that point, and holds
    /// it.</summary>
    private void OnStripDown(object sender, MouseButtonEventArgs e)
    {
        var stop = new Stop { Offset = Along(e) };
        stop.Colour = ColourAt(stop.Offset);
        _stops.Add(stop);
        Choose(stop);
        Commit();
        Hold(stop);
    }

    private void OnHandleDown(object sender, MouseButtonEventArgs e)
    {
        var stop = (Stop)((FrameworkElement)sender).Tag;
        Choose(stop);
        Show();
        Hold(stop);
        e.Handled = true;
    }

    /// <summary>Starts a drag. The canvas takes the mouse rather than the handle, because choosing redraws the handles
    /// and the pressed one is gone by the time the mouse moves.</summary>
    private void Hold(Stop stop)
    {
        _dragging = stop;
        Handles.CaptureMouse();
    }

    private void OnHandlesMove(object sender, MouseEventArgs e)
    {
        if (_dragging is null || !Handles.IsMouseCaptured) return;

        _dragging.Offset = Along(e);
        Commit();
    }

    private void OnHandlesUp(object sender, MouseButtonEventArgs e)
    {
        _dragging = null;
        Handles.ReleaseMouseCapture();
    }

    private void OnRemoveStop(object sender, RoutedEventArgs e) => RemoveChosen();

    private double Along(MouseEventArgs e) =>
        Math.Round(Math.Clamp(e.GetPosition(Handles).X / Handles.ActualWidth, 0, 1), 4);

    private List<Stop> Ordered() => [.. _stops.OrderBy(s => s.Offset)];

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

    // ── In a popup ───────────────────────────────────────────────────────────────────────────────

    // A popup closes when what is dragged in it is let go over another program's window, where the dropper always is. So it
    // is told to stay while something in here has the mouse, and to mind it again once that is over.
    protected override void OnGotMouseCapture(MouseEventArgs e)
    {
        if (Parent is Popup popup) popup.StaysOpen = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (Parent is Popup popup) Dispatcher.BeginInvoke(() => popup.StaysOpen = false);
    }

    // What a popup does not take it hands on to the panel, which would scroll under it.
    private void OnWheel(object sender, MouseWheelEventArgs e) => e.Handled = true;

    // ── Small things ─────────────────────────────────────────────────────────────────────────────

    private static Rgba Tuned(double hue, double saturation, double lightness) =>
        new Oklch(lightness, saturation * Oklch.Most(lightness, hue), hue).ToRgba();

    /// <summary>A track in the colours it passes through.</summary>
    private static Brush Track(Func<double, Rgba> at)
    {
        const int steps = 24;
        var brush = new LinearGradientBrush(new GradientStopCollection(
            Enumerable.Range(0, steps + 1).Select(i => new GradientStop(ToColor(at((double)i / steps)), (double)i / steps))), 0);
        brush.Freeze();
        return brush;
    }

    private static string Named(Rgba colour)
    {
        var name = Palette.Name(colour);
        return char.ToUpperInvariant(name[0]) + name[1..];
    }

    private static Color ToColor(Rgba c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
}
