using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Aquila.DesktopSurface;

/// <summary>
/// Where a surface's widgets are put, and how they are chosen, dragged and resized while editing — shared by a screen's
/// desktop (<see cref="ScreenCanvasWindow"/>) and a page window (<see cref="PageWindow"/>), which differ only in how
/// they sit on screen. Taken out of the screen's window when windows of pages arrived (docs/paginas-passo-2, phase 3);
/// every line of it was the screen's before.
///
/// An <see cref="AdornerDecorator"/>, so edit mode has an adorner layer to draw its outlines in. Widgets are held
/// inside <see cref="Limit"/>, measured from the canvas's own origin: a screen's size, or a window's room.
/// </summary>
internal sealed class WidgetCanvas : AdornerDecorator
{
    private bool _editing;
    private readonly Dictionary<UIElement, Adorner> _adorners = [];

    // A press on a widget: the widgets it moves and where each stood, where the pointer went down, whether it has gone
    // far enough to be a drag, and the widget a press without Ctrl leaves chosen alone if it is let go where it was.
    private List<(UIElement Widget, Point From)> _dragged = [];
    private Point _pressedAt;
    private bool _moved;
    private UIElement? _pressed;

    // A press on an empty spot: the rectangle it draws once dragged, and whether Ctrl adds what it catches.
    private Point? _bandFrom;
    private bool _bandAdds;
    private BoxAdorner? _band;

    // The widgets chosen here, drawn with a SelectionAdorner instead of the dashed one — the handles only on one chosen
    // alone — and the box round several; and what a handle drag needs to remember from the moment it began.
    private List<UIElement> _selection = [];
    private BoxAdorner? _setBox;
    private Brush _selectionAccent = Brushes.White;
    private Brush _selectionText = Brushes.Black;
    private bool _keepShape;
    private Rect _resizeFrom;
    private Point _resizePointer;

    // The widgets pointed at from the edit bar's list — one, or a folder's — drawn over their other outlines.
    private readonly List<HighlightAdorner> _highlights = [];

    private readonly ExtentCanvas _surface = new();

    public WidgetCanvas()
    {
        Child = _surface;
        _surface.ExtentChanged += () => ExtentChanged?.Invoke();

        _surface.MouseLeftButtonDown += OnSurfaceMouseLeftButtonDown;
        _surface.MouseMove += OnSurfaceMouseMove;
        _surface.MouseLeftButtonUp += OnSurfaceMouseLeftButtonUp;
        _surface.MouseRightButtonUp += OnSurfaceMouseRightButtonUp;
        _surface.MouseWheel += OnSurfaceMouseWheel;
    }

    /// <summary>Where widget controls get added (as plain WPF children).</summary>
    public Canvas Surface => _surface;

    /// <summary>The room widgets are held in, in DIPs from the canvas's origin.</summary>
    public Size Limit { get; set; }

    /// <summary>What the widgets cover, in canvas coordinates, a glow round one included — empty with none.</summary>
    public Rect Extent => _surface.Extent;

    /// <summary>Raised from the canvas's arrange when <see cref="Extent"/> changed. Do not resize a window from inside
    /// it: that lays the window out again mid-pass.</summary>
    public event Action? ExtentChanged;

    /// <summary>Raised after a widget is dragged to a new position (canvas coordinates, DIPs). The seam for persisting
    /// layout — this canvas deliberately doesn't know what a widget "is" or where its position gets stored.</summary>
    public event Action<UIElement, double, double>? WidgetMoved;

    /// <summary>Raised when a widget is right-clicked in edit mode, so the owner can offer actions that need to know
    /// about the OTHER surfaces (this one only knows its own).</summary>
    public event Action<UIElement>? WidgetRightClicked;

    /// <summary>Raised when a widget is pressed in edit mode, before any drag begins, with whether Ctrl was held.
    /// Selection and dragging share the gesture on purpose: you reach for a widget to move it or to change it, and
    /// making those two different gestures would mean explaining which is which. The owner says what is chosen
    /// (<see cref="SetSelected"/>) before this returns, and the drag takes every widget chosen with the one pressed.
    /// </summary>
    public event Action<UIElement, bool>? WidgetPressed;

    /// <summary>Raised when a widget pressed without Ctrl is let go where it was pressed — a click, which leaves it
    /// chosen on its own, as a file explorer does.</summary>
    public event Action<UIElement>? WidgetClicked;

