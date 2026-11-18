using System.Diagnostics;
using Ayikla.Core.Analysis;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

public class ThresholdEngineTests
{
    private static readonly DateTime Start = new(2026, 6, 13, 14, 0, 0);

    /// <summary>Taban setin log-keskinlik ölçeği: 1,4826 × MAD (0,3).</summary>
    private const double SharpScale = 1.4826 * 0.3;

    /// <summary>Taban setin parlaklık ölçeği: 1,4826 × MAD (6).</summary>
    private const double LumaScale = 1.4826 * 6;

    private readonly ThresholdEngine _engine = new();

    private static CullSettings At(Sensitivity sensitivity) => CullSettings.Default with
    {
        Blurry = new CategorySettings(true, sensitivity),
        Dark = new CategorySettings(true, sensitivity),
        Bright = new CategorySettings(true, sensitivity),
    };

    /// <summary>log(skor + 1) değeri <paramref name="log"/> olan keskinlik skoru.</summary>
    private static double SharpnessForLog(double log) => Math.Exp(log) - 1;

    private static PhotoMetrics Frame(
        int i,
        double? sharpness = null,
        double luma = 120,
        double clipped = 0,
        double dark = 0,
        ExposureFlag flag = ExposureFlag.None,
        DateTime? time = null) =>
        new($"f{i:D5}.NEF", time ?? Start.AddSeconds(i), sharpness ?? 499, BlurKind.Defocus, luma, clipped, dark, flag);

    /// <summary>198 kare: log keskinlik ln 500 ± (i % 11 − 5)·0,1 (MAD 0,3), parlaklık 120 ± (i % 11 − 5)·2 (MAD 6).</summary>
    private static List<PhotoMetrics> Base(int count = 198) => Enumerable.Range(0, count)
        .Select(i => Frame(
            i,
            sharpness: SharpnessForLog(Math.Log(500) + (((i % 11) - 5) * 0.1)),
            luma: 120 + (((i % 11) - 5) * 2)))
        .ToList();

    private static PhotoMetrics BlurOutlier(int i, double z) => Frame(i, sharpness: SharpnessForLog(Math.Log(500) + (z * SharpScale)));

    private static Finding? FindingOf(IReadOnlyList<Verdict> verdicts, string path, CullReason reason) =>
        verdicts.FirstOrDefault(v => v.Path == path)?.Findings.FirstOrDefault(f => f.Reason == reason);

    [Fact]
    public void Sensitivity_controls_which_outliers_are_flagged()
    {
        var set = Base();
        set.AddRange([BlurOutlier(1000, -2), BlurOutlier(1001, -3), BlurOutlier(1002, -4)]);

        string[] Flagged(Sensitivity s) => _engine.Evaluate(set, At(s))
            .Where(v => v.Findings.Any(f => f.Reason == CullReason.Blurry))
            .Select(v => v.Path)
            .Order()
            .ToArray();

        Assert.Equal(["f01000.NEF", "f01001.NEF", "f01002.NEF"], Flagged(Sensitivity.High));
        Assert.Equal(["f01001.NEF", "f01002.NEF"], Flagged(Sensitivity.Medium));
        Assert.Equal(["f01002.NEF"], Flagged(Sensitivity.Low));

        var verdicts = _engine.Evaluate(set, At(Sensitivity.High));
        Assert.Equal(-2, FindingOf(verdicts, "f01000.NEF", CullReason.Blurry)!.ZScore, 0.01);
        Assert.Equal(-3, FindingOf(verdicts, "f01001.NEF", CullReason.Blurry)!.ZScore, 0.01);
        Assert.Equal(-4, FindingOf(verdicts, "f01002.NEF", CullReason.Blurry)!.ZScore, 0.01);
    }

