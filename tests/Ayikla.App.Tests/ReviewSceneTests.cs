using Ayikla.App.ViewModels;
using Ayikla.Core;
using Ayikla.Core.Analysis;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;

namespace Ayikla.App.Tests;

/// <summary>Aşama 31: "Her andan en iyisi" filtresi ve sahne karşılaştırması.</summary>
public class ReviewSceneTests
{
    private static readonly DateTime Start = new(2026, 6, 13, 14, 0, 0);
    private const ulong Bits14 = (1UL << 14) - 1;
    private const ulong Other = 0xFFFF_FFFF_0000_0000UL;

    private sealed class NoThumbnails : IThumbnailService
    {
        public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct) =>
            Task.FromResult(new ThumbnailResult(null, PhotoMetadata.Empty, null));
    }

    private static PhotoTileViewModel Tile(string name, double seconds, ulong hash, double sharpness = 500)
    {
        var tile = new PhotoTileViewModel(new PhotoItem($@"C:\cekim\{name}.NEF", null), new NoThumbnails());
        var frame = new FrameAnalysis(
            new SharpnessResult(sharpness, Enumerable.Repeat(sharpness, 36).ToArray(), 6, null, 0, 0, BlurKind.Defocus),
            new ExposureResult(120, 0, 0, 0, 0, 0, new int[256], ExposureFlag.None),
            hash,
            1024,
            683,
            []);
        tile.ApplyAnalysis(new PhotoAnalysis(new FileStamp(tile.Item.PrimaryPath, 1, 1), frame), PhotoMetadata.Empty with { CaptureTime = Start.AddSeconds(seconds) }, null);
        return tile;
    }

    /// <summary>
    /// a: aynı an, kadraj biraz değişiyor (seri değil), en keskini a2. b: 3 karelik seri + 10 sn sonra aynı sahne. c: tek kare.
    /// </summary>
    private static List<PhotoTileViewModel> Shoot() =>
    [
        Tile("a0", 0, 0, 400),
        Tile("a1", 8, Bits14, 450),
        Tile("a2", 16, 0, 900),
        Tile("a3", 24, Bits14, 420),
        Tile("b0", 100, Other, 500),
        Tile("b1", 100.5, Other, 800),
        Tile("b2", 101, Other, 500),
        Tile("b3", 111, Other ^ Bits14, 300),
        Tile("c0", 400, 0x0F0F_0F0F_0F0F_0F0FUL),
    ];

    private static ReviewViewModel Evaluated(List<PhotoTileViewModel> tiles)
    {
        var review = new ReviewViewModel(new ThresholdEngine(), NullAppLog.Instance);
        review.Load(tiles);
        review.Evaluate();
        return review;
    }

    private static string[] Names(IEnumerable<PhotoTileViewModel> tiles) => tiles.Select(t => t.Item.BaseName).ToArray();

    [Fact]
    public void Moments_filter_shows_the_best_frame_of_each_scene()
    {
        var review = Evaluated(Shoot());
        var filter = review.Filters.Single(f => f.IsSceneFilter);

        review.SelectFilterCommand.Execute(filter);

        Assert.Equal("Her andan en iyisi", filter.Label);
        Assert.Equal(["a2", "b1", "c0"], Names(review.VisibleTiles));
        Assert.Equal(3, filter.Count);
        Assert.False(filter.IsAll);
    }

    [Fact]
    public void Moments_filter_has_no_count_before_evaluation()
    {
        var review = new ReviewViewModel(new ThresholdEngine(), NullAppLog.Instance);
        review.Load(Shoot());

        Assert.Null(review.Filters.Single(f => f.IsSceneFilter).Count);
    }

    [Fact]
    public void Frame_outside_a_burst_compares_its_scene()
    {
        var tiles = Shoot();
        var review = Evaluated(tiles);

        Assert.True(review.OpenCompare(tiles[0]));

        Assert.Equal(["a0", "a1", "a2", "a3"], Names(review.Compare.Items.Select(i => i.Tile)));
        Assert.Equal("a2", Assert.Single(review.Compare.Items, i => i.IsRecommended).Tile.Item.BaseName);
        Assert.Equal("Sahne karşılaştırma · 4 kare", review.Compare.Title);
    }

    [Fact]
    public void Frame_in_a_burst_compares_its_burst()
    {
        var tiles = Shoot();
        var review = Evaluated(tiles);

        Assert.True(review.OpenCompare(tiles[4]));

        Assert.Equal(["b0", "b1", "b2"], Names(review.Compare.Items.Select(i => i.Tile)));
        Assert.Equal("Seri karşılaştırma · 3 kare", review.Compare.Title);
    }

    [Fact]
    public void Single_frame_moment_has_nothing_to_compare()
    {
        var tiles = Shoot();
        var review = Evaluated(tiles);

        Assert.False(review.OpenCompare(tiles[^1]));
        Assert.False(review.Compare.IsOpen);
    }
}
