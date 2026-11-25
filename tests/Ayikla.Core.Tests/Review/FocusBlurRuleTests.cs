using Ayikla.Core.Analysis;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

/// <summary>
/// Aşama 23: kameranın odaklandığı yer bulanıksa kare skoru (en keskin hücreler, çoğu zaman arka plan) bunu göstermez.
/// Odak noktası keskinliğinin kendi z-skoru, yüz kuralı gibi ayrıca değerlendirilir; kişi ya da mekândan bağımsızdır.
/// </summary>
public class FocusBlurRuleTests
{
    private static readonly DateTime Start = new(2026, 11, 25, 14, 0, 0);

    private readonly ThresholdEngine _engine = new();

    private static PhotoMetrics Frame(int i, double? focus, double sharpness = 500, double? face = null) =>
        new($"f{i:D3}.JPG", Start.AddSeconds(i), sharpness, BlurKind.Defocus, 120, 0, 0, ExposureFlag.None, FaceSharpness: face, FocusSharpness: focus);

    /// <summary>30 kare: kare keskinliği aynı, odak noktası keskinliği 400 · e^(±0,25).</summary>
    private static List<PhotoMetrics> Segment() =>
        Enumerable.Range(0, 30).Select(i => Frame(i, 400 * Math.Exp(((i % 11) - 5) * 0.05))).ToList();

    private Finding? BlurOf(List<PhotoMetrics> set, string path, Sensitivity sensitivity = Sensitivity.Medium) =>
        _engine.Evaluate(set, CullSettings.Default with { Blurry = new CategorySettings(true, sensitivity) })
            .FirstOrDefault(v => v.Path == path)?.Findings.FirstOrDefault(f => f.Reason == CullReason.Blurry);

    [Fact]
    public void Soft_focus_point_with_sharp_background_is_blurry()
    {
        var set = Segment();
        set.Add(Frame(999, 100));

        var finding = BlurOf(set, "f999.JPG");

        Assert.NotNull(finding);
        Assert.Equal(100, finding.RawScore);
        Assert.True(finding.ZScore < -2.5, $"z {finding.ZScore:F1}");
        Assert.Equal("Kameranın odak noktası bu segmentin %100'ünden bulanık", finding.Explanation);
        Assert.Equal(BlurKind.Defocus, finding.BlurKind);
    }

    [Fact]
    public void Sharp_focus_point_is_not_flagged()
    {
        var set = Segment();
        set.Add(Frame(999, 380));

        Assert.Empty(_engine.Evaluate(set, CullSettings.Default with { Blurry = new CategorySettings(true, Sensitivity.High) }));
    }

    [Fact]
    public void Camera_focus_is_checked_even_when_the_found_face_is_sharp()
    {
        // Kural tabanlı yüz bulucu sahte yüz (desenli fon) bulabilir; kameranın odak noktası daha güvenilir kanıt.
        var set = Enumerable.Range(0, 30).Select(i => Frame(i, 400 * Math.Exp(((i % 11) - 5) * 0.05), face: 300)).ToList();
        set.Add(Frame(999, 100, face: 300));

        Assert.StartsWith("Kameranın odak noktası", BlurOf(set, "f999.JPG")!.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void Fewer_than_five_focus_points_leave_blur_to_other_rules()
    {
        var set = Enumerable.Range(0, 30).Select(i => Frame(i, i < 3 ? 400 : null)).ToList();
        set.Add(Frame(999, 100));

        Assert.Null(BlurOf(set, "f999.JPG", Sensitivity.High));
    }

    [Fact]
    public void Frames_without_a_focus_point_are_not_compared()
    {
        var set = Segment();
        set.Add(Frame(999, null, sharpness: 480));

        Assert.Null(BlurOf(set, "f999.JPG", Sensitivity.High));
    }

    [Fact]
    public void Metrics_carry_the_focus_score_from_the_analysis()
    {
        var frame = new FrameAnalysis(
            new SharpnessResult(500, [500], 1, null, 0, 0, BlurKind.Defocus),
            new ExposureResult(120, 0, 0, 0, 0, 0, new int[256], ExposureFlag.None),
            0,
            1024,
            683,
            [],
            new FocusAnalysis(0.4, 0.3, 0.125, false, 42.5));

        Assert.Equal(42.5, PhotoMetrics.From("a.JPG", frame, null).FocusSharpness);
        Assert.Null(PhotoMetrics.From("b.JPG", frame with { Focus = null }, null).FocusSharpness);

        // Nikon DSLR'nin ızgaradan tahmin edilen noktası: pencere içeriği konuya değil rastgele yere düşebilir (etiketli
        // D7500 setinde net karede 8, bulanık karede 123; patlak bir net kare bulanık işaretleniyordu). Kurala girmez.
        Assert.Null(PhotoMetrics.From("c.JPG", frame with { Focus = frame.Focus! with { Approximate = true } }, null).FocusSharpness);
    }
}
