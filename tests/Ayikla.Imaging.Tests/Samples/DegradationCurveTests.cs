using Ayikla.Core.Analysis;
using Ayikla.Core.Review;

namespace Ayikla.Imaging.Tests.Samples;

/// <summary>
/// Kullanıcının temiz karelerine kontrollü bozma uygulanınca tespit nerede başlıyor (Aşama 7.2, Task 2). Zorunlu olanlar
/// uç seviyeler ve monotonluktur; ara seviyelerin oranları rapora yazılır.
/// </summary>
public class DegradationCurveTests
{
    private static readonly double[] Sigmas = [0.5, 1, 1.5, 2, 3, 4];
    private static readonly int[] Lengths = [1, 3, 5, 9, 15, 25];
    private static readonly double[] Angles = [0, 45, 90];
    private static readonly double[] Evs = [-2, -1.5, -1, -0.5, -0.25, 0.25, 0.5, 1, 1.5];

    private static IEnumerable<Variant> AllVariants() =>
        Sigmas.Prepend(0.25).Select(s => new Variant(Variant.Gaussian, s))
            .Concat(Angles.SelectMany(a => Lengths.Select(l => new Variant(Variant.Motion, l, a))))
            .Concat(Evs.Select(e => new Variant(Variant.Exposure, e)))
            .Concat(new[] { 4.0, 8, 16 }.Select(n => new Variant(Variant.Noise, n)))
            .Append(new Variant(Variant.NoiseThenBlur, 8))
            .Concat(new[] { 60.0, 40 }.Select(q => new Variant(Variant.Recompress, q)));

    private static string Names(IEnumerable<CurvePoint> points) => string.Join(", ", points.Select(p => p.File));

    /// <summary>Her kare için: bir seviyede işaretlendiyse daha güçlü tüm seviyelerde de işaretlenir.</summary>
    private static void AssertMonotonic(IReadOnlyList<Variant> ascending, CullReason reason, Sensitivity s)
    {
        var curves = ascending.Select(DegradationCurves.Measure).ToList();
        for (var level = 1; level < curves.Count; level++)
        {
            var lost = curves[level].Where((p, i) => curves[level - 1][i].Flagged(s, reason) && !p.Flagged(s, reason)).ToList();
            Assert.True(lost.Count == 0, $"{ascending[level]} ({s}): {Names(lost)} daha zayıf seviyede işaretliydi");
        }
    }

    /// <summary>
    /// Belirgin odak kaçması Orta'da her karede yakalanır; σ ≥ 1'den sonra eğri monotondur. σ 0,5 → 1 arasında monoton
    /// değildir (bilinen sınır, Aşama 7.2 F4): hafif bulanıklıkta yüz bulunur ve yüz kuralı işaretler, daha güçlüsünde yüz
    /// kaybolur ve yalnız kare kuralı kalır.
    /// </summary>
    [LabeledShootFact]
    public void Gaussian_blur_curve()
    {
        Assert.True(DegradationCurves.CleanCount >= 15, $"temiz kare {DegradationCurves.CleanCount}");
        foreach (var sigma in Sigmas.Where(s => s >= 2))
        {
            var missed = DegradationCurves.Measure(new Variant(Variant.Gaussian, sigma)).Where(p => !p.Flagged(Sensitivity.Medium, CullReason.Blurry)).ToList();
            Assert.True(missed.Count == 0, $"σ {sigma}: kaçan {Names(missed)}");
        }

        foreach (var s in DegradationCurves.Sensitivities)
        {
            AssertMonotonic(Sigmas.Where(x => x >= 1).Select(x => new Variant(Variant.Gaussian, x)).ToList(), CullReason.Blurry, s);
        }
    }

