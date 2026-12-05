using System.Diagnostics;
using Ayikla.Core.Analysis;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

public class ReviewSessionTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly DateTime Start = new(2026, 6, 13, 14, 0, 0);
    private const double SharpScale = 1.4826 * 0.3;
    private const double LumaScale = 1.4826 * 6;

    private static CullSettings At(Sensitivity sensitivity) => CullSettings.Default with
    {
        Blurry = new CategorySettings(true, sensitivity),
        Dark = new CategorySettings(true, sensitivity),
        Bright = new CategorySettings(true, sensitivity),
    };

    private static PhotoMetrics Frame(int i, double logOffset = 0, double luma = 120, double dark = 0) =>
        new($"f{i:D5}.NEF", Start.AddSeconds(i), Math.Exp(Math.Log(500) + logOffset) - 1, BlurKind.Defocus, luma, 0, dark, ExposureFlag.None,
            unchecked((ulong)(i + 1) * 0x9E3779B97F4A7C15UL)); // her kareye farklı sahne: taban kareler seri oluşturmaz

    /// <summary>198 taban kare (Task 3 testleriyle aynı dağılım) + verilen aykırılar.</summary>
    private static List<PhotoMetrics> Set(params PhotoMetrics[] outliers)
    {
        var set = Enumerable.Range(0, 198).Select(i => Frame(i, ((i % 11) - 5) * 0.1, 120 + (((i % 11) - 5) * 2))).ToList();
        set.AddRange(outliers);
        return set;
    }

    private static PhotoMetrics Blurry(int i, double z) => Frame(i, z * SharpScale);

    private static ReviewSession Session(IReadOnlyList<PhotoMetrics> metrics, Sensitivity sensitivity = Sensitivity.Medium)
    {
        var session = new ReviewSession(new ThresholdEngine());
        session.UpdateSettings(At(sensitivity));
        session.SetMetrics(metrics);
        return session;
    }

    private static string[] Paths(ReviewSession session, ReviewGroupKind kind) =>
        session.Groups.SingleOrDefault(g => g.Kind == kind)?.Entries.Select(e => e.Path).ToArray() ?? [];

    [Fact]
    public void Photo_with_two_reasons_appears_in_both_groups()
    {
        var both = Frame(1000, -4 * SharpScale, 120 - (4 * LumaScale), dark: 0.3);
        var session = Session(Set(both, Blurry(1001, -4)));

        Assert.Equal([ReviewGroupKind.Blurry, ReviewGroupKind.Dark], session.Groups.Select(g => g.Kind));
        Assert.Contains("f01000.NEF", Paths(session, ReviewGroupKind.Blurry));
        Assert.Contains("f01000.NEF", Paths(session, ReviewGroupKind.Dark));
        Assert.Equal(2, session.Count(CullReason.Blurry));
        Assert.Equal(1, session.Count(CullReason.Dark));
        Assert.Equal(0, session.Count(CullReason.Bright));
        Assert.True(session.Matches("f01000.NEF", CullReason.Dark));
        Assert.False(session.Matches("f01001.NEF", CullReason.Dark));
    }

    [Fact]
    public void Entries_are_ordered_by_confidence_then_magnitude()
    {
        var session = Session(Set(Blurry(1000, -2.6), Blurry(1001, -5), Blurry(1002, -3.8)), Sensitivity.High);

        Assert.Equal(["f01001.NEF", "f01002.NEF", "f01000.NEF"], Paths(session, ReviewGroupKind.Blurry));
        Assert.All(session.Groups.Single().Entries, e => Assert.Equal(CullReason.Blurry, e.Finding!.Reason));
    }

    [Fact]
    public void ApproveAll_rejects_undecided_candidates_only()
    {
        var session = Session(Set(Blurry(1000, -4), Blurry(1001, -4), Blurry(1002, -4)));
        session.SetDecision("f01001.NEF", ReviewDecision.Keep);

        var approved = session.ApproveAll();

        Assert.Equal(2, approved);
        Assert.Equal(ReviewDecision.Reject, session.GetDecision("f01000.NEF"));
        Assert.Equal(ReviewDecision.Keep, session.GetDecision("f01001.NEF"));
        Assert.Equal(ReviewDecision.Reject, session.GetDecision("f01002.NEF"));
        Assert.Equal(2, session.RejectedCount);
        Assert.Equal(ReviewDecision.None, session.GetDecision("f00000.NEF"));
    }

    [Fact]
    public void Group_decision_touches_only_that_group()
    {
        var dark = Frame(1001, 0, 120 - (4 * LumaScale), dark: 0.3);
        var session = Session(Set(Blurry(1000, -4), dark));

        session.SetGroupDecision(ReviewGroupKind.Blurry, ReviewDecision.Keep);

        Assert.Equal(ReviewDecision.Keep, session.GetDecision("f01000.NEF"));
        Assert.Equal(ReviewDecision.None, session.GetDecision("f01001.NEF"));
    }

    [Fact]
    public void Decisions_survive_settings_change()
    {
        var session = Session(Set(Blurry(1000, -2), Blurry(1001, -2.2), Blurry(1002, -4)), Sensitivity.High);
        session.SetDecision("f01000.NEF", ReviewDecision.Reject);
        session.SetDecision("f01001.NEF", ReviewDecision.Keep);

        session.UpdateSettings(At(Sensitivity.Low));

        Assert.Null(session.GetVerdict("f01000.NEF"));
        Assert.Equal(ReviewDecision.Reject, session.GetDecision("f01000.NEF"));
        Assert.Equal(ReviewDecision.Keep, session.GetDecision("f01001.NEF"));
        Assert.Equal(["f01002.NEF"], Paths(session, ReviewGroupKind.Blurry));
        var other = Assert.Single(Paths(session, ReviewGroupKind.OtherRejected));
        Assert.Equal("f01000.NEF", other);
        Assert.Null(session.Groups.Single(g => g.Kind == ReviewGroupKind.OtherRejected).Entries.Single().Finding);
        Assert.DoesNotContain(session.Groups.SelectMany(g => g.Entries), e => e.Path == "f01001.NEF");
        Assert.Equal(1, session.RejectedCount);
    }

    [Fact]
    public void Clearing_decision_removes_from_other_rejected()
    {
        var session = Session(Set(Blurry(1000, -2)), Sensitivity.High);
        session.SetDecision("f01000.NEF", ReviewDecision.Reject);
        session.UpdateSettings(At(Sensitivity.Low));

        session.SetDecision("f01000.NEF", ReviewDecision.None);

        Assert.Empty(session.Groups);
        Assert.Equal(0, session.RejectedCount);
    }

    [Fact]
    public void Paths_compare_case_insensitively()
    {
        var session = Session(Set(Blurry(1000, -4)));

        session.SetDecision("F01000.nef", ReviewDecision.Reject);

        Assert.Equal(ReviewDecision.Reject, session.GetDecision("f01000.NEF"));
        Assert.NotNull(session.GetVerdict("F01000.NEF"));
        Assert.True(session.Matches("F01000.nef", CullReason.Blurry));
    }

    [Fact]
    public void Empty_groups_are_omitted()
    {
        var session = Session(Set());

        Assert.Empty(session.Groups);
        Assert.Empty(session.Verdicts);
    }

    /// <summary>4 karelik seri (0,5 sn arayla, aynı dHash): kare 1 gözü kapalı, kare 2 gözü kapalı ve bulanık.</summary>
    private static List<PhotoMetrics> BurstWithClosedEyes()
    {
        var set = Set();
        var burstStart = Start.AddSeconds(300); // taban karelerle aynı segment, son tabandan 3 sn'den uzak
        PhotoMetrics Member(int i, double openness, double logOffset = 0) => new(
            $"b{i}.NEF", burstStart.AddSeconds(i * 0.5), Math.Exp(Math.Log(500) + logOffset) - 1, BlurKind.Defocus, 120, 0, 0,
            ExposureFlag.None, 0x1234UL, [new FaceMetrics(0.4, 0.4, 0.2, openness)]);

        set.AddRange([Member(0, 0.7), Member(1, 0.1), Member(2, 0.1, -4 * SharpScale), Member(3, 0.72)]);
        return set;
    }

    [Fact]
    public void ApproveAll_never_rejects_on_closed_eyes_alone()
    {
        var session = Session(BurstWithClosedEyes());

        session.ApproveAll();

        Assert.Equal(ReviewDecision.None, session.GetDecision("b1.NEF")); // yalnız göz: incelemeye düşer, elenmez
        Assert.Equal(ReviewDecision.Reject, session.GetDecision("b2.NEF")); // göz + bulanık
        Assert.True(session.Matches("b1.NEF", CullReason.ClosedEyes));
    }

    [Fact]
    public void Exposes_bursts_and_recommended_frames()
    {
        var session = Session(BurstWithClosedEyes());

        // b0 ve b3 gözü açık, eşit keskin ve eşit pozlamalı: eşitlikte önce çekilen önerilir.
        Assert.True(session.IsRecommended("B0.nef"));
        Assert.False(session.IsRecommended("b3.NEF"));
        Assert.Equal(1, session.RecommendedCount);
        Assert.Equal(["b0.NEF", "b1.NEF", "b2.NEF", "b3.NEF"], session.BurstOf("b2.NEF"));
        Assert.Null(session.BurstOf("f00000.NEF"));
        Assert.Equal(2, session.Count(CullReason.ClosedEyes));
    }

    [Fact]
    public void Group_order_is_blurry_dark_bright_eyes_similar()
    {
        var session = new ReviewSession(new ThresholdEngine());
        session.UpdateSettings(CullSettings.Default with { SimilarEnabled = true });
        session.SetMetrics(BurstWithClosedEyes());

        Assert.Equal(
            [ReviewGroupKind.Blurry, ReviewGroupKind.ClosedEyes, ReviewGroupKind.Similar],
            session.Groups.Select(g => g.Kind));
    }

    [Fact]
    public void Settings_change_with_5000_frames_is_under_100ms()
    {
        var metrics = Enumerable.Range(0, 5000)
            .Select(i => new PhotoMetrics($"f{i:D5}.NEF", Start.AddSeconds(i * 2), 50 + ((i * 7919) % 900), BlurKind.Defocus, 40 + ((i * 104729) % 180), (i % 50) / 1000.0, (i % 40) / 100.0, ExposureFlag.None))
            .ToList();
        var session = Session(metrics);
        session.ApproveAll();
        _ = session.Groups;

        var timings = new List<double>();
        foreach (var sensitivity in new[] { Sensitivity.Low, Sensitivity.High, Sensitivity.Medium, Sensitivity.Low, Sensitivity.High })
        {
            var watch = Stopwatch.StartNew();
            session.UpdateSettings(At(sensitivity));
            _ = session.Groups.Sum(g => g.Entries.Count);
            timings.Add(watch.Elapsed.TotalMilliseconds);
        }

        timings.Sort();
        Assert.True(timings[2] < 100, $"medyan {timings[2]:F1} ms");
    }

    [Fact]
    public void Settings_change_with_5000_frames_of_people_is_under_100ms()
    {
        // Aşama 28: kişi tabanı yüz sayısıyla büyüyen kümeleme; metrik listesi başına bir kez hesaplanır.
        var metrics = Enumerable.Range(0, 5000)
            .Select(i => new PhotoMetrics(
                $"f{i:D5}.NEF", Start.AddSeconds(i * 2), 500, BlurKind.Defocus, 120, 0, 0, ExposureFlag.None, (ulong)i * 0x9E3779B97F4A7C15UL,
                [
                    new FaceMetrics(0.3, 0.4, 0.2, (i % 17) / 16.0, PersonBaselineTests.Look(i % 200), ByModel: true),
                    new FaceMetrics(0.7, 0.4, 0.2, (i % 13) / 12.0, PersonBaselineTests.Look(200 + (i % 150)), ByModel: true),
                ]))
            .ToList();

        var first = Stopwatch.StartNew();
        var session = Session(metrics);
        _ = session.Groups;
        first.Stop();

        var timings = new List<double>();
        foreach (var sensitivity in new[] { Sensitivity.Low, Sensitivity.High, Sensitivity.Medium, Sensitivity.Low, Sensitivity.High })
        {
            var watch = Stopwatch.StartNew();
            session.UpdateSettings(At(sensitivity) with { ClosedEyes = new CategorySettings(true, sensitivity) });
            _ = session.Groups.Sum(g => g.Entries.Count);
            timings.Add(watch.Elapsed.TotalMilliseconds);
        }

        timings.Sort();
        Assert.True(timings[2] < 100, $"medyan {timings[2]:F1} ms (ilk değerlendirme {first.Elapsed.TotalMilliseconds:F0} ms)");
        // İlk değerlendirme arayüzde arka planda (ReviewViewModel.EvaluateInBackgroundAsync); kaba üst sınır, paralel test yükünde de.
        output.WriteLine($"5000 frames / 10000 faces: initial {first.Elapsed.TotalMilliseconds:F0} ms; settings median {timings[2]:F1} ms");
        Assert.True(first.Elapsed.TotalMilliseconds < 5000, $"ilk değerlendirme {first.Elapsed.TotalMilliseconds:F0} ms");
    }
}
