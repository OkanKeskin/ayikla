using Ayikla.App.ViewModels;
using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Analysis;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;

namespace Ayikla.App.Tests;

public class ActionsViewModelTests
{
    private sealed class FakeActions : IFileActionService
    {
        public List<(IReadOnlyList<ActionRequest> Requests, ActionMode Mode)> Applied { get; } = [];

        public int Undos { get; private set; }

        private ActionJournal? _last;

        public Exception? Throw { get; set; }

        public Task<ActionResult> ApplyAsync(IReadOnlyList<ActionRequest> approved, ActionMode mode, CancellationToken ct)
        {
            if (Throw is not null)
            {
                return Task.FromException<ActionResult>(Throw);
            }

            Applied.Add((approved, mode));
            _last = new ActionJournal(Guid.NewGuid(), DateTime.UtcNow, mode, [new JournalStep(JournalStepKind.Moved, @"C:\Çekim\Düğün\a.CR3", "b", null, null, DateTime.UtcNow)], false);
            var marked = approved.Count(r => r.Kind == ActionKind.Mark);
            return Task.FromResult(new ActionResult(_last, approved.Count - marked, [new ActionFailure("x.CR3", "kilitli")], marked));
        }

        public Task<UndoResult> UndoAsync(ActionJournal journal, CancellationToken ct)
        {
            if (Throw is not null)
            {
                return Task.FromException<UndoResult>(Throw);
            }

            Undos++;
            _last = null;
            return Task.FromResult(new UndoResult(1, []));
        }

        public IReadOnlyList<string>? LastFolders { get; private set; }

        public ActionJournal? LastUndoable(IReadOnlyList<string> folders)
        {
            LastFolders = folders;
            return _last is not null && _last.IsWithin(folders) ? _last : null;
        }
    }

