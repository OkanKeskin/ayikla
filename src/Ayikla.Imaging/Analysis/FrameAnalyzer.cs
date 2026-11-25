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
    FaceDetectionOptions? options = null) : IFrameAnalyzer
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

    public static FrameAnalyzer CreateDefault(FaceDetectionOptions? options = null) =>
        new(new SharpnessAnalyzer(), new ExposureAnalyzer(), new DifferenceHasher(), new FaceRegionFinder(options), new EyeStateAnalyzer(options), options);

    public AnalyzedFrame Analyze(PreviewImage preview, ExifOrientation orientation, FocusPoint? focus = null)
    {
        using var frame = FrameDecoder.Decode(preview, orientation, AnalysisLongEdge);
        using var gray = new Mat();
        Cv2.CvtColor(frame, gray, ColorConversionCodes.BGR2GRAY);

        var candidates = faces.Find(frame);

        // Keskinlik yalnız bileşen geçişinin yüzlerinden: göz çifti kutusu (Aşama 8) düz tene kayabilir.
        var subjects = candidates.Where(c => !c.ByEyePair).Select(c => c.Bounds).ToList();
        var frameSharpness = sharpness.Analyze(gray, subjects.Count > 0 ? subjects : null);
        var (faceResults, faceScore) = AnalyzeFaces(preview, orientation, frame, candidates);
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
            MeasureFocus(preview, frame, orientation, focus));

        using var thumbnail = FrameDecoder.Resize(frame, ThumbnailLongEdge);
        return new AnalyzedFrame(analysis, FrameDecoder.EncodeJpeg(thumbnail, ThumbnailRenderer.JpegQuality));
    }

    /// <summary>
    /// Kameranın odak noktasında kare pencerenin ölçek normalize keskinliği (yüz keskinliği ölçüsü), analiz karesinde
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
        return new FocusAnalysis(point.X, point.Y, size, point.Approximate, sharpness.FaceSharpness(source, new Rect(x, y, side, side)));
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
        PreviewImage preview, ExifOrientation orientation, Mat frame, IReadOnlyList<FaceCandidate> candidates)
    {
        var result = candidates.Select(c => new FaceAnalysis(c.Bounds, null)).ToList();
        if (candidates.Count == 0)
        {
            return (result, null);
        }

        var upscale = Math.Max(preview.Width, preview.Height) > Math.Max(frame.Width, frame.Height);
        var largest = candidates.Where(c => !c.ByEyePair).MaxBy(c => c.Bounds.Width * c.Bounds.Height);
        var eligible = Enumerable.Range(0, candidates.Count).Where(i => candidates[i].Bounds.Width >= _options.MinEyeAnalysisWidth).ToList();
        if (eligible.Count == 0 && upscale)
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
                result[i] = result[i] with { Eyes = eyes.Analyze(full, candidates[i].Scale(scale)) };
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
