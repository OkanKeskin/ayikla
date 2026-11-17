using Ayikla.Core.Analysis;
using Ayikla.Imaging.Analysis;
using OpenCvSharp;
using static Ayikla.Imaging.Tests.Analysis.SyntheticFaces;

namespace Ayikla.Imaging.Tests.Analysis;

public class EyeStateAnalyzerTests
{
    private readonly EyeStateAnalyzer _analyzer = new();


    /// <summary>
    /// Göz genişliği yüz genişliğinin %20'si: 300 / 400 / 800 px yüz → 60 / 80 / 160 px göz. Daha küçük göz ölçülmez
    /// (<see cref="EyeStateAnalyzer.MinEyePixels"/>, <see cref="Small_eyes_give_no_result"/>).
    /// </summary>
    public static TheoryData<int> FaceWidths => new() { 300, 400, 800 };

    /// <summary>Yüzü çizer, yüz bulucuyla bulur (analizör gerçekte bulucunun dikdörtgenlerini alır) ve gözü ölçer.</summary>
    private EyeResult Measure(int faceWidth, EyeState state, double blurSigma = 0, Scalar? skin = null)
    {
        using var canvas = Canvas(faceWidth * 2, (int)(faceWidth * 2.2));
        var face = new Rect(faceWidth / 2, faceWidth / 3, faceWidth, (int)(faceWidth * 1.3));
        Draw(canvas, face, state, skin);
        if (blurSigma > 0)
        {
            Cv2.GaussianBlur(canvas, canvas, new Size(0, 0), blurSigma);
        }

        var candidate = Assert.Single(new FaceRegionFinder().Find(canvas));
        var result = _analyzer.Analyze(canvas, candidate);
        Assert.NotNull(result);
        return result;
    }

    /// <summary>2048 tuvalde 400×520 yüz; kesitte gözler 80 px genişliğinde.</summary>
    private static readonly Rect BigFace = new(800, 300, 400, 520);

    [Fact]
    public void Eye_is_relocated_when_the_candidate_eye_rect_is_on_the_brow()
    {
        // Bileşen geçişi gerçek fotoğraflarda göz kutusunu kaşa, saça, gözlük çerçevesine koyabiliyor (Aşama 9 ölçümü):
        // göz yüz kesitinde yeniden bulunur.
        using var canvas = Canvas(2048, 1536);
        var (left, right) = Draw(canvas, BigFace, EyeState.Open);
        var browY = left.Y - (int)(0.11 * BigFace.Width);
        var onBrows = new FaceCandidate(BigFace, new Rect(left.X - 40, browY - 8, 80, 16), new Rect(right.X - 40, browY - 8, 80, 16), 0.8);

        var result = _analyzer.Analyze(canvas, onBrows);

        Assert.NotNull(result);
        Assert.True(result.Openness >= 0.6, $"açıklık {result.Openness:F2}");
    }

    [Fact]
    public void Closed_eyes_score_low_even_with_dark_lashes()
    {
        // Makyajlı kapalı göz: kalın, koyu kirpik çizgisi açık göz kadar yüksek görünür; göz akı ve yuvarlak iris yoktur.
        using var canvas = Canvas(2048, 1536);
        var (left, right) = Draw(canvas, BigFace, EyeState.Closed);
        foreach (var eye in new[] { left, right })
        {
            Cv2.Ellipse(canvas, eye, new Size((int)(0.10 * BigFace.Width), (int)(0.02 * BigFace.Width)), 0, 0, 180, new Scalar(20, 25, 35), BigFace.Width / 30, LineTypes.AntiAlias);
        }

        var result = _analyzer.Analyze(canvas, Assert.Single(new FaceRegionFinder().Find(canvas)));

        Assert.NotNull(result);
        Assert.True(result.Openness <= 0.2, $"açıklık {result.Openness:F2}");
    }