    [Fact]
    public void Confidence_follows_z_bands()
    {
        var set = Base();
        set.AddRange([BlurOutlier(1000, -2), BlurOutlier(1001, -3), BlurOutlier(1002, -4)]);

        var verdicts = _engine.Evaluate(set, At(Sensitivity.High));

        Assert.Equal(Confidence.Low, FindingOf(verdicts, "f01000.NEF", CullReason.Blurry)!.Confidence);
        Assert.Equal(Confidence.Medium, FindingOf(verdicts, "f01001.NEF", CullReason.Blurry)!.Confidence);
        Assert.Equal(Confidence.High, FindingOf(verdicts, "f01002.NEF", CullReason.Blurry)!.Confidence);
    }

    [Fact]
    public void Explanation_states_percentile()
    {
        var set = Base();
        set.AddRange([BlurOutlier(1000, -2), BlurOutlier(1001, -3), BlurOutlier(1002, -4)]);

        var verdicts = _engine.Evaluate(set, At(Sensitivity.High));
        var worst = FindingOf(verdicts, "f01002.NEF", CullReason.Blurry)!;
        var mild = FindingOf(verdicts, "f01000.NEF", CullReason.Blurry)!;

        Assert.Equal("Keskinlik bu segmentin %100'ünden düşük", worst.Explanation);
        Assert.Equal(1.0, worst.Severity, 6);
        Assert.Equal("Keskinlik bu segmentin %99'undan düşük", mild.Explanation);
        Assert.False(worst.IsAbsolute);
        Assert.Equal(BlurKind.Defocus, worst.BlurKind);
    }

    [Theory]
    [InlineData(-4, 0.25, 0, CullReason.Dark)]
    [InlineData(4, 0, 0.03, CullReason.Bright)]
    [InlineData(2, 0, 0.03, null)]
    // Aşama 7.1: oran koşulu sağlanmayan ama EV farkı büyük kareler ExposureRelaxationTests'te.
    public void Dark_ratio_or_clipped_ratio_keeps_the_segment_share_text(double z, double dark, double clipped, CullReason? expected)
    {
        var set = Base();
        set.Add(Frame(1000, luma: 120 + (z * LumaScale), dark: dark, clipped: clipped));

        var verdict = _engine.Evaluate(set, At(Sensitivity.Medium)).SingleOrDefault(v => v.Path == "f01000.NEF");

        if (expected is null)
        {
            Assert.Null(verdict);
            return;
        }

        var finding = Assert.Single(verdict!.Findings);
        Assert.Equal(expected, finding.Reason);
        Assert.Equal(z, finding.ZScore, 0.01);
        var direction = expected == CullReason.Dark ? "düşük" : "yüksek";
        Assert.Equal($"Parlaklık bu segmentin %100'ünden {direction}", finding.Explanation);
    }

    [Theory]
    [InlineData(ExposureFlag.Overexposed, 120, 0.10, 0, CullReason.Bright, "Patlamış piksel oranı %10 (sınır %8)")]
    [InlineData(ExposureFlag.Underexposed, 120, 0, 0.52, CullReason.Dark, "Karanlık piksel oranı %52 (sınır %45)")]
    [InlineData(ExposureFlag.Underexposed, 18, 0, 0.10, CullReason.Dark, "Ortalama parlaklık 18 (sınır 25)")]
    [InlineData(ExposureFlag.Overexposed, 120, 0.084, 0, CullReason.Bright, "Patlamış piksel oranı %8,4 (sınır %8)")]
    [InlineData(ExposureFlag.Underexposed, 120, 0, 0.454, CullReason.Dark, "Karanlık piksel oranı %45,4 (sınır %45)")]
    [InlineData(ExposureFlag.Underexposed, 24.6, 0, 0.10, CullReason.Dark, "Ortalama parlaklık 24,6 (sınır 25)")]
    [InlineData(ExposureFlag.Underexposed, 120, 0, 0.4502, CullReason.Dark, "Karanlık piksel oranı %45,1 (sınır %45)")]
    [InlineData(ExposureFlag.Underexposed, 24.97, 0, 0.10, CullReason.Dark, "Ortalama parlaklık 24,9 (sınır 25)")]
    [InlineData(ExposureFlag.Overexposed, 120, 0.0802, 0, CullReason.Bright, "Patlamış piksel oranı %8,1 (sınır %8)")]
    [InlineData(ExposureFlag.Underexposed, 20, 0, 0.75, CullReason.Dark, "Ortalama parlaklık 20 (sınır 25)")]
    public void Absolute_flags_apply_at_low_sensitivity(ExposureFlag flag, double luma, double clipped, double dark, CullReason reason, string explanation)
    {
        var set = Base();
        set.Add(Frame(1000, luma: luma, clipped: clipped, dark: dark, flag: flag));

        var verdict = Assert.Single(_engine.Evaluate(set, At(Sensitivity.Low)));
        var finding = Assert.Single(verdict.Findings);

        Assert.Equal("f01000.NEF", verdict.Path);
        Assert.Equal(reason, finding.Reason);
        Assert.True(finding.IsAbsolute);
        Assert.Equal(Confidence.High, finding.Confidence);
        Assert.Equal(explanation, finding.Explanation);
    }