    /// <summary>Raised when a rectangle drawn from an empty spot is let go, with the widgets it touched and whether Ctrl
    /// was held — and for a click on an empty spot, with none.</summary>
    public event Action<IReadOnlyList<UIElement>, bool>? WidgetsBanded;

    /// <summary>Raised after a widget is resized with the wheel or a handle, with its new size in DIPs.</summary>
    public event Action<UIElement, double, double>? WidgetResized;

    /// <summary>Enters/leaves edit mode (#30): each widget gets an outline, and an empty spot catches a press — where a
    /// rectangle is drawn from. What the window around it does is the window's.</summary>
    public void SetEditing(bool editing)
    {
        if (_editing == editing) return;
        _editing = editing;

        // A canvas with no background lets a press on an empty spot through — to the desktop, on a screen.
        _surface.Background = editing ? Catcher : null;

        if (editing) RefreshEditModeAdorners(); else RemoveAdorners();
    }

    /// <summary>All but invisible, and enough to be hit.</summary>
    private static readonly Brush Catcher = CreateCatcher();

    private static Brush CreateCatcher()
    {
        var brush = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        brush.Freeze();
        return brush;
    }

    /// <summary>A canvas that says when the area its children cover changes — on arrange, which is where a widget
    /// added, moved or resized always ends up, whoever did it — and asks for the room down to their far edges, so a
    /// window sized to its content is sized to its widgets.</summary>
    private sealed class ExtentCanvas : Canvas
    {
        public Rect Extent { get; private set; } = Rect.Empty;
        public event Action? ExtentChanged;

        protected override Size MeasureOverride(Size constraint)
        {
            base.MeasureOverride(constraint);

            var far = new Size();
            foreach (UIElement child in InternalChildren)
            {
                if (child.Visibility == Visibility.Collapsed) continue;
                var drawn = Drawn(child);
                far.Width = Math.Max(far.Width, drawn.Right);
                far.Height = Math.Max(far.Height, drawn.Bottom);
            }
            return far;
        }

        /// <summary>A widget's box and whatever it draws past it: a glow stands outside.</summary>
        private static Rect Drawn(UIElement child)
        {
            var drawn = new Rect(child.DesiredSize);
            drawn.Union(VisualTreeHelper.GetContentBounds(child));
            drawn.Offset(WidgetCanvas.GetLeft(child), WidgetCanvas.GetTop(child));
            return drawn;
        }

        protected override Size ArrangeOverride(Size arrangeSize)
        {
            var size = base.ArrangeOverride(arrangeSize);

            var extent = Rect.Empty;
            foreach (UIElement child in InternalChildren)
            {
                if (child.Visibility == Visibility.Collapsed) continue;
                extent.Union(Drawn(child));
            }

            if (extent != Extent)
            {
                // A move is an arrange, not a measure, so the room asked for is asked again here.
                if (extent.BottomRight != Extent.BottomRight) Dispatcher.BeginInvoke(InvalidateMeasure);
                Extent = extent;
                ExtentChanged?.Invoke();
            }
            return size;
        }
    }

    private SelectionAdorner Selection(UIElement widget)
    {
        var adorner = new SelectionAdorner(widget, _selectionAccent, _selectionText, alone: _selection.Count == 1)
        {
            ShapeKept = _keepShape,
        };
        adorner.ResizeStarted += _ => OnResizeStarted();
        adorner.Resizing += corner => OnResizing(adorner, corner);
        adorner.ResizeCompleted += _ => adorner.ShapeKept = _keepShape;
        return adorner;
    }

    /// <summary>
    /// Draws the widgets here being edited — those of <paramref name="widgets"/> it holds — or none. The colours, and
    /// whether the editor's lock keeps the shape, come from the caller: this canvas knows neither the theme nor the
    /// editor.
    /// </summary>
    public void SetSelected(IReadOnlyCollection<UIElement> widgets, Brush accent, Brush onAccent, bool keepShape)
    {
        _selection = [.. widgets.Where(Surface.Children.Contains)];
        _selectionAccent = accent;
        _selectionText = onAccent;
        _keepShape = keepShape;

        // Made again rather than kept, so they wear the accent in force now — the theme may have changed since — and
        // the handles go to a widget chosen alone and to no other.
        var layer = AdornerLayer.GetAdornerLayer(Surface);
        foreach (var (adorned, adorner) in _adorners.Where(pair => pair.Value is SelectionAdorner).ToList())
        {
            layer?.Remove(adorner);
            _adorners.Remove(adorned);
        }
        if (_setBox is not null) layer?.Remove(_setBox);
        _setBox = null;

        RefreshEditModeAdorners();
    }

