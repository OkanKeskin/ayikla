using Ayikla.Core.Analysis;
using Ayikla.Imaging.Analysis;
using OpenCvSharp;
using static Ayikla.Imaging.Tests.Analysis.SyntheticFaces;

namespace Ayikla.Imaging.Tests.Analysis;

public class EyeStateAnalyzerTests
{
    private readonly EyeStateAnalyzer _analyzer = new();

    /// <summary>Göz genişliği yüz genişliğinin %20'si: 200 / 400 / 800 px yüz → 40 / 80 / 160 px göz.</summary>
    public static TheoryData<int> FaceWidths => new() { 200, 400, 800 };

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
        return _analyzer.Analyze(canvas, candidate);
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
            Assert.True(eye.BlobAspect >= EyeStateAnalyzer.OpenBlobAspect, $"blob {eye.BlobAspect:F2}");
        });
    }

    [Theory]
    [MemberData(nameof(FaceWidths))]
    public void Closed_eyes_score_low(int faceWidth)
    {
        var result = Measure(faceWidth, EyeState.Closed);

        Assert.True(result.Openness <= 0.25, $"açıklık {result.Openness:F2}");
        Assert.All(result.Eyes, eye => Assert.True(eye.BlobAspect < EyeStateAnalyzer.OpenBlobAspect, $"blob {eye.BlobAspect:F2}"));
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
        Assert.True(closed <= 0.25, $"kapalı {closed:F2}");
    }

    [Fact]
    public void Tiny_eye_region_does_not_throw()
    {
        using var canvas = Canvas(64, 64);
        var face = new FaceCandidate(new Rect(10, 10, 30, 40), new Rect(15, 20, 3, 2), new Rect(28, 20, 0, 0), 0.8);

        var result = _analyzer.Analyze(canvas, face);

        Assert.InRange(result.Openness, 0, 1);
    }
}
