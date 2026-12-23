using Ayikla.Core.Analysis;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

/// <summary>
/// Aşama 41: gece karesinde sarsıntıyla uzayan ışık izleri en keskin 3 hücreyi şişirir; karenin geneli belirgin daha net olan
/// kare önerilir. Sayılar RealBlur-J setinin gerçek çiftlerinden.
/// </summary>
public class NightBurstTests
{
    private static readonly DateTime Start = new(2026, 12, 23, 22, 0, 0);

    private static PhotoMetrics Frame(string name, double seconds, double sharpness, double? overall, double luma) =>
        new(name, Start.AddSeconds(seconds), sharpness, BlurKind.Defocus, luma, 0, 0, ExposureFlag.None, OverallSharpness: overall);

    private static string Recommended(params PhotoMetrics[] photos) =>
        photos[Assert.Single(BurstGrouper.Group(photos, new HashSet<int>())).Recommended].Path;

    [Fact]
    public void Light_trails_do_not_beat_the_sharp_night_frame() =>
        Assert.Equal("sharp", Recommended(Frame("sharp", 0, 113, 22.3, 50), Frame("trails", 1, 224, 10, 54)));

    [Fact]
    public void Slightly_brighter_blurry_night_frame_does_not_win_the_tie() =>
        Assert.Equal("sharp", Recommended(Frame("sharp", 0, 45, 20.5, 14), Frame("blurry", 1, 43, 10, 15)));

    [Fact]
    public void Daylight_frame_with_a_sharp_subject_is_not_dropped_for_a_sharp_background() =>
        Assert.Equal("subject", Recommended(Frame("subject", 0, 200, 10, 130), Frame("background", 1, 150, 40, 130)));

    [Fact]
    public void Brighter_frame_needs_more_than_its_brightness()
    {
        // İki kat parlak karede hücre skorları yalnız kontrasttan 2,8 kat büyür: daha net olduğunun kanıtı değil.
        Assert.Equal("dark", Recommended(Frame("dark", 0, 100, 10, 30), Frame("bright", 1, 60, 20, 60)));
    }

    [Fact]
    public void Frames_without_the_measure_are_compared_as_before() =>
        Assert.Equal("b", Recommended(Frame("a", 0, 100, null, 40), Frame("b", 1, 200, 5, 40)));

    [Fact]
    public void Sharp_faces_are_still_compared_by_face()
    {
        var face = Frame("face", 0, 100, 10, 40) with { FaceSharpness = 40 };
        var background = Frame("background", 1, 100, 30, 40) with { FaceSharpness = 10 };

        Assert.Equal("face", Recommended(face, background));
    }

    [Fact]
    public void Overall_is_not_moved_much_by_a_few_cells()
    {
        var even = Enumerable.Repeat(9.0, 36).ToList();
        var trails = Enumerable.Repeat(3.0, 33).Concat([900, 900, 900]).ToList();

        Assert.Equal(10, PhotoMetrics.Overall(even)!.Value, 6);
        Assert.True(PhotoMetrics.Overall(trails) < 7);
        Assert.Null(PhotoMetrics.Overall([]));
    }

    private static ThresholdResult RunAtNight(params PhotoMetrics[] tested) => new ThresholdEngine().Run(
        [.. Enumerable.Range(0, 40).Select(i => Frame($"n{i:D2}", i * 10, 600 * Math.Exp(((i % 11) - 5) * 0.1), 60, 48 + (i % 9)) with { DHash = ulong.MaxValue }), .. tested],
        CullSettings.Default);

    [Fact]
    public void Sharp_frame_found_blurry_by_its_cells_still_beats_the_light_trails()
    {
        // Işık izi kareyi "bulanık" olmaktan da kurtarır: bulanık elemesi önce yapılırsa net kare kaybederdi.
        var result = RunAtNight(Frame("sharp", 500, 113, 22.3, 50), Frame("trails", 501, 224, 10, 54));

        Assert.Equal(["sharp"], result.Verdicts.Where(v => v.Findings.Any(f => f.Reason == CullReason.Blurry)).Select(v => v.Path));
        Assert.Equal(["sharp"], result.RecommendedPaths);
    }

    [Fact]
    public void Scene_does_not_pick_the_light_trails_either()
    {
        var result = RunAtNight(Frame("s1", 500, 113, 22.3, 50), Frame("s2", 501, 112, 22, 50), Frame("trails", 506, 224, 10, 54));

        var scene = Assert.Single(result.Scenes, s => s.Members.Contains(42));
        Assert.Equal(3, scene.Members.Count);
        Assert.NotEqual(42, scene.Recommended);
    }

    [Fact]
    public void Frame_with_a_sharp_face_is_not_dropped_for_one_without_a_face() =>
        Assert.Equal("face", Recommended(Frame("face", 0, 200, 8, 40) with { FaceSharpness = 60 }, Frame("background", 1, 150, 12, 40)));

    [Fact]
    public void Drifted_framing_is_not_compared_overall()
    {
        // Zincir: ilk ve son kare benzemez (16 bit), ikisi de ortadakine benzer.
        var first = Frame("subject", 0, 300, 10, 40);
        var middle = Frame("middle", 1, 100, 10, 40) with { DHash = 0xFF };
        var last = Frame("busy", 2, 200, 14, 40) with { DHash = 0xFFFF };

        Assert.Equal("subject", Recommended(first, middle, last));
    }

    [Fact]
    public void Long_night_burst_is_grouped_quickly()
    {
        // 2 sn aralıklı gece çekimi tek seridir; yarısı daha net ama parlaklığı kadar değil: hiçbir çift erken bitmez.
        var photos = Enumerable.Range(0, 5000).Select(i => Frame($"{i}", i * 2, 100 + (i % 7), i % 2 == 0 ? 10 : 20, i % 2 == 0 ? 30 : 60)).ToList();
        BurstGrouper.Group(photos.Take(50).ToList(), new HashSet<int>());

        var watch = System.Diagnostics.Stopwatch.StartNew();
        BurstGrouper.Group(photos, new HashSet<int>());

        Assert.True(watch.ElapsedMilliseconds < 100, $"{watch.ElapsedMilliseconds} ms");
    }
}
