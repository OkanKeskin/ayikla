using Ayikla.App.ViewModels;
using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Actions;
using Ayikla.Infrastructure.Files;

namespace Ayikla.App.Tests.Robustness;

public sealed class ExampleWorkflowTheoryAttribute : TheoryAttribute
{
    public ExampleWorkflowTheoryAttribute()
    {
        if (ExampleWorkflowTests.Samples.Any(p => !File.Exists(p)))
        {
            Skip = "Gerçek RAW/JPEG örnekleri tests/samples altında bulunamadı.";
        }
    }
}

public sealed class ExampleWorkflowTests : IDisposable
{
    internal static readonly string[] Samples =
    [
        Path.Combine(EndToEnd.SamplesDirectory, "canon_r6.CR3"),
        Path.Combine(EndToEnd.SamplesDirectory, "ayiklama", "NET 1.JPG"),
        Path.Combine(EndToEnd.SamplesDirectory, "ayiklama", "BULANIK1.JPG"),
        Path.Combine(EndToEnd.SamplesDirectory, "ayiklama", "ÇOK KARANLIK NET1.JPG"),
    ];

    private readonly string _root = Directory.CreateTempSubdirectory("ayikla-workflow").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class NoThumbnails : IThumbnailService
    {
        public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct) =>
            Task.FromResult(new ThumbnailResult(null, PhotoMetadata.Empty, null));
    }

    [ExampleWorkflowTheory]
    [InlineData(ActionMode.MoveToRejectFolder)]
    [InlineData(ActionMode.TagXmp)]
    public async Task Real_photos_analyze_review_confirm_apply_and_undo_without_changing_originals(ActionMode mode)
    {
        var shoot = Directory.CreateDirectory(Path.Combine(_root, "Örnek çekim")).FullName;
        foreach (var sample in Samples)
        {
            File.Copy(sample, Path.Combine(shoot, Path.GetFileName(sample)));
        }

        var sidecar = Path.Combine(shoot, "BULANIK1.xmp");
        File.WriteAllText(sidecar, XmpSidecar.Create(ActionKind.Recommend));
        OddFiles.ZeroByte(shoot);
        var original = EndToEnd.Fingerprint(shoot);
        var cache = Path.Combine(_root, "cache");
        var results = await EndToEnd.AnalyzeFolderAsync(shoot, cache);
        Assert.Equal(5, results.Count);
        Assert.Equal(4, results.Count(r => r.Analysis is not null));
        Assert.Equal("sifir", Assert.Single(results, r => r.Error is not null).Item.BaseName);
        Assert.Equal(original, EndToEnd.Fingerprint(shoot));

        var cached = await EndToEnd.AnalyzeFolderAsync(shoot, cache);
        Assert.Equal(4, cached.Count(r => r.Analysis is not null));
        var tiles = cached.Select(r =>
        {
            var tile = new PhotoTileViewModel(r.Item, new NoThumbnails());
            tile.ApplyAnalysis(r.Analysis, r.Metadata, r.Error);
            return tile;
        }).ToList();
        var review = new ReviewViewModel(new ThresholdEngine(), NullAppLog.Instance) { ActionMode = mode };
        review.Load(tiles);
        review.Evaluate();
        var chosen = tiles.Single(t => t.Item.BaseName == "BULANIK1");
        review.ToggleDecision(chosen, ReviewDecision.Reject);
        var request = Assert.Single(review.BuildRequests(), r => r.Kind == ActionKind.Reject);
        Assert.Equal(chosen.Item, request.Item);

        var service = new FileActionService(new OperationJournalStore(Path.Combine(_root, "journal")),
            TrashServiceFactory.Create(), new DriveInfoProvider(), NullAppLog.Instance);
        var actions = new ActionsViewModel(service, NullAppLog.Instance) { Confirm = _ => Task.FromResult(false) };
        Assert.False(await actions.ApplyAsync([request], mode));
        Assert.Equal(original, EndToEnd.Fingerprint(shoot));

        actions.Confirm = _ => Task.FromResult(true);
        Assert.True(await actions.ApplyAsync([request], mode));
        Assert.True(actions.CanUndo);
        if (mode == ActionMode.MoveToRejectFolder)
        {
            Assert.Equal(4, (await new FileDiscoveryService().DiscoverAsync([shoot], CancellationToken.None)).Items.Count);
            Assert.False(File.Exists(chosen.Item.PrimaryPath));
        }
        else
        {
            Assert.Contains("xmp:Label=\"Red\"", File.ReadAllText(sidecar));
        }

        // Uygulama yeniden açıldığında da kalıcı günlükten geri alınabilmeli.
        var reopened = new ActionsViewModel(service, NullAppLog.Instance);
        await reopened.UndoCommand.ExecuteAsync(null);
        Assert.False(reopened.CanUndo);
        var restored = EndToEnd.Fingerprint(shoot);
        // XMP yeniden yazıldığı için tarihi değişebilir; fotoğrafların içerik ve tarihleri aynen korunur.
        Assert.Equal(original.Where(p => p.Key != sidecar).ToDictionary(), restored.Where(p => p.Key != sidecar).ToDictionary());
        Assert.Equal(original[sidecar].Sha256, restored[sidecar].Sha256);
    }
}
