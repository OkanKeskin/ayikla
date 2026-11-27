using Avalonia;
using Ayikla.App.Controls;
using Ayikla.Core.Analysis;

namespace Ayikla.App.Tests;

/// <summary>Aşama 23: kameranın odak noktası çerçevesi görüntünün piksel alanında, analizdeki pencereyle aynı yerde.</summary>
public class FocusFrameTests
{
    [Fact]
    public void Frame_is_a_square_of_the_window_size_centred_on_the_point()
    {
        var area = FocusFrame.Area(new Size(6000, 4000), new FocusAnalysis(0.25, 0.5, 0.125, false, 10));

        Assert.Equal(new Rect(1125, 1625, 750, 750), area);
    }

    [Fact]
    public void Frame_stays_inside_the_image_like_the_measured_window()
    {
        var area = FocusFrame.Area(new Size(4000, 6000), new FocusAnalysis(0.98, 0.01, 0.2, true, 10));

        Assert.Equal(new Rect(2800, 0, 1200, 1200), area);
    }

    [Fact]
    public void Stroke_stays_visible_when_a_large_image_is_fitted_to_the_window()
    {
        Assert.Equal(20, FocusFrame.StrokeFor(new Size(6000, 4000)), 6);
        Assert.Equal(2, FocusFrame.StrokeFor(new Size(300, 200)), 6);
    }

    [Fact]
    public void Zoomed_view_uses_a_thin_fixed_stroke()
    {
        // Aşama 23 incelemesi: %100'de 6000 px karede çizgi ~20 px'ti, denetlenen pencerenin kenarını örtüyordu.
        Assert.Equal(3, FocusFrame.StrokeFor(new Size(6000, 4000), fixedStroke: 3), 6);
    }
}
