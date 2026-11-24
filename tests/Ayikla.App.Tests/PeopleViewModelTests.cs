using Ayikla.App.ViewModels;
using Ayikla.Core;
using Ayikla.Core.Analysis;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;
using OpenCvSharp;

namespace Ayikla.App.Tests;

/// <summary>Kişi seçimi ekranı (Aşama 15): karelerdeki yüzler görünüme göre kümelenir, kullanıcı önemli kişileri seçer.</summary>
public class PeopleViewModelTests
{
    private static readonly FaceAppearance Bride = new([0.9f, 0.1f, 0f, 0f], [0f, 0.1f, 0.9f, 0f], [0.60f, 0.42f]);
    private static readonly FaceAppearance Groom = new([0f, 0f, 0.1f, 0.9f], [0f, 0f, 0.95f, 0.05f], [0.58f, 0.43f]);

    private sealed class NoThumbnails : IThumbnailService
    {
        public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct) =>
            Task.FromResult(new ThumbnailResult(null, PhotoMetadata.Empty, null));
    }

    private static PhotoTileViewModel Tile(int i, params FaceAnalysis[] faces)
    {
        var tile = new PhotoTileViewModel(new PhotoItem($@"C:\cekim\f{i:D3}.NEF", null), new NoThumbnails());
        var frame = new FrameAnalysis(
            new SharpnessResult(500, Enumerable.Repeat(500.0, 36).ToArray(), 6, null, 0, 0, BlurKind.Defocus),
            new ExposureResult(120, 0, 0, 0, 0, 0, new int[256], ExposureFlag.None),
            (ulong)(i + 1) * 0x9E3779B97F4A7C15UL,
            1024,
            683,
            faces);
        tile.ApplyAnalysis(new PhotoAnalysis(new FileStamp(tile.Item.PrimaryPath, 1, 1), frame), PhotoMetadata.Empty, null);
        return tile;
    }

    private static FaceAnalysis Face(FaceAppearance? appearance, double? openness = 0.8, int x = 300, int width = 120) =>
        new(new Rect(x, 150, width, 156), openness is { } o ? new EyeResult(o, []) : null, appearance);

    private static (ReviewViewModel Review, PeopleViewModel People) Create(List<PhotoTileViewModel> tiles)
    {
        var review = new ReviewViewModel(new ThresholdEngine(), NullAppLog.Instance);
        review.Load(tiles);
        review.Evaluate();
        return (review, new PeopleViewModel(review));
    }

    [Fact]
    public async Task Clusters_are_listed_by_frequency()
    {
        var tiles = new List<PhotoTileViewModel>
        {
            Tile(0, Face(Bride), Face(Groom, x: 600)),
            Tile(1, Face(Bride)),
            Tile(2, Face(Bride, width: 160)),
            Tile(3, Face(null)),
        };
        var (_, people) = Create(tiles);

        await people.OpenAsync(tiles);

        Assert.True(people.IsOpen);
        Assert.Equal([3, 1], people.Candidates.Select(c => c.Count));
        Assert.Equal(160, people.Candidates[0].Bounds.Width); // kesit en büyük yüzden
    }

    [Fact]
    public async Task Continue_sets_focus_with_names()
    {
        var tiles = new List<PhotoTileViewModel> { Tile(0, Face(Bride), Face(Groom, x: 600)), Tile(1, Face(Bride)) };
        var (review, people) = Create(tiles);
        await people.OpenAsync(tiles);

        people.Candidates[0].IsSelected = true;
        people.Candidates[0].Name = "Gelin";
        people.Candidates[1].IsSelected = true;
        people.ContinueCommand.Execute(null);

        Assert.False(people.IsOpen);
        Assert.Equal(["Gelin", "Kişi 2"], review.CurrentSettings.Focus.Select(p => p.Name));
    }

    [Fact]
    public async Task No_faces_offers_to_continue()
    {
        var tiles = new List<PhotoTileViewModel> { Tile(0), Tile(1) };
        var (review, people) = Create(tiles);

        await people.OpenAsync(tiles);
        people.ContinueCommand.Execute(null);

        Assert.False(people.HasCandidates);
        Assert.False(people.IsOpen);
        Assert.Empty(review.CurrentSettings.Focus);
    }

    [Fact]
    public async Task Choosing_people_reevaluates_without_reanalysis()
    {
        // Misafirin (damat görünümlü) gözü kapalı: odak yokken işaretlenir, yalnız gelin seçilince işaretlenmez.
        var tiles = new List<PhotoTileViewModel> { Tile(0, Face(Bride), Face(Groom, openness: 0.05, x: 600)), Tile(1, Face(Bride)) };
        var (review, people) = Create(tiles);
        var closed = review.Filters.Single(f => f.Reason == CullReason.ClosedEyes);
        Assert.Equal(1, closed.Count);

        await people.OpenAsync(tiles);
        people.Candidates.Single(c => c.Count == 2).IsSelected = true;
        people.ContinueCommand.Execute(null);

        Assert.Equal(0, review.Filters.Single(f => f.Reason == CullReason.ClosedEyes).Count);
    }

    [Fact]
    public void Focus_is_not_saved_with_the_settings()
    {
        // Odak çekime özeldir; ayar dosyasına görünüm imzası yazılmaz.
        var settings = CullSettings.Default with { Focus = [new ImportantPerson("Gelin", Bride)] };

        var json = System.Text.Json.JsonSerializer.Serialize(settings);

        Assert.DoesNotContain("Focus", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Important_people_filter_lists_matching_frames()
    {
        var tiles = new List<PhotoTileViewModel> { Tile(0, Face(Bride)), Tile(1, Face(Groom)), Tile(2, Face(Bride), Face(Groom, x: 600)) };
        var (review, _) = Create(tiles);
        var filter = review.Filters.Single(f => f.IsPeopleFilter);
        Assert.Null(filter.Count); // kişi seçilmeden sayı yok

        review.SetFocus([new ImportantPerson("Gelin", Bride)]);
        review.SelectFilterCommand.Execute(filter);

        Assert.Equal(2, filter.Count);
        Assert.Equal(["f000", "f002"], review.VisibleTiles.Select(t => t.Item.BaseName));
    }

    [Fact]
    public void Closed_eyes_info_mentions_people_matching_when_focused()
    {
        var tiles = new List<PhotoTileViewModel> { Tile(0, Face(Bride)) };
        var (review, _) = Create(tiles);

        Assert.DoesNotContain("kıyafet", new ReviewHeaderRow(review, ReviewGroupKind.ClosedEyes, 1, true).InfoText!, StringComparison.Ordinal);
        review.SetFocus([new ImportantPerson("Gelin", Bride)]);
        Assert.Contains("kıyafet", new ReviewHeaderRow(review, ReviewGroupKind.ClosedEyes, 1, true).InfoText!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reference_prefers_a_face_with_clothing_over_the_close_up()
    {
        // Son inceleme: en büyük yüz çoğu zaman yakın plandır, kıyafet bölgesi boştur; kıyafet ağırlığın yarısıdır.
        var closeUp = Bride with { Clothing = [] };
        var tiles = new List<PhotoTileViewModel> { Tile(0, Face(Bride)), Tile(1, Face(Bride)), Tile(2, Face(closeUp, width: 300)) };
        var (_, people) = Create(tiles);

        await people.OpenAsync(tiles);

        var candidate = Assert.Single(people.Candidates);
        Assert.Equal(300, candidate.Bounds.Width);
        Assert.NotEmpty(candidate.Appearance.Clothing);
    }

    [Fact]
    public async Task Tiny_faces_without_eye_analysis_are_not_listed()
    {
        var tiles = new List<PhotoTileViewModel> { Tile(0, Face(Bride)), Tile(1, Face(Groom, openness: null, width: 40)) };
        var (_, people) = Create(tiles);

        await people.OpenAsync(tiles);

        Assert.Single(people.Candidates);
    }

    [Fact]
    public async Task Count_is_frames_not_faces()
    {
        var tiles = new List<PhotoTileViewModel> { Tile(0, Face(Bride), Face(BrideTwin, x: 600)), Tile(1, Face(Bride)) };
        var (_, people) = Create(tiles);

        await people.OpenAsync(tiles);

        Assert.Equal(2, people.Candidates[0].Count);
    }

    private static readonly FaceAppearance BrideTwin = new([0.88f, 0.12f, 0f, 0f], [0f, 0.12f, 0.88f, 0f], [0.60f, 0.42f]);

    [Fact]
    public async Task Reopening_keeps_the_current_selection_and_cancel_keeps_focus()
    {
        var tiles = new List<PhotoTileViewModel> { Tile(0, Face(Bride), Face(Groom, x: 600)), Tile(1, Face(Bride)) };
        var (review, people) = Create(tiles);
        await people.OpenAsync(tiles);
        people.Candidates[0].IsSelected = true;
        people.Candidates[0].Name = "Gelin";
        people.ContinueCommand.Execute(null);

        await people.OpenAsync(tiles);

        Assert.True(people.Candidates[0].IsSelected);
        Assert.Equal("Gelin", people.Candidates[0].Name);
        people.Cancel();
        Assert.False(people.IsOpen);
        Assert.Equal(["Gelin"], review.Focus.Select(p => p.Name));
    }

    private static FaceAppearance Random54(Random r)
    {
        float[] H() { var a = Enumerable.Range(0, 54).Select(_ => (float)r.NextDouble()).ToArray(); var t = a.Sum(); return a.Select(x => x / t).ToArray(); }
        return new FaceAppearance(H(), H(), [(float)(0.55 + (r.NextDouble() * 0.1)), (float)(0.40 + (r.NextDouble() * 0.05))]);
    }

    [Fact]
    public void Choosing_people_updates_5000_frames_within_100_ms()
    {
        // Bölüm 6.7: seçim değişince sonuç < 100 ms güncellenir (yeniden analiz yok). Karede 3 yüz, 54 kutulu imzalar.
        var r = new Random(7);
        var tiles = Enumerable.Range(0, 5000)
            .Select(i => Tile(i, Face(Random54(r), x: 100), Face(Random54(r), x: 400), Face(Random54(r), x: 700)))
            .ToList();
        var (review, _) = Create(tiles);
        var people = new[] { new ImportantPerson("Gelin", Random54(r)), new ImportantPerson("Damat", Random54(r)) };
        review.SelectFilterCommand.Execute(review.Filters.Single(f => f.IsPeopleFilter));
        review.SetFocus(people); // ısınma

        var timings = Enumerable.Range(0, 5).Select(k =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            review.SetFocus(k % 2 == 0 ? [people[0]] : people);
            return watch.Elapsed.TotalMilliseconds;
        }).Order().ToList();

        Assert.True(timings[2] < 100, $"medyan {timings[2]:F1} ms");
    }
}
