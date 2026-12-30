using System.Windows.Controls;
using System.Windows.Input;

namespace Aquila.Controls;

/// <summary>
/// A slider whose thumb comes to the mouse wherever it is pressed, and follows it until it is let go: WPF's own either
/// steps towards it or jumps there and stops. Its Background is what lies along the track and its Foreground what fills
/// the thumb, so a track can show the colours it goes through.
/// </summary>
public sealed class ColorSlider : Slider
{
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        CaptureMouse();
        Follow(e);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (IsMouseCaptured) Follow(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
    }

    // From the slider's own width, which the thumb's middle runs from end to end. The Track would answer from where the
    // thumb was last laid out, and taking the mouse brings a move of its own before there is time to lay it out again.
    private void Follow(MouseEventArgs e)
    {
        var value = Minimum + (Maximum - Minimum) * e.GetPosition(this).X / ActualWidth;
        Value = IsSnapToTickEnabled ? TickFrequency * Math.Round(value / TickFrequency) : value;
    }
}
