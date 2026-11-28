using Ayikla.Core.Analysis;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

/// <summary>
/// Aşama 28: kişiye özel göz açıklığı tabanı. Seri çekimi olmayan karede model ölçüsü, aynı kişinin (görünüm imzası) çekimdeki
/// olağan açıklığıyla karşılaştırılır.
/// </summary>
public class PersonBaselineTests
{
    private static readonly DateTime Start = new(2026, 6, 13, 14, 0, 0);
    private readonly ThresholdEngine _engine = new();

    private static CullSettings Eyes(Sensitivity sensitivity) =>
        CullSettings.Default with { ClosedEyes = new CategorySettings(true, sensitivity), SimilarEnabled = false };

    /// <summary>Birbirinden tümüyle farklı görünüm imzası: kıyafet ve saç histogramında tek dolu kutu.</summary>
    internal static FaceAppearance Look(int person)
    {
        var clothing = new float[54];
        var hair = new float[54];
        clothing[person % 54] = 1;
        hair[person / 54 % 54] = 1;
        return new FaceAppearance(clothing, hair, []);
    }

    private static FaceMetrics Person(int person, double openness, double cx = 0.3) =>
        new(cx, 0.4, 0.2, openness, Look(person), ByModel: true);

    /// <summary>Tekil kare: bir dakika arayla (seri oluşmaz).</summary>
    private static PhotoMetrics Shot(int i, params FaceMetrics[] faces) =>
        new($"f{i:D5}.NEF", Start.AddMinutes(i), 500, BlurKind.Defocus, 120, 0, 0, ExposureFlag.None, (ulong)i * 0x9E3779B97F4A7C15UL, faces);

    private static Finding? EyeFinding(ThresholdResult result, int i) =>
        result.Verdicts.FirstOrDefault(v => v.Path == $"f{i:D5}.NEF")?.Findings.FirstOrDefault(f => f.Reason == CullReason.ClosedEyes);

    private static List<PhotoMetrics> Shoot(params double[] openness) =>
        openness.Select((o, i) => Shot(i, Person(0, o))).ToList();

    [Fact]
    public void Single_frame_far_below_the_persons_usual_openness_is_flagged()
    {
        // Etiketli sette "GÖZ KAPALI NET2": model 0,00, kural ölçüsü yok; aynı kişi öbür karelerde ~0,87. Mutlak kural (iki
        // yöntem anlaşmalı) kaçırıyordu.
        var shoot = Shoot(0.80, 0.85, 0.90, 0.82, 0.0);

        var finding = EyeFinding(_engine.Run(shoot, Eyes(Sensitivity.Medium)), 4);

        Assert.NotNull(finding);
        Assert.Equal(Confidence.Low, finding.Confidence);
        Assert.Equal("Göz açıklığı 0,00; bu kişinin çekimdeki olağan açıklığı 0,85 (olası)", finding.Explanation);
        Assert.All(Enumerable.Range(0, 4), i => Assert.Null(EyeFinding(_engine.Run(shoot, Eyes(Sensitivity.High)), i)));
    }

    [Fact]
    public void Baseline_needs_four_frames_of_that_person()
    {
        Assert.Null(EyeFinding(_engine.Run(Shoot(0.85, 0.90, 0.0), Eyes(Sensitivity.High)), 2));
    }

    [Fact]
    public void Narrow_eyed_person_is_measured_against_their_own_eyes()
    {
        // Gülümseyen / dar gözlü kişide model ölçüsü açık gözde de düşük: taban 0,5'in altındaysa kural uygulanmaz.
        Assert.Null(EyeFinding(_engine.Run(Shoot(0.30, 0.35, 0.32, 0.28, 0.02), Eyes(Sensitivity.High)), 4));
    }

    [Fact]
    public void Another_persons_eyes_are_not_the_baseline()
    {
        var shoot = Shoot(0.80, 0.85, 0.90, 0.82);
        shoot.Add(Shot(4, Person(1, 0.0)));

        Assert.Null(EyeFinding(_engine.Run(shoot, Eyes(Sensitivity.High)), 4));
    }

    [Fact]
    public void Look_alikes_in_one_frame_are_different_people()
    {
        // Açık sette üniformalı toplu fotoğraf: aynı görünümlü 17 yüz tek kişi sayılıyordu. Karede kişi başına bir yüz.
        var crowd = Shot(0, Person(0, 0.8, 0.1), Person(0, 0.85, 0.3), Person(0, 0.9, 0.5), Person(0, 0.82, 0.7), Person(0, 0.0, 0.9));

        Assert.Null(EyeFinding(_engine.Run([crowd], Eyes(Sensitivity.High)), 0));
    }

    [Theory]
    [InlineData(Sensitivity.Low, false)]
    [InlineData(Sensitivity.Medium, false)]
    [InlineData(Sensitivity.High, true)]
    public void Ratio_is_stricter_than_within_a_burst(Sensitivity sensitivity, bool flagged)
    {
        // Düğün setinde DSC03358 (açık göz 0,38, kişi tabanı 0,67) seri oranıyla (Yüksek 0,6) işaretleniyordu. Başka sahneyle
        // ve görünümle eşleşme seriden zayıf kanıt: oran Düşük 0,30 · Orta 0,40 · Yüksek 0,50.
        var shoot = Shoot(0.80, 0.85, 0.90, 0.82, 0.38);

        Assert.Equal(flagged, EyeFinding(_engine.Run(shoot, Eyes(sensitivity)), 4) is not null);
    }

    [Fact]
    public void Burst_comparison_stays_the_stronger_finding()
    {
        // Seride karşılaştırılan kare seri bulgusunu (Orta güven) alır; kişi tabanı yalnız karşılaştırılamayan yüzler için.
        var shoot = Shoot(0.80, 0.85, 0.90, 0.82);
        shoot.Add(new PhotoMetrics("f00004.NEF", Start.AddMinutes(10), 500, BlurKind.Defocus, 120, 0, 0, ExposureFlag.None, 7, [Person(0, 0.86)]));
        shoot.Add(new PhotoMetrics("f00005.NEF", Start.AddMinutes(10).AddSeconds(0.5), 500, BlurKind.Defocus, 120, 0, 0, ExposureFlag.None, 7, [Person(0, 0.0)]));

        var finding = EyeFinding(_engine.Run(shoot, Eyes(Sensitivity.Medium)), 5);

        Assert.NotNull(finding);
        Assert.Equal(Confidence.Medium, finding.Confidence);
    }

    [Fact]
    public void Rule_based_faces_have_no_person_baseline()
    {
        var shoot = Shoot(0.80, 0.85, 0.90, 0.82);
        shoot.Add(Shot(4, new FaceMetrics(0.3, 0.4, 0.2, 0.3, Look(0))));

        Assert.Null(EyeFinding(_engine.Run(shoot, Eyes(Sensitivity.High)), 4));
    }

    [Fact]
    public void Baseline_holds_when_important_people_are_chosen()
    {
        // Önemli kişi odağı yüzleri adlarıyla kopyalar; taban tüm çekimden, görünüm imzasıyla bulunur.
        var shoot = Shoot(0.80, 0.85, 0.90, 0.82, 0.0);
        var settings = Eyes(Sensitivity.Medium) with { Focus = [new ImportantPerson("Gelin", Look(0))] };

        var finding = EyeFinding(_engine.Run(shoot, settings), 4);

        Assert.NotNull(finding);
        Assert.EndsWith("(olası) · Gelin", finding.Explanation, StringComparison.Ordinal);
    }
}
