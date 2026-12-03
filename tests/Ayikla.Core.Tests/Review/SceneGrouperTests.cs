using System.Diagnostics;
using Ayikla.Core.Analysis;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

/// <summary>Aşama 31: aynı an (20–60 sn, kadraj biraz değişebilir) tek sahne; her sahneden en iyi kare.</summary>
public class SceneGrouperTests
{
    private static readonly DateTime Start = new(2026, 6, 13, 14, 0, 0);
    private static readonly IReadOnlySet<int> NoClosedEyes = new HashSet<int>();

    private static PhotoMetrics Frame(int i, double seconds, ulong hash = 0, double sharpness = 500, bool timed = true) =>
        new($"f{i:D5}.NEF", timed ? Start.AddSeconds(seconds) : null, sharpness, BlurKind.Defocus, 120, 0, 0, ExposureFlag.None, hash);

    /// <summary>İlk <paramref name="bits"/> biti açık parmak izi: 0'a Hamming mesafesi = bits.</summary>
    private static ulong Bits(int bits) => bits >= 64 ? ulong.MaxValue : (1UL << bits) - 1;

    private static IReadOnlyList<BurstGroup> Scenes(IReadOnlyList<PhotoMetrics> photos, IReadOnlySet<int>? closed = null)
    {
        closed ??= NoClosedEyes;
        return SceneGrouper.Group(photos, closed, BurstGrouper.Group(photos, closed));
    }

    [Fact]
    public void Same_moment_over_twenty_seconds_is_one_scene()
    {
        // Kadraj her karede biraz değişir (Hamming 14: seri sayılmaz), 8 sn arayla.
        var photos = new[] { Frame(0, 0, 0), Frame(1, 8, Bits(14)), Frame(2, 16, 0), Frame(3, 24, Bits(14)) };

        Assert.Empty(BurstGrouper.Group(photos, NoClosedEyes));
        var scene = Assert.Single(Scenes(photos));
        Assert.Equal([0, 1, 2, 3], scene.Members);
    }

    [Fact]
    public void Different_composition_starts_a_new_scene()
    {
        var photos = new[] { Frame(0, 0, 0), Frame(1, 5, 0), Frame(2, 10, Bits(32)), Frame(3, 15, Bits(32)) };

        Assert.Equal([[0, 1], [2, 3]], Scenes(photos).Select(s => s.Members));
    }

    [Fact]
    public void Pause_longer_than_twenty_seconds_starts_a_new_scene()
    {
        var photos = new[] { Frame(0, 0), Frame(1, 10), Frame(2, 35), Frame(3, 40) };

        Assert.Equal([[0, 1], [2, 3]], Scenes(photos).Select(s => s.Members));
    }

    [Fact]
    public void Scene_lasts_at_most_a_minute()
    {
        // 10 dakika boyunca her 5 sn'de bir, aynı kadraj (düğün dansı).
        var photos = Enumerable.Range(0, 120).Select(i => Frame(i, i * 5)).ToList();

        var scenes = Scenes(photos);

        Assert.All(scenes, s => Assert.True(photos[s.Members[^1]].CaptureTime - photos[s.Members[0]].CaptureTime <= TimeSpan.FromSeconds(60)));
        Assert.Equal(10, scenes.Count);
    }

    [Fact]
    public void Long_burst_is_never_split()
    {
        // 70 sn süren seri (her 2 sn'de bir, aynı kadraj): seri bölünmez, sahne 60 sn'yi aşabilir.
        var photos = Enumerable.Range(0, 36).Select(i => Frame(i, i * 2)).ToList();

        var scene = Assert.Single(Scenes(photos));
        Assert.Equal(36, scene.Members.Count);
    }

    [Fact]
    public void Best_frame_is_the_sharpest_with_open_eyes()
    {
        var photos = new[]
        {
            Frame(0, 0, 0, sharpness: 300),
            Frame(1, 8, Bits(14), sharpness: 900),
            Frame(2, 16, 0, sharpness: 700),
        };

        Assert.Equal(1, Assert.Single(Scenes(photos)).Recommended);
        Assert.Equal(2, Assert.Single(Scenes(photos, new HashSet<int> { 1 })).Recommended);
    }

    [Fact]
    public void Frames_without_time_are_their_own_scene()
    {
        var photos = new[] { Frame(0, 0), Frame(1, 5), Frame(2, 0, timed: false), Frame(3, 0, timed: false) };

        var scenes = Scenes(photos);

        Assert.Equal(3, scenes.Count);
        Assert.Contains(scenes, s => s.Members.SequenceEqual([2]));
        Assert.Contains(scenes, s => s.Members.SequenceEqual([3]));
    }

    [Fact]
    public void Every_frame_is_in_exactly_one_scene()
    {
        var random = new Random(3);
        var photos = Enumerable.Range(0, 400)
            .Select(i => Frame(i, i * random.Next(1, 30), unchecked((ulong)random.NextInt64()), timed: i % 50 != 7))
            .ToList();

        var members = Scenes(photos).SelectMany(s => s.Members).Order().ToList();

        Assert.Equal(Enumerable.Range(0, 400), members);
    }

    [Fact]
    public void Five_thousand_frames_are_grouped_quickly()
    {
        var random = new Random(5);
        var time = 0.0;
        var photos = Enumerable.Range(0, 5000).Select(i =>
        {
            time += random.Next(0, 4) == 0 ? random.Next(20, 120) : random.NextDouble() * 6;
            return Frame(i, time, unchecked((ulong)random.NextInt64()));
        }).ToList();
        var bursts = BurstGrouper.Group(photos, NoClosedEyes);
        SceneGrouper.Group(photos, NoClosedEyes, bursts); // ısınma

        var watch = Stopwatch.StartNew();
        SceneGrouper.Group(photos, NoClosedEyes, bursts);

        Assert.True(watch.ElapsedMilliseconds < 100, $"{watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Threshold_engine_reports_a_scene_for_every_frame()
    {
        var photos = Enumerable.Range(0, 40).Select(i => Frame(i, i * 7, i < 20 ? 0 : Bits(40))).ToList();

        var result = new ThresholdEngine().Run(photos, CullSettings.Default);

        Assert.Equal(40, result.Scenes.Sum(s => s.Members.Count));
        Assert.True(result.Scenes.Count >= 2);
    }
}
