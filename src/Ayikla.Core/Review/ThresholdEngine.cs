using System.Globalization;
using Ayikla.Core.Analysis;

namespace Ayikla.Core.Review;

/// <summary>
/// Göreceli eşik motoru (Bölüm 6). Set çekim zamanından segmentlere bölünür; her segmentte her metriğin medyanı
/// ve MAD'ı hesaplanır, kareler robust z-skoruyla değerlendirilir. Durumsuzdur: kaydırıcı değişince aynı
/// metriklerle yeniden çağrılır, yeniden analiz gerekmez.
/// </summary>
public sealed class ThresholdEngine : IThresholdEngine
{
    /// <summary>
    /// Log-keskinlik ölçeğinin tabanı (MAD sıfırsa epsilon). Algısal alt sınır: çok tutarlı bir seride (ürün,
    /// stüdyo) Orta hassasiyette ancak ~%30 düşük keskinlik aday olur; gözle ayırt edilemeyen fark işaretlenmez.
    /// </summary>
    public const double SharpnessLogFloor = 0.15;

    /// <summary>Parlaklık ölçeğinin tabanı (MAD sıfırsa epsilon): Orta hassasiyette ~12 luminans biriminden az fark işaretlenmez.</summary>
    public const double LumaFloor = 5.0;

    /// <summary>Bundan az kareli segmentte medyan / MAD anlamsız: göreceli kural ve çoğunluk (low-key) kuralı uygulanmaz.</summary>
    public const int MinRelativeFrames = 5;

    /// <summary>Göreceli "patlak" için ek koşul: patlak piksel oranı (Bölüm 5.3).</summary>
    public const double RelativeClippedMin = 0.02;

    /// <summary>Göreceli "karanlık" için ek koşul: karanlık piksel oranı (Bölüm 5.3).</summary>
    public const double RelativeDarkMin = 0.20;

    /// <summary>|z| bu değerden büyükse güven Yüksek (Düşük hassasiyetin k'sı).</summary>
    public const double HighConfidenceZ = 3.5;

    /// <summary>|z| bu değerden büyükse güven Orta (Orta hassasiyetin k'sı).</summary>
    public const double MediumConfidenceZ = 2.5;

    public IReadOnlyList<Verdict> Evaluate(IReadOnlyList<PhotoMetrics> batch, CullSettings s) => Run(batch, s).Verdicts;

    /// <summary>
    /// Segment bazında keskinlik / pozlama; ardından seri grupları, göz kapalı (olası) ve benzer kare. Göz durumu,
    /// kategori kapalı olsa bile önerilen kare seçiminde kullanılır (Bölüm 5.6: önce göz durumu).
    /// </summary>
    public ThresholdResult Run(IReadOnlyList<PhotoMetrics> batch, CullSettings s)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(s);

        var findings = new List<Finding>?[batch.Count];
        var segmentOf = new int[batch.Count];
        var segments = ShotSegmenter.Segment(batch.Select(m => m.CaptureTime).ToList(), s.SegmentGap);
        for (var segment = 0; segment < segments.Count; segment++)
        {
            EvaluateSegment(batch, segments[segment], segment, s, findings, segmentOf);
        }

        // Grup üyeliği gözden bağımsızdır; önerilen kare göz sonucuyla yeniden seçilir.
        var eyes = EyeRules.Find(batch, BurstGrouper.Group(batch, new HashSet<int>()), s.ClosedEyes.Sensitivity);
        var bursts = BurstGrouper.Group(batch, eyes.Keys.ToHashSet());

        if (s.ClosedEyes.Enabled)
        {
            foreach (var (index, finding) in eyes)
            {
                (findings[index] ??= []).Add(finding);
            }
        }

        if (s.SimilarEnabled)
        {
            foreach (var burst in bursts)
            {
                AddSimilar(batch, burst, findings);
            }
        }

        var verdicts = new List<Verdict>();
        for (var i = 0; i < batch.Count; i++)
        {
            if (findings[i] is { Count: > 0 } list)
            {
                verdicts.Add(new Verdict(batch[i].Path, segmentOf[i], list));
            }
        }