    /// <summary>The dashed box round several widgets chosen together, following them as they move; none round one.
    /// </summary>
    private void ShowSetBox()
    {
        var layer = AdornerLayer.GetAdornerLayer(Surface);
        if (layer is null) return;

        if (!_editing || _selection.Count < 2)
        {
            if (_setBox is not null) layer.Remove(_setBox);
            _setBox = null;
            return;
        }

        if (_setBox is null)
        {
            _setBox = new BoxAdorner(Surface, _selectionAccent, filled: false);
            layer.Add(_setBox);
        }

        var all = _selection.Select(BoxOf).Aggregate(Rect.Union);
        all.Inflate(10, 10);
        _setBox.Box = all;
    }

    /// <summary>Draws the widgets here among <paramref name="widgets"/> as pointed at, or none — see
    /// <see cref="HighlightAdorner"/>. The label once, over the first: the frontmost, as the list gives them.</summary>
    public void SetHighlighted(IReadOnlyCollection<UIElement> widgets, Brush accent, Brush onAccent, string label)
    {
        var layer = AdornerLayer.GetAdornerLayer(Surface);
        foreach (var highlight in _highlights) layer?.Remove(highlight);
        _highlights.Clear();

        if (!_editing || layer is null) return;
        foreach (var widget in widgets.Where(Surface.Children.Contains))
        {
            var highlight = new HighlightAdorner(widget, accent, onAccent, _highlights.Count == 0 ? label : string.Empty);
            layer.Add(highlight);
            _highlights.Add(highlight);
        }
    }

    private void OnResizeStarted()
    {
        if (_selection is not [FrameworkElement widget]) return;

        _resizeFrom = new Rect(GetLeft(widget), GetTop(widget), widget.ActualWidth, widget.ActualHeight);
        _resizePointer = Mouse.GetPosition(Surface);
    }

    /// <summary>
    /// A corner handle pulled: the widget resized live, from where the drag began, so a corner that hit the edge or
    /// the smallest size and came back is where the pointer is, not where the handle's own deltas add up to.
    ///
    /// Free, for every kind alike: the shape it keeps is the one it has, while the editor's lock is on or Shift is
    /// held. A rule per kind — dials kept, the rest free, Shift swapping them — had two widgets answering the same
    /// hand in opposite ways (João, 2026-11-02); a dial in a wide box simply has room beside it, which a background
    /// may want. The owner hears every step, because a new size is a new scale, and the text and strokes inside
    /// should follow the corner rather than jump when it is let go.
    /// </summary>
    private void OnResizing(SelectionAdorner adorner, Corner corner)
    {
        if (_selection is not [FrameworkElement widget]) return;

        var keepShape = _keepShape || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        adorner.ShapeKept = keepShape;
        var to = EditGeometry.Resize(_resizeFrom, corner, Mouse.GetPosition(Surface) - _resizePointer, keepShape, Limit);

        widget.Width = to.Width;
        widget.Height = to.Height;
        if (to.X != GetLeft(widget) || to.Y != GetTop(widget))
        {
            Canvas.SetLeft(widget, to.X);
            Canvas.SetTop(widget, to.Y);
            WidgetMoved?.Invoke(widget, to.X, to.Y);
        }
        WidgetResized?.Invoke(widget, to.Width, to.Height);
    }

    /// <summary>Moves widgets here by the arrow keys, as one, held inside as a drag holds them. By nothing, it only
    /// holds them there — widgets just placed, at an edge.</summary>
    public void Nudge(IReadOnlyList<UIElement> widgets, double dx, double dy)
    {
        var by = EditGeometry.MoveAll([.. widgets.Select(BoxOf)], new Vector(dx, dy), Limit);
        foreach (var widget in widgets)
        {
            var at = new Point(GetLeft(widget) + by.X, GetTop(widget) + by.Y);
            Canvas.SetLeft(widget, at.X);
            Canvas.SetTop(widget, at.Y);
            WidgetMoved?.Invoke(widget, at.X, at.Y);
        }
        ShowSetBox();
    }

    /// <summary>Where a widget stands on the canvas, and its size.</summary>
    private static Rect BoxOf(UIElement widget) => new(new Point(GetLeft(widget), GetTop(widget)), SizeOf(widget));

    /// <summary>The size a widget asked for, else the size it was given: one just built has not been laid out, and
    /// its RenderSize is still nothing.</summary>
    private static Size SizeOf(UIElement widget) =>
        widget is FrameworkElement { Width: var width, Height: var height } && double.IsFinite(width) && double.IsFinite(height)
            ? new Size(width, height)
            : widget.RenderSize;

