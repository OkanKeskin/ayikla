using Ayikla.Core.Analysis;
using Ayikla.Core.Imaging;
using Ayikla.Imaging.Preview;
using OpenCvSharp;

namespace Ayikla.Imaging.Analysis;

/// <summary>
/// Önizlemeyi bir kez analiz çözünürlüğüne (uzun kenar 1024, yön düzeltilmiş; Bölüm 5.1) çözer; keskinlik, pozlama,
/// dHash, yüzler ve küçük resim aynı kareden üretilir. Yüzler keskinliği ağırlıklandırır (Bölüm 5.2.4). Göz analizi
/// için yeterince büyük yüz varsa önizleme tam çözünürlükte bir kez daha çözülür; gözler ve en büyük yüzün keskinliği
/// oradan ölçülür (Bölüm 5.5.1, Aşama 7.1);
/// yüzsüz karelerde bu ikinci çözme yapılmaz.
/// </summary>
public sealed class FrameAnalyzer(
    ISharpnessAnalyzer sharpness,
    IExposureAnalyzer exposure,
    ISimilarityHasher hasher,
    IFaceRegionFinder faces,
    IEyeStateAnalyzer eyes,
    FaceDetectionOptions? options = null,
    LocalFaceModels? models = null) : IFrameAnalyzer
{
    public const int AnalysisLongEdge = 1024;
    public const int ThumbnailLongEdge = 320;

    /// <summary>
    /// Odak penceresinin kenarı, uzun kenara oranla (Aşama 23); ölçü 256 px'e ölçeklenir (yüz keskinliği ölçeği). AF alanı
    /// daha büyükse alan kullanılır.
    /// </summary>
    public const double FocusWindow = 0.125;

    /// <summary>Nokta ızgarasından tahmin edilen (yaklaşık) odak noktasında pencere: konum hatasını içine alsın.</summary>
    public const double ApproximateFocusWindow = 0.2;

    /// <summary>Kameranın koordinat alanı ile görüntünün en-boy oranı arasında kabul edilen en büyük fark.</summary>
    public const double MaxAspectDifference = 0.02;

    private readonly FaceDetectionOptions _options = options ?? new FaceDetectionOptions();

    /// <summary>Eğik ufuk (Aşama 32); durumsuz.</summary>
    private static readonly HorizonAnalyzer Horizon = new();
    /// <summary>Aynı anda yapılabilecek tam çözünürlüklü çözme sayısı (bulgu F6, bellek).</summary>
    public const int MaxConcurrentFullDecodes = 4;

    private readonly SemaphoreSlim _fullDecodeSlots = new(MaxConcurrentFullDecodes, MaxConcurrentFullDecodes);
    private int _fullDecodeCount;
    private int _activeFullDecodes;
    private int _peakFullDecodes;

    /// <summary>Tam çözünürlükte yapılan ikinci çözme sayısı (testler için).</summary>
    internal int FullDecodeCount => Volatile.Read(ref _fullDecodeCount);

    /// <summary>Aynı anda süren en çok tam çözünürlüklü çözme (testler için).</summary>
    internal int PeakConcurrentFullDecodes => Volatile.Read(ref _peakFullDecodes);

    /// <param name="models">Yerel yüz / göz modelleri (Aşama 26); null ise kural tabanlı.</param>
    public static FrameAnalyzer CreateDefault(FaceDetectionOptions? options = null, LocalFaceModels? models = null) =>
        new(new SharpnessAnalyzer(), new ExposureAnalyzer(), new DifferenceHasher(), new FaceRegionFinder(options), new EyeStateAnalyzer(options), options, models);

    /// <summary>
    /// Model yüzleri önce; kural tabanlı yüzlerden merkezi bir model yüzünün içinde (kenarlar %20 genişletilmiş) kalmayanlar
    /// eklenir: YuNet bazı yüzleri (düğün setinde DSC03301'in kapalı gözlü gelini) kaçırıyor, kural tabanlı bulucu buluyor.
    /// </summary>
    /// <returns>Birleşik liste ve her model yüzünün örttüğü (en büyük) kural yüzü: tekil göz kuralında ikinci kanıt.</returns>
    internal static (IReadOnlyList<FaceCandidate> Faces, Dictionary<int, FaceCandidate> Covered) Merge(
        IReadOnlyList<FaceCandidate>? modelFaces, IReadOnlyList<FaceCandidate> ruleFaces)
    {
        if (modelFaces is not { Count: > 0 })
        {
            return (ruleFaces, []);
        }

        var areas = modelFaces.Select(m => m.Bounds with
        {
            X = m.Bounds.X - (m.Bounds.Width / 5),
            Y = m.Bounds.Y - (m.Bounds.Height / 5),
            Width = m.Bounds.Width * 7 / 5,
            Height = m.Bounds.Height * 7 / 5,
        }).ToList();
        var covered = new Dictionary<int, FaceCandidate>();
        var extra = new List<FaceCandidate>();
        foreach (var rule in ruleFaces)
        {
            var center = new Point(rule.Bounds.X + (rule.Bounds.Width / 2), rule.Bounds.Y + (rule.Bounds.Height / 2));
            // Yan yana başlarda kutular örtüşür: merkezi içeren kutulardan merkezi en yakın olana (Aşama 27).
            var owner = Enumerable.Range(0, areas.Count)
                .Where(i => areas[i].Contains(center))
                .OrderBy(i => Math.Pow(modelFaces[i].Bounds.X + (modelFaces[i].Bounds.Width / 2.0) - center.X, 2)
                    + Math.Pow(modelFaces[i].Bounds.Y + (modelFaces[i].Bounds.Height / 2.0) - center.Y, 2))
                .DefaultIfEmpty(-1)
                .First();
            if (owner < 0)
            {
                extra.Add(rule);
            }
            else if (!covered.TryGetValue(owner, out var current) || rule.Bounds.Width > current.Bounds.Width)
            {
                covered[owner] = rule;
            }
        }

        return ([.. modelFaces, .. extra], covered);
    }

    public AnalyzedFrame Analyze(PreviewImage preview, ExifOrientation orientation, FocusPoint? focus = null)
    {
        using var frame = FrameDecoder.Decode(preview, orientation, AnalysisLongEdge);
        using var gray = new Mat();
        Cv2.CvtColor(frame, gray, ColorConversionCodes.BGR2GRAY);

        var ruleFaces = faces.Find(frame);
        var (candidates, covered) = Merge(models?.Detect(frame), ruleFaces);

        // Tam çözme model öncesindeki karelerde yapılır (kural tabanlı bulucunun büyük yüzü): model yüzleri tetiklemez.
        // Tetiklenseydi düğün setinde kare başına süre 360 → 1000 ms (4 eşzamanlı tam çözme sırası).
        var fullDecode = ruleFaces.Any(c => c.Bounds.Width >= _options.MinEyeAnalysisWidth);

        // Keskinlik yalnız bileşen geçişinin yüzlerinden: göz çifti kutusu (Aşama 8) düz tene kayabilir. Aşama 26: keskinlik
        // ve yüz keskinliği kural tabanlı yüzlerle eskisi gibi (model yüzleriyle etiketli sette net karelerde yeni "bulanık"
        // bulgular çıkıyordu); pozlama (Aşama 12) ve göz tüm yüzleri kullanır.
        var ruleSubjects = ruleFaces.Where(c => !c.ByEyePair).ToList();
        var subjects = ruleSubjects.Select(c => c.Bounds).ToList();
        var frameSharpness = sharpness.Analyze(gray, subjects.Count > 0 ? subjects : null);
        var largest = ruleSubjects.MaxBy(c => c.Bounds.Width * c.Bounds.Height);
        var (faceResults, faceScore) = AnalyzeFaces(preview, orientation, frame, candidates, covered, fullDecode, largest);
        faceResults = faceResults.Select(f => f with { Appearance = AppearanceSignature.Compute(frame, f.Bounds, _options) }).ToList();

        // Yüzler doğru pozlanmışsa patlak giysi / duvar tek başına "aşırı aydınlık" değildir (Aşama 12).
        var exposureResult = exposure.Analyze(frame);
        exposureResult = exposureResult with
        {
            Flag = ExposureAnalyzer.WithFaces(exposureResult, frame, faceResults.Select(f => f.Bounds).ToList()),
        };
        var analysis = new FrameAnalysis(
            frameSharpness with { FaceScore = faceScore },
            exposureResult,
            hasher.ComputeDHash(gray),
            frame.Width,
            frame.Height,
            faceResults,
            MeasureFocus(preview, frame, orientation, focus),
            Horizon.Measure(gray));

        using var thumbnail = FrameDecoder.Resize(frame, ThumbnailLongEdge);
        return new AnalyzedFrame(analysis, FrameDecoder.EncodeJpeg(thumbnail, ThumbnailRenderer.JpegQuality));
    }

    /// <summary>
    /// Kameranın odak noktasında kare pencerenin ayrıntı oranı (Aşama 24, kontrasttan bağımsız), analiz karesinde
    /// (uzun kenar 1024): Bölüm 5.1, skor önizlemenin boyundan bağımsız olsun (son inceleme: önizleme boyunda ölçülünce
    /// 1616 px RAW önizlemesi ile 8256 px JPEG aynı sahnede %31 ayrıştı). Pencere kareden taşmaz. Kameranın koordinat
    /// alanı görüntüyle örtüşmüyorsa (en-boy farkı > %2: kırpılmış dışa aktarım, APS-C / 1:1 kipi) nokta kullanılmaz.
    /// </summary>
    private FocusAnalysis? MeasureFocus(PreviewImage preview, Mat source, ExifOrientation orientation, FocusPoint? focus)
    {
        if (focus is null || !SameShape(preview, orientation, focus))
        {
            return null;
        }

        var point = focus.Oriented(orientation);
        var size = Math.Min(1, Math.Max(point.Approximate ? ApproximateFocusWindow : FocusWindow, point.Size ?? 0));
        var side = Math.Min((int)Math.Round(size * Math.Max(source.Width, source.Height)), Math.Min(source.Width, source.Height));
        var x = Math.Clamp((int)Math.Round((point.X * source.Width) - (side / 2.0)), 0, source.Width - side);
        var y = Math.Clamp((int)Math.Round((point.Y * source.Height) - (side / 2.0)), 0, source.Height - side);
        return new FocusAnalysis(point.X, point.Y, size, point.Approximate, sharpness.FocusDetail(source, new Rect(x, y, side, side)));
    }

    /// <summary>Kameranın koordinat alanı ile saklanan (yön öncesi) görüntünün en-boy oranı en çok %2 farklı mı.</summary>
    private static bool SameShape(PreviewImage preview, ExifOrientation orientation, FocusPoint focus)
    {
        if (focus.Aspect is not { } aspect || preview.Width <= 0 || preview.Height <= 0)
        {
            return true;
        }

        // HEIF pikselleri zaten döndürülmüş gelir: saklanan oranı geri çevir.
        var swapped = preview.IsOriented && orientation is ExifOrientation.Transpose or ExifOrientation.Rotate90
            or ExifOrientation.Transverse or ExifOrientation.Rotate270;
        var stored = swapped ? preview.Height / (double)preview.Width : preview.Width / (double)preview.Height;
        return Math.Abs((aspect / stored) - 1) <= MaxAspectDifference;
    }

    /// <summary>
    /// Model yüzüne örttüğü kural yüzünün göz ölçüsünü ekler: mesh gözü ölçebildiyse ikinci kanıt (<see cref="FaceAnalysis.RuleOpenness"/>),
    /// ölçemediyse (el yüzü kapatıyor, baş çok dönük) kural ölçüsü yüzün göz sonucu olur; kural tabanlı kapalı göz kaybolmaz.
    /// </summary>
    internal static FaceAnalysis WithRuleEyes(FaceAnalysis modelFace, EyeResult? ruleEyes) =>
        modelFace.Eyes is null && ruleEyes is not null
            ? modelFace with { Eyes = ruleEyes, ByModel = false, RuleOpenness = null }
            : modelFace with { RuleOpenness = ruleEyes?.Openness };

    /// <summary>
    /// Göz çifti yüzü (<see cref="FaceCandidate.ByEyePair"/>) yüz keskinliğine girmez, yalnız göz analizi için kullanılır: gözü
    /// tam çözünürlükte bulunamazsa ya da göz analizi için küçükse düşürülür (Aşama 10). Açık sette sahte yüz 17 → 11; kaybedilen
    /// 3 gerçek yüz göz analizine giremeyecek kadar küçüktü ve karara katkı vermiyordu. Küçük göz çifti adaylarının çoğu
    /// sahtedir: onları tutmak sahte yüzü 37'ye çıkarıyordu (büyük önizleme en büyük yüze yakınlaşır).
    /// </summary>
    private static List<FaceAnalysis> Confirmed(List<FaceAnalysis> result, IReadOnlyList<FaceCandidate> candidates) =>
        result.Where((r, i) => !candidates[i].ByEyePair || r.Eyes is not null).ToList();

    /// <summary>
    /// Gözler ve en büyük yüzün (özne; göz çifti geçişinin yüzleri hariç, bkz. <see cref="FaceCandidate.ByEyePair"/>) ölçek
    /// normalize keskinliği tam çözünürlükten ölçülür. İkinci çözmeyi yalnız göz analizi tetikler (yüz ≥
    /// <see cref="FaceDetectionOptions.MinEyeAnalysisWidth"/>); yüz keskinliği onu paylaşır, kendi başına çözme yaptırmaz
    /// (hız, Bölüm 7.5). Önizleme analiz çözünürlüğünden büyük değilse analiz karesi kullanılır.
    /// </summary>
    private (List<FaceAnalysis> Faces, double? FaceScore) AnalyzeFaces(
        PreviewImage preview,
        ExifOrientation orientation,
        Mat frame,
        IReadOnlyList<FaceCandidate> candidates,
        Dictionary<int, FaceCandidate> covered,
        bool fullDecode,
        FaceCandidate? largest)
    {
        // Model yüzlerinin gözü analiz karesinden ölçülür (Aşama 26): düğün setinde 1024'te ayrım tam çözünürlükteki kadar iyi
        // (kapalı en yüksek 0,16, açık en düşük ikinci 0,38) ve ek çözme yok (26 MP tam çözme kareyi 4 kat yavaşlatıyordu).
        var result = candidates
            .Select(c => c.ByModel && models is not null
                ? new FaceAnalysis(c.Bounds, models.Eyes(frame, c), ByModel: true)
                : new FaceAnalysis(c.Bounds, null))
            .ToList();
        if (candidates.Count == 0)
        {
            return (result, null);
        }

        var upscale = Math.Max(preview.Width, preview.Height) > Math.Max(frame.Width, frame.Height);
        // Kural tabanlı göz ölçüsü büyük kural yüzünde; tam çözme yüz keskinliği için de kullanılır (en büyük yüz model yüzü olabilir).
        var eligible = Enumerable.Range(0, candidates.Count)
            .Where(i => !candidates[i].ByModel && candidates[i].Bounds.Width >= _options.MinEyeAnalysisWidth)
            .ToList();
        if (!fullDecode && upscale)
        {
            return (Confirmed(result, candidates), null); // göz analizi yok: yalnız yüz keskinliği için tam çözme yapılmaz
        }

        Mat? decoded = null;
        if (upscale)
        {
            // Tam çözünürlüklü kare (24 MP ≈ 72 MB) yalnız ölçüm boyunca yaşar; aynı anda en çok
            // MaxConcurrentFullDecodes tane tutulur ki çok çekirdekte özel bellek şişmesin (bulgu F6).
            _fullDecodeSlots.Wait();
            Interlocked.Increment(ref _fullDecodeCount);
            var active = Interlocked.Increment(ref _activeFullDecodes);
            for (var peak = Volatile.Read(ref _peakFullDecodes); active > peak; peak = Volatile.Read(ref _peakFullDecodes))
            {
                Interlocked.CompareExchange(ref _peakFullDecodes, active, peak);
            }
        }

        try
        {
            if (upscale)
            {
                decoded = FrameDecoder.Decode(preview, orientation, int.MaxValue);
            }

            var full = decoded ?? frame;
            var scale = full.Width / (double)frame.Width;
            foreach (var i in eligible)
            {
                if (!candidates[i].ByModel || models is null)
                {
                    result[i] = result[i] with { Eyes = eyes.Analyze(full, candidates[i].Scale(scale)) };
                }
            }

            // Model yüzünün örttüğü kural yüzü büyükse onun göz ölçüsü de alınır: tekil göz kuralında ikinci, bağımsız kanıt.
            foreach (var (index, rule) in covered.Where(c => c.Value.Bounds.Width >= _options.MinEyeAnalysisWidth))
            {
                result[index] = WithRuleEyes(result[index], eyes.Analyze(full, rule.Scale(scale)));
            }

            return (Confirmed(result, candidates), largest is null ? null : sharpness.FaceSharpness(full, largest.Scale(scale).Bounds));
        }
        finally
        {
            decoded?.Dispose();
            if (upscale)
            {
                Interlocked.Decrement(ref _activeFullDecodes);
                _fullDecodeSlots.Release();
            }
        }
    }
}
