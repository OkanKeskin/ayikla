using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Ayikla.Core.Analysis;

namespace Ayikla.App.Controls;

/// <summary>
/// Büyük önizlemede kameranın odak noktası çerçevesi (Aşama 23). Görüntüyle aynı boyutta katman olarak durur; çerçeve
/// analizde ölçülen pencerenin aynısıdır (kenara yaslanır). Izgaradan tahmin edilen nokta kesik çizgiyle çizilir.
/// </summary>
public sealed class FocusFrame : Control
{
    public static readonly StyledProperty<FocusAnalysis?> CameraFocusProperty =
        AvaloniaProperty.Register<FocusFrame, FocusAnalysis?>(nameof(CameraFocus));

    /// <summary>Sabit çizgi kalınlığı (görüntü pikselinde): %100 görünümünde ince çizgi için; null = uzun kenara göre.</summary>
    public static readonly StyledProperty<double?> FixedStrokeProperty =
        AvaloniaProperty.Register<FocusFrame, double?>(nameof(FixedStroke));

    private static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#4C8DFF"));

    static FocusFrame() => AffectsRender<FocusFrame>(CameraFocusProperty, FixedStrokeProperty);

    public FocusFrame() => IsHitTestVisible = false;

    public double? FixedStroke
    {
        get => GetValue(FixedStrokeProperty);
        set => SetValue(FixedStrokeProperty, value);
    }

    public FocusAnalysis? CameraFocus
    {
        get => GetValue(CameraFocusProperty);
        set => SetValue(CameraFocusProperty, value);
    }

    /// <summary>Çerçeve: kenarı uzun kenarın <see cref="FocusAnalysis.Size"/> katı, noktada ortalı, görüntü içinde.</summary>
    public static Rect Area(Size image, FocusAnalysis focus)
    {
        ArgumentNullException.ThrowIfNull(focus);
        var side = Math.Min(focus.Size * Math.Max(image.Width, image.Height), Math.Min(image.Width, image.Height));
        var x = Math.Clamp((focus.X * image.Width) - (side / 2), 0, image.Width - side);
        var y = Math.Clamp((focus.Y * image.Height) - (side / 2), 0, image.Height - side);
        return new Rect(x, y, side, side);
    }

    /// <summary>Çizgi kalınlığı görüntü pikselinde: sığdır görünümünde küçültülen büyük karede de seçilsin (uzun kenarın 1/300'ü).</summary>
    public static double StrokeFor(Size image, double? fixedStroke = null) =>
        fixedStroke ?? Math.Max(2, Math.Max(image.Width, image.Height) / 300);

    public override void Render(DrawingContext context)
    {
        if (CameraFocus is not { } focus || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        var size = Bounds.Size;
        var stroke = StrokeFor(size, FixedStroke);
        var pen = new Pen(Accent, stroke, focus.Approximate ? new DashStyle([3, 2], 0) : null);
        context.DrawRectangle(null, pen, Area(size, focus).Deflate(stroke / 2));
    }
}