    /// <summary>
    /// Ağır hareket bulanıklığı (25 px, 1024 biriminde) Orta'da karelerin en az %90'ında, Yüksek'te hepsinde; 15 px
    /// Yüksek'te en az %90'ında yakalanır ve çoğunlukla "hareket" etiketi alır. Bilinen sınır (Aşama 7.2 F3): yön
    /// boyunca uzanan yapı (yatay jaluzi, yatay hareket) Laplacian'da keskin kalır ve yüz bulanıklıkta kaybolunca kare
    /// skoru karışık kadrajlı (dikey yakın / yatay geniş) setin geniş ölçeğiyle değerlendirilir; ara uzunluklarda eğri
    /// monoton değildir.
    /// </summary>
    [LabeledShootFact]
    public void Motion_blur_curve()
    {
        foreach (var angle in Angles)
        {
            var heavy = DegradationCurves.Measure(new Variant(Variant.Motion, 25, angle));
            var missed = heavy.Where(p => !p.Flagged(Sensitivity.Medium, CullReason.Blurry)).ToList();
            Assert.True(missed.Count * 10 <= heavy.Count, $"25 px {angle}°: Orta'da kaçan {Names(missed)}");
            Assert.All(heavy, p => Assert.True(p.Flagged(Sensitivity.High, CullReason.Blurry), $"25 px {angle}°: Yüksek'te kaçan {p.File}"));

            var strong = DegradationCurves.Measure(new Variant(Variant.Motion, 15, angle));
            var missedHigh = strong.Where(p => !p.Flagged(Sensitivity.High, CullReason.Blurry)).ToList();
            Assert.True(missedHigh.Count * 10 <= strong.Count, $"15 px {angle}°: Yüksek'te kaçan {Names(missedHigh)}");

            foreach (var points in new[] { strong, heavy })
            {
                var flagged = points.Where(p => p.Flagged(Sensitivity.Medium, CullReason.Blurry)).ToList();
                var motion = flagged.Count(p => p.BlurKind(Sensitivity.Medium) == BlurKind.Motion);
                Assert.True(motion * 3 >= flagged.Count * 2, $"{points[0].Variant}: hareket etiketi {motion}/{flagged.Count}");
            }
        }
    }

    /// <summary>
    /// Algılanamayacak kadar hafif bulanıklık (σ 0,25 ya da 1 px hareket, 1024 biriminde; 2048 tabanda 0,5 / 2 px) Düşük
    /// hassasiyette hiçbir karede işaretlenmez. Daha güçlü "hafif" seviyeler (σ 0,5 = 2048'de 1 px) yüz keskinliğini
    /// %40'a kadar düşürür ve sıkı bir stüdyo setinde göreceli olarak gerçekten en yumuşak kare olur; o yüzden sınır burada.
    /// </summary>
    [LabeledShootFact(Skip = "Bulgu F5: gerçek yüz kaybolunca el yüz sayılıyor (açık sette 286 karede bileşen geçişinin 11 sahte yüzü yüz keskinliğine giriyor); Aşama 8 ölçümleri bunları gerçek yüzleri kaybetmeden ayıramadı, ertelendi")]
    public void Imperceptible_blur_is_not_flagged_at_low()
    {
        foreach (var variant in Angles.Select(a => new Variant(Variant.Motion, 1, a)).Prepend(new Variant(Variant.Gaussian, 0.25)))
        {
            var flagged = DegradationCurves.Measure(variant).Where(p => p.Flagged(Sensitivity.Low, CullReason.Blurry)).ToList();
            Assert.True(flagged.Count == 0, $"{variant} Düşük'te işaretlendi: {Names(flagged)}");
        }
    }

