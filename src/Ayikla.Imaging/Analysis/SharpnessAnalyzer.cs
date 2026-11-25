using Ayikla.Core.Analysis;
using OpenCvSharp;

namespace Ayikla.Imaging.Analysis;

/// <summary>
/// Keskinlik (Bölüm 5.2): 3×3 Gauss sonrası 6×6 ızgarada hücre başına Laplacian varyansı; kare skoru en keskin
/// 3 hücrenin ortalamasıdır (bilerek bulanık arka planlı portreler cezalandırılmasın). Yüz verilirse yüz bölgesi
/// ağırlıklıdır.
/// <para>
/// Hareket / odak dışı ayrımı Sobel X/Y gradyanlarından yapılır, ancak spec'teki "yön histogramı" yerine yön başına
/// <b>ince / kaba ölçek enerji oranı</b> kullanılır. Histogram sahnede hangi yönde ne kadar yapı olduğunu ölçer;
/// gerçek fotoğraflarda (bina, ufuk) keskin kareler bile güçlü yön gösterdiği için hareketi odak dışından
/// ayıramadı (ölçüm: ledger, Task 3). Oran ise o yönde ince ayrıntının ne kadar kaybolduğunu ölçer: sahnede o yönde
/// az yapı varsa pay ve payda birlikte küçülür. Odak dışında oran her yönde birlikte düşer; harekette yalnızca
/// hareket yönünde düşer.
/// </para>
/// </summary>
public sealed class SharpnessAnalyzer : ISharpnessAnalyzer
{
    public const int GridSize = 6;
    public const int TopCellCount = 3;

    /// <summary>Yüz skoru ağırlığı. Spec ağırlık vermiyor; yüzün odakta olması karenin asıl ölçütü (plan kararı).</summary>
    public const double FaceWeight = 0.7;

    /// <summary>Kaba ölçek: ince ayrıntıyı silen Gauss σ'sı (analiz çözünürlüğü 1024 px).</summary>
    private const double CoarseSigma = 2.0;

    /// <summary>Yön taraması adımı (derece).</summary>
    private const int AngleStep = 5;

    /// <summary>
    /// Yönlülük (1 − en düşük oran / en yüksek oran) bu eşiği aşarsa bulanıklık hareket kaynaklı sayılır.
    /// Kalibrasyon: ledger, Task 3.
    /// </summary>
    public const double MotionThreshold = 0.15;

    /// <summary>Yüz keskinliği bu genişliğe ölçeklenmiş yüzde ölçülür (farklı boyuttaki yüzler karşılaştırılabilsin).</summary>
    public const int FaceSharpnessWidth = 256;

    /// <summary>Tam çözünürlükte bundan dar yüzde ayrıntı yok: yüz keskinliği ölçülmez.</summary>
    public const int MinFaceSharpnessWidth = 128;

    /// <summary>Yüz kutusunun ortadaki bu oranı ölçülür: kenardaki arka plan (keskin jaluzi, bambu) girmesin.</summary>
    public const double FaceSharpnessCore = 0.8;

    /// <summary>Normalizasyonda ortalama parlaklığın tabanı: neredeyse siyah yüzde oran patlamasın.</summary>
    private const double MinFaceMean = 16;

    /// <summary>
    /// Ölçek: Laplacian varyansı / ortalama parlaklık² × 10⁴. Pozlama farkı (karanlık / parlak kare) parlaklığı ve
    /// kontrastı birlikte ölçekler; oran bundan bağımsızdır (etiketli çekim: karanlık karelerin yüzü ham varyansta
    /// bulanık kadar düşük çıkıyordu).
    /// </summary>
    private const double FaceSharpnessScale = 1e4;

    /// <summary>Ayrıntı oranının kaba ölçeği (Gauss σ, piksel).</summary>
    public const double DetailCoarseSigma = 2.0;

    /// <summary>Bundan dar pencerede ayrıntı oranı ölçülmez.</summary>
    public const int MinDetailWindow = 32;

