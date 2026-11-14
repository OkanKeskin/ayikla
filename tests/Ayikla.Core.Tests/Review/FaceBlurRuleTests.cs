using Ayikla.Core.Analysis;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

/// <summary>
/// Aşama 7.1: odak arka plana kaçmış portre. Kare skoru en keskin hücrelerden (jaluzi, bambu) geldiği için yüzü yumuşak
/// kare segmentte sıradan görünür; yüz keskinliğinin kendi z-skoru ayrıca değerlendirilir.
/// </summary>
public class FaceBlurRuleTests
{
    private static readonly DateTime Start = new(2026, 11, 13, 14, 0, 0);

    private readonly ThresholdEngine _engine = new();

    private static PhotoMetrics Frame(int i, double? face, double sharpness = 500) =>
        new($"f{i:D3}.JPG", Start.AddSeconds(i), sharpness, BlurKind.Defocus, 120, 0, 0, ExposureFlag.None, FaceSharpness: face);

    /// <summary>30 kare: kare keskinliği aynı, yüz keskinliği 400 · e^(±0,25).</summary>
    private static List<PhotoMetrics> Segment() =>
        Enumerable.Range(0, 30).Select(i => Frame(i, 400 * Math.Exp(((i % 11) - 5) * 0.05))).ToList();

    /// <summary>30 kare, yüzler neredeyse aynı (400 · e^(±0,02)): MAD tabanın altında, ölçek tabandan gelir.</summary>
    private static List<PhotoMetrics> TightSegment() =>
        Enumerable.Range(0, 30).Select(i => Frame(i, 400 * Math.Exp(((i % 3) - 1) * 0.02))).ToList();

    private Finding? BlurOf(List<PhotoMetrics> set, string path, Sensitivity sensitivity = Sensitivity.Medium) =>
        _engine.Evaluate(set, CullSettings.Default with { Blurry = new CategorySettings(true, sensitivity) })
            .FirstOrDefault(v => v.Path == path)?.Findings.FirstOrDefault(f => f.Reason == CullReason.Blurry);

    [Fact]
    public void Soft_face_with_sharp_background_is_blurry()
    {
        var set = Segment();
        set.Add(Frame(999, 100));

        var finding = BlurOf(set, "f999.JPG");

        Assert.NotNull(finding);
        Assert.Equal(100, finding.RawScore);
        Assert.True(finding.ZScore < -2.5, $"z {finding.ZScore:F1}");
        Assert.Equal("Yüz keskinliği bu segmentin %100'ünden düşük", finding.Explanation);
        Assert.False(finding.IsAbsolute);
    }

    [Fact]
    public void Sharp_faces_are_not_flagged()
    {
        var set = Segment();
        set.Add(Frame(999, 380));

        Assert.Empty(_engine.Evaluate(set, CullSettings.Default with { Blurry = new CategorySettings(true, Sensitivity.High) }));
    }

    [Fact]
    public void Naturally_softer_sharp_face_is_not_flagged_at_medium()
    {
        // Aşama 7.2 (F2): aynı kişinin aynı stüdyodaki dört "NET" etiketli yüzü 15,6 · 21,1 · 23,4 · 24,6 (poz, ifade,
        // sakal); en yumuşağı ortancanın ~0,7'si. Yüzden yüze doğal fark kare keskinliğinden geniştir.
        var set = TightSegment();
        set.Add(Frame(999, 400 * 0.62));

        Assert.Null(BlurOf(set, "f999.JPG"));
    }

    [Fact]
    public void Face_at_half_the_typical_sharpness_is_flagged_at_high()
    {
        var set = TightSegment();
        set.Add(Frame(999, 400 * 0.5));

        Assert.NotNull(BlurOf(set, "f999.JPG", Sensitivity.High));
    }

    [Fact]
    public void Fewer_than_five_faces_leave_blur_to_frame_sharpness()
    {
        // Yüzü olmayan çekim (manzara, ürün) ve çok az yüzlü segment eski kurala göre değerlendirilir.
        var set = Enumerable.Range(0, 30).Select(i => Frame(i, i < 3 ? 400 : null)).ToList(); // aykırı kareyle 4 yüz
        set.Add(Frame(999, 100));

        Assert.Null(BlurOf(set, "f999.JPG", Sensitivity.High));
    }

    [Fact]
    public void Frame_rule_still_applies_when_faces_are_sharp()
    {
        var set = Segment();
        set.Add(Frame(999, 400, sharpness: 20));

        var finding = BlurOf(set, "f999.JPG");

        Assert.NotNull(finding);
        Assert.StartsWith("Keskinlik bu segmentin", finding.Explanation, StringComparison.Ordinal);
    }
}
