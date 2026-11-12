using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

public class ShotSegmenterTests
{
    private static readonly DateTime Start = new(2026, 6, 13, 14, 0, 0);
    private static readonly TimeSpan Gap = TimeSpan.FromMinutes(15);

    /// <summary>Ardışık bloklar: her blok 1 sn arayla <c>count</c> kare, bloktan önce <c>gapBefore</c> boşluk.</summary>
    private static List<DateTime?> Times(params (int Count, TimeSpan GapBefore)[] blocks)
    {
        var times = new List<DateTime?>();
        var t = Start;
        foreach (var (count, gapBefore) in blocks)
        {
            t += gapBefore;
            for (var i = 0; i < count; i++)
            {
                times.Add(t);
                t += TimeSpan.FromSeconds(1);
            }
        }

        return times;
    }

    private static int[] Sizes(IReadOnlyList<IReadOnlyList<int>> segments) => segments.Select(s => s.Count).ToArray();

    [Fact]
    public void Gap_longer_than_15_minutes_splits()
    {
        var segments = ShotSegmenter.Segment(Times((60, TimeSpan.Zero), (60, TimeSpan.FromMinutes(40))), Gap);

        Assert.Equal([60, 60], Sizes(segments));
        Assert.Equal(Enumerable.Range(0, 60), segments[0]);
        Assert.Equal(Enumerable.Range(60, 60), segments[1]);
    }

    [Fact]
    public void Gap_of_exactly_15_minutes_does_not_split()
    {
        // 1 sn arayla son kare ile ilk kare arasında tam 15 dk olsun.
        var times = Times((60, TimeSpan.Zero));
        var last = times[^1]!.Value;
        times.AddRange(Enumerable.Range(0, 60).Select(i => (DateTime?)last.AddMinutes(15).AddSeconds(i)));

        Assert.Equal([120], Sizes(ShotSegmenter.Segment(times, Gap)));
    }

    [Fact]
    public void Small_segment_merges_with_the_closer_neighbour()
    {
        var times = Times((60, TimeSpan.Zero), (10, TimeSpan.FromMinutes(40)), (60, TimeSpan.FromMinutes(20)));

        Assert.Equal([60, 70], Sizes(ShotSegmenter.Segment(times, Gap)));
    }

    [Fact]
    public void Set_smaller_than_minimum_is_one_segment()
    {
        var times = Times(Enumerable.Range(0, 20).Select(_ => (1, TimeSpan.FromHours(1))).ToArray());

        Assert.Equal([20], Sizes(ShotSegmenter.Segment(times, Gap)));
    }

    [Fact]
    public void Frames_without_capture_time_form_one_segment_in_input_order()
    {
        var times = Enumerable.Repeat<DateTime?>(null, 45).ToList();

        var segments = ShotSegmenter.Segment(times, Gap);

        Assert.Single(segments);
        Assert.Equal(Enumerable.Range(0, 45), segments[0]);
    }

    [Fact]
    public void Untimed_frames_are_their_own_segment_when_large_enough()
    {
        var times = Times((50, TimeSpan.Zero));
        times.AddRange(Enumerable.Repeat<DateTime?>(null, 40));

        Assert.Equal([50, 40], Sizes(ShotSegmenter.Segment(times, Gap)));
    }

    [Fact]
    public void Few_untimed_frames_merge_into_previous_segment()
    {
        var times = Times((50, TimeSpan.Zero));
        times.AddRange(Enumerable.Repeat<DateTime?>(null, 5));

        Assert.Equal([55], Sizes(ShotSegmenter.Segment(times, Gap)));
    }

    [Fact]
    public void Indices_are_ordered_by_capture_time()
    {
        var times = Times((60, TimeSpan.Zero));
        times.Reverse();

        var segment = Assert.Single(ShotSegmenter.Segment(times, Gap));

        Assert.Equal(Enumerable.Range(0, 60).Reverse(), segment);
    }

    [Fact]
    public void Empty_input_has_no_segments()
    {
        Assert.Empty(ShotSegmenter.Segment([], Gap));
    }
}
