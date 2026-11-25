using Ayikla.Core.Analysis;
using OpenCvSharp;

namespace Ayikla.Core.Tests.Analysis;

public class LoupeMathTests
{
    private static FrameAnalysis Frame(double[] cells, params FaceAnalysis[] faces) => new(
        new SharpnessResult(cells.Max(), cells, 6, null, 0, 0, BlurKind.Defocus),
        new ExposureResult(120, 0, 0, 0, 0, 0, new int[256], ExposureFlag.None),
        0,
        1000,
        500,
        faces);

    [Fact]
    public void Focus_point_is_the_largest_face_center()
    {
        var cells = new double[36];
        cells[0] = 900; // en keskin hücre sol üstte, ama yüz öncelikli
        var frame = Frame(cells, new FaceAnalysis(new Rect(100, 100, 40, 50), null), new FaceAnalysis(new Rect(600, 200, 200, 100), null));

        var (x, y) = LoupeMath.FocusPoint(frame);

        Assert.Equal(0.7, x, 6);
        Assert.Equal(0.5, y, 6);
    }

    [Fact]
    public void Focus_point_prefers_the_important_face()
    {
        // Aşama 15: önemli kişi seçiliyse %100 yakınlaştırma onun yüzüne gider, en büyük yüze değil.
        var cells = new double[36];
        var important = new FaceAnalysis(new Rect(100, 100, 40, 50), null);
        var frame = Frame(cells, important, new FaceAnalysis(new Rect(600, 200, 200, 100), null));

        var (x, y) = LoupeMath.FocusPoint(frame, f => ReferenceEquals(f, important));

        Assert.Equal(0.12, x, 6);
        Assert.Equal(0.25, y, 6);
    }

    [Fact]
    public void Focus_point_is_where_the_camera_focused_before_the_largest_face()
    {
        // Aşama 23: %100 yakınlaştırma "odak kontrolü" içindir; kameranın odaklandığı yer kural tabanlı yüzden güvenilir.
        var cells = new double[36];
        var frame = Frame(cells, new FaceAnalysis(new Rect(600, 200, 200, 100), null)) with
        {
            Focus = new FocusAnalysis(0.3, 0.4, 0.125, false, 20),
        };

        Assert.Equal((0.3, 0.4), LoupeMath.FocusPoint(frame));
    }

    [Fact]
    public void Important_face_still_comes_before_the_camera_focus()
    {
        var important = new FaceAnalysis(new Rect(100, 100, 40, 50), null);
        var frame = Frame(new double[36], important) with { Focus = new FocusAnalysis(0.8, 0.8, 0.125, false, 20) };

        var (x, y) = LoupeMath.FocusPoint(frame, f => ReferenceEquals(f, important));

        Assert.Equal(0.12, x, 6);
        Assert.Equal(0.25, y, 6);
    }

    [Fact]
    public void Approximate_camera_focus_does_not_override_a_found_face()
    {
        // Nikon DSLR ızgara tahmini kaba: bulunan yüz varsa ona gidilir; yüz yoksa tahmini nokta yine en keskin hücreden iyidir.
        var cells = new double[36];
        cells[0] = 900;
        var approximate = new FocusAnalysis(0.4, 0.6, 0.2, true, 20);

        Assert.Equal((0.7, 0.5), LoupeMath.FocusPoint(Frame(cells, new FaceAnalysis(new Rect(600, 200, 200, 100), null)) with { Focus = approximate }));
        Assert.Equal((0.4, 0.6), LoupeMath.FocusPoint(Frame(cells) with { Focus = approximate }));
    }

