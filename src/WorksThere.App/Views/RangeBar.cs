using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;

namespace WorksThere.App.Views;

/// <summary>Two handles on a bar that mark the part to keep. The rest is dimmed.</summary>
public sealed class RangeBar : Control
{
    public const double HandleWidth = 12;
    private const double SmallestPart = 0.1;

    public static readonly StyledProperty<double> MaximumProperty = AvaloniaProperty.Register<RangeBar, double>(nameof(Maximum), 1);
    public static readonly StyledProperty<double> StartProperty =
        AvaloniaProperty.Register<RangeBar, double>(nameof(Start), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<double> EndProperty =
        AvaloniaProperty.Register<RangeBar, double>(nameof(End), 1, defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<IBrush?> HandleBrushProperty = AvaloniaProperty.Register<RangeBar, IBrush?>(nameof(HandleBrush));
    public static readonly StyledProperty<IBrush?> DimBrushProperty = AvaloniaProperty.Register<RangeBar, IBrush?>(nameof(DimBrush));

    private bool _movesEnd;
    private bool _dragging;

    static RangeBar()
    {
        AffectsRender<RangeBar>(MaximumProperty, StartProperty, EndProperty, HandleBrushProperty, DimBrushProperty);
        FocusableProperty.OverrideDefaultValue<RangeBar>(true);
    }

    public double Maximum { get => GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public double Start { get => GetValue(StartProperty); set => SetValue(StartProperty, value); }
    public double End { get => GetValue(EndProperty); set => SetValue(EndProperty, value); }
    public IBrush? HandleBrush { get => GetValue(HandleBrushProperty); set => SetValue(HandleBrushProperty, value); }
    public IBrush? DimBrush { get => GetValue(DimBrushProperty); set => SetValue(DimBrushProperty, value); }

    // The handles sit outside the part they mark, so there is room for them at both ends.
    private double Track => Math.Max(1, Bounds.Width - 2 * HandleWidth);
    private double ToX(double value) => HandleWidth + Track * Math.Clamp(value / Maximum, 0, 1);

    public override void Render(DrawingContext context)
    {
        var (height, start, end) = (Bounds.Height, ToX(Start), ToX(End));
        context.FillRectangle(Brushes.Transparent, new(Bounds.Size));
        if (DimBrush is { } dim)
        {
            context.FillRectangle(dim, new(HandleWidth, 0, Math.Max(0, start - HandleWidth), height));
            context.FillRectangle(dim, new(end, 0, Math.Max(0, Bounds.Width - HandleWidth - end), height));
        }
        if (HandleBrush is not { } brush)
            return;
        context.DrawRectangle(brush, null, new RoundedRect(new(start - HandleWidth, 0, HandleWidth, height), 5, 0, 0, 5));
        context.DrawRectangle(brush, null, new RoundedRect(new(end, 0, HandleWidth, height), 0, 5, 5, 0));
        context.FillRectangle(brush, new(start, 0, Math.Max(0, end - start), 3));
        context.FillRectangle(brush, new(start, height - 3, Math.Max(0, end - start), 3));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var x = e.GetPosition(this).X;
        _movesEnd = Math.Abs(x - ToX(End)) < Math.Abs(x - ToX(Start));
        _dragging = true;
        e.Pointer.Capture(this);
        MoveTo(x);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragging)
            MoveTo(e.GetPosition(this).X);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragging = false;
    }

    /// <summary>Arrows move the start, and with Shift the end.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var step = e.Key switch { Key.Left => -0.1, Key.Right => 0.1, _ => 0 };
        if (step == 0)
            return;
        _movesEnd = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        Set((_movesEnd ? End : Start) + step);
        e.Handled = true;
    }

    private void MoveTo(double x) => Set((x - HandleWidth) / Track * Maximum);

    private void Set(double value)
    {
        value = Math.Round(value, 1);
        if (_movesEnd)
            End = Math.Clamp(value, Math.Min(Start + SmallestPart, Maximum), Maximum);
        else
            Start = Math.Clamp(value, 0, Math.Max(0, End - SmallestPart));
    }
}
