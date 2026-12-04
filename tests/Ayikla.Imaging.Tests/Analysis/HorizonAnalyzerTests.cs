using Ayikla.Imaging.Analysis;
using OpenCvSharp;

namespace Ayikla.Imaging.Tests.Analysis;

/// <summary>Aşama 32: eğik ufuk (klasik Canny + Hough doğruları).</summary>
public class HorizonAnalyzerTests
{
    private const int Width = 1024;
    private const int Height = 683;

    /// <summary>
    /// Aydınlık gökyüzü, karanlık deniz; aradaki ufuk merkezden geçer ve <paramref name="degrees"/> eğik (y aşağı:
    /// pozitif = sağa doğru alçalıyor). Hafif gürültü.
    /// </summary>
    private static Mat Seascape(double degrees, int seed = 1)
    {
        var image = new Mat(Height, Width, MatType.CV_8UC1, Scalar.All(200));
        var slope = Math.Tan(degrees * Math.PI / 180);
        Point At(int x) => new(x, (int)Math.Round((Height / 2.0) + ((x - (Width / 2.0)) * slope)));
        Cv2.FillPoly(image, [[At(-10), At(Width + 10), new Point(Width + 10, Height + 10), new Point(-10, Height + 10)]], Scalar.All(60));
        AddNoise(image, seed, 6);
        return image;
    }

    private static void AddNoise(Mat image, int seed, double sigma)
    {
        var random = new Random(seed);
        image.GetArray(out byte[] data);
        for (var i = 0; i < data.Length; i++)
        {
            var gaussian = Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
            data[i] = (byte)Math.Clamp(data[i] + (gaussian * sigma), 0, 255);
        }

        image.SetArray(data);
    }

    private static readonly HorizonAnalyzer Analyzer = new();

    [Theory]
    [InlineData(3.0)]
    [InlineData(-5.0)]
    [InlineData(1.5)]
    [InlineData(8.0)]
    public void Tilted_horizon_angle_is_measured(double degrees)
    {
        using var image = Seascape(degrees);

        var angle = Analyzer.Measure(image);

        Assert.NotNull(angle);
        Assert.InRange(angle.Value, degrees - 0.3, degrees + 0.3);
    }

    [Fact]
    public void Level_horizon_is_near_zero()
    {
        using var image = Seascape(0);

        Assert.InRange(Analyzer.Measure(image)!.Value, -0.3, 0.3);
    }

    [Fact]
    public void Frame_without_lines_has_no_horizon()
    {
        using var image = new Mat(Height, Width, MatType.CV_8UC1, Scalar.All(128));
        AddNoise(image, 3, 25); // yüksek ISO gibi

        Assert.Null(Analyzer.Measure(image));
    }

    [Fact]
    public void Steep_diagonal_is_not_a_horizon()
    {
        using var image = Seascape(30);

        Assert.Null(Analyzer.Measure(image));
    }

    [Fact]
    public void Lines_that_disagree_are_not_a_horizon()
    {
        // Perspektifte birbirine yaklaşan iki uzun kenar (−6° ve +6°): tek bir ufuk yok.
        using var image = new Mat(Height, Width, MatType.CV_8UC1, Scalar.All(180));
        var up = Math.Tan(-6 * Math.PI / 180);
        var down = Math.Tan(6 * Math.PI / 180);
        Cv2.Line(image, new Point(0, 200), new Point(Width, (int)(200 + (Width * down))), Scalar.All(30), 6);
        Cv2.Line(image, new Point(0, 500), new Point(Width, (int)(500 + (Width * up))), Scalar.All(30), 6);
        AddNoise(image, 4, 4);

        Assert.Null(Analyzer.Measure(image));
    }

    [Fact]
    public void Perspective_lane_lines_are_not_a_horizon()
    {
        // Gerçek setteki yanlış uyarı: atletizm pisti çizgileri (beyaz şerit, iki yanı aynı kırmızı zemin).
        using var image = new Mat(Height, Width, MatType.CV_8UC1, Scalar.All(120));
        for (var y = 80; y < Height; y += 110)
        {
            Cv2.Line(image, new Point(0, y), new Point(Width, y + (int)(Width * Math.Tan(-6.5 * Math.PI / 180))), Scalar.All(235), 5);
        }

        AddNoise(image, 5, 5);

        Assert.Null(Analyzer.Measure(image));
    }