    [Fact]
    public void Mouth_is_not_taken_for_eyes()
    {
        // Gözler ve kaşlar görünmüyor (ör. elle kapatılmış): ağız ve burun göz çifti sayılmaz, sonuç yoktur.
        using var canvas = Canvas(2048, 1536);
        var (left, right) = Draw(canvas, BigFace, EyeState.Open);
        Cv2.Rectangle(canvas, new Rect(BigFace.X + 40, left.Y - 90, BigFace.Width - 80, 130), Skin, -1);
        var face = new FaceCandidate(BigFace, new Rect(left.X - 40, left.Y - 10, 80, 20), new Rect(right.X - 40, right.Y - 10, 80, 20), 0.8);

        Assert.Null(_analyzer.Analyze(canvas, face));
    }

    [Fact]
    public void Glasses_frame_is_not_taken_for_eyes()
    {
        using var canvas = Canvas(2048, 1536);
        var (left, right) = Draw(canvas, BigFace, EyeState.Open);
        var frame = new Scalar(30, 30, 35);
        var lens = new Size((int)(0.15 * BigFace.Width), (int)(0.08 * BigFace.Width));
        Cv2.Ellipse(canvas, left, lens, 0, 0, 360, frame, 3, LineTypes.AntiAlias);
        Cv2.Ellipse(canvas, right, lens, 0, 0, 360, frame, 3, LineTypes.AntiAlias);
        var face = new FaceCandidate(BigFace, new Rect(left.X - 60, left.Y - 32, 120, 64), new Rect(right.X - 60, right.Y - 32, 120, 64), 0.8);

        var result = _analyzer.Analyze(canvas, face);

        Assert.NotNull(result);
        Assert.True(result.Openness >= 0.6, $"açıklık {result.Openness:F2}");
    }

    [Fact]
    public void Nostrils_are_not_taken_for_eyes()
    {
        // Alttan çekimde burun delikleri geniş ve koyu, simetrik, arası ten; yüz kutusu boynu da alınca (yükseklik /
        // genişlik 1,8) arama bandına girer. En alttaki çift olarak gözlerin yerine seçilmemeli.
        using var canvas = Canvas(2048, 1536);
        var (left, right) = Draw(canvas, BigFace, EyeState.Open);
        var noseY = BigFace.Y + (int)(0.6 * BigFace.Height);
        var nostril = new Size((int)(0.045 * BigFace.Width), (int)(0.025 * BigFace.Width));
        foreach (var dx in new[] { -0.12, 0.12 })
        {
            Cv2.Ellipse(canvas, new Point(BigFace.X + (BigFace.Width / 2) + (int)(dx * BigFace.Width), noseY), nostril, 0, 0, 360, new Scalar(20, 25, 35), -1, LineTypes.AntiAlias);
        }

        var tall = new Rect(BigFace.X, BigFace.Y, BigFace.Width, (int)(1.8 * BigFace.Width));
        var face = new FaceCandidate(tall, new Rect(left.X - 40, left.Y - 10, 80, 20), new Rect(right.X - 40, right.Y - 10, 80, 20), 0.8);

        var result = _analyzer.Analyze(canvas, face);

        Assert.NotNull(result);
        Assert.True(result.Openness >= 0.6, $"açıklık {result.Openness:F2}");
    }

    [Fact]
    public void Tilted_face_eyes_are_found()
    {
        // Düğün setinde başı eğik yüzlerin ayna simetrisi yatay eksende −0,06…0,24 ölçülüyor, gözler bulunmuyordu (Aşama 10):
        // simetri göz çizgisine hizalanarak ölçülür.
        using var canvas = Canvas(2048, 1536);
        Draw(canvas, BigFace, EyeState.Open);
        var center = new Point2f(BigFace.X + (BigFace.Width / 2f), BigFace.Y + (BigFace.Height / 2f));
        using (var rotation = Cv2.GetRotationMatrix2D(center, 14, 1.0))
        {
            Cv2.WarpAffine(canvas, canvas, rotation, canvas.Size(), InterpolationFlags.Linear, BorderTypes.Replicate);
        }

        var bounds = new Rect(BigFace.X - 40, BigFace.Y - 20, BigFace.Width + 80, BigFace.Height + 40);
        var face = new FaceCandidate(bounds, new Rect(BigFace.X + 88, BigFace.Y + 208, 80, 20), new Rect(BigFace.X + 232, BigFace.Y + 208, 80, 20), 0.8);

        var result = _analyzer.Analyze(canvas, face);

        Assert.NotNull(result);
        Assert.True(result.Openness >= 0.6, $"açıklık {result.Openness:F2}");
    }

