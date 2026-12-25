using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Toc.App.Controls;

/// <summary>Curseur de table de mixage : un repère marque la valeur neutre, la partie jaune montre l'écart. Double-clic : retour au neutre.</summary>
public sealed class Fader : RangeBase
{
    public static readonly DependencyProperty NeutralProperty = DependencyProperty.Register(nameof(Neutral), typeof(double), typeof(Fader),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StepProperty = DependencyProperty.Register(nameof(Step), typeof(double), typeof(Fader), new PropertyMetadata(1d));

    public double Neutral { get => (double)GetValue(NeutralProperty); set => SetValue(NeutralProperty, value); }
    public double Step { get => (double)GetValue(StepProperty); set => SetValue(StepProperty, value); }

    const double Pad = 8;

    static Fader()
    {
        FocusableProperty.OverrideMetadata(typeof(Fader), new FrameworkPropertyMetadata(true));
        FocusVisualStyleProperty.OverrideMetadata(typeof(Fader), new FrameworkPropertyMetadata(null));
        ValueProperty.OverrideMetadata(typeof(Fader), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
        MinimumProperty.OverrideMetadata(typeof(Fader), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
        MaximumProperty.OverrideMetadata(typeof(Fader), new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));
    }

    public Fader()
    {
        Height = 28;
        Cursor = Cursors.Hand;
        IsEnabledChanged += (_, _) => InvalidateVisual();
    }

    // L'échelle est déformée pour que la valeur neutre tombe à un endroit lisible (×1 entre ×0,1 et ×20).
    double ToX(double v)
    {
        double w = Math.Max(ActualWidth - 2 * Pad, 1), min = Minimum, max = Maximum, n = Math.Clamp(Neutral, min, max);
        double at = NeutralAt;
        if (v <= n) return Pad + (n > min ? (v - min) / (n - min) * at * w : 0);
        return Pad + (at + (v - n) / (max - n) * (1 - at)) * w;
    }

    double FromX(double x)
    {
        double w = Math.Max(ActualWidth - 2 * Pad, 1), t = Math.Clamp((x - Pad) / w, 0, 1), min = Minimum, max = Maximum, n = Math.Clamp(Neutral, min, max), at = NeutralAt;
        if (Math.Abs(x - ToX(n)) < 5) return n; // cran sur la valeur neutre
        return t <= at && at > 0 ? min + t / at * (n - min) : n + (t - at) / (1 - at) * (max - n);
    }

    double NeutralAt => Neutral <= Minimum ? 0 : Neutral >= Maximum ? 1 : Math.Clamp((Neutral - Minimum) / (Maximum - Minimum), 0.25, 0.75);

    protected override void OnRender(DrawingContext d)
    {
        double y = Math.Round(ActualHeight / 2), x = ToX(Value), n = ToX(Neutral);
        d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        d.PushOpacity(IsEnabled ? 1 : 0.4);
        d.DrawRoundedRectangle(Ui.Deep, Ui.Pen(Ui.LineStrong, 1), new Rect(Pad, y - 2.5, Math.Max(ActualWidth - 2 * Pad, 1), 5), 2.5, 2.5);
        if (Math.Abs(x - n) > 1) d.DrawRectangle(Ui.Accent, null, new Rect(Math.Min(x, n), y - 2, Math.Abs(x - n), 4));
        d.DrawRectangle(Ui.Muted, null, new Rect(Math.Round(n) - 0.75, y - 8, 1.5, 16));
        bool moved = Value != Neutral;
        d.DrawRoundedRectangle(moved ? Ui.Accent : Ui.Paper, IsKeyboardFocused ? Ui.Pen(Ui.Accent, 3) : Ui.Pen(Ui.Ink, 2), new Rect(x - 5.5, y - 10, 11, 20), 2.5, 2.5);
        d.DrawLine(Ui.Pen(Ui.Dark, 1.5), new Point(x, y - 4.5), new Point(x, y + 4.5));
        d.Pop();
    }

    void Drag(MouseEventArgs e)
    {
        double v = FromX(e.GetPosition(this).X);
        SetCurrentValue(ValueProperty, Math.Clamp(Math.Round(v / Step) * Step, Minimum, Maximum));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        e.Handled = true;
        if (e.ClickCount == 2) { SetCurrentValue(ValueProperty, Neutral); return; }
        CaptureMouse();
        Drag(e);
    }

    protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) Drag(e); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        double? to = e.Key switch
        {
            Key.Left or Key.Down => Value - Step,
            Key.Right or Key.Up => Value + Step,
            Key.PageDown => Value - Step * 5,
            Key.PageUp => Value + Step * 5,
            Key.Home => Minimum,
            Key.End => Maximum,
            Key.Delete or Key.Back => Neutral,
            _ => null,
        };
        if (to is null) return;
        SetCurrentValue(ValueProperty, Math.Clamp(to.Value, Minimum, Maximum));
        e.Handled = true;
    }
}
