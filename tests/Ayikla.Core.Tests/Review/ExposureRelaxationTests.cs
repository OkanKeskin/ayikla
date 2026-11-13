using Ayikla.Core.Analysis;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

/// <summary>
/// Aşama 7.1: göreceli pozlama kuralı, patlak / karanlık piksel oranı düşük olsa da segment ortancasından belirgin EV
/// farkıyla tetiklenir (kullanıcı onaylı sapma, Bölüm 5.3).
/// </summary>
public class ExposureRelaxationTests
{
    private static readonly DateTime Start = new(2026, 11, 13, 14, 0, 0);

    private readonly ThresholdEngine _engine = new();

    private static CullSettings At(Sensitivity sensitivity) => CullSettings.Default with
    {
        Dark = new CategorySettings(true, sensitivity),
        Bright = new CategorySettings(true, sensitivity),
    };

    private static PhotoMetrics Frame(int i, double luma, double clipped = 0.001, double dark = 0.01) =>
        new($"f{i:D3}.JPG", Start.AddSeconds(i), 500, BlurKind.Defocus, luma, clipped, dark, ExposureFlag.None);

    /// <summary>30 kare: ortalama parlaklık 150 ± 5, karanlık oran %1, patlak oran %0,1.</summary>
    private static List<PhotoMetrics> Segment() =>
        Enumerable.Range(0, 30).Select(i => Frame(i, 150 + ((i % 11) - 5))).ToList();

    private List<CullReason> Reasons(List<PhotoMetrics> set, Sensitivity sensitivity, string path = "f999.JPG") =>
        _engine.Evaluate(set, At(sensitivity))
            .Where(v => v.Path == path)
            .SelectMany(v => v.Findings.Select(f => f.Reason))
            .ToList();

    [Fact]
    public void Uniformly_underexposed_frame_is_dark_at_medium()
    {
        var set = Segment();
        set.Add(Frame(999, 34, dark: 0.026));

        Assert.Equal([CullReason.Dark], Reasons(set, Sensitivity.Medium));

        var finding = _engine.Evaluate(set, At(Sensitivity.Medium)).Single(v => v.Path == "f999.JPG").Findings.Single();
        Assert.Equal("Parlaklık segment ortancasından 2,1 EV koyu", finding.Explanation);
        Assert.False(finding.IsAbsolute);
    }

    [Fact]
    public void Slightly_dark_frame_only_at_high()
    {
        var set = Segment();
        set.Add(Frame(999, 124));

        Assert.Empty(Reasons(set, Sensitivity.Medium));
        Assert.Equal([CullReason.Dark], Reasons(set, Sensitivity.High));
    }

    [Fact]
    public void Bright_frame_without_clipping_at_medium()
    {
        var set = Segment();
        set.Add(Frame(999, 191, clipped: 0.003));

        Assert.Equal([CullReason.Bright], Reasons(set, Sensitivity.Medium));
        var finding = _engine.Evaluate(set, At(Sensitivity.Medium)).Single(v => v.Path == "f999.JPG").Findings.Single();
        Assert.Equal("Parlaklık segment ortancasından 0,3 EV açık", finding.Explanation);
    }

    [Fact]
    public void Moderately_bright_frame_only_at_high()
    {
        var set = Segment();
        set.Add(Frame(999, 183));

        Assert.Empty(Reasons(set, Sensitivity.Medium));
        Assert.Equal([CullReason.Bright], Reasons(set, Sensitivity.High));
    }

    [Fact]
    public void Small_deviation_never_flagged()
    {
        var set = Segment();
        set.Add(Frame(999, 171));

        Assert.Empty(Reasons(set, Sensitivity.High));
    }

    [Fact]
    public void Low_key_set_is_not_flagged_wholesale()
    {
        var set = Enumerable.Range(0, 30).Select(i => i < 20 ? Frame(i, 40, dark: 0.1) : Frame(i, 150)).ToList();
        set.Add(Frame(999, 34, dark: 0.1));

        Assert.DoesNotContain(CullReason.Dark, Reasons(set, Sensitivity.Medium));
        Assert.DoesNotContain(
            _engine.Evaluate(set, At(Sensitivity.Medium)),
            v => v.Findings.Any(f => f.Reason == CullReason.Dark) && v.Path != "f999.JPG");
    }

    [Theory]
    [InlineData(Sensitivity.Low, 0.60)]
    [InlineData(Sensitivity.Medium, 0.30)]
    [InlineData(Sensitivity.High, 0.25)]
    public void Ev_gap_thresholds_follow_sensitivity(Sensitivity sensitivity, double ev)
    {
        Assert.Equal(ev, ThresholdEngine.RelativeEvGap(sensitivity));
    }
}
