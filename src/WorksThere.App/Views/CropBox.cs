using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using WorksThere.Core;

namespace WorksThere.App.Views;

/// <summary>
/// A picture with a frame around the part to keep. The frame moves by dragging it and resizes
/// by dragging a corner. It keeps its shape and stays inside the picture.
/// </summary>
public sealed class CropBox : Control
{
    private const double Reach = 16; // How close to a corner still counts as the corner.
    private const double Smallest = 0.1;

    public static readonly StyledProperty<Bitmap?> SourceProperty = AvaloniaProperty.Register<CropBox, Bitmap?>(nameof(Source));
    public static readonly StyledProperty<PictureShape?> ShapeProperty = AvaloniaProperty.Register<CropBox, PictureShape?>(nameof(Shape));
    public static readonly StyledProperty<CropPlace?> PlaceProperty =
        AvaloniaProperty.Register<CropBox, CropPlace?>(nameof(Place), defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Whether to show only the part inside the frame, as the result.</summary>
    public static readonly StyledProperty<bool> ShowsResultProperty = AvaloniaProperty.Register<CropBox, bool>(nameof(ShowsResult));
    public static readonly StyledProperty<IBrush?> FrameBrushProperty = AvaloniaProperty.Register<CropBox, IBrush?>(nameof(FrameBrush));

    private static readonly IBrush Dim = new SolidColorBrush(Colors.Black, 0.6);
    private static readonly Cursor Moves = new(StandardCursorType.SizeAll);
    private static readonly Cursor Falls = new(StandardCursorType.TopLeftCorner);
    private static readonly Cursor Rises = new(StandardCursorType.TopRightCorner);

    private Point? _grabbed; // Where in the frame it was grabbed to move it.
    private (bool Right, bool Bottom)? _corner;
    private Point _anchor; // The corner across, which stays put.

    static CropBox()
    {
        AffectsRender<CropBox>(SourceProperty, ShapeProperty, PlaceProperty, ShowsResultProperty, FrameBrushProperty);
        FocusableProperty.OverrideDefaultValue<CropBox>(true);
    }

    public Bitmap? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public PictureShape? Shape { get => GetValue(ShapeProperty); set => SetValue(ShapeProperty, value); }
    public CropPlace? Place { get => GetValue(PlaceProperty); set => SetValue(PlaceProperty, value); }
    public bool ShowsResult { get => GetValue(ShowsResultProperty); set => SetValue(ShowsResultProperty, value); }
    public IBrush? FrameBrush { get => GetValue(FrameBrushProperty); set => SetValue(FrameBrushProperty, value); }

    /// <summary>Where a picture of this size is drawn: as large as fits, in the middle.</summary>
    private Rect Fit(Size size)
    {
        var scale = Math.Min(Bounds.Width / size.Width, Bounds.Height / size.Height);
        return new Rect(Bounds.Size).CenterRect(new Rect(size * scale));
    }

    private Rect Area(Size size, CropPlace? place)
    {
        var (x, y, width, height) = Shape!.CropArea(size.Width, size.Height, place);
        return new(x, y, width, height);
    }

    /// <summary>The whole picture, and the frame on it.</summary>
    public (Rect Picture, Rect Frame) Layout()
    {
        var picture = Fit(Source!.Size);
        return (picture, Area(picture.Size, Place).Translate(picture.Position));
    }

    private bool IsReady => Source is not null && Shape is not null && Bounds.Width > 0 && Bounds.Height > 0;

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new(Bounds.Size));
        if (!IsReady)
            return;
        using var smooth = context.PushRenderOptions(new() { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality });
        if (ShowsResult)
        {
            var part = Area(Source!.Size, Place);
            context.DrawImage(Source, part, Fit(part.Size));
            return;
        }

        var (picture, frame) = Layout();
        context.DrawImage(Source!, picture);
        context.DrawGeometry(Dim, null, new GeometryGroup
        {
            FillRule = FillRule.EvenOdd, // Everything but the frame.
            Children = { new RectangleGeometry(picture), new RectangleGeometry(frame) },
        });

