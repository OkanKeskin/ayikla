using Ayikla.Core.Analysis;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

/// <summary>
/// Aşama 39: seride ya da sahnede bulanık sayılmayan bir kare varken bulanık işaretli kare önerilmez. Karanlık ama net karenin
/// ham skoru, aydınlık ama bulanık kareninkinden düşük olabilir.
/// </summary>
public class BlurryRecommendationTests
{
    private static readonly DateTime Start = new(2026, 12, 23, 14, 0, 0);

    private static PhotoMetrics Frame(string name, double seconds, double sharpness, double luma, ulong hash = 0) =>
        new(name, Start.AddSeconds(seconds), sharpness, BlurKind.Defocus, luma, 0, 0, ExposureFlag.None, hash);

    /// <summary>30 sıradan tekil kare (parlaklık 145–155, keskinlik ~120; dHash hepsinden uzak) ve denenen kareler.</summary>
    private static ThresholdResult Run(CullSettings settings, params PhotoMetrics[] tested) =>
        new ThresholdEngine().Run(
            [.. Enumerable.Range(0, 30).Select(i => Frame($"n{i:D2}.JPG", i * 10, 120 * Math.Exp(((i % 11) - 5) * 0.06), 145 + (i % 11), ulong.MaxValue)), .. tested],
            settings);

    private static readonly PhotoMetrics DarkSharp = Frame("dark.JPG", 400, 13, 34);
    private static readonly PhotoMetrics BrightBlurry = Frame("blurry.JPG", 401, 30, 150);

    private static string? SceneBest(ThresholdResult result, params PhotoMetrics[] tested)
    {
        var scene = Assert.Single(result.Scenes, s => s.Members.Contains(30));
        Assert.Equal(tested.Length, scene.Members.Count);
        return tested[scene.Recommended - 30].Path;
    }

    [Fact]
    public void Dark_sharp_frame_is_recommended_over_a_bright_blurry_one()
    {
        var result = Run(CullSettings.Default, DarkSharp, BrightBlurry);

        Assert.Contains(result.Verdicts.Single(v => v.Path == "blurry.JPG").Findings, f => f.Reason == CullReason.Blurry);
        Assert.Equal(["dark.JPG"], result.RecommendedPaths);
        Assert.Equal("dark.JPG", SceneBest(result, DarkSharp, BrightBlurry));
    }

    [Fact]
    public void Scene_of_single_frames_follows_the_same_rule()
    {
        var blurry = BrightBlurry with { CaptureTime = Start.AddSeconds(410) }; // 10 sn: seri değil, aynı sahne

        var result = Run(CullSettings.Default, DarkSharp, blurry);

        Assert.Empty(result.Bursts);
        Assert.Equal("dark.JPG", SceneBest(result, DarkSharp, blurry));
    }

    [Fact]
    public void Blurry_category_switched_off_does_not_change_the_recommendation()
    {
        // Göz durumundaki gibi: kategori yalnız incelemeye düşmeyi kapatır.
        var result = Run(CullSettings.Default with { Blurry = new CategorySettings(false, Sensitivity.Medium) }, DarkSharp, BrightBlurry);

        Assert.DoesNotContain(result.Verdicts.SelectMany(v => v.Findings), f => f.Reason == CullReason.Blurry);
        Assert.Equal(["dark.JPG"], result.RecommendedPaths);
    }

    [Fact]
    public void Well_exposed_sharp_frame_still_wins_over_a_dark_sharp_one() =>
        Assert.Equal(["good.JPG"], Run(CullSettings.Default, DarkSharp, Frame("good.JPG", 401, 100, 150)).RecommendedPaths);

    [Fact]
    public void If_every_frame_is_blurry_the_sharpest_is_recommended() =>
        Assert.Equal(["b.JPG"], Run(CullSettings.Default, Frame("a.JPG", 400, 20, 150), Frame("b.JPG", 401, 30, 150)).RecommendedPaths);

    [Fact]
    public void Sharp_face_wins_over_a_sharp_background()
    {
        // Her adayda yüz var: yüzü net, fonu yumuşak kare (kare skoruyla "bulanık") odağı fona kaçmış kareye yenilmez.
        var set = Enumerable.Range(0, 30).Select(i => Frame($"n{i:D2}.JPG", i * 10, 120 * Math.Exp(((i % 11) - 5) * 0.03), 150, ulong.MaxValue) with { FaceSharpness = 40 + (i % 5) - 2 })
            .Append(Frame("face.JPG", 400, 70, 150) with { FaceSharpness = 40 })
            .Append(Frame("background.JPG", 401, 120, 150) with { FaceSharpness = 24 }).ToList();

        var result = new ThresholdEngine().Run(set, CullSettings.Default);

        Assert.Equal(["face.JPG"], result.Verdicts.Where(v => v.Findings.Any(f => f.Reason == CullReason.Blurry)).Select(v => v.Path));
        Assert.Equal(["face.JPG"], result.RecommendedPaths);
    }

    [Fact]
    public void Darker_of_two_equally_sharp_frames_is_not_recommended()
    {
        // Dağınık ışık: 77 "karanlık" sayılmaz (ham skoru "bulanık" görünür), 40 sayılır; ikisi de aynı netlikte.
        var set = Enumerable.Range(0, 40).Select(i => Frame($"n{i:D2}.JPG", i * 10, 120, 110 + (i % 9 * 10), ulong.MaxValue))
            .Append(Frame("less-dark.JPG", 500, 45, 77)).Append(Frame("darker.JPG", 501, 17, 40)).ToList();

        var result = new ThresholdEngine().Run(set, CullSettings.Default);

        Assert.Equal([CullReason.Blurry], result.Verdicts.Single(v => v.Path == "less-dark.JPG").Findings.Select(f => f.Reason));
        Assert.Equal([CullReason.Dark], result.Verdicts.Single(v => v.Path == "darker.JPG").Findings.Select(f => f.Reason));
        Assert.Equal(["less-dark.JPG"], result.RecommendedPaths);
    }

    [Fact]
    public void Dark_category_switched_off_does_not_change_the_recommendation() =>
        Assert.Equal(["dark.JPG"], Run(CullSettings.Default with { Dark = new CategorySettings(false, Sensitivity.Medium) }, DarkSharp, BrightBlurry).RecommendedPaths);

    [Fact]
    public void Open_eyes_come_before_sharpness()
    {
        // 0 gözü kapalı ama net, 1 gözü açık ama bulanık (Bölüm 5.6: önce göz durumu).
        var photos = new[] { Frame("closed.JPG", 0, 120, 150), Frame("open.JPG", 1, 30, 150) };

        Assert.Equal(1, Assert.Single(BurstGrouper.Group(photos, new HashSet<int> { 0 }, new HashSet<int> { 1 })).Recommended);
    }
}
