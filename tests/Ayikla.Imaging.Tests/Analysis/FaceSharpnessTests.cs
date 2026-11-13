using Ayikla.Core.Imaging;
using Ayikla.Imaging.Analysis;
using Ayikla.Imaging.Preview;
using OpenCvSharp;
using static Ayikla.Imaging.Tests.TestImages;

namespace Ayikla.Imaging.Tests.Analysis;

/// <summary>Aşama 7.1: yüz bölgesinin ölçek normalize keskinliği (tam çözünürlükten, 256 px genişliğe ölçeklenmiş).</summary>
public class FaceSharpnessTests
{
    private readonly SharpnessAnalyzer _analyzer = new();

    [Fact]
    public void Face_sharpness_is_scale_normalized()
    {
        using var large = Texture(900, 1170);
        using var small = large.Resize(new Size(300, 390), 0, 0, InterpolationFlags.Area);

        var a = _analyzer.FaceSharpness(large, new Rect(0, 0, 900, 1170))!.Value;
        var b = _analyzer.FaceSharpness(small, new Rect(0, 0, 300, 390))!.Value;

        // Küçük kopya önce 900→300, sonra 300→256 iki kez ölçeklenir (ek yumuşama): ölçülen 0,79.
        Assert.InRange(b / a, 0.75, 1.25);
    }

    [Fact]
    public void Face_sharpness_ignores_exposure()
    {
        // Karanlık kare: aynı yüz %60 parlaklıkta. Ham Laplacian varyansı ~%36'ya düşerdi; normalize skor değişmez.
        using var face = Texture(600, 780);
        using var dark = new Mat();
        face.ConvertTo(dark, -1, 0.6);

        var a = _analyzer.FaceSharpness(face, new Rect(0, 0, 600, 780))!.Value;
        var b = _analyzer.FaceSharpness(dark, new Rect(0, 0, 600, 780))!.Value;

        Assert.InRange(b / a, 0.9, 1.1);
    }

    [Fact]
    public void Face_sharpness_drops_with_blur()
    {
        using var sharp = Texture(600, 780);
        var scores = new[] { 0.0, 1, 2, 4 }.Select(sigma =>
        {
            using var blurred = GaussianBlurred(sharp, sigma);
            return _analyzer.FaceSharpness(blurred, new Rect(0, 0, 600, 780))!.Value;
        }).ToList();

        for (var i = 1; i < scores.Count; i++)
        {
            Assert.True(scores[i] < scores[i - 1], string.Join(" > ", scores.Select(s => s.ToString("F0"))));
        }
    }

    [Fact]
    public void Tiny_face_gives_null()
    {
        using var image = Texture(800, 600);

        Assert.Null(_analyzer.FaceSharpness(image, new Rect(100, 100, 100, 130)));
        Assert.NotNull(_analyzer.FaceSharpness(image, new Rect(100, 100, 128, 166)));
    }

    [Fact]
    public void Largest_face_is_used()
    {
        // Büyük yüz özne, küçük yüz arka plandaki kişi: yalnız büyük yüzün bulanıklığı skoru değiştirir.
        var big = new Rect(300, 300, 500, 650);
        var small = new Rect(1400, 500, 300, 390);

        var both = Score(blur: null);
        var bigBlurred = Score(blur: big);
        var smallBlurred = Score(blur: small);

        Assert.True(bigBlurred < 0.5 * both, $"büyük bulanık {bigBlurred:F0}, ikisi keskin {both:F0}");
        Assert.InRange(smallBlurred / both, 0.9, 1.1);

        double Score(Rect? blur)
        {
            using var canvas = SyntheticFaces.Canvas(2048, 1536);
            foreach (var face in new[] { big, small })
            {
                SyntheticFaces.Draw(canvas, face, EyeState.Open);
                Beard(canvas, face, seed: face.X);
            }

            if (blur is { } region)
            {
                using var roi = new Mat(canvas, region);
                Cv2.GaussianBlur(roi, roi, new Size(0, 0), 4);
            }

            Cv2.ImEncode(".jpg", canvas, out var jpeg, new ImageEncodingParam(ImwriteFlags.JpegQuality, 95));
            var frame = FrameAnalyzer.CreateDefault()
                .Analyze(new PreviewImage(jpeg, 2048, 1536, PreviewSource.JpegFile), ExifOrientation.Normal)
                .Analysis;
            Assert.Equal(2, frame.Faces.Count);
            return frame.Sharpness.FaceScore!.Value;
        }
    }

    /// <summary>Yüzün alt üçte birine sakal gibi koyu noktalar (keskinliği ölçülecek doku; göz onayı üst yarıya bakar).</summary>
    private static void Beard(Mat canvas, Rect face, int seed)
    {
        var random = new Random(seed);
        for (var i = 0; i < 500; i++)
        {
            var x = face.X + (int)(face.Width * (0.3 + (0.4 * random.NextDouble())));
            var y = face.Y + (int)(face.Height * (0.62 + (0.25 * random.NextDouble())));
            Cv2.Circle(canvas, new Point(x, y), random.Next(1, 3), new Scalar(40, 55, 80), -1);
        }
    }
}
