using Ayikla.App.ViewModels;
using Ayikla.Core;
using Ayikla.Core.Analysis;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;

namespace Ayikla.App.Tests;

/// <summary>Aşama 32: eğik ufuk karoda ve büyük önizlemede not olarak; eleme sebebi değil.</summary>
public class HorizonTileTests
{
    private sealed class NoThumbnails : IThumbnailService
    {
        public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct) =>
            Task.FromResult(new ThumbnailResult(null, PhotoMetadata.Empty, null));
    }

    private static PhotoTileViewModel Tile(string name, double? horizon)
    {
        var tile = new PhotoTileViewModel(new PhotoItem($@"C:\cekim\{name}.NEF", null), new NoThumbnails());
        var frame = new FrameAnalysis(
            new SharpnessResult(500, Enumerable.Repeat(500.0, 36).ToArray(), 6, null, 0, 0, BlurKind.Defocus),
            new ExposureResult(120, 0, 0, 0, 0, 0, new int[256], ExposureFlag.None),
            0,
            1024,
            683,
            [],
            Horizon: horizon);
        tile.ApplyAnalysis(new PhotoAnalysis(new FileStamp(tile.Item.PrimaryPath, 1, 1), frame), PhotoMetadata.Empty with { CaptureTime = new DateTime(2026, 6, 13, 14, 0, 0) }, null);
        return tile;
    }

    [Fact]
    public void Tilted_horizon_is_noted_on_the_tile()
    {
        var tile = Tile("deniz", 3.24);

        Assert.True(tile.HasHorizonNote);
        Assert.Equal("Ufuk 3,2° eğik (sağ taraf aşağıda) · düzeltilebilir", tile.HorizonText);
        Assert.Contains("Ufuk 3,2° eğik", tile.ToolTip, StringComparison.Ordinal);
    }

    [Fact]
    public void Level_or_unmeasured_horizon_has_no_note()
    {
        Assert.False(Tile("duz", 0.4).HasHorizonNote);
        Assert.Null(Tile("yok", null).HorizonText);
    }

    [Fact]
    public void Tilted_horizon_is_not_a_cull_reason()
    {
        var tiles = Enumerable.Range(0, 40).Select(i => Tile($"k{i:D2}", i % 2 == 0 ? 4.0 : null)).ToList();
        var review = new ReviewViewModel(new ThresholdEngine(), NullAppLog.Instance);
        review.Load(tiles);
        review.Evaluate();

        Assert.All(tiles, t => Assert.Null(t.Verdict));
        Assert.False(review.ApplyCommand.CanExecute(null));
    }
}