        // White inside the color, so the frame shows on any picture.
        context.DrawRectangle(new Pen(FrameBrush, 2), frame);
        context.DrawRectangle(new Pen(Brushes.White), frame.Deflate(1.5));
        foreach (var corner in new[] { frame.TopLeft, frame.TopRight, frame.BottomLeft, frame.BottomRight })
            context.DrawRectangle(Brushes.White, new Pen(FrameBrush, 2), new Rect(corner.X - 6, corner.Y - 6, 12, 12), 3, 3);
    }

    private static (bool Right, bool Bottom)? CornerAt(Point point, Rect frame)
    {
        var (right, bottom) = (point.X > frame.Center.X, point.Y > frame.Center.Y);
        var corner = new Point(right ? frame.Right : frame.X, bottom ? frame.Bottom : frame.Y);
        return Math.Abs(point.X - corner.X) <= Reach && Math.Abs(point.Y - corner.Y) <= Reach ? (right, bottom) : null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsReady || ShowsResult)
            return;
        var point = e.GetPosition(this);
        var (_, frame) = Layout();
        if (CornerAt(point, frame) is { } corner)
        {
            _corner = corner;
            _anchor = new(corner.Right ? frame.X : frame.Right, corner.Bottom ? frame.Y : frame.Bottom);
        }
        else if (frame.Contains(point))
        {
            _grabbed = point - frame.Center;
        }
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!IsReady || ShowsResult)
            return;
        var point = e.GetPosition(this);
        if (_corner is { } corner)
            Resize(point, corner);
        else if (_grabbed is { } grabbed)
            MoveTo(point - grabbed);
        else
            Cursor = CornerAt(point, Layout().Frame) is { } near ? near.Right == near.Bottom ? Falls : Rises
                : Layout().Frame.Contains(point) ? Moves : Cursor.Default;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        (_corner, _grabbed) = (null, null);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var step = e.Key switch
        {
            Key.Left => new Point(-4, 0),
            Key.Right => new Point(4, 0),
            Key.Up => new Point(0, -4),
            Key.Down => new Point(0, 4),
            _ => default,
        };
        if (step == default || !IsReady || ShowsResult)
            return;
        MoveTo(Layout().Frame.Center + step);
        e.Handled = true;
    }

    private void MoveTo(Point center)
    {
        var (picture, frame) = Layout();
        Set(picture, new Rect(
            Math.Clamp(center.X - frame.Width / 2, picture.X, Math.Max(picture.X, picture.Right - frame.Width)),
            Math.Clamp(center.Y - frame.Height / 2, picture.Y, Math.Max(picture.Y, picture.Bottom - frame.Height)),
            frame.Width, frame.Height), (Place ?? new()).Scale);
    }

    private void Resize(Point point, (bool Right, bool Bottom) corner)
    {
        var picture = Fit(Source!.Size);
        var largest = Area(picture.Size, new()).Size;
        // How far the corner is from the one across, and how much room there is on that side.
        var (across, down) = (corner.Right ? point.X - _anchor.X : _anchor.X - point.X, corner.Bottom ? point.Y - _anchor.Y : _anchor.Y - point.Y);
        var (wide, high) = (corner.Right ? picture.Right - _anchor.X : _anchor.X - picture.X, corner.Bottom ? picture.Bottom - _anchor.Y : _anchor.Y - picture.Y);
        var most = Math.Min(1, Math.Min(wide / largest.Width, high / largest.Height));
        var scale = Math.Clamp(Math.Max(across / largest.Width, down / largest.Height), Math.Min(Smallest, most), most);
        var size = largest * scale;
        Set(picture, new Rect(
            corner.Right ? _anchor.X : _anchor.X - size.Width, corner.Bottom ? _anchor.Y : _anchor.Y - size.Height, size.Width, size.Height), scale);
    }

    private void Set(Rect picture, Rect frame, double scale) => Place = new(
        (frame.Center.X - picture.X) / picture.Width, (frame.Center.Y - picture.Y) / picture.Height, scale);
}
