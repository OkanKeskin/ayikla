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