    [Fact]
    public void Small_eyes_give_no_result()
    {
        // Kaynakta 150 px yüz: göz ~30 px; bu çözünürlükte açık göz de kapalı gibi ölçülür (Commons grupları, Aşama 9).
        using var canvas = Canvas(400, 400);
        var face = new Rect(125, 100, 150, 195);
        var (left, right) = Draw(canvas, face, EyeState.Open);
        var candidate = new FaceCandidate(face, new Rect(left.X - 15, left.Y - 5, 30, 10), new Rect(right.X - 15, right.Y - 5, 30, 10), 0.8);

        Assert.Null(_analyzer.Analyze(canvas, candidate));
    }

    [Theory]
    [MemberData(nameof(FaceWidths))]
    public void Open_eyes_score_high(int faceWidth)
    {
        var result = Measure(faceWidth, EyeState.Open);

        Assert.True(result.Openness >= 0.6, $"açıklık {result.Openness:F2}");
        Assert.Equal(2, result.Eyes.Count);
        Assert.All(result.Eyes, eye =>
        {
            Assert.True(eye.ScleraRatio > 0.05, $"sklera {eye.ScleraRatio:F3}");
            Assert.True(eye.DarkBandRatio >= EyeStateAnalyzer.OpenOpening, $"açıklık yüksekliği {eye.DarkBandRatio:F2}");
        });
    }

    [Theory]
    [MemberData(nameof(FaceWidths))]
    public void Closed_eyes_score_low(int faceWidth)
    {
        var result = Measure(faceWidth, EyeState.Closed);

        Assert.True(result.Openness <= 0.2, $"açıklık {result.Openness:F2}");
        Assert.All(result.Eyes, eye => Assert.True(eye.DarkBandRatio < EyeStateAnalyzer.ClosedOpening, $"açıklık yüksekliği {eye.DarkBandRatio:F2}"));
    }

    [Theory]
    [MemberData(nameof(FaceWidths))]
    public void Half_closed_is_between_open_and_closed(int faceWidth)
    {
        var open = Measure(faceWidth, EyeState.Open).Openness;
        var half = Measure(faceWidth, EyeState.HalfClosed).Openness;
        var closed = Measure(faceWidth, EyeState.Closed).Openness;

        Assert.True(open > half && half > closed, $"açık {open:F2}, yarı {half:F2}, kapalı {closed:F2}");
    }

    [Theory]
    [MemberData(nameof(FaceWidths))]
    public void Ordering_survives_slight_blur(int faceWidth)
    {
        var open = Measure(faceWidth, EyeState.Open, blurSigma: 1).Openness;
        var closed = Measure(faceWidth, EyeState.Closed, blurSigma: 1).Openness;

        Assert.True(open > closed + 0.3, $"açık {open:F2}, kapalı {closed:F2}");
    }

    [Theory]
    [MemberData(nameof(FaceWidths))]
    public void Fair_skin_in_bright_light_is_not_mistaken_for_sclera(int faceWidth)
    {
        // Açık ten, parlak ışık: BGR (200, 220, 240) → S ≈ 42, V = 240; göz akı eşiğini (S < 50, V > 160) de geçer.
        var fair = new Scalar(200, 220, 240);

        var open = Measure(faceWidth, EyeState.Open, skin: fair).Openness;
        var closed = Measure(faceWidth, EyeState.Closed, skin: fair).Openness;

        Assert.True(open >= 0.6, $"açık {open:F2}");
        Assert.True(closed <= 0.2, $"kapalı {closed:F2}");
    }

    [Fact]
    public void Tiny_eye_region_does_not_throw()
    {
        using var canvas = Canvas(64, 64);
        var face = new FaceCandidate(new Rect(10, 10, 30, 40), new Rect(15, 20, 3, 2), new Rect(28, 20, 0, 0), 0.8);

        var result = _analyzer.Analyze(canvas, face);

        Assert.Null(result);
    }
}
