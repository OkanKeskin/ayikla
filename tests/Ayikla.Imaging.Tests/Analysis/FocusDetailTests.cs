using Ayikla.Imaging.Analysis;
using OpenCvSharp;
using static Ayikla.Imaging.Tests.TestImages;

namespace Ayikla.Imaging.Tests.Analysis;

/// <summary>
/// Aşama 24: odak noktasında ayrıntı oranı (ince / kaba ölçek Laplacian enerjisi). Varyans / parlaklık² ölçüsü içeriğe ve
/// kontrasta çok bağlıydı (kullanıcının Sony setinde net karelerde 2,7–90); oran ayrıntının ne kadarının ince ölçekte
/// kaldığını ölçer. Düğün setinde bulanık / net ayrımı (AUC) 0,75'ten 0,87'ye çıktı.
/// </summary>
public class FocusDetailTests
{
    private readonly SharpnessAnalyzer _analyzer = new();

    private static readonly Rect Window = new(0, 0, 256, 256);

    private static Mat Blurred(Mat source, double sigma)
    {
        var result = new Mat();
        Cv2.GaussianBlur(source, result, new Size(0, 0), sigma);
        return result;
    }

    [Fact]
    public void Detail_drops_monotonically_with_blur()
    {
        using var sharp = Texture(256, 256);
        var previous = double.MaxValue;
        foreach (var sigma in new[] { 0.0, 0.8, 1.5, 2.5, 4.0 })
        {
            using var image = sigma == 0 ? sharp.Clone() : Blurred(sharp, sigma);
            var detail = _analyzer.FocusDetail(image, Window)!.Value;

            Assert.True(detail < previous, $"σ {sigma}: {detail:F2} ≥ {previous:F2}");
            previous = detail;
        }
    }

    [Fact]
    public void Detail_does_not_depend_on_contrast_or_brightness()
    {
        // Flama, sis, karanlık ortam: kontrast yarıya iner, parlaklık kayar; netlik aynı.
        using var sharp = Texture(256, 256);
        using var flat = new Mat();
        sharp.ConvertTo(flat, -1, 0.5, 90);

        var full = _analyzer.FocusDetail(sharp, Window)!.Value;
        var low = _analyzer.FocusDetail(flat, Window)!.Value;

        Assert.InRange(low / full, 0.9, 1.1);
    }

    [Fact]
    public void Flat_window_has_no_evidence()
    {
        using var flat = new Mat(256, 256, MatType.CV_8UC3, Scalar.All(140));

        Assert.Null(_analyzer.FocusDetail(flat, Window));
    }

    [Fact]
    public void Window_is_clipped_to_the_image()
    {
        using var sharp = Texture(200, 200);

        Assert.NotNull(_analyzer.FocusDetail(sharp, new Rect(100, 100, 256, 256)));
        Assert.Null(_analyzer.FocusDetail(sharp, new Rect(190, 190, 256, 256))); // 10 px: ayrıntı yok
    }
}
