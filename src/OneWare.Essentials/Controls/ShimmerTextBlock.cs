using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;

namespace OneWare.Essentials.Controls;

/// <summary>
/// <see cref="TextBlock" /> with a soft highlight sweeping from left to right, for status texts of running work.
/// The text rests dimmed and brightens to its full <see cref="TextBlock.Foreground" /> under the highlight. It uses
/// the same clock and default cycle as <see cref="LogoLoader" />, so both move together. The highlight is an animated
/// brush of the compositor, so it keeps moving while the UI thread is busy and the text is not rendered again.
/// </summary>
public class ShimmerTextBlock : TextBlock
{
    public static readonly StyledProperty<TimeSpan> CycleDurationProperty =
        LogoLoader.CycleDurationProperty.AddOwner<ShimmerTextBlock>();

    private const double RestOpacity = 0.45;
    private const double HighlightHalfWidth = 36;

    private CompositionLinearGradientBrush? _brush;

    public TimeSpan CycleDuration
    {
        get => GetValue(CycleDurationProperty);
        set => SetValue(CycleDurationProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        if (_brush == null)
        {
            base.RenderTextLayout(context, origin);
            return;
        }

        // The property OpacityMask only takes brushes that don't change
        using (context.PushOpacityMask(_brush, new Rect(Bounds.Size)))
        {
            base.RenderTextLayout(context, origin);
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        StartAnimation();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        StopAnimation();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == CycleDurationProperty ||
            (change.Property == BoundsProperty && change.GetOldValue<Rect>().Width != change.GetNewValue<Rect>().Width))
            StartAnimation();
    }

    private void StartAnimation()
    {
        StopAnimation();
        if (Bounds.Width <= 0 || CycleDuration <= TimeSpan.Zero ||
            ElementComposition.GetElementVisual(this)?.Compositor is not { } compositor) return;

        var rest = Color.FromArgb((byte)(RestOpacity * 255), 0, 0, 0);
        _brush = compositor.CreateLinearGradientBrush();
        // The pad spread keeps the text dimmed outside the highlight
        _brush.GradientStops =
        [
            new GradientStop(rest, 0),
            new GradientStop(Colors.Black, 0.5),
            new GradientStop(rest, 1)
        ];
        _brush.StartAnimation(nameof(_brush.StartPoint), CreateSweep(compositor, -HighlightHalfWidth));
        _brush.StartAnimation(nameof(_brush.EndPoint), CreateSweep(compositor, HighlightHalfWidth));
        InvalidateVisual();
    }

    private void StopAnimation()
    {
        if (_brush == null) return;
        _brush = null;
        InvalidateVisual();
    }

    private CompositionAnimation CreateSweep(Compositor compositor, double offset)
    {
        // The highlight enters left of the text and leaves right of it, so each sweep starts and ends dimmed
        var from = -HighlightHalfWidth;
        var travel = Bounds.Width + 2 * HighlightHalfWidth;
        // Starts in the middle of the cycle to stay in step with LogoLoader
        var progress = AnimationFrameLoop.GetProgress(CycleDuration);
        var wrap = Math.Clamp((float)(1 - progress), 0.001f, 0.998f);

        var animation = compositor.CreateRelativePointKeyFrameAnimation();
        animation.Duration = CycleDuration;
        animation.IterationBehavior = AnimationIterationBehavior.Forever;
        var linear = new Avalonia.Animation.Easings.LinearEasing();
        animation.InsertKeyFrame(0, GetPoint(progress), linear);
        animation.InsertKeyFrame(wrap, GetPoint(1), linear);
        animation.InsertKeyFrame(wrap + 0.001f, GetPoint(0), linear);
        animation.InsertKeyFrame(1, GetPoint(progress), linear);
        return animation;

        RelativePoint GetPoint(double position)
        {
            return new RelativePoint(from + travel * position + offset, 0, RelativeUnit.Absolute);
        }
    }
}
