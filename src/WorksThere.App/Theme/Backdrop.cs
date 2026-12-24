using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace WorksThere.App.Theme;

/// <summary>The picture a theme has behind the window.</summary>
public enum Art
{
    None,
    NightSky,
    Trees,
    Scanlines,
    LowSun,
    RuledPaper,
    Dots,
    Grid,
}

/// <summary>Fills a page with the window's color and the theme's picture. Its content goes on top.</summary>
public sealed class Backdrop : Decorator
{
    public static readonly StyledProperty<IBrush?> BackgroundProperty = Border.BackgroundProperty.AddOwner<Backdrop>();
    public static readonly StyledProperty<Art> ArtProperty = AvaloniaProperty.Register<Backdrop, Art>(nameof(Art));

    /// <summary>The colors of the picture, back to front.</summary>
    public static readonly StyledProperty<IReadOnlyList<IBrush>?> PaintProperty =
        AvaloniaProperty.Register<Backdrop, IReadOnlyList<IBrush>?>(nameof(Paint));

    private static readonly (double X, double Y, double Radius)[] Stars =
    [
        (835, 575, 2), (734, 515, 2), (693, 481, 1), (771, 608, 1.3), (835, 500, 1), (769, 490, 2), (792, 523, 1.3), (829, 588, 1.3),
        (678, 523, 1), (719, 493, 1.3), (654, 513, 1), (857, 496, 2), (794, 506, 2), (747, 532, 1), (712, 587, 1.3), (642, 548, 2),
        (705, 581, 1.3), (741, 567, 1), (620, 531, 1.3), (600, 585, 1), (626, 576, 1), (849, 515, 1), (610, 540, 1.3),
        (815, 508, 1.3), (903, 480, 1.3), (660, 530, 1), (14, 388, 1.3), (8, 135, 2), (14, 602, 1.3), (8, 562, 1), (8, 636, 2),
        (952, 600, 1), (14, 480, 1), (8, 457, 1.3), (14, 145, 2), (584, 198, 1.3), (14, 92, 1.3), (8, 326, 1.3), (584, 670, 2),
        (14, 324, 1), (584, 85, 2), (8, 462, 2), (14, 215, 1), (584, 567, 1.3), (8, 424, 2), (584, 654, 1),
    ];

    private static readonly Geometry Moon = Geometry.Parse("M838 470a62 62 0 1 0 52 92a50 50 0 0 1-52-92Z");

    // 960 wide and 200 high.
    private static readonly Geometry FarTrees = Geometry.Parse("M0 200V120L18 87H13L32 46L51 87H46L64 120L82 74H77L96 18L115 74H110L128 120L146 88H141L160 50L179 88H174L192 120L210 83H205L224 38L243 83H238L256 120L274 87H269L288 47L307 87H302L320 120L338 76H333L352 23L371 76H366L384 120L402 78H397L416 26L435 78H430L448 120L466 77H461L480 24L499 77H494L512 120L530 72H525L544 13L563 72H558L576 120L594 80H589L608 30L627 80H622L640 120L658 84H653L672 41L691 84H686L704 120L722 88H717L736 48L755 88H750L768 120L786 76H781L800 23L819 76H814L832 120L850 90H845L864 53L883 90H878L896 120L914 80H909L928 30L947 80H942L960 120V200Z");
    private static readonly Geometry NearTrees = Geometry.Parse("M0 200V165L13 139H10L24 108L38 139H35L48 165L61 138H58L72 106L86 138H83L96 165L109 138H106L120 106L134 138H131L144 165L157 130H154L168 88L182 130H179L192 165L205 136H202L216 101L230 136H227L240 165L253 132H250L264 92L278 132H275L288 165L301 134H298L312 95L326 134H323L336 165L349 135H346L360 98L374 135H371L384 165L397 140H394L408 109L422 140H419L432 165L445 136H442L456 101L470 136H467L480 165L493 129H490L504 84L518 129H515L528 165L541 129H538L552 86L566 129H563L576 165L589 126H586L600 79L614 126H611L624 165L637 130H634L648 88L662 130H659L672 165L685 125H682L696 77L710 125H707L720 165L733 128H730L744 83L758 128H755L768 165L781 126H778L792 79L806 126H803L816 165L829 133H826L840 94L854 133H851L864 165L877 140H874L888 109L902 140H899L912 165L925 140H922L936 110L950 140H947L960 165V200Z");
    private static readonly IBrush StarBrush = new SolidColorBrush(Color.Parse("#7683BD"));

    static Backdrop() => AffectsRender<Backdrop>(BackgroundProperty, ArtProperty, PaintProperty);

    public IBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public Art Art { get => GetValue(ArtProperty); set => SetValue(ArtProperty, value); }
    public IReadOnlyList<IBrush>? Paint { get => GetValue(PaintProperty); set => SetValue(PaintProperty, value); }

    public override void Render(DrawingContext context)
    {
        var (width, height) = (Bounds.Width, Bounds.Height);
        if (width <= 0 || height <= 0)
            return;
        context.FillRectangle(Background ?? Brushes.Transparent, new(Bounds.Size));
        if (Paint is not { Count: > 0 } paint)
            return;
        using var _ = context.PushClip(new Rect(Bounds.Size));
        switch (Art)
        {
            case Art.NightSky:
                // Drawn for 960 by 680. It fills the window and keeps its shape.
                var scale = Math.Max(width / 960, height / 680);
                using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation((width - 960 * scale) / 2, (height - 680 * scale) / 2)))
                {
                    foreach (var (x, y, radius) in Stars)
                        context.DrawEllipse(StarBrush, null, new Point(x, y), radius, radius);
                    context.DrawGeometry(paint[0], null, Moon);
                }
                break;
            case Art.Trees:
                using (context.PushTransform(Matrix.CreateScale(width / 960, 210 / 200.0) * Matrix.CreateTranslation(0, height - 210)))
                {
                    context.DrawGeometry(paint[0], null, FarTrees);
                    context.DrawGeometry(paint[^1], null, NearTrees);
                }
                break;
            case Art.LowSun:
                context.DrawEllipse(paint[0], null, new Point(width - 170, height), 128, 128);
                break;
            case Art.RuledPaper:
                for (var y = 27.0; y < height; y += 28)
                    context.FillRectangle(paint[0], new(0, y, width, 1));
                context.FillRectangle(paint[^1], new(11, 0, 1, height));
                break;
            case Art.Dots:
                for (var x = 22.0; x < width + 7; x += 44)
                {
                    for (var y = 22.0; y < height + 7; y += 44)
                        context.DrawEllipse(paint[0], null, new Point(x, y), 7, 7);
                }
                break;
            case Art.Grid:
                for (var x = 0.0; x < width; x += 24)
                    context.FillRectangle(paint[0], new(x, 0, 1, height));
                for (var y = 0.0; y < height; y += 24)
                    context.FillRectangle(paint[0], new(0, y, width, 1));
                break;
            case Art.Scanlines:
                for (var y = 0.0; y < height; y += 4)
                    context.FillRectangle(paint[0], new(0, y, width, 1));
                break;
        }
    }
}