    private void RemoveAdorners()
    {
        var layer = AdornerLayer.GetAdornerLayer(Surface);
        foreach (var adorner in _adorners.Values)
            layer?.Remove(adorner);
        _adorners.Clear();

        foreach (var highlight in _highlights) layer?.Remove(highlight);
        _highlights.Clear();

        if (_setBox is not null) layer?.Remove(_setBox);
        _setBox = null;
        if (_band is not null) layer?.Remove(_band);
        _band = null;
        _bandFrom = null;
    }

    /// <summary>
    /// A press: on a widget, the owner hears it first and says what is chosen, and the drag then takes every widget
    /// chosen with this one, or this one alone; on an empty spot, a rectangle to choose with, once the pointer has gone
    /// some way — and let go where it was pressed, a rectangle that caught nothing.
    /// </summary>
    private void OnSurfaceMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_editing) return;

        var toggle = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var child = FindWidgetUnder(e.OriginalSource as DependencyObject);

        if (child is null)
        {
            _bandFrom = e.GetPosition(Surface);
            _bandAdds = toggle;
        }
        else
        {
            WidgetPressed?.Invoke(child, toggle);

            // A press with Ctrl that let go of the widget moves nothing.
            IReadOnlyList<UIElement> moving = _selection.Contains(child) ? _selection : toggle ? [] : [child];
            _dragged = [.. moving.Select(widget => (widget, new Point(GetLeft(widget), GetTop(widget))))];
            _pressed = toggle ? null : child;
        }

        _pressedAt = e.GetPosition(Surface);
        _moved = false;
        Surface.CaptureMouse();
        e.Handled = true;
    }

    /// <summary>Nothing moves until the pointer has gone as far as Windows calls a drag, so a click never shifts a
    /// widget a pixel. Then every widget pressed takes the same step, held inside as one — past the edge of a screen
    /// they would just be hidden.</summary>
    private void OnSurfaceMouseMove(object sender, MouseEventArgs e)
    {
        if (_bandFrom is null && _dragged.Count == 0) return;

        var pointer = e.GetPosition(Surface);
        _moved |= Math.Abs(pointer.X - _pressedAt.X) >= SystemParameters.MinimumHorizontalDragDistance
                  || Math.Abs(pointer.Y - _pressedAt.Y) >= SystemParameters.MinimumVerticalDragDistance;
        if (!_moved) return;

        if (_bandFrom is { } corner)
        {
            if (_band is null && AdornerLayer.GetAdornerLayer(Surface) is { } layer)
            {
                _band = new BoxAdorner(Surface, _selectionAccent, filled: true);
                layer.Add(_band);
            }
            if (_band is not null) _band.Box = new Rect(corner, pointer);
            return;
        }

        var by = EditGeometry.MoveAll([.. _dragged.Select(d => new Rect(d.From, SizeOf(d.Widget)))],
            pointer - _pressedAt, Limit);
        foreach (var (widget, from) in _dragged)
        {
            Canvas.SetLeft(widget, from.X + by.X);
            Canvas.SetTop(widget, from.Y + by.Y);
        }
        ShowSetBox();
    }

    private void OnSurfaceMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        // Every press in edit mode takes the mouse, a Ctrl press that let go of its widget included; a handle's drag
        // takes it to the handle, and is not this.
        if (!Surface.IsMouseCaptured) return;

        var (dragged, pressed, moved, band, onEmpty) = (_dragged, _pressed, _moved, _band, _bandFrom is not null);
        var adds = _bandAdds;
        _dragged = [];
        _pressed = null;
        _bandFrom = null;
        _band = null;
        Surface.ReleaseMouseCapture();

        if (band is not null)
        {
            AdornerLayer.GetAdornerLayer(Surface)?.Remove(band);
            var widgets = Surface.Children.Cast<UIElement>().Where(w => w.Visibility == Visibility.Visible).ToList();
            var caught = EditGeometry.Touching([.. widgets.Select(BoxOf)], band.Box);
            WidgetsBanded?.Invoke([.. caught.Select(i => widgets[i])], adds);
            return;
        }

        // A click on an empty spot is a rectangle that caught nothing.
        if (onEmpty)
        {
            WidgetsBanded?.Invoke([], adds);
            return;
        }

        foreach (var (widget, from) in dragged)
            if (GetLeft(widget) != from.X || GetTop(widget) != from.Y)
                WidgetMoved?.Invoke(widget, GetLeft(widget), GetTop(widget));

        if (!moved && pressed is not null) WidgetClicked?.Invoke(pressed);
    }

    private void OnSurfaceMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_editing) return;

        var child = FindWidgetUnder(e.OriginalSource as DependencyObject);
        if (child is null) return;

        WidgetRightClicked?.Invoke(child);
        e.Handled = true;
    }

    /// <summary>
    /// Wheel over a widget resizes it. Both dimensions scale by one factor, held at the ends of the range so the
    /// shape survives them: a widget keeps the shape it has — its kind's, or one the user chose with a handle. The
    /// corner handles are the precise method; this is the quick one.
    /// </summary>
    private void OnSurfaceMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_editing) return;

        var child = FindWidgetUnder(e.OriginalSource as DependencyObject);
        if (child is not FrameworkElement widget) return;

        var scale = e.Delta > 0 ? 1.08 : 1 / 1.08;
        var size = EditGeometry.Scale(new Size(widget.ActualWidth, widget.ActualHeight), scale, Limit);

        widget.Width = size.Width;
        widget.Height = size.Height;

        // Growing near an edge would push the widget out, so keep it inside as it changes size — and say so, or the
        // owner keeps the old position and the widget comes back over the edge the next time it is placed.
        var from = new Point(GetLeft(widget), GetTop(widget));
        var at = EditGeometry.ClampPosition(from, size, Limit);
        if (at != from)
        {
            Canvas.SetLeft(widget, at.X);
            Canvas.SetTop(widget, at.Y);
            WidgetMoved?.Invoke(widget, at.X, at.Y);
        }

        WidgetResized?.Invoke(widget, size.Width, size.Height);
        e.Handled = true;
    }

    /// <summary>Adds a widget that came from another surface, clamped into this one (surfaces differ in size, so the
    /// old position may not exist here).</summary>
    public void AdoptWidget(UIElement widget, double x, double y)
    {
        Surface.Children.Add(widget);

        var at = EditGeometry.ClampPosition(new Point(x, y), widget.RenderSize, Limit);
        Canvas.SetLeft(widget, at.X);
        Canvas.SetTop(widget, at.Y);

        RefreshEditModeAdorners();
    }

    public void ReleaseWidget(UIElement widget)
    {
        Surface.Children.Remove(widget);
        _selection.Remove(widget);
        RefreshEditModeAdorners();
    }

    /// <summary>
    /// Re-syncs the outlines with the current children — dashed on each, solid with handles on the selected one.
    /// Adorners are per element, so a widget added or rebuilt needs its own. One that is still right is kept and
    /// only measured again: a refresh usually means a widget changed size, and while a handle is being pulled it
    /// is asked for at every step — making that handle again would drop it from under the pointer.
    /// </summary>
    public void RefreshEditModeAdorners()
    {
        if (!_editing) return;
        var layer = AdornerLayer.GetAdornerLayer(Surface);
        if (layer is null) return;

        foreach (var (widget, adorner) in _adorners.ToList())
        {
            if (Surface.Children.Contains(widget) && adorner is SelectionAdorner == _selection.Contains(widget))
            {
                adorner.InvalidateMeasure();
                continue;
            }
            layer.Remove(adorner);
            _adorners.Remove(widget);
        }

        foreach (UIElement widget in Surface.Children)
        {
            if (_adorners.ContainsKey(widget)) continue;
            Adorner adorner = _selection.Contains(widget) ? Selection(widget) : new EditModeAdorner(widget);
            layer.Add(adorner);
            _adorners[widget] = adorner;
        }

        ShowSetBox();
    }

    /// <summary>Walks up from whatever was hit to the direct child of the canvas — the widget as a whole,
    /// not the gauge/text inside it.</summary>
    private UIElement? FindWidgetUnder(DependencyObject? hit)
    {
        while (hit is not null && hit != Surface)
        {
            if (VisualTreeHelper.GetParent(hit) == Surface) return hit as UIElement;
            hit = VisualTreeHelper.GetParent(hit);
        }
        return null;
    }

    /// <summary>Canvas.Left/Top are NaN until set; treat that as 0 so arithmetic stays sane.</summary>
    private static double GetLeft(UIElement e) => double.IsNaN(Canvas.GetLeft(e)) ? 0 : Canvas.GetLeft(e);
    private static double GetTop(UIElement e) => double.IsNaN(Canvas.GetTop(e)) ? 0 : Canvas.GetTop(e);
}
