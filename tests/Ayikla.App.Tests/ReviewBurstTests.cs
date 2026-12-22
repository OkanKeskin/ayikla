using Ayikla.App.ViewModels;
using Ayikla.Core;
using Ayikla.Core.Analysis;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;
using OpenCvSharp;

namespace Ayikla.App.Tests;

public class ReviewBurstTests
{
    private static readonly DateTime Start = new(2026, 6, 13, 14, 0, 0);

    private sealed class NoThumbnails : IThumbnailService
    {
        public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct) =>
            Task.FromResult(new ThumbnailResult(null, PhotoMetadata.Empty, null));
    }

    private static PhotoTileViewModel Tile(string name, DateTime time, ulong hash, double? openness)
    {
        var tile = new PhotoTileViewModel(new PhotoItem($@"C:\cekim\{name}.NEF", null), new NoThumbnails());
        FaceAnalysis[] faces = openness is { } o ? [new(new Rect(400, 200, 200, 260), new EyeResult(o, []))] : [];
        var frame = new FrameAnalysis(
            new SharpnessResult(500, Enumerable.Repeat(500.0, 36).ToArray(), 6, null, 0, 0, BlurKind.Defocus),
            new ExposureResult(120, 0, 0, 0, 0, 0, new int[256], ExposureFlag.None),
            hash,
            1024,
            683,
            faces);
        var metadata = PhotoMetadata.Empty with { CaptureTime = time };
        tile.ApplyAnalysis(new PhotoAnalysis(new FileStamp(tile.Item.PrimaryPath, 1, 1), frame), metadata, null);
        return tile;
    }

    /// <summary>40 tekil kare (farklı sahneler, 10 sn arayla) + 4 karelik seri; serinin 2. karesinde göz kapalı.</summary>
    private static List<PhotoTileViewModel> Tiles()
    {
        var tiles = Enumerable.Range(0, 40)
            .Select(i => Tile($"t{i:D2}", Start.AddSeconds(i * 10), unchecked((ulong)(i + 1) * 0x9E3779B97F4A7C15UL), null))
            .ToList();
        double[] openness = [0.7, 0.1, 0.72, 0.68];
        tiles.AddRange(openness.Select((o, i) => Tile($"s{i}", Start.AddSeconds(500 + (i * 0.5)), 0x00FF00FF00FF00FFUL, o)));
        return tiles;
    }

    private static ReviewViewModel Evaluated(List<PhotoTileViewModel> tiles)
    {
        var review = new ReviewViewModel(new ThresholdEngine(), NullAppLog.Instance);
        review.Load(tiles);
        review.Evaluate();
        return review;
    }

    [Fact]
    public void Recommended_filter_shows_only_recommended_tiles()
    {
        var tiles = Tiles();
        var review = Evaluated(tiles);

        review.SelectFilterCommand.Execute(review.Filters.Single(f => f.IsRecommendedFilter));

        var tile = Assert.Single(review.VisibleTiles);
        Assert.Equal("s0", tile.Item.BaseName);
        Assert.True(tile.IsRecommended);
        Assert.Equal(1, review.Filters.Single(f => f.IsRecommendedFilter).Count);
    }

    [Fact]
    public void Similar_filter_has_no_count_while_the_category_is_off()
    {
        var review = Evaluated(Tiles());
        var similar = review.Filters.Single(f => f.Reason == CullReason.Similar);

        Assert.Null(similar.Count);

        review.SimilarEnabled = true;

        Assert.Equal(3, similar.Count);
    }

    [Fact]
    public void Users_label_on_a_recommended_frame_replaces_green_in_xmp_mode()
    {
        // Aşama 29: önerilen kareye kullanıcı renk verdiyse o yazılır; yalnız yıldız verdiyse otomatik yeşili yazan taraf ekler (Recommended).
        var tiles = Tiles();
        var review = Evaluated(tiles);
        review.IsModeXmp = true;
        var best = tiles.Single(t => t.Item.BaseName == "s0");
        review.Reveal(best);

        review.ToggleSelectedLabel(ColorLabel.Blue);
        var labelled = Assert.Single(review.BuildRequests());

        review.ToggleSelectedLabel(ColorLabel.Blue);
        review.RateSelected(3);
        var rated = Assert.Single(review.BuildRequests());

        Assert.Equal((Core.Actions.ActionKind.Mark, new PhotoMark(0, ColorLabel.Blue)), (labelled.Kind, labelled.Mark));
        Assert.Equal((Core.Actions.ActionKind.Mark, new PhotoMark(3, ColorLabel.None)), (rated.Kind, rated.Mark));
        Assert.True(rated.Recommended); // Aşama 35: "Önerilen" kelimesi yıldız verilince de yazılır
    }

    [Fact]
    public void Approve_all_leaves_closed_eye_only_tiles_undecided()
    {
        var tiles = Tiles();
        var review = Evaluated(tiles);
        var closed = tiles.Single(t => t.Item.BaseName == "s1");
        Assert.True(closed.IsClosedEyes);

        review.ApproveAllCommand.Execute(null);

        Assert.Equal(ReviewDecision.None, closed.Decision);
    }

    [Fact]
    public void Recommended_green_does_not_replace_a_label_already_on_file()
    {
        // Aşama 36: Lightroom'da mavi verilmiş önerilen kare otomatik yeşile dönmez; işareti yazılınca bekleyen kalmaz.
        var tiles = Tiles();
        var review = Evaluated(tiles);
        review.IsModeXmp = true;
        var best = tiles.Single(t => t.Item.BaseName == "s0");
        review.SetFileMarks(new Dictionary<string, PhotoMark> { [best.Item.PrimaryPath] = new(0, ColorLabel.Blue) });

        Assert.Empty(review.BuildRequests());
        Assert.False(review.ApplyCommand.CanExecute(null));

        review.SetFileMarks(new Dictionary<string, PhotoMark>());
        review.Reveal(best);
        review.RateSelected(3);
        review.MarksWritten(review.BuildRequests());
        Assert.Equal(3, best.Mark.Rating);
        Assert.Equal(Core.Actions.ActionKind.Recommend, Assert.Single(review.BuildRequests()).Kind);
    }

    [Fact]
    public void Removed_green_of_a_recommended_frame_is_not_added_back()
    {
        var tiles = Tiles();
        var review = Evaluated(tiles);
        review.IsModeXmp = true;
        var best = tiles.Single(t => t.Item.BaseName == "s0");
        review.SetFileMarks(new Dictionary<string, PhotoMark> { [best.Item.PrimaryPath] = new(0, ColorLabel.Green) });
        review.Reveal(best);

        review.ToggleSelectedLabel(ColorLabel.Green);
        var request = Assert.Single(review.BuildRequests());
        Assert.Equal((PhotoMark.None, false), (request.Mark, request.Recommended));

        review.MarksWritten([request]);
        Assert.Empty(review.BuildRequests()); // sonraki Uygula da yeşili geri getirmez
        Assert.False(review.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public void Rating_changed_while_applying_stays_pending()
    {
        var tiles = Tiles();
        var review = Evaluated(tiles);
        review.Reveal(tiles[0]);
        review.RateSelected(3);
        var requests = review.BuildRequests();

        review.RateSelected(5); // işlem sürerken
        review.MarksWritten(requests);

        Assert.Equal(5, tiles[0].Mark.Rating);
        Assert.Equal(new PhotoMark(3, ColorLabel.None), Assert.Single(review.BuildRequests()).OnFile);
    }
}
