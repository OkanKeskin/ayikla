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
            new CardImportService(new FileDiscoveryService(), new NoMetadata(), new FileCopier(), trash, log), drives, log, marks: new XmpMarkReader(log));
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

    private static void Star(string photo, int rating, string? label = null) => File.WriteAllText(
        Path.ChangeExtension(photo, ".xmp"), XmpSidecar.Create(ActionKind.Mark, new PhotoMark(rating, label is null ? ColorLabel.None : Enum.Parse<ColorLabel>(label))));

    private static async Task Apply(MainWindowViewModel main)
    {
        await main.Review.ApplyHandler!();
        await main.MarksTask;
    }

    [Fact]
    public async Task Stars_in_the_sidecars_are_shown_and_only_changes_are_written()
    {
        var shoot = Folder("çekim");
        Star(Photo(shoot, "a"), 4, "Blue");
        Star(Photo(shoot, "b"), 2);
        Photo(shoot, "c");
        var main = Create();
        await main.LoadPathsAsync([shoot]);
        main.Review.IsModeXmp = true;
        PhotoTileViewModel Tile(string name) => main.Tiles.Single(t => t.Item.BaseName == name);

        Assert.Equal(new PhotoMark(4, ColorLabel.Blue), Tile("a").Mark);
        Assert.False(main.Review.ApplyCommand.CanExecute(null)); // dosyada yazılı yıldız bekleyen işlem değildir

        main.Review.Reveal(Tile("b"));
        main.Review.RateSelected(0);
        Assert.Equal(Tile("b").Item, Assert.Single(main.Review.BuildRequests()).Item);
        await Apply(main);

        Assert.Equal(PhotoMark.None, Tile("b").Mark);
        Assert.DoesNotContain("Rating", File.ReadAllText(Path.Combine(shoot, "b.xmp")));
        Assert.False(main.Review.ApplyCommand.CanExecute(null));

        await main.Actions.UndoCommand.ExecuteAsync(null);
        await main.MarksTask;
        Assert.Equal(2, Tile("b").Mark.Rating); // geri alınca dosyadaki değer görünür
    }

    [Fact]
    public async Task Star_filter_combines_with_the_selected_filter_and_reveal_clears_it()
    {
        var shoot = Folder("çekim");
        foreach (var (name, rating) in new[] { ("a", 5), ("b", 3), ("c", 1) })
        {
            Star(Photo(shoot, name), rating);
        }

        Photo(shoot, "d");
        var main = Create();
        await main.LoadPathsAsync([shoot]);
        string Visible() => string.Concat(main.Review.VisibleTiles.Select(t => t.Item.BaseName));

        Assert.True(main.HandleKey(Avalonia.Input.Key.D3, Avalonia.Input.KeyModifiers.Shift, false));
        Assert.Equal("ab", Visible());
        Assert.Equal([true, true, true, false, false], main.Review.StarFilters.Select(s => s.IsActive));

        main.Review.Select(main.Review.VisibleTiles[1]);
        main.Review.RateSelected(1); // yanlış tuş düzeltilebilsin: kare hemen kaybolmaz
        Assert.Equal("ab", Visible());

        main.Review.SelectedFilter = main.Review.Filters.Single(f => f.IsRecommendedFilter);
        Assert.Equal("", Visible());
        main.Review.SelectedFilter = main.Review.Filters[0];
        Assert.Equal("a", Visible());

        main.Review.Reveal(main.Tiles.Single(t => t.Item.BaseName == "d"));
        Assert.Equal((0, "abcd"), (main.Review.MinRating, Visible()));

        main.Review.SetMinRatingCommand.Execute(5);
        main.Review.SetMinRatingCommand.Execute(5); // aynı yıldıza yeniden: kapanır
        Assert.Equal("abcd", Visible());
        main.Review.SetMinRatingCommand.Execute(5);
        Assert.True(main.HandleKey(Avalonia.Input.Key.D0, Avalonia.Input.KeyModifiers.Shift, false));
        Assert.Equal("abcd", Visible());
    }

    [Fact]
    public async Task Change_that_could_not_be_written_stays_pending()
    {
        var shoot = Folder("çekim");
        var a = Photo(shoot, "a");
        File.WriteAllText(Path.ChangeExtension(a, ".xmp"), "<yarım");
        var main = Create();
        await main.LoadPathsAsync([shoot]);
        main.Review.IsModeXmp = true;
        main.Review.Reveal(main.Tiles[0]);
        main.Review.RateSelected(5);

        await Apply(main);

        Assert.Equal(5, main.Tiles[0].Mark.Rating);
        Assert.True(main.Review.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task Star_filter_does_not_hide_the_photo_open_in_the_loupe()
    {
        var shoot = Folder("çekim");
        Star(Photo(shoot, "a"), 2);
        var main = Create();
        await main.LoadPathsAsync([shoot]);
        main.Review.Reveal(main.Tiles[0]);
        main.HandleKey(Avalonia.Input.Key.Enter, Avalonia.Input.KeyModifiers.None, false);
        Assert.True(main.Loupe.IsOpen);

        main.HandleKey(Avalonia.Input.Key.D3, Avalonia.Input.KeyModifiers.Shift, false);

        Assert.Equal(0, main.Review.MinRating);
    }

    [Fact]
    public async Task Stars_inside_jpegs_appear_after_opening_and_can_be_removed()
    {
        var shoot = Folder("çekim");
        var path = Path.Combine(shoot, "a.jpg");
        byte[] xmp = [.. "http://ns.adobe.com/xap/1.0/\0"u8, .. System.Text.Encoding.UTF8.GetBytes(XmpSidecar.Create(ActionKind.Mark, new PhotoMark(4, ColorLabel.None)))];
        File.WriteAllBytes(path, [0xFF, 0xD8, 0xFF, 0xE1, (byte)((xmp.Length + 2) >> 8), (byte)(xmp.Length + 2), .. xmp, 0xFF, 0xD9]);
        Photo(shoot, "b");
        var main = Create();
        await main.LoadPathsAsync([shoot]);
        await main.MarksTask;
        PhotoTileViewModel Tile(string name) => main.Tiles.Single(t => t.Item.BaseName == name);
        Assert.Equal(4, Tile("a").Mark.Rating);
        Assert.False(main.Review.ApplyCommand.CanExecute(null));

        // Bekleyen kaldırma, başka bir karenin taşınması sonrası yeniden yüklemede kaybolmaz.
        main.Review.Reveal(Tile("a"));
        main.Review.RateSelected(0);
        await main.LoadPathsAsync([shoot]);
        await main.MarksTask;
        Assert.Equal(0, Tile("a").Mark.Rating);
        Assert.True(main.Review.ApplyCommand.CanExecute(null));

        main.Review.IsModeXmp = true;
        await Apply(main);
        Assert.Equal(0, Tile("a").Mark.Rating);
        Assert.False(main.Review.ApplyCommand.CanExecute(null));

        await main.Actions.UndoCommand.ExecuteAsync(null);
        await main.MarksTask;
        Assert.Equal(4, Tile("a").Mark.Rating);
    }
}
