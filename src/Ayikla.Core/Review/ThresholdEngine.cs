using Ayikla.Core.Localization;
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

    /// <summary>
    /// Yüz keskinliği log ölçeğinin tabanı. Yüzden yüze doğal fark (poz, ifade, sakal, makyaj) kare keskinliğinden
    /// geniştir: Aşama 7.2'de aynı kişinin aynı stüdyodaki dört "NET" etiketli yüzü 15,6–24,6 arasında, en yumuşağı
    /// ortancanın ~0,7'si. Bu tabanla Orta'da ortancanın ~0,53'ünden, Yüksek'te ~0,64'ünden yumuşak yüz aday olur.
    /// </summary>
    public const double FaceSharpnessLogFloor = 0.25;

    /// <summary>
    /// Kameranın odak noktasındaki ayrıntı oranının (Aşama 24) log ölçek tabanı. Oran dar yayılır (kullanıcının düğün setinde
    /// net kareler ~3–8, ortanca ~5,7; gürültü / JPEG tabanı ~2,4); bu tabanla sınır tipik ayrıntının Düşük'te ~%35'i, Orta'da
    /// ~%47'si, Yüksek'te ~%58'i. Yüz tabanı (0,25, log(x+1)) bu ölçekte Düşük'te kuralı hiç tetiklemiyordu (son inceleme).
    /// </summary>
    public const double FocusDetailLogFloor = 0.3;

    /// <summary>Parlaklık ölçeğinin tabanı (MAD sıfırsa epsilon): Orta hassasiyette ~12 luminans biriminden az fark işaretlenmez.</summary>
    public const double LumaFloor = 5.0;

    /// <summary>Bundan az kareli segmentte medyan / MAD anlamsız: göreceli kural ve çoğunluk (low-key) kuralı uygulanmaz.</summary>
    public const int MinRelativeFrames = 5;

    /// <summary>Göreceli "patlak" için ek koşul: patlak piksel oranı (Bölüm 5.3).</summary>
    public const double RelativeClippedMin = 0.02;

    /// <summary>Göreceli "karanlık" için ek koşul: karanlık piksel oranı (Bölüm 5.3).</summary>
    public const double RelativeDarkMin = 0.20;

    /// <summary>
    /// Göreceli pozlamada oran koşuluna alternatif (Aşama 7.1, kullanıcı onaylı sapma, Bölüm 5.3): kare segment
    /// ortancasından en az bu kadar koyu / açıksa (log2 parlaklık oranı; ≈ 0,45 bir durak) piksel oranı düşük olsa da
    /// işaretlenir. Düz pozlanmış gerçek çekimde belirgin eksik pozlu kare bile %20 simsiyah piksele ulaşmıyor. Değerler
    /// etiketli çekimden ölçüldü (ledger).
    /// </summary>
    public static double RelativeEvGap(Sensitivity sensitivity) => sensitivity switch
    {
        Sensitivity.Low => 0.60,
        Sensitivity.Medium => 0.30,
        Sensitivity.High => 0.25,
        _ => throw new ArgumentOutOfRangeException(nameof(sensitivity)),
    };

    /// <summary>
    /// Kare keskinliğinin karanlık telafisi (Aşama 38): Laplacian varyansı kontrastla, o da parlaklıkla küçülür. Etiketli
    /// çekimin net kareleri 1–4 durak karartılınca skor parlaklık oranının ~1,5 kuvvetiyle düştü (ortanca 1,37–1,55). Tam 2
    /// (yüz keskinliğindeki gibi) gürültüyle birlikte karanlık ve gerçekten bulanık kareleri gizliyordu.
    /// </summary>
    public const double DarkSharpnessExponent = 1.5;

    /// <summary>|z| bu değerden büyükse güven Yüksek (Düşük hassasiyetin k'sı).</summary>
    public const double HighConfidenceZ = 3.5;

    /// <summary>|z| bu değerden büyükse güven Orta (Orta hassasiyetin k'sı).</summary>
    public const double MediumConfidenceZ = 2.5;

    public IReadOnlyList<Verdict> Evaluate(IReadOnlyList<PhotoMetrics> batch, CullSettings s) => Run(batch, s).Verdicts;

    /// <summary>
    /// Segment bazında keskinlik / pozlama; ardından seri grupları, göz kapalı (olası) ve benzer kare. Göz durumu,
    /// kategori kapalı olsa bile önerilen kare seçiminde kullanılır (Bölüm 5.6: önce göz durumu); bulanıklık da (Aşama 39).
    /// </summary>
    public ThresholdResult Run(IReadOnlyList<PhotoMetrics> batch, CullSettings s)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(s);

        var findings = new List<Finding>?[batch.Count];
        var segmentOf = new int[batch.Count];
        var blurry = new HashSet<int>();
        var segments = ShotSegmenter.Segment(batch.Select(m => m.CaptureTime).ToList(), s.SegmentGap);
        for (var segment = 0; segment < segments.Count; segment++)
        {
            EvaluateSegment(batch, segments[segment], segment, s, findings, segmentOf, blurry);
        }

        // Grup üyeliği gözden bağımsızdır; önerilen kare göz sonucuyla yeniden seçilir.
        // Önemli kişiler seçiliyse (Aşama 15) göz kuralları yalnız onlarla eşleşen yüzlere bakar.
        // Kişi tabanı (Aşama 28) odaktan önce, tüm çekimden: önemli kişi seçimi tabanı değiştirmez.
        var eyes = EyeRules.Find(People.Focused(batch, s.Focus), BurstGrouper.Group(batch, new HashSet<int>()), s.ClosedEyes.Sensitivity, PersonBaselines.For(batch));
        var bursts = BurstGrouper.Group(batch, eyes.Keys.ToHashSet(), blurry);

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

        var closed = eyes.Keys.ToHashSet();
        return new ThresholdResult(verdicts, bursts, bursts.Select(b => batch[b.Recommended].Path).ToList(), SceneGrouper.Group(batch, closed, bursts, blurry));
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
                L.T($"{burst.Members.Count} karelik seride önerilen kare: {name}", $"Recommended photo in a {burst.Members.Count}-photo burst: {name}")));
        }
    }

    private static void EvaluateSegment(
        IReadOnlyList<PhotoMetrics> batch, IReadOnlyList<int> indices, int segment, CullSettings s, List<Finding>?[] output, int[] segmentOf, HashSet<int> blurry)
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
            // Ham karanlık (Aşama 13): aydınlık konulu karanlık kare bayrak taşımaz ama low-key bölümün parçasıdır.
            underexposed += m.AbsoluteExposure == ExposureFlag.Underexposed
                || m.DarkRatio > ExposureLimits.UnderexposedDarkRatio
                || m.MeanLuma < ExposureLimits.UnderexposedMeanLuma ? 1 : 0;
            overexposed += m.AbsoluteExposure == ExposureFlag.Overexposed ? 1 : 0;
        }

        var sharpStats = Stats.Of(logSharpness);
        var lumaStats = Stats.Of(luma);

        // Özne keskinliği (Aşama 7.1): kare skoru en keskin hücrelerden gelir; odak arka plana (jaluzi, bambu) kaçmış
        // portrede yumuşak yüz sıradan görünür. Yüzü olan kareler yeterliyse yüz keskinliğinin kendi z-skoru da bakılır.
        var faceLogs = indices
            .Select(i => batch[i].FaceSharpness)
            .OfType<double>()
            .Select(LogSharpness)
            .ToArray();
        var faceStats = faceLogs.Length >= MinRelativeFrames ? Stats.Of(faceLogs) : null;

        // Kameranın odak noktası (Aşama 23): kameranın odaklandığı yer bulanıksa odak kaçmıştır. Yalnız odak skoru olan
        // kareler birbiriyle karşılaştırılır (karışık kamera / yazmayan model).
        var focusLogs = indices
            .Select(i => batch[i].FocusSharpness)
            .OfType<double>()
            .Select(LogDetail)
            .ToArray();
        var focusStats = focusLogs.Length >= MinRelativeFrames ? Stats.Of(focusLogs) : null;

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

            var lumaZ = RobustStats.ZScore(luma[i], lumaStats.Median, lumaStats.Mad, LumaFloor);
            var evBelow = EvGap(lumaStats.Median, luma[i]);
            var manyDarkPixels = m.DarkRatio > RelativeDarkMin;
            var absoluteDark = s.Dark.Enabled && m.AbsoluteExposure == ExposureFlag.Underexposed && !lowKey;
            var dark = absoluteDark || (s.Dark.Enabled && relative && lumaZ < -s.Dark.Sensitivity.K()
                && (manyDarkPixels || evBelow >= RelativeEvGap(s.Dark.Sensitivity)));

            // Karanlık karenin skoru segment parlaklığına taşınır; yalnız kare "karanlık" işaretlendiyse. Yoksa gerçekten
            // bulanık bir kare hiçbir sebep almadan incelemeden kaybolabilirdi (Aşama 38 incelemesi).
            var compensated = evBelow > 0 ? LogSharpness(m.Sharpness * Math.Pow(2, DarkSharpnessExponent * evBelow)) : logSharpness[i];
            var log = dark ? compensated : logSharpness[i];
            var sharpZ = RobustStats.ZScore(log, sharpStats.Median, sharpStats.Mad, SharpnessLogFloor);

            // Özne yumuşak, karenin geri kalanı keskin: odak özneyi kaçırmış (yönlülük arka planı ölçer). Önce bulunan
            // yüz, yoksa ya da keskinse kameranın odak noktası (sahte yüz desenli fondan gelebilir).
            var subject = SubjectBlur(faceStats, m.FaceSharpness, LogSharpness, FaceSharpnessLogFloor, s.Blurry.Sensitivity, L.T("Yüz keskinliği bu segmentin {0} düşük", "Face sharpness is lower than {0} of this segment"))
                ?? SubjectBlur(focusStats, m.FocusSharpness, LogDetail, FocusDetailLogFloor, s.Blurry.Sensitivity, L.T("Kameranın odak noktası bu segmentin {0} bulanık", "Camera focus point is blurrier than {0} of this segment"));

            Finding? blur = null;
            if (relative && sharpZ < -s.Blurry.Sensitivity.K())
            {
                var severity = sharpStats.ShareAbove(log);
                blur = new Finding(
                    CullReason.Blurry, m.Sharpness, sharpZ, severity, RelativeConfidence(sharpZ), false, m.BlurKind,
                    L.T($"Keskinlik bu segmentin {Percent(severity)} düşük", $"Sharpness is lower than {Percent(severity)} of this segment"));
            }
            else if (subject is not null)
            {
                blur = subject with { Confidence = RelativeConfidence(subject.ZScore) };
            }

            // Önerilen kare seçimi için, kategoriler kapalı olsa da (Aşama 39). Burada telafi "karanlık" işaretine bağlı değil:
            // yoksa işaret sınırının hemen altındaki kare bulanık, ondan çok daha karanlık olanı net sayılırdı.
            if (subject is not null
                || (relative && RobustStats.ZScore(compensated, sharpStats.Median, sharpStats.Mad, SharpnessLogFloor) < -s.Blurry.Sensitivity.K()))
            {
                blurry.Add(indices[i]);
            }

            if (blur is not null && s.Blurry.Enabled)
            {
                findings.Add(blur);
            }

            if (dark)
            {
                var severity = lumaStats.ShareAbove(luma[i]);
                var explanation = absoluteDark
                    ? m.MeanLuma >= ExposureLimits.UnderexposedMeanLuma
                        ? L.T(
                            $"Karanlık piksel oranı %{Versus(m.DarkRatio * 100, ExposureLimits.UnderexposedDarkRatio * 100, above: true)} (sınır %{Round(ExposureLimits.UnderexposedDarkRatio * 100)})",
                            $"Dark pixel ratio {Versus(m.DarkRatio * 100, ExposureLimits.UnderexposedDarkRatio * 100, above: true)}% (limit {Round(ExposureLimits.UnderexposedDarkRatio * 100)}%)")
                        : L.T(
                            $"Ortalama parlaklık {Versus(m.MeanLuma, ExposureLimits.UnderexposedMeanLuma, above: false)} (sınır {Round(ExposureLimits.UnderexposedMeanLuma)})",
                            $"Mean brightness {Versus(m.MeanLuma, ExposureLimits.UnderexposedMeanLuma, above: false)} (limit {Round(ExposureLimits.UnderexposedMeanLuma)})")
                    : manyDarkPixels
                        ? L.T($"Parlaklık bu segmentin {Percent(severity)} düşük", $"Brightness is lower than {Percent(severity)} of this segment")
                        : L.T($"Parlaklık segment ortancasından %{LumaPercent(luma[i], lumaStats.Median)} düşük", $"Brightness is {LumaPercent(luma[i], lumaStats.Median)}% below the segment median");
                findings.Add(new Finding(
                    CullReason.Dark, m.MeanLuma, lumaZ, severity, absoluteDark ? Confidence.High : RelativeConfidence(lumaZ), absoluteDark, null, explanation));
            }

            if (s.Bright.Enabled)
            {
                var evAbove = EvGap(luma[i], lumaStats.Median);
                var byRatio = m.ClippedRatio > RelativeClippedMin;
                var brighter = relative && lumaZ > s.Bright.Sensitivity.K() && (byRatio || evAbove >= RelativeEvGap(s.Bright.Sensitivity));
                var absolute = m.AbsoluteExposure == ExposureFlag.Overexposed && !highKey;
                if (brighter || absolute)
                {
                    var severity = lumaStats.ShareBelow(luma[i]);
                    var explanation = absolute
                        ? L.T(
                            $"Patlamış piksel oranı %{Versus(m.ClippedRatio * 100, ExposureLimits.OverexposedClippedRatio * 100, above: true)} (sınır %{Round(ExposureLimits.OverexposedClippedRatio * 100)})",
                            $"Clipped pixel ratio {Versus(m.ClippedRatio * 100, ExposureLimits.OverexposedClippedRatio * 100, above: true)}% (limit {Round(ExposureLimits.OverexposedClippedRatio * 100)}%)")
                        : byRatio
                            ? L.T($"Parlaklık bu segmentin {Percent(severity)} yüksek", $"Brightness is higher than {Percent(severity)} of this segment")
                            : L.T($"Parlaklık segment ortancasından %{LumaPercent(luma[i], lumaStats.Median)} yüksek", $"Brightness is {LumaPercent(luma[i], lumaStats.Median)}% above the segment median");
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

    /// <summary>
    /// Özne bölgesinin (yüz, kameranın odak noktası) kendi segment z-skoruyla bulanıklığı; işaretlenmezse null. Güven
    /// çağıranda segment boyuna göre verilir.
    /// </summary>
    private static Finding? SubjectBlur(
        Stats? stats, double? score, Func<double, double> logOf, double floor, Sensitivity sensitivity, string explanation)
    {
        if (stats is null || score is not { } value)
        {
            return null;
        }

        var log = logOf(value);
        var z = RobustStats.ZScore(log, stats.Median, stats.Mad, floor);
        if (z >= -sensitivity.K())
        {
            return null;
        }

        var severity = stats.ShareAbove(log);
        return new Finding(
            CullReason.Blurry, value, z, severity, Confidence.Low, false, BlurKind.Defocus,
            string.Format(CultureInfo.InvariantCulture, explanation, Percent(severity)));
    }

    /// <summary>
    /// log2(üst / alt): iki ortalama parlaklık (gama kodlu Y) arasındaki oran; sıfır tanımlı kalsın diye +1. Gerçek EV
    /// değildir (bir pozlama durağı bu ölçekte ≈ 0,45), kullanıcıya gösterilmez.
    /// </summary>
    private static double EvGap(double upper, double lower) => Math.Log2((Math.Max(0, upper) + 1) / (Math.Max(0, lower) + 1));

    /// <summary>Ortalama parlaklığın segment ortancasından yüzde farkı (açıklama metni).</summary>
    private static string LumaPercent(double luma, double median) =>
        Round(Math.Abs(1 - (luma / Math.Max(1, median))) * 100);

    /// <summary>Skor dağılımı çarpık olduğu için log kullanılır (Bölüm 5.2.7); +1 sıfır skoru tanımlı tutar.</summary>
    private static double LogSharpness(double score) => Math.Log(Math.Max(0, score) + 1);

    /// <summary>Ayrıntı oranı (≥ 0, net pencerede ~3–8): oranlar log farkıyla karşılaştırılır; +1 dar yayılımı daha da sıkıştırırdı.</summary>
    private static double LogDetail(double ratio) => Math.Log(Math.Max(ratio, 0.05));

    private static Confidence BandConfidence(double z) => Math.Abs(z) switch
    {
        >= HighConfidenceZ => Confidence.High,
        >= MediumConfidenceZ => Confidence.Medium,
        _ => Confidence.Low,
    };

    private static string Percent(double share)
    {
        var percent = (int)Math.Round(share * 100, MidpointRounding.AwayFromZero);
        return L.IsEnglish ? $"{percent}%" : TurkishText.PercentAblative(percent);
    }

    private static CultureInfo Turkish => L.Culture;

    private static string Round(double value) =>
        Math.Round(value, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);

    /// <summary>
    /// Sınırla karşılaştırılan değer: tam sayıya yuvarlanınca sınıra eşit görünürse bir ondalıkla, sınırı aştığı yöne
    /// yuvarlanarak yazılır ("%8,4 (sınır %8)", "%45,1 (sınır %45)", "24,9 (sınır 25)"; Aşama 13: "%8 (sınır %8)" çelişkili
    /// okunuyordu). <paramref name="above"/>: sınır üstten mi aşılıyor.
    /// </summary>
    private static string Versus(double value, double limit, bool above)
    {
        if (Round(value) != Round(limit))
        {
            return Round(value);
        }

        var tenths = above ? Math.Ceiling((value * 10) - 1e-9) / 10 : Math.Floor((value * 10) + 1e-9) / 10; // kayan nokta payı
        return tenths.ToString("0.0", Turkish);
    }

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