        return new ThresholdResult(verdicts, bursts, bursts.Select(b => batch[b.Recommended].Path).ToList());
    }

    private static void AddSimilar(IReadOnlyList<PhotoMetrics> batch, BurstGroup burst, List<Finding>?[] findings)
    {
        var recommended = batch[burst.Recommended];
        var name = Path.GetFileNameWithoutExtension(recommended.Path);
        foreach (var member in burst.Members.Where(m => m != burst.Recommended))
        {
            var m = batch[member];
            var severity = recommended.Sharpness > 0 ? Math.Clamp(1 - (m.Sharpness / recommended.Sharpness), 0, 1) : 0;
            (findings[member] ??= []).Add(new Finding(
                CullReason.Similar, m.Sharpness, 0, severity, Confidence.Low, false, null,
                $"{burst.Members.Count} karelik seride önerilen kare: {name}"));
        }
    }

    private static void EvaluateSegment(
        IReadOnlyList<PhotoMetrics> batch, IReadOnlyList<int> indices, int segment, CullSettings s, List<Finding>?[] output, int[] segmentOf)
    {
        var n = indices.Count;
        var logSharpness = new double[n];
        var luma = new double[n];
        var underexposed = 0;
        var overexposed = 0;
        for (var i = 0; i < n; i++)
        {
            var m = batch[indices[i]];
            logSharpness[i] = LogSharpness(m.Sharpness);
            luma[i] = m.MeanLuma;
            underexposed += m.AbsoluteExposure == ExposureFlag.Underexposed ? 1 : 0;
            overexposed += m.AbsoluteExposure == ExposureFlag.Overexposed ? 1 : 0;
        }

        var sharpStats = Stats.Of(logSharpness);
        var lumaStats = Stats.Of(luma);

        // Bilinçli low-key / high-key: segmentin çoğunluğu aynı mutlak bayrağı taşıyorsa o bayrak tek kareyi işaretlemez,
        // göreceli kural geçerli olur (Bölüm 5.3). 5 kareden azında çoğunluk anlamsız: tek patlak kare yine işaretlenir.
        var relative = n >= MinRelativeFrames;
        var lowKey = relative && underexposed > n / 2.0;
        var highKey = relative && overexposed > n / 2.0;

        // 30 kareden küçük segment (yalnızca tüm set küçükse oluşur): z birkaç kareden geliyor, güven en çok Düşük.
        var reliable = n >= ShotSegmenter.MinSegmentSize;
        Confidence RelativeConfidence(double z) => reliable ? BandConfidence(z) : Confidence.Low;

        for (var i = 0; i < n; i++)
        {
            var m = batch[indices[i]];
            var findings = new List<Finding>(3);

            if (s.Blurry.Enabled)
            {
                var z = RobustStats.ZScore(logSharpness[i], sharpStats.Median, sharpStats.Mad, SharpnessLogFloor);
                if (relative && z < -s.Blurry.Sensitivity.K())
                {
                    var severity = sharpStats.ShareAbove(logSharpness[i]);
                    findings.Add(new Finding(
                        CullReason.Blurry, m.Sharpness, z, severity, RelativeConfidence(z), false, m.BlurKind,
                        $"Keskinlik bu segmentin {Percent(severity)} düşük"));
                }
            }

            var lumaZ = RobustStats.ZScore(luma[i], lumaStats.Median, lumaStats.Mad, LumaFloor);

            if (s.Dark.Enabled)
            {
                var darker = relative && lumaZ < -s.Dark.Sensitivity.K() && m.DarkRatio > RelativeDarkMin;
                var absolute = m.AbsoluteExposure == ExposureFlag.Underexposed && !lowKey;
                if (darker || absolute)
                {
                    var severity = lumaStats.ShareAbove(luma[i]);
                    var explanation = absolute
                        ? m.DarkRatio > ExposureLimits.UnderexposedDarkRatio
                            ? $"Karanlık piksel oranı %{Round(m.DarkRatio * 100)} (sınır %{Round(ExposureLimits.UnderexposedDarkRatio * 100)})"
                            : $"Ortalama parlaklık {Round(m.MeanLuma)} (sınır {Round(ExposureLimits.UnderexposedMeanLuma)})"
                        : $"Parlaklık bu segmentin {Percent(severity)} düşük";
                    findings.Add(new Finding(
                        CullReason.Dark, m.MeanLuma, lumaZ, severity, absolute ? Confidence.High : RelativeConfidence(lumaZ), absolute, null, explanation));
                }
            }

            if (s.Bright.Enabled)
            {
                var brighter = relative && lumaZ > s.Bright.Sensitivity.K() && m.ClippedRatio > RelativeClippedMin;
                var absolute = m.AbsoluteExposure == ExposureFlag.Overexposed && !highKey;
                if (brighter || absolute)
                {
                    var severity = lumaStats.ShareBelow(luma[i]);
                    var explanation = absolute
                        ? $"Patlamış piksel oranı %{Round(m.ClippedRatio * 100)} (sınır %{Round(ExposureLimits.OverexposedClippedRatio * 100)})"
                        : $"Parlaklık bu segmentin {Percent(severity)} yüksek";
                    findings.Add(new Finding(
                        CullReason.Bright, m.MeanLuma, lumaZ, severity, absolute ? Confidence.High : RelativeConfidence(lumaZ), absolute, null, explanation));
                }
            }

            segmentOf[indices[i]] = segment;
            if (findings.Count > 0)
            {
                output[indices[i]] = findings;
            }
        }
    }

    /// <summary>Skor dağılımı çarpık olduğu için log kullanılır (Bölüm 5.2.7); +1 sıfır skoru tanımlı tutar.</summary>
    private static double LogSharpness(double score) => Math.Log(Math.Max(0, score) + 1);

    private static Confidence BandConfidence(double z) => Math.Abs(z) switch
    {
        >= HighConfidenceZ => Confidence.High,
        >= MediumConfidenceZ => Confidence.Medium,
        _ => Confidence.Low,
    };

    private static string Percent(double share) => TurkishText.PercentAblative((int)Math.Round(share * 100, MidpointRounding.AwayFromZero));

    private static string Round(double value) =>
        Math.Round(value, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);

    /// <summary>Bir segmentteki bir metriğin medyanı, MAD'ı ve sıralı kopyası (yüzdelik için).</summary>
    private sealed class Stats
    {
        private readonly double[] _sorted;

        private Stats(double[] sorted, double median, double mad)
        {
            _sorted = sorted;
            Median = median;
            Mad = mad;
        }

        public double Median { get; }

        public double Mad { get; }

        public static Stats Of(double[] values)
        {
            var sorted = (double[])values.Clone();
            var median = RobustStats.Median(sorted); // sıralar
            return new Stats(sorted, median, RobustStats.Mad(sorted, median));
        }

        /// <summary>Diğer karelerden değeri <paramref name="x"/>'ten büyük olanların oranı.</summary>
        public double ShareAbove(double x) => Share(_sorted.Length - UpperBound(x));

        /// <summary>Diğer karelerden değeri <paramref name="x"/>'ten küçük olanların oranı.</summary>
        public double ShareBelow(double x) => Share(LowerBound(x));

        private double Share(int count) => _sorted.Length > 1 ? count / (double)(_sorted.Length - 1) : 0;

        private int LowerBound(double x)
        {
            int lo = 0, hi = _sorted.Length;
            while (lo < hi)
            {
                var mid = (lo + hi) / 2;
                if (_sorted[mid] < x)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }

            return lo;
        }

        private int UpperBound(double x)
        {
            int lo = 0, hi = _sorted.Length;
            while (lo < hi)
            {
                var mid = (lo + hi) / 2;
                if (_sorted[mid] <= x)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }

            return lo;
        }
    }
}
