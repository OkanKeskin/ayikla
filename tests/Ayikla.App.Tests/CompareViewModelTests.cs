using Ayikla.App.ViewModels;
using Ayikla.Core;
using Ayikla.Core.Analysis;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Analysis;
using OpenCvSharp;

namespace Ayikla.App.Tests;

public class CompareViewModelTests
{
    private static readonly DateTime Start = new(2026, 6, 13, 14, 0, 0);

    private sealed class NoThumbnails : IThumbnailService
    {
        public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct) =>
            Task.FromResult(new ThumbnailResult(null, PhotoMetadata.Empty, null));
    }

    private sealed class NoDiscovery : IFileDiscoveryService
    {
        public Task<DiscoveryResult> DiscoverAsync(IReadOnlyList<string> paths, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class NoActions : Ayikla.Core.Actions.IFileActionService
    {
        public Task<Ayikla.Core.Actions.ActionResult> ApplyAsync(IReadOnlyList<Ayikla.Core.Actions.ActionRequest> approved, Ayikla.Core.Actions.ActionMode mode, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<Ayikla.Core.Actions.UndoResult> UndoAsync(Ayikla.Core.Actions.ActionJournal journal, CancellationToken ct) =>
            throw new NotSupportedException();

        public Ayikla.Core.Actions.ActionJournal? LastUndoable(IReadOnlyList<string> folders) => null;
    }

    private sealed class NoImport : Ayikla.Infrastructure.Import.ICardImportService
    {
        public Task<Ayikla.Infrastructure.Import.ImportPlan> PlanAsync(IReadOnlyList<string> sources, CancellationToken ct) => throw new NotSupportedException();

        public Task<Ayikla.Infrastructure.Import.ImportResult> ImportAsync(IReadOnlyList<string> sources, string targetRoot, IProgress<Ayikla.Infrastructure.Import.ImportProgress>? progress, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    private sealed class NoDrives : Ayikla.Infrastructure.Files.IDriveInfoProvider
    {
        public bool IsRemovable(string path) => false;
    }

    private sealed class NoPipeline : IAnalysisPipeline
    {
        public Task RunAsync(IReadOnlyList<PhotoItem> items, Action<AnalysisBatch> onBatch, CancellationToken ct) => Task.CompletedTask;
    }

    private static PhotoTileViewModel Tile(string name, DateTime time, ulong hash, double? openness, double sharpness = 500)
    {
        var tile = new PhotoTileViewModel(new PhotoItem($@"C:\cekim\{name}.NEF", null), new NoThumbnails());
        FaceAnalysis[] faces = openness is { } o ? [new(new Rect(400, 200, 200, 260), new EyeResult(o, []))] : [];
        var frame = new FrameAnalysis(
            new SharpnessResult(sharpness, Enumerable.Repeat(sharpness, 36).ToArray(), 6, null, 0, 0, BlurKind.Defocus),
            new ExposureResult(120, 0, 0, 0, 0, 0, new int[256], ExposureFlag.None),
            hash,
            1024,
            683,
            faces);
        tile.ApplyAnalysis(new PhotoAnalysis(new FileStamp(tile.Item.PrimaryPath, 1, 1), frame), PhotoMetadata.Empty with { CaptureTime = time }, null);
        return tile;
    }

    /// <summary>Tekil kare + ters sırayla verilmiş 3 karelik seri (s2 en keskin, s1 gözü kapalı).</summary>
    private static List<PhotoTileViewModel> Tiles() =>
    [
        Tile("tek", Start, 0x0F0F_0F0F_0F0F_0F0FUL, null),
        Tile("s2", Start.AddSeconds(101), 0xFF00UL, 0.7, sharpness: 900),
        Tile("s1", Start.AddSeconds(100.5), 0xFF00UL, 0.1),
        Tile("s0", Start.AddSeconds(100), 0xFF00UL, 0.72),
    ];

    private static ReviewViewModel Evaluated(List<PhotoTileViewModel> tiles)
    {
        var review = new ReviewViewModel(new ThresholdEngine(), NullAppLog.Instance);
        review.Load(tiles);
        review.Evaluate();
        return review;
    }

    [Fact]
    public void Opens_burst_members_in_time_order_with_recommended_marked()
    {
        var tiles = Tiles();
        var review = Evaluated(tiles);

        Assert.True(review.OpenCompare(tiles.Single(t => t.Item.BaseName == "s1")));

        Assert.True(review.Compare.IsOpen);
        Assert.Equal(["s0", "s1", "s2"], review.Compare.Items.Select(i => i.Tile.Item.BaseName));
        Assert.Equal(["s2"], review.Compare.Items.Where(i => i.IsRecommended).Select(i => i.Tile.Item.BaseName));
        Assert.Equal("Göz 0,10 (olası kapalı)", review.Compare.Items[1].EyeText);
    }

    [Fact]
    public void Does_not_open_for_a_frame_outside_any_burst()
    {
        var tiles = Tiles();
        var review = Evaluated(tiles);

        Assert.False(review.OpenCompare(tiles[0]));
        Assert.False(review.Compare.IsOpen);
    }

    [Fact]
    public void Escape_closes_comparison_first()
    {
        var main = new MainWindowViewModel(new NoDiscovery(), new NoThumbnails(), new NoPipeline(), new ThresholdEngine(), new NoActions(), new NoImport(), new NoDrives(), NullAppLog.Instance);
        var tiles = Tiles();
        main.Review.Load(tiles);
        main.Review.Evaluate();
        main.Review.Select(tiles[1]);

        main.CompareCommand.Execute(null);
        Assert.True(main.Review.Compare.IsOpen);
        Assert.True(main.EscapeCommand.CanExecute(null));

        main.EscapeCommand.Execute(null);

        Assert.False(main.Review.Compare.IsOpen);
        Assert.False(main.EscapeCommand.CanExecute(null)); // analiz yok, karşılaştırma kapalı: Esc'in yapacağı bir şey yok
    }
}