    [Fact]
    public void Low_key_segment_is_not_flagged_wholesale()
    {
        var set = Enumerable.Range(0, 70)
            .Select(i => Frame(i, luma: 20 + ((i % 5) - 2), dark: 0.5, flag: ExposureFlag.Underexposed))
            .Concat(Enumerable.Range(70, 30).Select(i => Frame(i, luma: 120)))
            .ToList();

        var verdicts = _engine.Evaluate(set, At(Sensitivity.High));

        Assert.DoesNotContain(verdicts, v => v.Findings.Any(f => f.Reason == CullReason.Dark));
    }

    [Fact]
    public void Low_key_segment_counts_dark_frames_without_the_flag()
    {
        // Aşama 13: aydınlık konulu karanlık kare mutlak bayrak taşımaz ama low-key bölümün parçasıdır. Çoğunluk ham karanlıkla
        // (karanlık oran > %45 ya da ortalama < 25) sayılır; yoksa bayraksız kareler çoğunluğu düşürür, kalan bayraklı kareler
        // tek tek işaretlenirdi (açık sette low-key 8/19).
        var set = Enumerable.Range(0, 70)
            .Select(i => Frame(i, luma: 40 + ((i % 5) - 2), dark: 0.5))
            .Concat(Enumerable.Range(70, 10).Select(i => Frame(i, luma: 38, dark: 0.5, flag: ExposureFlag.Underexposed)))
            .Concat(Enumerable.Range(80, 30).Select(i => Frame(i, luma: 120)))
            .ToList();

        var verdicts = _engine.Evaluate(set, At(Sensitivity.Medium));

        Assert.DoesNotContain(verdicts, v => v.Findings.Any(f => f.Reason == CullReason.Dark));
    }

    [Fact]
    public void High_key_segment_is_not_flagged_wholesale()
    {
        var set = Enumerable.Range(0, 70)
            .Select(i => Frame(i, luma: 235 + ((i % 5) - 2), clipped: 0.12, flag: ExposureFlag.Overexposed))
            .Concat(Enumerable.Range(70, 30).Select(i => Frame(i, luma: 120)))
            .ToList();

        var verdicts = _engine.Evaluate(set, At(Sensitivity.High));

        Assert.DoesNotContain(verdicts, v => v.Findings.Any(f => f.Reason == CullReason.Bright));
    }

    [Fact]
    public void Segments_are_judged_separately()
    {
        // 150 gece karesi + 40 dk sonra 40 gündüz karesi. Tek segment olsaydı gündüz kareleri "patlak" sayılırdı.
        var night = Enumerable.Range(0, 150).Select(i => Frame(i, luma: 40 + (((i % 11) - 5) * 2)));
        var dayStart = Start.AddSeconds(150).AddMinutes(40);
        var day = Enumerable.Range(150, 40).Select(i => Frame(i, luma: 150 + (((i % 11) - 5) * 2), clipped: 0.03, time: dayStart.AddSeconds(i)));
        var set = night.Concat(day).ToList();

        Assert.Empty(_engine.Evaluate(set, At(Sensitivity.High)));

        var oneSegment = At(Sensitivity.High) with { SegmentGap = TimeSpan.FromHours(2) };
        Assert.Equal(40, _engine.Evaluate(set, oneSegment).Count(v => v.Findings.Any(f => f.Reason == CullReason.Bright)));
    }