    /// <summary>
    /// Gri standart sapması bunun altındaki pencere düzdür (gökyüzü, duvar): netlik kanıtı yok. Düşük tutulur: çok bulanık
    /// ince doku da kontrastını yitirir, "kanıt yok" değil düşük skor almalı (Aşama 24 son inceleme).
    /// </summary>
    public const double MinDetailContrast = 1.5;

    public double? FocusDetail(Mat bgr, Rect window)
    {
        ArgumentNullException.ThrowIfNull(bgr);
        var area = window & new Rect(0, 0, bgr.Width, bgr.Height);
        if (area.Width < MinDetailWindow || area.Height < MinDetailWindow)
        {
            return null;
        }

        using var roi = new Mat(bgr, area);
        using var gray8 = new Mat();
        if (roi.Channels() == 1)
        {
            roi.CopyTo(gray8);
        }
        else
        {
            Cv2.CvtColor(roi, gray8, ColorConversionCodes.BGR2GRAY);
        }

        // Kayan noktada: kaba ölçek 8 bite yuvarlanınca yuvarlama gürültüsü düşük kontrastta paydayı şişiriyordu.
        using var gray = new Mat();
        gray8.ConvertTo(gray, MatType.CV_32F);
        Cv2.MeanStdDev(gray, out _, out var contrast);
        if (contrast.Val0 < MinDetailContrast)
        {
            return null;
        }

        // İnce ölçek de 3×3 Gauss sonrası (Bölüm 5.2.1): ISO gürültüsü payda değil payı şişirip bulanık pencereyi net
        // gösteriyordu.
        using var denoised = new Mat();
        Cv2.GaussianBlur(gray, denoised, new Size(3, 3), 0);
        using var fine = new Mat();
        Cv2.Laplacian(denoised, fine, MatType.CV_32F, 3);
        Cv2.MeanStdDev(fine, out _, out var fineEnergy);
        using var smooth = new Mat();
        Cv2.GaussianBlur(gray, smooth, new Size(0, 0), DetailCoarseSigma);
        using var coarse = new Mat();
        Cv2.Laplacian(smooth, coarse, MatType.CV_32F, 3);
        Cv2.MeanStdDev(coarse, out _, out var coarseEnergy);

        // Gürültünün iki ölçekteki payı çıkarılır (Immerkær tahmini × çekirdeğin enerji kazancı): gürültü ince ölçekte kalıp
        // kaba ölçekte silindiği için gürültülü bulanık pencere oran olarak net görünüyordu (son inceleme).
        var noise = NoiseSigma(gray);
        var fineSquared = (fineEnergy.Val0 * fineEnergy.Val0) - (noise * noise * FineNoiseGain);
        var coarseSquared = (coarseEnergy.Val0 * coarseEnergy.Val0) - (noise * noise * CoarseNoiseGain);
        if (coarseSquared <= 1e-6)
        {
            return null;
        }

        return Math.Sqrt(Math.Max(fineSquared, 0) / coarseSquared);
    }

    /// <summary>Beyaz gürültünün ince ölçek süzgecinden (3×3 Gauss + Laplacian) geçince varyans kazancı.</summary>
    private static readonly double FineNoiseGain = KernelEnergy(m =>
    {
        using var smooth = new Mat();
        Cv2.GaussianBlur(m, smooth, new Size(3, 3), 0);
        var result = new Mat();
        Cv2.Laplacian(smooth, result, MatType.CV_32F, 3);
        return result;
    });

    /// <summary>Beyaz gürültünün kaba ölçek süzgecinden (Gauss σ 2 + Laplacian) geçince varyans kazancı.</summary>
    private static readonly double CoarseNoiseGain = KernelEnergy(m =>
    {
        using var smooth = new Mat();
        Cv2.GaussianBlur(m, smooth, new Size(0, 0), DetailCoarseSigma);
        var result = new Mat();
        Cv2.Laplacian(smooth, result, MatType.CV_32F, 3);
        return result;
    });

    /// <summary>Süzgecin dürtü yanıtının kareler toplamı (birim varyanslı beyaz gürültünün çıkış varyansı).</summary>
    private static double KernelEnergy(Func<Mat, Mat> filter)
    {
        using var impulse = new Mat(31, 31, MatType.CV_32F, Scalar.All(0));
        impulse.Set(15, 15, 1f);
        using var response = filter(impulse);
        return Cv2.Norm(response, NormTypes.L2SQR);
    }