    [Fact]
    public void Horizon_above_a_slanted_shoreline_wins()
    {
        // Gerçek setteki yanlış uyarı: düz deniz ufku (gökyüzü / deniz) ve altında eğik kıyı çizgisi (deniz / çakıl).
        using var image = new Mat(Height, Width, MatType.CV_8UC1, Scalar.All(215));
        Cv2.Rectangle(image, new Rect(0, 230, Width, Height), Scalar.All(95), -1);
        var slope = Math.Tan(-7.5 * Math.PI / 180);
        Point At(int x) => new(x, (int)Math.Round(470 + (x * slope)));
        Cv2.FillPoly(image, [[At(-10), At(Width + 10), new Point(Width + 10, Height + 10), new Point(-10, Height + 10)]], Scalar.All(170));
        AddNoise(image, 6, 5);

        var angle = Analyzer.Measure(image);

        Assert.NotNull(angle);
        Assert.InRange(angle.Value, -0.3, 0.3);
    }

    [Fact]
    public void Partly_hidden_level_horizon_above_a_slanted_shoreline_gives_no_tilt()
    {
        // Gerçek setteki yanlış uyarı (Gagra plajı): deniz ufku düz ama sağda dağın arkasında (kareyi yarı geçiyor), altında
        // kareyi baştan başa geçen eğik kıyı çizgisi. Kıyı çizgisi ufuk sayılmamalı.
        using var image = new Mat(Height, Width, MatType.CV_8UC1, Scalar.All(215));
        Cv2.Rectangle(image, new Rect(0, 230, Width, Height), Scalar.All(95), -1);
        Cv2.FillPoly(image, [[new Point(560, 230), new Point(700, 120), new Point(860, 90), new Point(Width + 10, 60), new Point(Width + 10, 236), new Point(560, 236)]], Scalar.All(55));
        var slope = Math.Tan(-7.5 * Math.PI / 180);
        Point At(int x) => new(x, (int)Math.Round(560 + (x * slope)));
        Cv2.FillPoly(image, [[At(-10), At(Width + 10), new Point(Width + 10, Height + 10), new Point(-10, Height + 10)]], Scalar.All(170));
        AddNoise(image, 7, 5);

        var angle = Analyzer.Measure(image);

        Assert.True(angle is null || Math.Abs(angle.Value) < 1, $"{angle}");
    }

    /// <summary>Kareyi baştan başa geçen, <paramref name="degrees"/> eğik dolu bant (iki kenarı da bölge sınırı).</summary>
    private static Point[] Band(double degrees, double top, double bottom)
    {
        var slope = Math.Tan(degrees * Math.PI / 180);
        int Y(double y0, int x) => (int)Math.Round(y0 + ((x - (Width / 2.0)) * slope));
        return [new(-10, Y(top, -10)), new(Width + 10, Y(top, Width + 10)), new(Width + 10, Y(bottom, Width + 10)), new(-10, Y(bottom, -10))];
    }

    [Fact]
    public void Converging_room_edges_are_not_a_horizon()
    {
        // Aşama 32 incelemesi: kamera düz, oda yandan çekilmiş; tavan / duvar kenarı +5°, duvar / zemin kenarı −5°.
        using var image = new Mat(Height, Width, MatType.CV_8UC1, Scalar.All(225));
        var ceiling = Math.Tan(5 * Math.PI / 180);
        var floor = Math.Tan(-5 * Math.PI / 180);
        Point Wall(double y0, double slope, int x) => new(x, (int)Math.Round(y0 + ((x - (Width / 2.0)) * slope)));
        Cv2.FillPoly(image, [[Wall(160, ceiling, -10), Wall(160, ceiling, Width + 10), Wall(520, floor, Width + 10), Wall(520, floor, -10)]], Scalar.All(150));
        Cv2.FillPoly(image, [[Wall(520, floor, -10), Wall(520, floor, Width + 10), new Point(Width + 10, Height + 10), new Point(-10, Height + 10)]], Scalar.All(70));
        AddNoise(image, 8, 5);

        Assert.Null(Analyzer.Measure(image));
    }