    [LabeledShootFact]
    public void Exposure_curve()
    {
        foreach (var ev in Evs.Where(e => Math.Abs(e) >= 1))
        {
            var reason = ev < 0 ? CullReason.Dark : CullReason.Bright;
            var opposite = ev < 0 ? CullReason.Bright : CullReason.Dark;
            var points = DegradationCurves.Measure(new Variant(Variant.Exposure, ev));
            var missed = points.Where(p => !p.Flagged(Sensitivity.Medium, reason)).ToList();
            Assert.True(missed.Count == 0, $"{ev} EV: kaçan {Names(missed)}");
            var wrong = points.Where(p => DegradationCurves.Sensitivities.Any(s => p.Flagged(s, opposite))).ToList();
            Assert.True(wrong.Count == 0, $"{ev} EV ters yönde işaretlendi: {Names(wrong)}");
        }

        foreach (var ev in new[] { -0.25, 0.25 })
        {
            // Orta'da: Yüksek'te taban karenin kendi sapması + 0,25 EV eşiği geçebilir (Yüksek bilerek saldırgan).
            var flagged = DegradationCurves.Measure(new Variant(Variant.Exposure, ev))
                .Where(p => p.Flagged(Sensitivity.Medium, CullReason.Dark) || p.Flagged(Sensitivity.Medium, CullReason.Bright)).ToList();
            Assert.True(flagged.Count == 0, $"{ev} EV Orta'da işaretlendi: {Names(flagged)}");
        }

        foreach (var s in DegradationCurves.Sensitivities)
        {
            AssertMonotonic(Evs.Where(e => e < 0).OrderByDescending(e => e).Select(e => new Variant(Variant.Exposure, e)).ToList(), CullReason.Dark, s);
            AssertMonotonic(Evs.Where(e => e > 0).Order().Select(e => new Variant(Variant.Exposure, e)).ToList(), CullReason.Bright, s);
        }
    }

    [LabeledShootFact(Skip = "Bulgu F5: gerçek yüz kaybolunca el yüz sayılıyor (açık sette 286 karede bileşen geçişinin 11 sahte yüzü yüz keskinliğine giriyor); Aşama 8 ölçümleri bunları gerçek yüzleri kaybetmeden ayıramadı, ertelendi")]
    public void Noise_does_not_look_sharp_or_blurry()
    {
        foreach (var sigma in new[] { 4.0, 8, 16 })
        {
            var flagged = DegradationCurves.Measure(new Variant(Variant.Noise, sigma)).Where(p => p.Flagged(Sensitivity.Medium, CullReason.Blurry)).ToList();
            Assert.True(flagged.Count == 0, $"gürültü {sigma}: bulanık sayıldı {Names(flagged)}");
        }

        var hidden = DegradationCurves.Measure(new Variant(Variant.NoiseThenBlur, 8)).Where(p => !p.Flagged(Sensitivity.Medium, CullReason.Blurry)).ToList();
        Assert.True(hidden.Count == 0, $"gürültü bulanıklığı gizledi: {Names(hidden)}");
    }

    [LabeledShootFact]
    public void Recompression_is_not_a_defect()
    {
        foreach (var quality in new[] { 60.0, 40 })
        {
            var flagged = DegradationCurves.Measure(new Variant(Variant.Recompress, quality)).Where(p => p.Findings[Sensitivity.Medium].Count > 0).ToList();
            Assert.True(flagged.Count == 0, $"kalite {quality}: {string.Join(", ", flagged.Select(p => $"{p.File} {string.Join("/", p.Findings[Sensitivity.Medium].Select(f => f.Reason))}"))}");
        }
    }

    [LabeledShootFact]
    public void Curve_report_is_written()
    {
        var path = Path.Combine(SampleFiles.Directory, "bozma-rapor.md");
        File.WriteAllText(path, DegradationCurves.ToMarkdown(AllVariants()));
        Assert.True(new FileInfo(path).Length > 0);
    }

    /// <summary>
    /// Aşama 38: karartılan net kare (yüzü bulunamayacak kadar karanlık: −3, −4 EV) hiçbir hassasiyette bulanık sayılmaz; aynı
    /// karartma belirgin bulanık (σ 2) kareyi gizlemez.
    /// </summary>
    [LabeledShootFact]
    public void Darkening_neither_fakes_nor_hides_blur()
    {
        foreach (var ev in new[] { -3.0, -4 })
        {
            var sharp = DegradationCurves.Measure(new Variant(Variant.Exposure, ev));
            var wrong = sharp.Where(p => DegradationCurves.Sensitivities.Any(s => p.Flagged(s, CullReason.Blurry))).ToList();
            Assert.True(wrong.Count == 0, $"{ev} EV net kare bulanık sayıldı: {Names(wrong)}");

            var missed = DegradationCurves.Measure(new Variant(Variant.BlurThenDarken, ev)).Where(p => !p.Flagged(Sensitivity.Medium, CullReason.Blurry)).ToList();
            Assert.True(missed.Count == 0, $"{ev} EV bulanık kare kaçtı: {Names(missed)}");
        }
    }
}
