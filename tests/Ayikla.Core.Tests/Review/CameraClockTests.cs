using System.Diagnostics;
using Ayikla.Core.Analysis;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

/// <summary>Aşama 30: iki kameranın saat farkı, aynı anların birlikte çekilmesinden bulunur.</summary>
public class CameraClockTests
{
    private static readonly DateTime Start = new(2026, 6, 13, 14, 0, 0);

    private static PhotoMetrics Shot(string camera, DateTime time, int i) =>
        new($"{camera}_{i:D5}.ARW", time, 500, BlurKind.Defocus, 120, 0, 0, ExposureFlag.None, (ulong)i, Camera: camera);

    /// <summary>
    /// Bir düğün gibi: <paramref name="moments"/> önemli an (her birinde iki kamera da 2–6 kare), arada her kamera kendi
    /// başına rastgele kareler. B kamerasının saati <paramref name="offset"/> kadar ileri.
    /// </summary>
    private static List<PhotoMetrics> Wedding(TimeSpan offset, int moments = 40, int seed = 1, bool independent = false)
    {
        var random = new Random(seed);
        var shots = new List<PhotoMetrics>();
        var i = 0;
        for (var m = 0; m < moments; m++)
        {
            var moment = Start.AddSeconds(random.Next(0, 6 * 3600));
            for (var k = random.Next(2, 7); k > 0; k--)
            {
                shots.Add(Shot("A", moment.AddSeconds(random.NextDouble() * 4), i++));
            }

            var other = independent ? Start.AddSeconds(random.Next(0, 6 * 3600)) : moment;
            for (var k = random.Next(2, 7); k > 0; k--)
            {
                shots.Add(Shot("B", other.AddSeconds(random.NextDouble() * 4) + offset, i++));
            }
        }

        for (var k = 0; k < 150; k++)
        {
            shots.Add(Shot(k % 2 == 0 ? "A" : "B", Start.AddSeconds(random.Next(0, 6 * 3600)), i++));
        }

        return shots;
    }

    [Theory]
    [InlineData(83)]
    [InlineData(-47)]
    [InlineData(3600 + 125)] // saat dilimi / yaz saati hatası
    public void Offset_of_the_second_camera_is_found(int seconds)
    {
        var suggestion = Assert.Single(CameraClock.Suggest(Wedding(TimeSpan.FromSeconds(seconds))));

        AssertCorrects(suggestion, seconds);
        Assert.True(suggestion.Matches >= CameraClock.MinMatches);
    }

    /// <summary>Referans en çok kareli kamera: B düzeltilirse −fark, A düzeltilirse +fark eklenir.</summary>
    private static void AssertCorrects(ClockSuggestion suggestion, int bAheadSeconds)
    {
        var expected = suggestion.Camera == "B" ? -bAheadSeconds : bAheadSeconds;
        Assert.Equal(suggestion.Camera == "B" ? "A" : "B", suggestion.Reference);
        Assert.InRange(suggestion.Offset.TotalSeconds, expected - 2.5, expected + 2.5);
    }

    public static TheoryData<int> Seeds() => [.. Enumerable.Range(1, 30)];

    /// <summary>
    /// Tek fotoğrafçı, saatleri aynı iki gövde (Aşama 30 incelemesi): A ile çeker, anların bir kısmında 1–4 kareyi B ile
    /// <paramref name="minDelay"/>–<paramref name="maxDelay"/> sn sonra çeker. Tek yönlü gecikme bir saat farkı değildir.
    /// </summary>
    private static List<PhotoMetrics> SecondBody(int seed, int minDelay, int maxDelay)
    {
        var random = new Random(seed);
        var photos = new List<PhotoMetrics>();
        var time = new DateTime(2026, 6, 13, 12, 0, 0);
        for (var i = 0; i < 400; i++)
        {
            time = time.AddSeconds(random.Next(15, 120));
            photos.Add(Shot("A", time, photos.Count));
            if (random.NextDouble() < 0.35)
            {
                var switchAt = time.AddSeconds(random.Next(minDelay, maxDelay + 1));
                for (var k = random.Next(1, 5); k > 0; k--)
                {
                    photos.Add(Shot("B", switchAt, photos.Count));
                    switchAt = switchAt.AddSeconds(random.NextDouble() * 2);
                }
            }
        }

        return photos;
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Second_body_used_a_few_seconds_later_is_not_a_clock_offset(int seed)
    {
        Assert.Empty(CameraClock.Suggest(SecondBody(seed, 3, 12)));
        Assert.Empty(CameraClock.Suggest(SecondBody(seed, 5, 18)));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Cameras_shooting_different_moments_get_no_suggestion(int seed)
    {
        Assert.Empty(CameraClock.Suggest(Wedding(TimeSpan.FromSeconds(83), seed: seed, independent: true)));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Offset_is_found_in_every_shoot(int seed)
    {
        // Az ortak an (20) ve kameraların kendi başına çektiği çok kare: yine bulunur.
        AssertCorrects(Assert.Single(CameraClock.Suggest(Wedding(TimeSpan.FromSeconds(-212), moments: 20, seed: seed))), -212);
    }

    [Fact]
    public void Clocks_that_already_agree_get_no_suggestion()
    {
        Assert.Empty(CameraClock.Suggest(Wedding(TimeSpan.FromSeconds(1))));
    }

    [Fact]
    public void A_camera_with_few_frames_is_not_judged()
    {
        var shots = Wedding(TimeSpan.FromSeconds(83));
        var fewOfB = shots.Where(s => s.Camera == "A").Concat(shots.Where(s => s.Camera == "B").Take(CameraClock.MinFrames - 1)).ToList();

        Assert.Empty(CameraClock.Suggest(fewOfB));
    }

    [Fact]
    public void Single_camera_and_unknown_cameras_get_no_suggestion()
    {
        var one = Wedding(TimeSpan.Zero).Select(s => s with { Camera = "A" }).ToList();
        var unknown = Wedding(TimeSpan.FromSeconds(83)).Select(s => s with { Camera = null }).ToList();

        Assert.Empty(CameraClock.Suggest(one));
        Assert.Empty(CameraClock.Suggest(unknown));
    }

    [Fact]
    public void Correction_moves_the_cameras_frames()
    {
        var shots = Wedding(TimeSpan.FromSeconds(83));
        var offsets = new Dictionary<string, TimeSpan> { ["B"] = TimeSpan.FromSeconds(-83) };

        var corrected = CameraClock.Apply(shots, offsets);

        Assert.Empty(CameraClock.Suggest(corrected));
        Assert.Equal(shots.First(s => s.Camera == "B").CaptureTime!.Value.AddSeconds(-83), corrected.First(s => s.Camera == "B").CaptureTime);
        Assert.Equal(shots.First(s => s.Camera == "A").CaptureTime, corrected.First(s => s.Camera == "A").CaptureTime);
    }

    [Fact]
    public void Five_thousand_frames_are_matched_quickly()
    {
        var shots = Wedding(TimeSpan.FromSeconds(83), moments: 900, seed: 7);
        Assert.True(shots.Count >= 5000, $"{shots.Count} kare");
        CameraClock.Suggest(shots.Take(200).ToList()); // ısınma

        var watch = Stopwatch.StartNew();
        var suggestion = Assert.Single(CameraClock.Suggest(shots));
        watch.Stop();

        AssertCorrects(suggestion, 83);
        Assert.True(watch.ElapsedMilliseconds < 200, $"{watch.ElapsedMilliseconds} ms");
    }
}
