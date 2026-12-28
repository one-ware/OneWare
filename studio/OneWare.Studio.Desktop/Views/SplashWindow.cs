using System;
using System.Numerics;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using OneWare.Core.Data;

namespace OneWare.Studio.Desktop.Views;

/// <summary>
///     Shown while the application starts: the product name and year on a calm dark card, with a field of squares that
///     picks up the square of the ONE WARE logo.
/// </summary>
public class SplashWindow : Window
{
    private const double CardWidth = 640;
    private const double CardHeight = 360;
    private const double ShadowMargin = 24;
    private const double ContentMargin = 40;
    private const double IndicatorWidth = 160;
    private static readonly Color BackgroundColor = Color.Parse("#141516");
    private static readonly Color BorderColor = Color.Parse("#2A2C2E");
    private static readonly Color ForegroundColor = Color.Parse("#F2F3F3");
    private static readonly Color MutedColor = Color.Parse("#8B9092");
    private static readonly Color AccentColor = Color.Parse("#00B8A5");

    // Paths from branding/logo-oneware.svg, cropped to the glyph bounds (35.6, 29.4, 368.2 x 52.6).
    private const double LogoOffsetX = -35.6;
    private const double LogoOffsetY = -29.4;
    private const double LogoWidth = 368.2;
    private const double LogoHeight = 52.6;

    private const string LogoWhitePath =
        "M180.7,51.5 h31.8 v8.4 h-31.8 Z " +
        "M212.5,29.4 L160.1,29.4 L160.1,42.6 L168.5,42.6 L168.5,37.7 L212.5,37.7 Z " +
        "M168.5,73.6 L168.5,68.7 L160.1,68.7 L160.1,82 L212.5,82 L212.5,73.6 Z " +
        "M160.1,48.1 h15.1 v15.1 h-15.1 Z " +
        "M35.6,29.4 v44.3 V82 h8.4 h35.7 H88 v-8.4 V37.8 v-8.4 Z M79.6,73.6 H43.9 V37.8 h35.7 Z " +
        "M142.1,82 L150.3,82 L150.3,29.4 L141.9,29.4 L141.9,69.3 L106.2,29.4 L97.9,29.4 L97.9,82 " +
        "L106.3,82 L106.3,41.9 L141.9,82 Z " +
        "M301.1,38.1l-11.8,35.1h-3.9l-10.3-29.9l-10.3,29.9h-3.9l-11.8-35.1h3.8L263,68.3l10.5-30.2h3.5l10.3,30.3" +
        "l10.3-30.3H301.1z " +
        "M328.8,63.9h-19.6l-4.2,9.4h-3.9l16-35.1h3.7l16,35.1H333L328.8,63.9z M327.5,60.8L319.1,42l-8.4,18.9H327.5z " +
        "M366.7,73.2l-8-11.3c-0.9,0.1-1.8,0.2-2.8,0.2h-9.4v11.1h-3.7V38.1h13.1c8.9,0,14.3,4.5,14.3,12" +
        "c0,5.5-2.9,9.4-8,11l8.6,12H366.7z M366.5,50.2c0-5.6-3.7-8.8-10.7-8.8h-9.3v17.6h9.3C362.8,58.9,366.5,55.7,366.5,50.2z " +
        "M403.8,70v3.2H379V38.1h24.1v3.2h-20.4v12.5h18.1V57h-18.1v13H403.8z";

    private const string LogoAccentPath = "M224.3,48.2 h15.1 v15.1 h-15.1 Z";

    private static readonly CornerRadius Radius = new(12);
    private readonly Border _card;
    private readonly Border _indicator;

    public SplashWindow()
    {
        Width = CardWidth + ShadowMargin * 2;
        Height = CardHeight + ShadowMargin * 2;
        CanResize = false;
        WindowDecorations = WindowDecorations.None;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Title = "OneWare Studio";
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];

        var logo = new Viewbox
        {
            Width = 168,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(ContentMargin),
            Child = new Canvas
            {
                Width = LogoWidth,
                Height = LogoHeight,
                Children =
                {
                    CreateLogoPath(LogoWhitePath, new SolidColorBrush(ForegroundColor)),
                    CreateLogoPath(LogoAccentPath, new SolidColorBrush(AccentColor))
                }
            }
        };

