using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using WorksThere.Core;

namespace WorksThere.App.Views;

/// <summary>
/// Shows a whole picture, or a part of it close up that can be dragged around. Two of them
/// with the same center show the same part, even when one picture has fewer pixels.
/// </summary>
public sealed class PictureView : Control
{
    public static readonly StyledProperty<Bitmap?> SourceProperty = AvaloniaProperty.Register<PictureView, Bitmap?>(nameof(Source));
    public static readonly StyledProperty<double> ZoomProperty = AvaloniaProperty.Register<PictureView, double>(nameof(Zoom), 1);

    /// <summary>The middle of the visible part, from 0 to 1 across and down.</summary>
    public static readonly StyledProperty<Point> CenterProperty =
        AvaloniaProperty.Register<PictureView, Point>(nameof(Center), new(0.5, 0.5), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    /// <summary>Quarter turns to the right. Only for a whole picture.</summary>
    public static readonly StyledProperty<Turn> TurnProperty = AvaloniaProperty.Register<PictureView, Turn>(nameof(Turn));

    private Point? _last;

    static PictureView()
    {
        AffectsRender<PictureView>(SourceProperty, ZoomProperty, CenterProperty, TurnProperty);
        ClipToBoundsProperty.OverrideDefaultValue<PictureView>(true);
    }

    public Bitmap? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public double Zoom { get => GetValue(ZoomProperty); set => SetValue(ZoomProperty, value); }
    public Turn Turn { get => GetValue(TurnProperty); set => SetValue(TurnProperty, value); }
    public Point Center { get => GetValue(CenterProperty); set => SetValue(CenterProperty, value); }

    /// <summary>The size the whole picture is drawn at, which can be larger than the control.</summary>
    private Size Drawn
    {
        get
        {
            var size = Source!.Size;
            var fit = Math.Min(Bounds.Width / size.Width, Bounds.Height / size.Height);
            return size * (Zoom > 1 ? fit * Zoom : Math.Min(fit, 1));
        }
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new(Bounds.Size)); // Makes every point draggable.
        if (Source is null || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;
        if (Turn != Turn.None)
        {
            RenderTurned(context, Source);
            return;
        }
        var drawn = Drawn;
        // The picture's edges never come inside the control unless it's smaller.
        double Offset(double room, double size, double center) =>
            size <= room ? (room - size) / 2 : Math.Clamp(room / 2 - size * center, room - size, 0);
        var place = new Rect(
            Offset(Bounds.Width, drawn.Width, Center.X), Offset(Bounds.Height, drawn.Height, Center.Y), drawn.Width, drawn.Height);
        using (context.PushRenderOptions(new() { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            context.DrawImage(Source, place);
    }

    private void RenderTurned(DrawingContext context, Bitmap source)
    {
        var size = source.Size;
        var (width, height) = Turn is Turn.Right or Turn.Left ? (size.Height, size.Width) : (size.Width, size.Height);
        var drawn = size * Math.Min(1, Math.Min(Bounds.Width / width, Bounds.Height / height));
        using (context.PushTransform(Matrix.CreateRotation(Turn.Degrees() * Math.PI / 180) * Matrix.CreateTranslation(Bounds.Width / 2, Bounds.Height / 2)))
        using (context.PushRenderOptions(new() { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            context.DrawImage(source, new Rect(-drawn.Width / 2, -drawn.Height / 2, drawn.Width, drawn.Height));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        _last = e.GetPosition(this);
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_last is not { } last || Source is null || Zoom <= 1)
            return;
        var now = e.GetPosition(this);
        var drawn = Drawn;
        Center = new(
            Math.Clamp(Center.X - (now.X - last.X) / drawn.Width, 0, 1),
            Math.Clamp(Center.Y - (now.Y - last.Y) / drawn.Height, 0, 1));
        _last = now;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _last = null;
    }
}