    [Fact]
    public void Upright_posts_overrule_a_slanted_edge()
    {
        // Masa örtüsü / sahne kenarı perspektifle 4° eğik görünüyor ama kapı kasaları ve direkler dik: kamera düz.
        using var image = new Mat(Height, Width, MatType.CV_8UC1, Scalar.All(60));
        Cv2.FillPoly(image, [Band(4, 380, Height + 40)], Scalar.All(220));
        foreach (var x in new[] { 150, 480, 820 })
        {
            Cv2.Rectangle(image, new Rect(x, 20, 26, 330), Scalar.All(170), -1);
        }

        AddNoise(image, 9, 5);

        Assert.Null(Analyzer.Measure(image));
    }

    [Fact]
    public void Tilted_posts_confirm_a_tilted_horizon()
    {
        // Gerçek eğik çekim: ufuk da direkler de aynı açıyla dönmüş.
        using var image = new Mat(Height, Width, MatType.CV_8UC1, Scalar.All(205));
        Cv2.FillPoly(image, [Band(4, 380, Height + 40)], Scalar.All(70));
        var tilt = 4 * Math.PI / 180;
        foreach (var x in new[] { 150, 480, 820 })
        {
            // Dik direğin 4° saat yönünde dönmüş hali: üst uç sağa kayar (y aşağı).
            Point At(double px, double py) => new((int)Math.Round(x + ((px - x) * Math.Cos(tilt)) - ((py - 360) * Math.Sin(tilt))), (int)Math.Round(360 + ((px - x) * Math.Sin(tilt)) + ((py - 360) * Math.Cos(tilt))));
            Cv2.FillPoly(image, [[At(x, 40), At(x + 26, 40), At(x + 26, 360), At(x, 360)]], Scalar.All(120));
        }

        AddNoise(image, 10, 5);

        var angle = Analyzer.Measure(image);

        Assert.NotNull(angle);
        Assert.InRange(angle.Value, 3.6, 4.4);
    }

    [Fact]
    public void Short_line_is_not_enough()
    {
        // Masa kenarı gibi kısa bir çizgi (genişliğin %20'si).
        using var image = new Mat(Height, Width, MatType.CV_8UC1, Scalar.All(180));
        Cv2.Line(image, new Point(400, 340), new Point(600, 352), Scalar.All(30), 6);

        Assert.Null(Analyzer.Measure(image));
    }
}

/// <summary>Süre ölçümü: diğer testlerle aynı anda koşmaz (tam takım yükünde ölçüm şişer).</summary>
[CollectionDefinition(nameof(TimingCollection), DisableParallelization = true)]
public sealed class TimingCollection;

[Collection(nameof(TimingCollection))]
public class HorizonAnalyzerTimingTests
{
    private const int Width = 1024;
    private const int Height = 683;
    private static readonly HorizonAnalyzer Analyzer = new();

    [Fact]
    public void Textured_frame_is_measured_quickly()
    {
        // Aşama 32 incelemesi: yaprak / kalabalık / çakıl gibi yoğun kenarlı karede Hough 200–300 ms sürüyordu.
        using var image = new Mat(Height, Width, MatType.CV_8UC1);
        image.GetArray(out byte[] data);
        var random = new Random(11);
        random.NextBytes(data);
        image.SetArray(data);
        Cv2.GaussianBlur(image, image, new Size(0, 0), 1.6);
        Cv2.Normalize(image, image, 0, 255, NormTypes.MinMax);
        Analyzer.Measure(image); // ısınma

        var times = Enumerable.Range(0, 5).Select(_ =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Analyzer.Measure(image);
            return watch.Elapsed.TotalMilliseconds;
        }).Order().ToList();

        Assert.True(times[2] < 40, $"ortanca {times[2]:0} ms");
    }
}
