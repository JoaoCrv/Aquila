using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Aquila.Helpers;

namespace Aquila.Controls;

/// <summary>
/// A colour, shown as itself; a click opens the <see cref="ColorPicker"/> to change it.
///
/// Built rather than borrowed because WPF-UI ships no colour picker, and the alternative on offer was a text box
/// wanting six hexadecimal digits — which is fine for the person writing the app and hopeless for everyone the app is
/// for.
///
/// The value is the text a preset stores — a <see cref="Models.Paint"/>, written as CSS — rather than a Color:
/// converting at the edge keeps one representation in the file and one in the UI, with a single crossing between them.
/// </summary>
public partial class ColorField : UserControl
{
    // A press began here and found the window closed.
    private bool _pressed;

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
        DependencyProperty.Register(nameof(Swatches), typeof(IEnumerable), typeof(ColorField));

    /// <summary>The colours this design already has, its main one first: what a new one has to match.</summary>
    public IEnumerable? Swatches
    {
        get => (IEnumerable?)GetValue(SwatchesProperty);
        set => SetValue(SwatchesProperty, value);
    }

    private void Show()
    {
        Swatch.Background = PaintBrush.From(Color);
        // Changed from somewhere else with the window open — an undo.
        if (Picker.Child is ColorPicker open && open.Written != Color) open.Load(Color);
    }

    /// <summary>A press that finds the window open has just closed it, by falling outside it: the release that follows
    /// is not asking for another.</summary>
    private void OnPress(object sender, MouseButtonEventArgs e) => _pressed = Picker.Child is null;

    /// <summary>
    /// Opens the window on the button coming back UP, not going down.
    ///
    /// A popup with StaysOpen false takes the mouse when it opens, so one opened on the press reads the
    /// release that follows as a click outside itself and shuts again — leaving a control that only stays
    /// open if you hold the button and drag onto it.
    /// </summary>
    private void OnOpen(object sender, MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        _pressed = false;

        // The preset's colours are asked for again each time, and then left alone: none may move under the mouse while
        // one is being chosen.
        GetBindingExpression(SwatchesProperty)?.UpdateTarget();
        var picker = new ColorPicker(Color, Gradients, Swatches?.OfType<string>() ?? []);
        picker.Picked += () => Color = picker.Written;
        Picker.Child = picker;

        // Under this line, and over the panel it is on rather than past its side: the widget being coloured is out there.
        var window = Window.GetWindow(this)!;
        Picker.PlacementTarget = window;
        Picker.PlacementRectangle = new Rect((window.ActualWidth - picker.Width) / 2, TranslatePoint(default, window).Y,
            picker.Width, ActualHeight);
        window.PreviewKeyDown += OnKey;
        Picker.IsOpen = true;
        e.Handled = true;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        ((ColorPicker)Picker.Child).TakeTyped();
        ((Window)Picker.PlacementTarget).PreviewKeyDown -= OnKey;
        Picker.Child = null;
    }

    /// <summary>Two keys mean this window while it is open and the widget otherwise: Escape closes it, and Delete takes
    /// out the gradient's chosen colour.</summary>
    private void OnKey(object sender, KeyEventArgs e)
    {
        var picker = (ColorPicker)Picker.Child;
        if (e.Key == Key.Escape)
        {
            picker.Load(Color);     // drops what was being typed
            Picker.IsOpen = false;
        }
        else if (e.Key == Key.Delete && Keyboard.FocusedElement is not TextBox) picker.RemoveChosen();
        else return;
        e.Handled = true;
    }
}