    [Fact]
    public void Closeups_show_the_camera_focus_then_faces_in_image_pixels()
    {
        // Aşama 23: yakın plan paneli (Narrative Select'teki gibi) yüzleri ve kameranın odağını büyük önizlemeyi
        // yakınlaştırmadan yan yana gösterir. Analiz karesi 1000×500, gösterilen önizleme 4000×2000 (×4).
        var small = new FaceAnalysis(new Rect(100, 100, 40, 50), null);
        var large = new FaceAnalysis(new Rect(600, 200, 100, 100), null);
        var frame = Frame(new double[36], small, large) with { Focus = new FocusAnalysis(0.5, 0.5, 0.125, false, 20) };

        var closeups = LoupeMath.Closeups(frame, 4000, 2000);

        Assert.Equal(["Kamera odağı", "Yüz 1", "Yüz 2"], closeups.Select(c => c.Label));
        Assert.Equal(new LoupeCloseup("Kamera odağı", 1750, 750, 500), closeups[0]);
        Assert.Equal(new LoupeCloseup("Yüz 1", 2320, 720, 560), closeups[1]); // büyük yüz önce, kenarı 1,4 kat
        Assert.Equal(new LoupeCloseup("Yüz 2", 340, 360, 280), closeups[2]);
    }

    [Fact]
    public void Closeups_put_the_important_face_first_and_skip_tiny_faces()
    {
        var important = new FaceAnalysis(new Rect(100, 100, 40, 50), null);
        var tiny = new FaceAnalysis(new Rect(900, 10, 8, 10), null);
        var frame = Frame(new double[36], new FaceAnalysis(new Rect(600, 200, 100, 100), null), important, tiny);

        var closeups = LoupeMath.Closeups(frame, 1000, 500, f => ReferenceEquals(f, important));

        Assert.Equal(2, closeups.Count);
        Assert.Equal((100 + 20) - 35, closeups[0].X); // önemli kişi önce (kenar 70)
    }

    [Fact]
    public void Closeup_crops_stay_inside_the_image()
    {
        var frame = Frame(new double[36], new FaceAnalysis(new Rect(960, 460, 40, 40), null)) with
        {
            Focus = new FocusAnalysis(0.99, 0.01, 0.2, true, 20),
        };

        var closeups = LoupeMath.Closeups(frame, 1000, 500);

        Assert.Equal("Kamera odağı (yaklaşık)", closeups[0].Label);
        Assert.All(closeups, c => Assert.True(c.X >= 0 && c.Y >= 0 && c.X + c.Size <= 1000 && c.Y + c.Size <= 500, c.ToString()));
    }

    [Fact]
    public void Focus_point_without_faces_is_the_sharpest_cell_center()
    {
        var cells = Enumerable.Repeat(10.0, 36).ToArray();
        cells[(2 * 6) + 4] = 500; // satır 2, sütun 4

        var (x, y) = LoupeMath.FocusPoint(Frame(cells));

        Assert.Equal(4.5 / 6, x, 6);
        Assert.Equal(2.5 / 6, y, 6);
    }

    [Fact]
    public void Heat_color_is_warm_at_the_top_and_cold_at_zero()
    {
        var hot = LoupeMath.HeatColor(1000, 1000);
        var cold = LoupeMath.HeatColor(0, 1000);

        Assert.True(hot.R > hot.B);
        Assert.True(cold.B > cold.R);
        Assert.Equal(115, hot.A); // %45 opak
        Assert.Equal(115, cold.A);
    }

    [Fact]
    public void Heat_color_with_zero_max_is_cold()
    {
        var color = LoupeMath.HeatColor(0, 0);

        Assert.True(color.B > color.R);
    }

    [Fact]
    public void Histogram_points_cover_all_bins_within_the_box()
    {
        var histogram = new int[256];
        histogram[0] = 10;
        histogram[128] = 5000;
        histogram[255] = 1;

        var points = LoupeMath.HistogramPoints(histogram, 256, 80);

        Assert.Equal(256, points.Count);
        Assert.All(points, p => Assert.InRange(p.Y, 0, 80));
        Assert.All(points, p => Assert.InRange(p.X, 0, 256));
        Assert.Equal(0, points[128].Y, 6); // en yüksek kutu tepeye
        Assert.Equal(80, points[1].Y, 6); // boş kutu tabanda
        Assert.True(points[0].Y < points[255].Y);
    }
}