    private sealed class NoThumbnails : IThumbnailService
    {
        public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct) =>
            Task.FromResult(new ThumbnailResult(null, PhotoMetadata.Empty, null));
    }

    private static readonly ActionRequest[] TwoRejects =
    [
        new(new PhotoItem(@"C:\c\a.CR3", null), ActionKind.Reject, [CullReason.Blurry]),
        new(new PhotoItem(@"C:\c\b.CR3", null), ActionKind.Reject, []),
    ];

    [Fact]
    public async Task Confirmation_is_part_of_the_busy_window_and_cannot_be_opened_twice()
    {
        var service = new FakeActions();
        var confirmation = new TaskCompletionSource<bool>();
        var count = 0;
        var actions = new ActionsViewModel(service, NullAppLog.Instance)
        {
            Confirm = _ => { count++; return confirmation.Task; },
        };
        var first = actions.ApplyAsync(TwoRejects, ActionMode.MoveToRejectFolder);
        Assert.True(actions.IsBusy);
        Assert.False(await actions.ApplyAsync(TwoRejects, ActionMode.MoveToRejectFolder));
        Assert.Equal(1, count);
        confirmation.SetResult(false);
        Assert.False(await first);
        Assert.False(actions.IsBusy);
        Assert.Empty(service.Applied);
    }

    [Fact]
    public async Task Declined_confirmation_touches_nothing()
    {
        var service = new FakeActions();
        var actions = new ActionsViewModel(service, NullAppLog.Instance) { Confirm = _ => Task.FromResult(false) };

        var applied = await actions.ApplyAsync(TwoRejects, ActionMode.MoveToRejectFolder);

        Assert.False(applied);
        Assert.Empty(service.Applied);
        Assert.False(actions.CanUndo);
    }

    [Fact]
    public async Task Confirmation_shows_the_summary_and_apply_enables_undo()
    {
        var service = new FakeActions();
        string? shown = null;
        var actions = new ActionsViewModel(service, NullAppLog.Instance) { Confirm = text => { shown = text; return Task.FromResult(true); } };
        ActionMode? appliedMode = null;
        actions.Applied += mode => appliedMode = mode;

        var applied = await actions.ApplyAsync(TwoRejects, ActionMode.MoveToRejectFolder);

        Assert.True(applied);
        Assert.Equal("2 fotoğraf _Elenenler klasörüne taşınacak (1 bulanık, 1 elle). Devam edilsin mi?", shown);
        Assert.Equal(ActionMode.MoveToRejectFolder, appliedMode);
        Assert.Equal("2 fotoğraf _Elenenler klasörüne taşındı · 1 hata", actions.Message);
        Assert.True(actions.UndoCommand.CanExecute(null));
    }

    private static ActionRequest Marked(string name) =>
        new(new PhotoItem($@"C:\c\{name}.CR3", null), ActionKind.Mark, [], new PhotoMark(3, ColorLabel.None));

    [Fact]
    public async Task Rated_photos_are_not_reported_as_moved()
    {
        // Aşama 29 incelemesi: taşıma modunda puanlanan kareler "taşındı" sayılıyordu (dosyaları yerinde).
        var actions = new ActionsViewModel(new FakeActions(), NullAppLog.Instance) { Confirm = _ => Task.FromResult(true) };

        await actions.ApplyAsync([TwoRejects[0], Marked("m1"), Marked("m2")], ActionMode.MoveToRejectFolder);
        Assert.Equal("1 fotoğraf _Elenenler klasörüne taşındı · 2 fotoğrafa yıldız / renk yazıldı · 1 hata", actions.Message);

        await actions.ApplyAsync([Marked("m1")], ActionMode.MoveToTrash);
        Assert.Equal("1 fotoğrafa yıldız / renk yazıldı · 1 hata", actions.Message);
    }

    [Fact]
    public async Task Failed_files_are_listed_to_the_user()
    {
        var service = new FakeActions();
        (string Summary, IReadOnlyList<string> Lines)? report = null;
        var actions = new ActionsViewModel(service, NullAppLog.Instance)
        {
            Confirm = _ => Task.FromResult(true),
            Report = (summary, lines) => { report = (summary, lines); return Task.CompletedTask; },
        };

        await actions.ApplyAsync(TwoRejects, ActionMode.MoveToRejectFolder);

        Assert.NotNull(report);
        // Son inceleme (Aşama 20): bu cümle pencereye gömülüydü, içe aktarma raporunda da çıkıyordu.
        Assert.Equal("2 fotoğraf _Elenenler klasörüne taşındı · 1 hata. Aşağıdaki dosyalara dokunulmadı ya da geri alınamadı:", report!.Value.Summary);
        Assert.Equal(["x.CR3: kilitli"], report.Value.Lines);
    }

    [Fact]
    public async Task Service_crash_does_not_escape_and_is_reported()
    {
        var service = new FakeActions { Throw = new ArgumentException("UNC kök") };
        var actions = new ActionsViewModel(service, NullAppLog.Instance) { Confirm = _ => Task.FromResult(true) };

        var applied = await actions.ApplyAsync(TwoRejects, ActionMode.MoveToTrash);

        Assert.False(applied);
        Assert.False(actions.IsBusy);
        Assert.Equal("İşlem tamamlanamadı: UNC kök", actions.Message);
    }

    [Fact]
    public async Task Undo_crash_does_not_escape()
    {
        var service = new FakeActions();
        var actions = new ActionsViewModel(service, NullAppLog.Instance) { Confirm = _ => Task.FromResult(true) };
        await actions.ApplyAsync(TwoRejects, ActionMode.TagXmp);
        service.Throw = new InvalidOperationException("çöp yok");

        await actions.UndoCommand.ExecuteAsync(null);

        Assert.Equal("Geri alma tamamlanamadı: çöp yok", actions.Message);
        Assert.False(actions.IsBusy);
    }

    [Fact]
    public async Task Undo_runs_and_disables_itself()
    {
        var service = new FakeActions();
        var actions = new ActionsViewModel(service, NullAppLog.Instance) { Confirm = _ => Task.FromResult(true) };
        await actions.ApplyAsync(TwoRejects, ActionMode.MoveToTrash);
        ActionMode? undoneMode = null;
        actions.Undone += mode => undoneMode = mode;

        await actions.UndoCommand.ExecuteAsync(null);

        Assert.Equal(1, service.Undos);
        Assert.Equal(ActionMode.MoveToTrash, undoneMode);
        Assert.False(actions.CanUndo);
        Assert.Equal("Son işlem geri alındı (Düğün klasörü, 1 dosya)", actions.Message);
    }

    [Fact]
    public async Task Undo_is_available_after_restart_when_a_journal_exists()
    {
        var service = new FakeActions();
        await service.ApplyAsync(TwoRejects, ActionMode.TagXmp, CancellationToken.None);

        var actions = new ActionsViewModel(service, NullAppLog.Instance);

        Assert.True(actions.CanUndo);
    }

    private static PhotoTileViewModel Tile(string name, ulong hash, DateTime time, double sharpness = 500)
    {
        var tile = new PhotoTileViewModel(new PhotoItem($@"C:\c\{name}.CR3", null), new NoThumbnails());
        var frame = new FrameAnalysis(
            new SharpnessResult(sharpness, Enumerable.Repeat(sharpness, 36).ToArray(), 6, null, 0, 0, BlurKind.Defocus),
            new ExposureResult(120, 0, 0, 0, 0, 0, new int[256], ExposureFlag.None),
            hash,
            1024,
            683,
            []);
        tile.ApplyAnalysis(new PhotoAnalysis(new FileStamp(tile.Item.PrimaryPath, 1, 1), frame), PhotoMetadata.Empty with { CaptureTime = time }, null);
        return tile;
    }

    [Fact]
    public void Requests_contain_rejected_photos_and_recommended_ones_only_for_xmp()
    {
        var start = new DateTime(2026, 6, 13, 14, 0, 0);
        List<PhotoTileViewModel> tiles = [Tile("s0", 0xFF, start), Tile("s1", 0xFF, start.AddSeconds(0.5), 900), Tile("tek", 0x0F0F0F0F0F0F0F0FUL, start.AddMinutes(1))];
        var review = new ReviewViewModel(new ThresholdEngine(), NullAppLog.Instance);
        review.Load(tiles);
        review.Evaluate();
        review.ToggleDecision(tiles[2], ReviewDecision.Reject);

        Assert.True(review.ApplyCommand.CanExecute(null));
        var moveRequests = review.BuildRequests();
        var reject = Assert.Single(moveRequests);
        Assert.Equal(ActionKind.Reject, reject.Kind);
        Assert.Equal("tek", reject.Item.BaseName);

        review.ActionMode = ActionMode.TagXmp;
        var xmpRequests = review.BuildRequests();

        Assert.Equal(2, xmpRequests.Count);
        Assert.Contains(xmpRequests, r => r.Kind == ActionKind.Recommend && r.Item.BaseName == "s1");
    }

    [Fact]
    public void Apply_is_disabled_without_anything_to_apply()
    {
        var review = new ReviewViewModel(new ThresholdEngine(), NullAppLog.Instance);
        review.Load([Tile("a", 1, DateTime.Now)]);
        review.Evaluate();

        Assert.False(review.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task Undo_is_limited_to_the_open_folder_and_names_it()
    {
        // Aşama 18: başka klasördeki işlem sessizce geri alınmaz; mesaj hangi klasörün geri alındığını söyler.
        var service = new FakeActions();
        var actions = new ActionsViewModel(service, NullAppLog.Instance) { Confirm = _ => Task.FromResult(true) };
        await actions.ApplyAsync(TwoRejects, ActionMode.MoveToRejectFolder);

        actions.SetFolders([@"D:\Başka"]);
        Assert.False(actions.CanUndo);

        actions.SetFolders([@"C:\Çekim\Düğün"]);
        Assert.True(actions.CanUndo);
        await actions.UndoCommand.ExecuteAsync(null);

        Assert.Equal(1, service.Undos);
        Assert.Equal([@"C:\Çekim\Düğün"], service.LastFolders);
        Assert.StartsWith("Son işlem geri alındı (Düğün klasörü, 1 dosya)", actions.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Undo_is_disabled_while_import_is_open()
    {
        var service = new FakeActions();
        var actions = new ActionsViewModel(service, NullAppLog.Instance) { Confirm = _ => Task.FromResult(true) };
        await actions.ApplyAsync(TwoRejects, ActionMode.MoveToRejectFolder);
        Assert.True(actions.UndoCommand.CanExecute(null));

        actions.IsImportOpen = true;

        Assert.False(actions.UndoCommand.CanExecute(null));
    }

    [Fact]
    public async Task Apply_is_refused_while_the_cache_is_being_cleaned()
    {
        // Son inceleme (Aşama 21): temizlik sürerken "çöpe gönder" çöpün yer kontrolünü boşa çıkarırdı.
        var service = new FakeActions();
        var asked = false;
        var actions = new ActionsViewModel(service, NullAppLog.Instance)
        {
            Confirm = _ =>
            {
                asked = true;
                return Task.FromResult(true);
            },
            IsBlocked = true,
        };

        Assert.False(await actions.ApplyAsync(TwoRejects, ActionMode.MoveToTrash));
        Assert.False(asked);
    }
}
