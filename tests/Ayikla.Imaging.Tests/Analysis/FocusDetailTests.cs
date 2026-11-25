using Ayikla.Imaging.Analysis;
using OpenCvSharp;
using static Ayikla.Imaging.Tests.TestImages;

namespace Ayikla.Imaging.Tests.Analysis;

/// <summary>
/// Aşama 24: odak noktasında ayrıntı oranı (ince / kaba ölçek Laplacian enerjisi). Varyans / parlaklık² ölçüsü içeriğe ve
/// kontrasta çok bağlıydı (kullanıcının Sony setinde net karelerde 2,7–90); oran ayrıntının ne kadarının ince ölçekte
/// kaldığını ölçer; kontrasta, parlaklığa ve (telafiyle) gürültüye dayanıklı. Düğün setinde bulanık / net çift sıralaması %75 → %78.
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

    [Theory]
    [InlineData(0.5)]
    [InlineData(0.25)]
    [InlineData(0.1)]
    public void Detail_does_not_depend_on_contrast_or_brightness(double contrast)
    {
        // Flama, sis, loş salon, koyu takım: kontrast düşer, parlaklık kayar; netlik aynı. Son inceleme: kaba ölçek 8 bite
        // yuvarlanınca %10 kontrastta oran σ≈1 bulanıklık gibi düşüyordu.
        using var sharp = Texture(256, 256);
        using var flat = new Mat();
        sharp.ConvertTo(flat, -1, contrast, 128 * (1 - contrast));

        var full = _analyzer.FocusDetail(sharp, Window)!.Value;
        var low = _analyzer.FocusDetail(flat, Window)!.Value;

        Assert.True(low / full is > 0.9 and < 1.1, $"kontrast {contrast}: {low:F2} / {full:F2}");
    }

    [Fact]
    public void Noisy_defocused_window_does_not_look_sharp()
    {
        // Son inceleme: yüksek ISO gürültüsü ince ölçekte kalıp kaba ölçekte silinince oran tersine dönüyordu (gürültülü σ4
        // bulanık pencere net pencereden yüksek). Bölüm 5.2.1: gürültü skoru şişirmesin.
        using var sharp = Texture(256, 256);
        var previous = double.MaxValue;
        foreach (var sigma in new[] { 0.0, 1.5, 2.5, 4.0 })
        {
            using var image = sigma == 0 ? sharp.Clone() : Blurred(sharp, sigma);
            using var noise = new Mat(image.Size(), MatType.CV_16SC3);
            Cv2.Randn(noise, Scalar.All(0), Scalar.All(3));
            using var noisy = new Mat();
            image.ConvertTo(noisy, MatType.CV_16SC3);
            Cv2.Add(noisy, noise, noisy);
            noisy.ConvertTo(noisy, MatType.CV_8UC3);

            var detail = _analyzer.FocusDetail(noisy, Window)!.Value;

            Assert.True(detail < previous, $"gürültülü σ {sigma}: {detail:F2} ≥ {previous:F2}");
            previous = detail;
        }
    }

    [Fact]
    public void Heavily_defocused_fine_texture_scores_low_instead_of_no_evidence()
    {
        // Son inceleme: odak çok kaçınca ince doku kontrastını yitirip "düz" sayılıyor, kural kareyi atlıyordu.
        // Küçük (2–4 px) dikdörtgenlerden ince doku: kumaş, dantel, yaprak. (Saf beyaz gürültü sensör gürültüsünden ayırt
        // edilemez; gürültü telafisi onu kanıt saymaz.)
        using var fine = new Mat(256, 256, MatType.CV_8UC3, Scalar.All(128));
        var random = new Random(5);
        for (var i = 0; i < 3000; i++)
        {
            var rect = new Rect(random.Next(256), random.Next(256), random.Next(2, 5), random.Next(2, 5));
            Cv2.Rectangle(fine, rect, Scalar.All(random.Next(70, 186)), -1);
        }

        using var defocused = Blurred(fine, 6);

        var sharp = _analyzer.FocusDetail(fine, Window)!.Value;
        var soft = _analyzer.FocusDetail(defocused, Window);

        Assert.NotNull(soft);
        Assert.True(soft < 0.5 * sharp, $"bulanık {soft:F2}, net {sharp:F2}");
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
