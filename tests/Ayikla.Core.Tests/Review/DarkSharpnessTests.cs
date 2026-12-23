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
    public void Result_does_not_depend_on_the_dark_category_being_on()
    {
        Assert.Empty(FindingsOf(13, 34, dark: false));
        Assert.Equal([CullReason.Blurry], FindingsOf(1.5, 34, dark: false).Select(f => f.Reason));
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

    [Theory]
    [InlineData(150)]
    [InlineData(140)]
    [InlineData(220)]
    public void Frame_with_ordinary_or_high_brightness_is_not_compensated(double luma) =>
        Assert.Contains(FindingsOf(30, luma), f => f.Reason == CullReason.Blurry);
}