    [Fact]
    public void Disabled_category_produces_nothing()
    {
        var set = Base();
        set.Add(BlurOutlier(1000, -4));
        set.Add(Frame(1001, clipped: 0.10, flag: ExposureFlag.Overexposed));

        var settings = At(Sensitivity.High) with
        {
            Blurry = new CategorySettings(false, Sensitivity.High),
            Bright = new CategorySettings(false, Sensitivity.High),
        };

        Assert.Empty(_engine.Evaluate(set, settings));
    }

    [Fact]
    public void Zero_mad_is_safe()
    {
        var identical = Enumerable.Range(0, 50).Select(i => Frame(i, sharpness: 500)).ToList();

        Assert.Empty(_engine.Evaluate(identical, At(Sensitivity.High)));

        identical.Add(Frame(50, sharpness: 250));
        var verdict = Assert.Single(_engine.Evaluate(identical, At(Sensitivity.Medium)));
        var finding = Assert.Single(verdict.Findings);
        Assert.Equal(CullReason.Blurry, finding.Reason);
        Assert.True(double.IsFinite(finding.ZScore));
        Assert.True(double.IsFinite(finding.Severity));
    }

    [Fact]
    public void Tiny_sets_do_not_throw()
    {
        Assert.Empty(_engine.Evaluate([Frame(0)], At(Sensitivity.High)));
        Assert.Empty(_engine.Evaluate([Frame(0, sharpness: 500), Frame(1, sharpness: 50, luma: 30, dark: 0.3)], At(Sensitivity.High)));
        Assert.Empty(_engine.Evaluate([], At(Sensitivity.High)));

        var single = Assert.Single(_engine.Evaluate([Frame(0, clipped: 0.10, flag: ExposureFlag.Overexposed)], At(Sensitivity.Low)));
        Assert.Equal(CullReason.Bright, Assert.Single(single.Findings).Reason);
    }

    [Fact]
    public void Small_sets_use_relative_rule_with_low_confidence()
    {
        // 5–29 kare: MAD birkaç kareden geliyor, z güvenilir değil; aday gösterilir ama "Düşük güven".
        double[] sharpness = [500, 510, 505, 330, 495];
        var set = sharpness.Select((s, i) => Frame(i, sharpness: s)).ToList();

        var verdict = Assert.Single(_engine.Evaluate(set, At(Sensitivity.Medium)));
        var finding = Assert.Single(verdict.Findings);

        Assert.Equal("f00003.NEF", verdict.Path);
        Assert.Equal(CullReason.Blurry, finding.Reason);
        Assert.Equal(Confidence.Low, finding.Confidence);
    }

    [Fact]
    public void Sets_under_five_frames_have_no_relative_rule()
    {
        double[] sharpness = [500, 505, 495, 250];
        var set = sharpness.Select((s, i) => Frame(i, sharpness: s, luma: i == 3 ? 20 : 120, dark: i == 3 ? 0.4 : 0)).ToList();

        Assert.Empty(_engine.Evaluate(set, At(Sensitivity.High)));
    }

    [Fact]
    public void Imperceptible_luma_difference_on_dark_background_is_not_flagged()
    {
        // Siyah fonlu stüdyo serisi: karanlık oran ek koşulu hep sağlanır; 3 birimlik fark görünmez.
        var set = Enumerable.Range(0, 100).Select(i => Frame(i, luma: 60 + (((i % 3) - 1) * 0.3), dark: 0.35)).ToList();
        set.Add(Frame(100, luma: 57, dark: 0.35));

        Assert.Empty(_engine.Evaluate(set, At(Sensitivity.Medium)));
    }

