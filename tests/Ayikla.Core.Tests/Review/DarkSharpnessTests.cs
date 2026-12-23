using Ayikla.Core.Analysis;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

/// <summary>
/// Aşama 38: kare keskinliği (Laplacian varyansı) kontrastla, o da parlaklıkla küçülür. Karanlık ama net kare "bulanık"
/// sayılmaz; karanlık ve gerçekten bulanık kare yine sayılır.
/// </summary>
public class DarkSharpnessTests
{
    private static readonly DateTime Start = new(2026, 12, 23, 14, 0, 0);

    private static PhotoMetrics Frame(int i, double sharpness, double luma) =>
        new($"f{i:D3}.JPG", Start.AddSeconds(i), sharpness, BlurKind.Defocus, luma, 0, 0, ExposureFlag.None);

    /// <summary>30 aydınlık kare (parlaklık 145–155, keskinlik ~120) ve denenen kare.</summary>
    private static List<Finding> FindingsOf(double sharpness, double luma, Sensitivity sensitivity = Sensitivity.High, bool dark = true)
    {
        var set = Enumerable.Range(0, 30).Select(i => Frame(i, 120 * Math.Exp(((i % 11) - 5) * 0.06), 145 + (i % 11))).Append(Frame(999, sharpness, luma)).ToList();
        var settings = CullSettings.Default with { Blurry = new CategorySettings(true, sensitivity), Dark = new CategorySettings(dark, Sensitivity.Medium) };
        return new ThresholdEngine().Evaluate(set, settings).SingleOrDefault(v => v.Path == "f999.JPG")?.Findings.ToList() ?? [];
    }

    [Theory]
    [InlineData(Sensitivity.Low)]
    [InlineData(Sensitivity.Medium)]
    [InlineData(Sensitivity.High)]
    public void Dark_but_sharp_frame_is_only_dark(Sensitivity sensitivity)
    {
        // ÇOK KARANLIK NET3 gibi: parlaklık 150 → 34, keskinlik aynı oranın ~1,5 kuvvetiyle düşmüş.
        Assert.Equal([CullReason.Dark], FindingsOf(13, 34, sensitivity).Select(f => f.Reason));
    }

    [Fact]
    public void Dark_and_blurry_frame_keeps_both_reasons()
    {
        var findings = FindingsOf(1.5, 34, Sensitivity.Medium);

        Assert.Equal([CullReason.Blurry, CullReason.Dark], findings.Select(f => f.Reason));
        Assert.Equal(1.5, findings[0].RawScore); // gösterilen skor ham ölçüm
    }

    [Fact]
    public void Low_score_is_never_dropped_without_a_dark_finding()
    {
        // "Karanlık" kapalı: düşük skorun başka açıklaması yok, kare incelemeden kaybolmaz.
        Assert.Equal([CullReason.Blurry], FindingsOf(13, 34, dark: false).Select(f => f.Reason));

        // Dağınık ışık (75–165): parlaklığı 36 olan bulanık kare Orta'da "karanlık" değil (z −1,8 ile −2,5 arası).
        var mixed = Enumerable.Range(0, 40).Select(i => Frame(i, 120, 75 + (i % 10 * 10))).Append(Frame(999, 15, 36)).ToList();
        // Low-key bölüm: mutlak "karanlık" bilerek söylenmez.
        var lowKey = Enumerable.Range(0, 40).Select(i => Frame(i, 60, 15 + (i % 11)) with { AbsoluteExposure = ExposureFlag.Underexposed })
            .Append(Frame(999, 10, 9) with { AbsoluteExposure = ExposureFlag.Underexposed }).ToList();
        foreach (var set in new[] { mixed, lowKey })
        {
            foreach (var s in new[] { Sensitivity.Low, Sensitivity.Medium, Sensitivity.High })
            {
                var verdict = new ThresholdEngine().Evaluate(set, CullSettings.Default with { Blurry = new CategorySettings(true, s) }).SingleOrDefault(v => v.Path == "f999.JPG");
                Assert.Equal([CullReason.Blurry], verdict?.Findings.Select(f => f.Reason) ?? []);
            }
        }
    }

    [Fact]
    public void Underexposed_frame_is_compensated_in_a_segment_with_mixed_light()
    {
        // Düğün setindeki gibi: parlaklık 40–160 arası dağınık, z küçük; kareyi mutlak sınır karanlık sayar.
        var set = Enumerable.Range(0, 30).Select(i => Frame(i, 120, 40 + ((i % 11) * 12)))
            .Append(Frame(999, 13, 20) with { AbsoluteExposure = ExposureFlag.Underexposed }).ToList();

        var findings = new ThresholdEngine().Evaluate(set, CullSettings.Default).Single(v => v.Path == "f999.JPG").Findings;

        Assert.Equal([CullReason.Dark], findings.Select(f => f.Reason));
    }

    [Fact]
    public void Bright_frame_is_not_penalized() => // ters yönde telafi 100'ü ~56'ya indirir ve bulanık sayardı
        Assert.DoesNotContain(FindingsOf(100, 220), f => f.Reason == CullReason.Blurry);
}
