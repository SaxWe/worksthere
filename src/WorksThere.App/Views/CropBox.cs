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
/// by dragging a corner. It keeps its shape, unless that is free, and then the edges can be dragged
/// too. It stays inside the picture.
/// </summary>
public sealed class CropBox : Control
{
    private const double Reach = 16; // How close to a corner or edge still counts as it.
    private const double SmallestSide = 24; // Of a free frame, as shown.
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

    private static readonly Cursor Widens = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor Heightens = new(StandardCursorType.SizeNorthSouth);

    private Point? _grabbed; // Where in the frame it was grabbed to move it.
    private (int X, int Y)? _handle; // The dragged corner or edge: -1 is left or top, 1 is right or bottom, 0 is neither.
    private Rect _held; // The frame when the handle was grabbed.
    private Point _off; // How far from the handle it was grabbed.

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
        foreach (var handle in Shape!.IsFree ? [.. Corners, .. Edges] : Corners)
        {
            var at = PlaceOf(handle, frame);
            context.DrawRectangle(Brushes.White, new Pen(FrameBrush, 2), new Rect(at.X - 6, at.Y - 6, 12, 12), 3, 3);
        }
    }

    private static readonly (int X, int Y)[] Corners = [(-1, -1), (1, -1), (-1, 1), (1, 1)];
    private static readonly (int X, int Y)[] Edges = [(-1, 0), (1, 0), (0, -1), (0, 1)];

    private static Point PlaceOf((int X, int Y) handle, Rect frame) =>
        new(frame.Center.X + handle.X * frame.Width / 2, frame.Center.Y + handle.Y * frame.Height / 2);

    private (int X, int Y)? HandleAt(Point point, Rect frame)
    {
        if (!frame.Inflate(Reach).Contains(point))
            return null;
        // Leaves the middle of a small frame free, to move it by.
        static int Side(double at, double low, double high)
        {
            var inside = Math.Min(Reach, (high - low) / 3);
            return at <= low + inside ? -1 : at >= high - inside ? 1 : 0;
        }
        var handle = (X: Side(point.X, frame.X, frame.Right), Y: Side(point.Y, frame.Y, frame.Bottom));
        return (Shape!.IsFree ? handle != (0, 0) : handle is { X: not 0, Y: not 0 }) ? handle : null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsReady || ShowsResult)
            return;
        var point = e.GetPosition(this);
        var (_, frame) = Layout();
        if (HandleAt(point, frame) is { } handle)
            (_handle, _held, _off) = (handle, frame, point - PlaceOf(handle, frame));
        else if (frame.Contains(point))
            _grabbed = point - frame.Center;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!IsReady || ShowsResult)
            return;
        var point = e.GetPosition(this);
        if (_handle is { } handle)
            Resize(point - _off, handle, _held);
        else if (_grabbed is { } grabbed)
            MoveTo(point - grabbed);
        else
            Cursor = HandleAt(point, Layout().Frame) switch
            {
                (_, 0) => Widens,
                (0, _) => Heightens,
                { } near => near.X == near.Y ? Falls : Rises,
                null => Layout().Frame.Contains(point) ? Moves : Cursor.Default,
            };
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        (_handle, _grabbed) = (null, null);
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
        var frame = Layout().Frame;
        // With Shift the right or bottom edge moves instead.
        if (Shape!.IsFree && e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            Resize(frame.BottomRight + step, (step.X != 0 ? 1 : 0, step.Y != 0 ? 1 : 0), frame);
        else
            MoveTo(frame.Center + step);
        e.Handled = true;
    }

    private void MoveTo(Point center)
    {
        var (picture, frame) = Layout();
        Set(picture, new Rect(
            Math.Clamp(center.X - frame.Width / 2, picture.X, Math.Max(picture.X, picture.Right - frame.Width)),
            Math.Clamp(center.Y - frame.Height / 2, picture.Y, Math.Max(picture.Y, picture.Bottom - frame.Height)),
            frame.Width, frame.Height), (Place ?? new()).For(Shape!).Scale);
    }

    private void Resize(Point point, (int X, int Y) handle, Rect from)
    {
        var picture = Fit(Source!.Size);
        if (Shape!.IsFree)
        {
            var (left, right) = Stretch(handle.X, point.X, from.X, from.Right, picture.X, picture.Right);
            var (top, bottom) = Stretch(handle.Y, point.Y, from.Y, from.Bottom, picture.Y, picture.Bottom);
            Set(picture, new Rect(left, top, right - left, bottom - top), 1);
            return;
        }
        var (toRight, toBottom) = (handle.X > 0, handle.Y > 0);
        var anchor = PlaceOf((-handle.X, -handle.Y), from); // The corner across, which stays put.
        var largest = Area(picture.Size, new()).Size;
        // How far the corner is from the one across, and how much room there is on that side.
        var (across, down) = (toRight ? point.X - anchor.X : anchor.X - point.X, toBottom ? point.Y - anchor.Y : anchor.Y - point.Y);
        var (wide, high) = (toRight ? picture.Right - anchor.X : anchor.X - picture.X, toBottom ? picture.Bottom - anchor.Y : anchor.Y - picture.Y);
        var most = Math.Min(1, Math.Min(wide / largest.Width, high / largest.Height));
        var scale = Math.Clamp(Math.Max(across / largest.Width, down / largest.Height), Math.Min(Smallest, most), most);
        var size = largest * scale;
        Set(picture, new Rect(
            toRight ? anchor.X : anchor.X - size.Width, toBottom ? anchor.Y : anchor.Y - size.Height, size.Width, size.Height), scale);
    }

    /// <summary>Moves one end of a line to a point. The other end stays, and the line keeps some length and its limits.</summary>
    private static (double Low, double High) Stretch(int end, double to, double low, double high, double least, double most)
    {
        var length = Math.Min(SmallestSide, high - low);
        return end switch
        {
            < 0 => (Math.Clamp(to, least, Math.Max(least, high - length)), high),
            > 0 => (low, Math.Clamp(to, Math.Min(most, low + length), most)),
            _ => (low, high),
        };
    }

    /// <param name="scale">The size of a frame that keeps its shape. A free one is measured here.</param>
    private void Set(Rect picture, Rect frame, double scale)
    {
        var (x, y) = ((frame.Center.X - picture.X) / picture.Width, (frame.Center.Y - picture.Y) / picture.Height);
        Place = Shape!.IsFree
            ? new(x, y, Math.Min(1, frame.Width / picture.Width), Math.Min(1, frame.Height / picture.Height))
            : new(x, y, scale);
    }
}