    [Fact]
    public void Imperceptible_luma_difference_on_white_background_is_not_flagged()
    {
        var set = Enumerable.Range(0, 100).Select(i => Frame(i, luma: 200 + (((i % 3) - 1) * 0.3), clipped: 0.25)).ToList();
        set.Add(Frame(100, luma: 203, clipped: 0.25));

        Assert.Empty(_engine.Evaluate(set, At(Sensitivity.Medium)));
    }

    [Fact]
    public void Imperceptible_sharpness_difference_in_consistent_set_is_not_flagged()
    {
        // Aynı ürün çekimi: keskinlik %1 içinde; %13 düşük kare gözle ayırt edilemez.
        var set = Enumerable.Range(0, 100).Select(i => Frame(i, sharpness: SharpnessForLog(Math.Log(500) + (((i % 3) - 1) * 0.01)))).ToList();
        set.Add(Frame(100, sharpness: SharpnessForLog(Math.Log(500 * 0.87))));

        Assert.Empty(_engine.Evaluate(set, At(Sensitivity.Medium)));
    }

    [Fact]
    public void Small_low_key_set_is_not_flagged_wholesale()
    {
        // 20 karelik konser: çoğunluk mutlak karanlık; hepsi "Karanlık · Yüksek güven" listelenmemeli.
        var set = Enumerable.Range(0, 14)
            .Select(i => Frame(i, luma: 20 + ((i % 5) - 2), dark: 0.5, flag: ExposureFlag.Underexposed))
            .Concat(Enumerable.Range(14, 6).Select(i => Frame(i, luma: 60, dark: 0.1)))
            .ToList();

        var verdicts = _engine.Evaluate(set, At(Sensitivity.Medium));

        Assert.DoesNotContain(verdicts, v => v.Findings.Any(f => f.Reason == CullReason.Dark));
    }

    [Fact]
    public void Untimed_frames_are_evaluated()
    {
        var set = Base().Select(m => m with { CaptureTime = null }).ToList();
        set.Add(BlurOutlier(1000, -4) with { CaptureTime = null });

        var verdict = Assert.Single(_engine.Evaluate(set, At(Sensitivity.Medium)));

        Assert.Equal("f01000.NEF", verdict.Path);
    }

    [Fact]
    public void Findings_are_ordered_blurry_dark_bright()
    {
        var set = Base();
        set.Add(Frame(1000, sharpness: SharpnessForLog(Math.Log(500) - (4 * SharpScale)), luma: 120 - (4 * LumaScale), dark: 0.3));

        var verdict = Assert.Single(_engine.Evaluate(set, At(Sensitivity.Medium)));

        Assert.Equal([CullReason.Blurry, CullReason.Dark], verdict.Findings.Select(f => f.Reason));
    }

    [Fact]
    public void Evaluates_10000_frames_under_100ms()
    {
        var set = new List<PhotoMetrics>();
        for (var segment = 0; segment < 3; segment++)
        {
            var start = Start.AddHours(segment * 2);
            set.AddRange(Enumerable.Range(0, 3334).Select(i => Frame(
                (segment * 10000) + i,
                sharpness: 100 + ((i * 7919) % 900),
                luma: 60 + ((i * 104729) % 150),
                clipped: (i % 50) / 1000.0,
                dark: (i % 40) / 100.0,
                time: start.AddSeconds(i))));
        }

        _engine.Evaluate(set, CullSettings.Default); // ısınma
        var timings = Enumerable.Range(0, 5).Select(_ =>
        {
            var watch = Stopwatch.StartNew();
            _engine.Evaluate(set, CullSettings.Default);
            return watch.Elapsed.TotalMilliseconds;
        }).Order().ToList();

        Assert.True(timings[2] < 100, $"medyan {timings[2]:F1} ms");
    }
}
