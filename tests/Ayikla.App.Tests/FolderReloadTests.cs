using Ayikla.App.ViewModels;
using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Actions;
using Ayikla.Infrastructure.Analysis;
using Ayikla.Infrastructure.Files;
using Ayikla.Infrastructure.Import;

namespace Ayikla.App.Tests;

public sealed class FolderReloadTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ayikla-reload").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class NoThumbnails : IThumbnailService
    {
        public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct) =>
            Task.FromResult(new ThumbnailResult(null, PhotoMetadata.Empty, null));
    }

    private sealed class NoPipeline : IAnalysisPipeline
    {
        public Task RunAsync(IReadOnlyList<PhotoItem> items, Action<AnalysisBatch> onBatch, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class FixedDrive : IDriveInfoProvider
    {
        public bool IsRemovable(string path) => false;
    }

    private sealed class NoTrash : ITrashService
    {
        public TrashReceipt MoveToTrash(string path) => throw new NotSupportedException();
        public void Restore(TrashReceipt receipt) => throw new NotSupportedException();
    }

    private MainWindowViewModel Create(IFileDiscoveryService? discovery = null)
    {
        var log = NullAppLog.Instance;
        var drives = new FixedDrive();
        var trash = new NoTrash();
        var main = new MainWindowViewModel(discovery ?? new FileDiscoveryService(), new NoThumbnails(),
            new NoPipeline(), new ThresholdEngine(),
            new FileActionService(new OperationJournalStore(Path.Combine(_root, "journal")), trash, drives, log),
            new CardImportService(new FileDiscoveryService(), new NoMetadata(), new FileCopier(), trash, log), drives, log);
        main.Actions.Confirm = _ => Task.FromResult(true);
        return main;
    }

    private sealed class NoMetadata : IMetadataReader
    {
        public PhotoMetadata? Read(string path) => PhotoMetadata.Empty;
    }

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;

    private static string Photo(string folder, string name)
    {
        var path = Path.Combine(folder, name + ".jpg");
        File.WriteAllText(path, name);
        return path;
    }

    [Fact]
    public async Task Opening_an_empty_folder_keeps_undo_bound_to_the_visible_photos()
    {
        var shoot = Folder("çekim");
        var empty = Folder("boş");
        Photo(shoot, "a");
        Photo(shoot, "b");
        var main = Create();
        await main.LoadPathsAsync([shoot]);
        await main.Actions.ApplyAsync([new(main.Tiles[0].Item, ActionKind.Reject, [])], ActionMode.MoveToRejectFolder);
        await main.LoadPathsAsync([shoot]);
        Assert.True(main.Actions.CanUndo);

        await main.LoadPathsAsync([empty]);

        Assert.Single(main.Tiles);
        Assert.True(main.Actions.CanUndo);
        await main.Actions.UndoCommand.ExecuteAsync(null);
        await main.LoadPathsAsync([shoot]);
        Assert.Equal(2, main.Tiles.Count);
    }

    [Fact]
    public async Task Moving_the_last_photo_clears_the_grid_and_undo_restores_it()
    {
        var shoot = Folder("çekim");
        var photo = Photo(shoot, "son");
        var main = Create();
        await main.LoadPathsAsync([shoot]);
        await main.Actions.ApplyAsync([new(main.Tiles[0].Item, ActionKind.Reject, [])], ActionMode.MoveToRejectFolder);
        await main.LoadPathsAsync([shoot]);

        Assert.Empty(main.Tiles);
        Assert.Empty(main.Review.VisibleTiles);
        Assert.False(main.HasItems);
        Assert.True(main.Actions.CanUndo);
        Assert.False(File.Exists(photo));

        await main.Actions.UndoCommand.ExecuteAsync(null);
        await main.LoadPathsAsync([shoot]);
        Assert.Single(main.Tiles);
        Assert.True(File.Exists(photo));
    }
}