        var product = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            // The side bearing of the large letters is compensated, so they line up with the logo
            Margin = new Thickness(ContentMargin - 3, 0, 0, 62),
            Children =
            {
                CreateTitle("Studio", FontWeight.SemiBold, ForegroundColor),
                CreateTitle(Global.Version.Major.ToString(), FontWeight.Light, AccentColor, -18)
            }
        };

        var footer = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(ContentMargin, 0, ContentMargin, 28),
            Children =
            {
                CreateCaption("Starting\u2026", 0),
                CreateCaption($"Version {Global.Version.ToString(3)}", 1)
            }
        };

        var squares = new SquareField
        {
            Width = 360,
            Height = CardHeight - 72,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top
        };

        _indicator = new Border
        {
            Width = IndicatorWidth,
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0, AccentColor.R, AccentColor.G, AccentColor.B), 0),
                    new GradientStop(AccentColor, 0.5),
                    new GradientStop(Color.FromArgb(0, AccentColor.R, AccentColor.G, AccentColor.B), 1)
                }
            }
        };

        var progressTrack = new Border
        {
            Height = 2,
            VerticalAlignment = VerticalAlignment.Bottom,
            Background = new SolidColorBrush(ForegroundColor, 0.05),
            ClipToBounds = true,
            Child = _indicator
        };

        var outline = new Border
        {
            CornerRadius = Radius,
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(BorderColor),
            IsHitTestVisible = false
        };

        var clip = new Border
        {
            CornerRadius = Radius,
            ClipToBounds = true,
            Child = new Panel
            {
                Children = { squares, logo, product, footer, progressTrack, outline }
            }
        };

        _card = new Border
        {
            Margin = new Thickness(ShadowMargin),
            CornerRadius = Radius,
            Background = new SolidColorBrush(BackgroundColor),
            BoxShadow = new BoxShadows(new BoxShadow
            {
                OffsetY = 8,
                Blur = 24,
                Color = Color.FromArgb(0x60, 0, 0, 0)
            }),
            Child = clip
        };

        Content = _card;

        Opened += (_, _) => ApplyTransparencyFallback();
        _indicator.Loaded += (_, _) => StartIndicatorAnimation();
    }

    private void ApplyTransparencyFallback()
    {
        if (ActualTransparencyLevel != WindowTransparencyLevel.None) return;

        // Without a compositor the transparent margin would render as a solid frame.
        Width = CardWidth;
        Height = CardHeight;
        _card.Margin = default;
        _card.BoxShadow = default;
    }

    // Runs on the compositor so it keeps moving while initialization blocks the UI thread.
    private void StartIndicatorAnimation()
    {
        if (ElementComposition.GetElementVisual(_indicator) is not { } visual) return;

        var animation = visual.Compositor.CreateVector3KeyFrameAnimation();
        animation.Target = nameof(CompositionVisual.Offset);
        animation.InsertKeyFrame(0f, new Vector3(-(float)IndicatorWidth, 0, 0));
        animation.InsertKeyFrame(1f, new Vector3((float)CardWidth, 0, 0), new SineEaseInOut());
        animation.Duration = TimeSpan.FromMilliseconds(1600);
        animation.IterationBehavior = AnimationIterationBehavior.Forever;
        visual.StartAnimation(nameof(CompositionVisual.Offset), animation);
    }

    private static TextBlock CreateTitle(string text, FontWeight weight, Color color, double topMargin = 0)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = 60,
            Margin = new Thickness(0, topMargin, 0, 0),
            LetterSpacing = -1.5,
            FontWeight = weight,
            Foreground = new SolidColorBrush(color)
        };
    }

    private static TextBlock CreateCaption(string text, int column)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = 12,
            Foreground = new SolidColorBrush(MutedColor),
            [Grid.ColumnProperty] = column
        };
    }

    private static Path CreateLogoPath(string data, IBrush fill)
    {
        return new Path
        {
            Data = Geometry.Parse(data),
            Fill = fill,
            [Canvas.LeftProperty] = LogoOffsetX,
            [Canvas.TopProperty] = LogoOffsetY
        };
    }

    /// <summary>
    ///     Squares on a regular grid that get larger and brighter towards the upper right corner.
    /// </summary>
    private sealed class SquareField : Control
    {
        private const double CellSize = 24;
        private const double MaxSquareSize = 15;

        public override void Render(DrawingContext context)
        {
            var size = Bounds.Size;
            var columns = (int)(size.Width / CellSize);
            var rows = (int)(size.Height / CellSize);

            for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
            {
                // Distance to the upper right corner, bent by two waves so the edge does not look like a plain circle
                var x = (columns - 1 - column) / (double)columns;
                var y = row / (double)rows;
                var wave = 0.10 * Math.Sin(column * 0.9 + row * 0.35) + 0.07 * Math.Cos(row * 1.1 - column * 0.4);
                var strength = Math.Clamp(1.05 - Math.Sqrt(x * x + y * y * 0.9) + wave, 0, 1);
                if (strength < 0.06) continue;

                var side = 2 + (MaxSquareSize - 2) * strength;
                var brush = new SolidColorBrush(AccentColor, 0.08 + 0.82 * strength * strength);
                var center = new Point(size.Width - (columns - column - 0.5) * CellSize, (row + 0.5) * CellSize);
                context.FillRectangle(brush, new Rect(center.X - side / 2, center.Y - side / 2, side, side));
            }
        }
    }
}
