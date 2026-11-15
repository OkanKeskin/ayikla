using System.Diagnostics;
using Ayikla.Imaging.Analysis;
using OpenCvSharp;
using static Ayikla.Imaging.Tests.Analysis.SyntheticFaces;

namespace Ayikla.Imaging.Tests.Analysis;

/// <summary>
/// Göz çifti önce yüz bulma (Aşama 8, bulgu F7): ten bölgesi boyun, gövde ya da ten renkli arka planla tek parça olduğunda
/// bileşen şekil filtreleri yüzü reddeder; yüz göz çiftinden ve yüz yapısından bulunur.
/// </summary>
public class EyePairFaceFinderTests
{
    private readonly FaceRegionFinder _finder = new();

    private static bool Contains(Rect r, Point p) => p.X >= r.Left && p.X <= r.Right && p.Y >= r.Top && p.Y <= r.Bottom;

    private static Point Mid((Point Left, Point Right) eyes) => new((eyes.Left.X + eyes.Right.X) / 2, (eyes.Left.Y + eyes.Right.Y) / 2);

    /// <summary>Yüz, aynı ten renginde boyun ve alt kenara kadar inen gövde: tek ten bileşeni.</summary>
    private static (Point Left, Point Right) FaceWithNeckAndBody(Mat canvas, EyeState eyes)
    {
        var drawn = Draw(canvas, new Rect(400, 150, 180, 230), eyes);
        Cv2.Rectangle(canvas, new Rect(450, 370, 80, 120), Skin, -1);
        Cv2.Rectangle(canvas, new Rect(300, 480, 380, 288), Skin, -1);
        return drawn;
    }

    [Fact]
    public void Face_merged_with_neck_and_body_is_found()
    {
        using var canvas = Canvas();
        var eyes = FaceWithNeckAndBody(canvas, EyeState.Open);

        var found = Assert.Single(_finder.Find(canvas));

        Assert.True(Contains(found.Bounds, Mid(eyes)), $"{found.Bounds} ∌ {Mid(eyes)}");
    }

    [Fact]
    public void Face_on_skin_coloured_wall_is_found()
    {
        using var canvas = new Mat(768, 1024, MatType.CV_8UC3, new Scalar(110, 140, 190));
        var eyes = Draw(canvas, new Rect(420, 200, 180, 230), EyeState.Open);

        var found = Assert.Single(_finder.Find(canvas));

        Assert.True(Contains(found.Bounds, Mid(eyes)), $"{found.Bounds} ∌ {Mid(eyes)}");
    }

    [Fact]
    public void Closed_eyes_face_merged_with_neck_is_found()
    {
        using var canvas = Canvas();
        var eyes = FaceWithNeckAndBody(canvas, EyeState.Closed);

        var found = Assert.Single(_finder.Find(canvas));

        Assert.True(Contains(found.Bounds, Mid(eyes)), $"{found.Bounds} ∌ {Mid(eyes)}");
    }

    [Fact]
    public void Eye_pair_inside_a_found_face_is_not_a_second_face()
    {
        // Yakın planda yüzün içindeki küçük bir yüz deseni (burun delikleri, desen, yansıma) göz çifti geçişinde ayrı yüz
        // olur ve kendi göz analizini alırdı (kapalı sayılabilir). Bulunmuş yüzün içinde kalan aday eklenmez.
        using var canvas = Canvas();
        var big = new Rect(300, 100, 400, 520);
        Draw(canvas, big, EyeState.Open);
        Draw(canvas, new Rect(470, 112, 60, 78), EyeState.Open);

        var found = Assert.Single(_finder.Find(canvas));

        Assert.True(found.Bounds.Width > 300, $"{found.Bounds}");
    }

    [Fact]
    public void Skin_coloured_texture_is_not_a_face()
    {
        // Ten renkli dokulu yüzey (ahşap, boya, kalabalık): rastgele koyu yatay lekeler göz çifti gibi eşleşebilir.
        using var canvas = new Mat(768, 1024, MatType.CV_8UC3, Skin);
        var random = new Random(7);
        for (var i = 0; i < 400; i++)
        {
            var width = random.Next(4, 15);
            var center = new Point(random.Next(20, 1004), random.Next(20, 748));
            Cv2.Ellipse(canvas, center, new Size(width / 2, Math.Max(1, width / 4)), 0, 0, 360, new Scalar(40, 50, 70), -1, LineTypes.AntiAlias);
        }

        Assert.Empty(_finder.Find(canvas));
    }

    [Fact]
    public void Eye_pair_without_mouth_is_not_a_face()
    {
        // İki koyu leke ve ten, ama ağız ve burun yok: yüz yapısı eksik.
        using var canvas = Canvas();
        var face = new Rect(400, 200, 200, 260);
        Cv2.Ellipse(canvas, new Point(500, 330), new Size(100, 130), 0, 0, 360, Skin, -1, LineTypes.AntiAlias);
        Cv2.Rectangle(canvas, new Rect(460, 440, 80, 200), Skin, -1);
        var eyeY = face.Y + (int)(0.42 * face.Height);
        DrawEye(canvas, new Point(face.X + (int)(0.32 * face.Width), eyeY), face.Width, EyeState.Open);
        DrawEye(canvas, new Point(face.X + (int)(0.68 * face.Width), eyeY), face.Width, EyeState.Open);

        Assert.Empty(_finder.Find(canvas));
    }

    [Fact]
    public void Pairing_is_bounded_on_dense_texture()
    {
        // Leke sayısının karesiyle büyüyen eşleştirme sınırlı kalmalı (en büyük lekeler tutulur).
        using (var warm = new Mat(120, 160, MatType.CV_8UC3, Skin))
        {
            _finder.Find(warm);
        }

        using var canvas = new Mat(768, 1024, MatType.CV_8UC3, Skin);
        var random = new Random(11);
        for (var i = 0; i < 5000; i++)
        {
            Cv2.Circle(canvas, new Point(random.Next(2, 1022), random.Next(2, 766)), random.Next(1, 3), new Scalar(40, 50, 70), -1);
        }

        var watch = Stopwatch.StartNew();
        _finder.Find(canvas);
        watch.Stop();

        Assert.True(watch.ElapsedMilliseconds < 500, $"{watch.ElapsedMilliseconds} ms");
    }
}