    /// <summary>
    /// Görüntü gürültüsünün standart sapması (Immerkær 1996): iki Laplacian farkı çekirdeğinin mutlak yanıtı; yapıdan çok
    /// gürültüye duyarlıdır. Kenar boyunca biraz fazla tahmin eder: net dokulu pencerede payı az da olsa düşürür.
    /// </summary>
    private static double NoiseSigma(Mat gray)
    {
        using var kernel = Mat.FromPixelData(3, 3, MatType.CV_32F, new float[] { 1, -2, 1, -2, 4, -2, 1, -2, 1 });
        using var response = new Mat();
        Cv2.Filter2D(gray, response, MatType.CV_32F, kernel, borderType: BorderTypes.Reflect);
        using var inner = new Mat(response, new Rect(1, 1, gray.Width - 2, gray.Height - 2));
        var sum = Cv2.Norm(inner, NormTypes.L1);
        return Math.Sqrt(Math.PI / 2) * sum / (6.0 * (gray.Width - 2) * (gray.Height - 2));
    }

    public double? FaceSharpness(Mat fullBgr, Rect faceInFull)
    {
        ArgumentNullException.ThrowIfNull(fullBgr);
        var face = faceInFull & new Rect(0, 0, fullBgr.Width, fullBgr.Height);
        if (face.Width < MinFaceSharpnessWidth || face.Height < 2)
        {
            return null;
        }

        var height = Math.Max(2, (int)Math.Round(face.Height * (FaceSharpnessWidth / (double)face.Width)));
        using var crop = new Mat(fullBgr, face);
        using var scaled = new Mat();
        Cv2.Resize(crop, scaled, new Size(FaceSharpnessWidth, height), 0, 0, InterpolationFlags.Area);
        using var gray = new Mat();
        if (scaled.Channels() == 1)
        {
            scaled.CopyTo(gray);
        }
        else
        {
            Cv2.CvtColor(scaled, gray, ColorConversionCodes.BGR2GRAY);
        }

        Cv2.GaussianBlur(gray, gray, new Size(3, 3), 0); // ISO gürültüsü skoru şişirmesin (Bölüm 5.2.1)
        using var laplacian = new Mat();
        Cv2.Laplacian(gray, laplacian, MatType.CV_64F);

        var margin = (1 - FaceSharpnessCore) / 2;
        var core = new Rect(
            (int)(laplacian.Width * margin),
            (int)(laplacian.Height * margin),
            Math.Max(1, (int)(laplacian.Width * FaceSharpnessCore)),
            Math.Max(1, (int)(laplacian.Height * FaceSharpnessCore)));
        using var coreGray = new Mat(gray, core);
        var mean = Math.Max(MinFaceMean, Cv2.Mean(coreGray).Val0);
        return FaceSharpnessScale * Variance(laplacian, core) / (mean * mean);
    }

    public SharpnessResult Analyze(Mat gray, IReadOnlyList<Rect>? faces)
    {
        ArgumentNullException.ThrowIfNull(gray);
        if (gray.Type() != MatType.CV_8UC1)
        {
            throw new ArgumentException("Gri (CV_8UC1) kare bekleniyor.", nameof(gray));
        }

        using var smoothed = new Mat();
        Cv2.GaussianBlur(gray, smoothed, new Size(3, 3), 0); // ISO gürültüsü skoru şişirmesin

        using var laplacian = new Mat();
        Cv2.Laplacian(smoothed, laplacian, MatType.CV_64F);

        var cells = CellVariances(laplacian);
        var topCells = cells.OrderDescending().Take(TopCellCount).Average();

        double? faceScore = null;
        if (faces is { Count: > 0 })
        {
            var bounds = new Rect(0, 0, gray.Width, gray.Height);
            faceScore = faces
                .Select(face => face & bounds)
                .Where(face => face.Width > 1 && face.Height > 1)
                .Select(face => Variance(laplacian, face))
                .DefaultIfEmpty()
                .Max();
        }

        var score = faceScore is { } f ? (FaceWeight * f) + ((1 - FaceWeight) * topCells) : topCells;
        var (directionality, motionAngle) = Directionality(smoothed);

        return new SharpnessResult(
            score,
            cells,
            GridSize,
            faceScore,
            directionality,
            motionAngle,
            Kind: directionality >= MotionThreshold ? BlurKind.Motion : BlurKind.Defocus);
    }

