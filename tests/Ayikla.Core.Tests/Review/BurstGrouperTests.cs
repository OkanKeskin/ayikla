using System.Diagnostics;
using Ayikla.Core.Analysis;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

public class BurstGrouperTests
{
    private static readonly DateTime Start = new(2026, 6, 13, 14, 0, 0);
    private static readonly IReadOnlySet<int> NoClosedEyes = new HashSet<int>();

    private static PhotoMetrics Frame(int i, double seconds, ulong hash = 0xF0F0_F0F0_0F0F_0F0FUL, double sharpness = 500, double clipped = 0, double luma = 120, bool timed = true) =>
        new($"f{i:D5}.NEF", timed ? Start.AddSeconds(seconds) : null, sharpness, BlurKind.Defocus, luma, clipped, 0, ExposureFlag.None, hash);

    [Fact]
    public void Burst_with_same_hash_forms_one_group()
    {
        var photos = Enumerable.Range(0, 5).Select(i => Frame(i, i * 0.5)).ToList();

        var group = Assert.Single(BurstGrouper.Group(photos, NoClosedEyes));

        Assert.Equal([0, 1, 2, 3, 4], group.Members);
    }

    [Fact]
    public void Hamming_distance_above_10_is_not_grouped()
    {
        var photos = new[] { Frame(0, 0, hash: 0), Frame(1, 0.5, hash: (1UL << 11) - 1) };

        Assert.Empty(BurstGrouper.Group(photos, NoClosedEyes));
    }

    [Fact]
    public void Hamming_distance_of_10_is_grouped()
    {
        var photos = new[] { Frame(0, 0, hash: 0), Frame(1, 0.5, hash: (1UL << 10) - 1) };

        Assert.Single(BurstGrouper.Group(photos, NoClosedEyes));
    }

    [Fact]
    public void Gap_longer_than_3_seconds_splits()
    {
        var photos = new[] { Frame(0, 0), Frame(1, 0.5), Frame(2, 4.0), Frame(3, 4.5) };

        var groups = BurstGrouper.Group(photos, NoClosedEyes);

        Assert.Equal(2, groups.Count);
        Assert.Equal([0, 1], groups[0].Members);
        Assert.Equal([2, 3], groups[1].Members);
    }

    [Fact]
    public void Chained_frames_join_one_group()
    {
        // A–B 2 sn, B–C 2 sn, A–C 4 sn: tek bağlantıyla aynı seri.
        var photos = new[] { Frame(0, 0), Frame(1, 2), Frame(2, 4) };

        Assert.Equal([0, 1, 2], Assert.Single(BurstGrouper.Group(photos, NoClosedEyes)).Members);
    }

    [Fact]
    public void Frames_without_capture_time_are_not_grouped()
    {
        var photos = Enumerable.Range(0, 4).Select(i => Frame(i, i * 0.5, timed: false)).ToList();

        Assert.Empty(BurstGrouper.Group(photos, NoClosedEyes));
    }

    [Fact]
    public void Members_are_in_time_order()
    {
        var photos = new[] { Frame(0, 1.0), Frame(1, 0.0), Frame(2, 0.5) };

        Assert.Equal([1, 2, 0], Assert.Single(BurstGrouper.Group(photos, NoClosedEyes)).Members);
    }

    [Fact]
    public void Sharpest_frame_is_recommended()
    {
        var photos = new[] { Frame(0, 0, sharpness: 400), Frame(1, 0.5, sharpness: 900), Frame(2, 1, sharpness: 500) };

        Assert.Equal(1, Assert.Single(BurstGrouper.Group(photos, NoClosedEyes)).Recommended);
    }

    [Fact]
    public void Near_tie_in_sharpness_is_decided_by_exposure()
    {
        // 960 en keskinin (1000) %90'ı içinde; pozlaması daha iyi olduğu için önerilir.
        var photos = new[] { Frame(0, 0, sharpness: 1000, clipped: 0.06), Frame(1, 0.5, sharpness: 960), Frame(2, 1, sharpness: 400) };

        Assert.Equal(1, Assert.Single(BurstGrouper.Group(photos, NoClosedEyes)).Recommended);
    }

    [Fact]
    public void Closed_eye_frame_is_not_recommended()
    {
        var photos = new[] { Frame(0, 0, sharpness: 900), Frame(1, 0.5, sharpness: 500), Frame(2, 1, sharpness: 400) };

        Assert.Equal(1, Assert.Single(BurstGrouper.Group(photos, new HashSet<int> { 0 })).Recommended);
    }

    [Fact]
    public void If_every_frame_has_closed_eyes_the_sharpest_is_recommended()
    {
        var photos = new[] { Frame(0, 0, sharpness: 400), Frame(1, 0.5, sharpness: 900) };

        Assert.Equal(1, Assert.Single(BurstGrouper.Group(photos, new HashSet<int> { 0, 1 })).Recommended);
    }

    [Fact]
    public void Face_sharpness_decides_when_every_member_has_a_face()
    {
        // Kare keskinliği eşit; yüzün keskinliği farklı (odak yüzde mi?): yüz keskin olan önerilir.
        var photos = new[]
        {
            Frame(0, 0) with { FaceSharpness = 40 },
            Frame(1, 0.5) with { FaceSharpness = 120 },
            Frame(2, 1) with { FaceSharpness = 60 },
        };

        Assert.Equal(1, Assert.Single(BurstGrouper.Group(photos, NoClosedEyes)).Recommended);
    }

    [Fact]
    public void Frame_sharpness_decides_when_face_detection_is_mixed()
    {
        // Yüz yalnız bazı karelerde bulundu: yüz skoru karşılaştırılamaz, kare keskinliği kullanılır.
        var photos = new[]
        {
            Frame(0, 0, sharpness: 900) with { FaceSharpness = 40 },
            Frame(1, 0.5, sharpness: 500),
        };

        Assert.Equal(0, Assert.Single(BurstGrouper.Group(photos, NoClosedEyes)).Recommended);
    }

    [Fact]
    public void Groups_10000_frames_under_50ms()
    {
        // 1 sn arayla; her 5 karede bir sahne değişir (dHash çok farklı).
        var photos = Enumerable.Range(0, 10_000)
            .Select(i => Frame(i, i, hash: (i / 5 % 2 == 0) ? 0UL : ulong.MaxValue, sharpness: 100 + (i % 7)))
            .ToList();

        BurstGrouper.Group(photos, NoClosedEyes); // ısınma
        var timings = Enumerable.Range(0, 5).Select(_ =>
        {
            var watch = Stopwatch.StartNew();
            BurstGrouper.Group(photos, NoClosedEyes);
            return watch.Elapsed.TotalMilliseconds;
        }).Order().ToList();

        Assert.Equal(2000, BurstGrouper.Group(photos, NoClosedEyes).Count);
        Assert.True(timings[2] < 50, $"medyan {timings[2]:F1} ms");
    }
}