    private static double[] CellVariances(Mat laplacian)
    {
        var cells = new double[GridSize * GridSize];
        for (var row = 0; row < GridSize; row++)
        {
            for (var column = 0; column < GridSize; column++)
            {
                var x0 = column * laplacian.Width / GridSize;
                var y0 = row * laplacian.Height / GridSize;
                var x1 = (column + 1) * laplacian.Width / GridSize;
                var y1 = (row + 1) * laplacian.Height / GridSize;
                cells[(row * GridSize) + column] = Variance(laplacian, new Rect(x0, y0, x1 - x0, y1 - y0));
            }
        }

        return cells;
    }

    private static double Variance(Mat source, Rect region)
    {
        if (region.Width <= 0 || region.Height <= 0)
        {
            return 0; // ızgaradan küçük karede boş hücre (ör. 4×4 JPEG): ayrıntı yok
        }

        using var roi = new Mat(source, region);
        Cv2.MeanStdDev(roi, out _, out var stdDev);
        return stdDev.Val0 * stdDev.Val0;
    }

    /// <summary>
    /// Yön başına ince / kaba ölçek türev enerjisi oranı s(θ). Yönlü türev enerjisi yapı tensöründen kapalı
    /// biçimde: E(θ) = cos²θ·Jxx + 2·sinθ·cosθ·Jxy + sin²θ·Jyy. Dönüş: 1 − min s / max s ve s'nin en düşük
    /// olduğu açı (ince ayrıntının en çok kaybolduğu yön = hareket yönü, görüntü koordinatlarında, y aşağı).
    /// </summary>
    private static (double Directionality, double MotionAngle) Directionality(Mat smoothed)
    {
        var fine = StructureTensor(smoothed);

        using var coarseImage = new Mat();
        Cv2.GaussianBlur(smoothed, coarseImage, new Size(0, 0), CoarseSigma);
        var coarse = StructureTensor(coarseImage);

        var minRatio = double.MaxValue;
        var maxRatio = 0.0;
        var motionAngle = 0.0;
        for (var degrees = 0; degrees < 180; degrees += AngleStep)
        {
            var radians = degrees * Math.PI / 180;
            var fineEnergy = Energy(fine, radians);
            var coarseEnergy = Energy(coarse, radians);
            if (coarseEnergy <= 1e-9)
            {
                return (0, 0); // düz kare: yön yok
            }

            var ratio = fineEnergy / coarseEnergy;
            if (ratio < minRatio)
            {
                minRatio = ratio;
                motionAngle = degrees;
            }

            maxRatio = Math.Max(maxRatio, ratio);
        }

        return maxRatio <= 0 ? (0, 0) : (1 - (minRatio / maxRatio), motionAngle);
    }

    private static (double Xx, double Xy, double Yy) StructureTensor(Mat image)
    {
        using var gx = new Mat();
        using var gy = new Mat();
        Cv2.Sobel(image, gx, MatType.CV_32F, 1, 0);
        Cv2.Sobel(image, gy, MatType.CV_32F, 0, 1);

        using var xx = gx.Mul(gx).ToMat();
        using var xy = gx.Mul(gy).ToMat();
        using var yy = gy.Mul(gy).ToMat();
        return (Cv2.Mean(xx).Val0, Cv2.Mean(xy).Val0, Cv2.Mean(yy).Val0);
    }

    private static double Energy((double Xx, double Xy, double Yy) tensor, double radians)
    {
        var c = Math.Cos(radians);
        var s = Math.Sin(radians);
        return (c * c * tensor.Xx) + (2 * s * c * tensor.Xy) + (s * s * tensor.Yy);
    }
}
