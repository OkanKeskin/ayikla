using Avalonia.Input;
using Ayikla.App.ViewModels;
using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Analysis;
using Ayikla.Infrastructure.Files;
using Ayikla.Infrastructure.Import;

namespace Ayikla.App.Tests;

/// <summary>Bölüm 9.4: fare kullanmadan tüm iş akışı. Tuşlar görünüm modeline yönlendirilir.</summary>
public class KeyboardTests
{
    private sealed class Discovery(int count) : IFileDiscoveryService
    {
        public Task<DiscoveryResult> DiscoverAsync(IReadOnlyList<string> paths, CancellationToken ct) => Task.FromResult(
            new DiscoveryResult(Enumerable.Range(0, count).Select(i => new PhotoItem(null, $@"C:\cekim\IMG_{i:0000}.JPG")).ToList(), 0, []));
    }

    private sealed class NoThumbnails : IThumbnailService
    {
        public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct) => Task.FromResult(new ThumbnailResult(null, PhotoMetadata.Empty, null));
    }

    private sealed class NoPipeline : IAnalysisPipeline
    {
        public Task RunAsync(IReadOnlyList<PhotoItem> items, Action<AnalysisBatch> onBatch, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class RecordingActions : IFileActionService
    {
        private ActionJournal? _last;

        public List<(IReadOnlyList<ActionRequest> Requests, ActionMode Mode)> Applied { get; } = [];

        public int Undos { get; private set; }

        public Task<ActionResult> ApplyAsync(IReadOnlyList<ActionRequest> approved, ActionMode mode, CancellationToken ct)
        {
            Applied.Add((approved, mode));
            _last = new ActionJournal(Guid.NewGuid(), DateTime.UtcNow, mode, [], false);
            return Task.FromResult(new ActionResult(_last, approved.Count, []));
        }

        public Task<UndoResult> UndoAsync(ActionJournal journal, CancellationToken ct)
        {
            Undos++;
            _last = null;
            return Task.FromResult(new UndoResult(0, []));
        }

        public ActionJournal? LastUndoable(IReadOnlyList<string> folders) => _last;
    }

    private sealed class NoImport : ICardImportService
    {
        public Task<ImportPlan> PlanAsync(IReadOnlyList<string> sources, CancellationToken ct) => Task.FromResult(new ImportPlan(1, 1, 1));

        public Task<ImportResult> ImportAsync(IReadOnlyList<string> sources, string targetRoot, IProgress<ImportProgress>? progress, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    private sealed class Drives : IDriveInfoProvider
    {
        public bool IsRemovable(string path) => path.StartsWith(@"E:\", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<(MainWindowViewModel Main, RecordingActions Actions)> OpenAsync(int count = 10)
    {
        var actions = new RecordingActions();
        var main = new MainWindowViewModel(
            new Discovery(count), new NoThumbnails(), new NoPipeline(), new ThresholdEngine(), actions, new NoImport(), new Drives(), NullAppLog.Instance);
        main.Actions.Confirm = _ => Task.FromResult(true); // onay penceresinde "Devam et"
        await main.LoadPathsAsync([@"C:\cekim"]);
        return (main, actions);
    }

    private static bool Press(MainWindowViewModel main, Key key, KeyModifiers modifiers = KeyModifiers.None, bool text = false) =>
        main.HandleKey(key, modifiers, text);

    private static int SelectedIndex(MainWindowViewModel main) =>
        main.Review.SelectedTile is { } tile ? main.Review.VisibleTiles.ToList().IndexOf(tile) : -1;

    [Fact]
    public async Task Arrow_without_selection_selects_first_tile()
    {
        var (main, _) = await OpenAsync();

        Assert.True(Press(main, Key.Right));

        Assert.Equal(0, SelectedIndex(main));
        Assert.True(main.Review.VisibleTiles[0].IsSelected);
    }

    [Fact]
    public async Task Arrows_move_by_one_and_by_column_count_and_stop_at_edges()
    {
        var (main, _) = await OpenAsync();
        main.GridColumns = 4;

        Press(main, Key.Right); // ilk karo
        Press(main, Key.Right);
        Assert.Equal(1, SelectedIndex(main));

        Press(main, Key.Down);
        Assert.Equal(5, SelectedIndex(main));

        Press(main, Key.Down);
        Press(main, Key.Down);
        Assert.Equal(9, SelectedIndex(main)); // son karoda durur

        Press(main, Key.Right);
        Assert.Equal(9, SelectedIndex(main));

        Press(main, Key.Up);
        Press(main, Key.Up);
        Press(main, Key.Up);
        Assert.Equal(1, SelectedIndex(main));

        Press(main, Key.Left);
        Press(main, Key.Left);
        Assert.Equal(0, SelectedIndex(main));
        Assert.False(main.Review.VisibleTiles[1].IsSelected);
    }

    [Fact]
    public async Task Down_into_a_partial_last_row_goes_to_the_last_tile()
    {
        var (main, _) = await OpenAsync(); // 10 karo, 4 sütun: son satırda 8 ve 9
        main.GridColumns = 4;
        main.Review.Reveal(main.Review.VisibleTiles[6]);

        Press(main, Key.Down);

        Assert.Equal(9, SelectedIndex(main));
    }

    [Fact]
    public void Arrows_on_empty_list_do_nothing()
    {
        var main = new MainWindowViewModel(
            new Discovery(0), new NoThumbnails(), new NoPipeline(), new ThresholdEngine(), new RecordingActions(), new NoImport(), new Drives(), NullAppLog.Instance);

        Press(main, Key.Right);
        Press(main, Key.Down);

        Assert.Null(main.Review.SelectedTile);
    }

    [Fact]
    public async Task X_rejects_without_toggling_and_U_clears()
    {
        var (main, _) = await OpenAsync();
        Press(main, Key.Right);
        var tile = main.Review.SelectedTile!;

        Press(main, Key.X);
        Assert.Equal(ReviewDecision.Reject, tile.Decision);

        Press(main, Key.X);
        Assert.Equal(ReviewDecision.Reject, tile.Decision); // tersine çevirmez

        Press(main, Key.P);
        Assert.Equal(ReviewDecision.Keep, tile.Decision);

        Press(main, Key.U);
        Assert.Equal(ReviewDecision.None, tile.Decision);
    }

    [Fact]
    public async Task Decision_keys_are_ignored_while_typing()
    {
        var (main, _) = await OpenAsync();
        Press(main, Key.Right);

        Assert.False(Press(main, Key.X, text: true));

        Assert.Equal(ReviewDecision.None, main.Review.SelectedTile!.Decision);
    }

    [Fact]
    public async Task Keys_pressed_in_a_popup_are_left_to_the_popup()
    {
        // Ayarlar açılır paneli ayrı bir kök; olayları ana pencereden tünelleşir. Odaktaki anahtar / kaydırıcı için
        // X, oklar, Enter ve Esc panelde kalmalı (Esc paneli kapatır, analizi durdurmaz).
        var (main, _) = await OpenAsync();
        Press(main, Key.Right);
        var tile = main.Review.SelectedTile!;

        Assert.False(main.HandleKey(Key.X, KeyModifiers.None, textInputFocused: false, inPopup: true));
        Assert.False(main.HandleKey(Key.Right, KeyModifiers.None, textInputFocused: false, inPopup: true));
        Assert.False(main.HandleKey(Key.Escape, KeyModifiers.None, textInputFocused: false, inPopup: true));

        Assert.Equal(ReviewDecision.None, tile.Decision);
        Assert.Same(tile, main.Review.SelectedTile);
    }

    [Fact]
    public async Task Decision_keys_ignore_a_selection_hidden_by_the_filter()
    {
        var (main, _) = await OpenAsync();
        Press(main, Key.Right);
        var tile = main.Review.SelectedTile!;

        Press(main, Key.D2, KeyModifiers.Alt); // Bulanık: analiz yok, liste boş — seçili kare görünmüyor
        Press(main, Key.X);
        Press(main, Key.D3);

        Assert.Equal(PhotoMark.None, tile.Mark);

        Assert.Equal(ReviewDecision.None, tile.Decision);
    }

    [Fact]
    public async Task Grid_keys_are_ignored_while_compare_is_open()
    {
        var (main, _) = await OpenAsync();
        Press(main, Key.Right);
        var tile = main.Review.SelectedTile!;
        main.Review.Compare.Show([new CompareItem(main.Review, main.Review.VisibleTiles[1], false)]);

        Press(main, Key.Right);
        Press(main, Key.X);

        Assert.Same(tile, main.Review.SelectedTile); // karşılaştırmanın altında görünmeyen seçim taşınmaz
        Assert.Equal(ReviewDecision.None, tile.Decision);
    }

    [Fact]
    public async Task Alt_number_keys_select_filters()
    {
        // Aşama 29: rakamlar Lightroom gibi yıldız / renk; filtreler Alt+1–8.
        var (main, _) = await OpenAsync();

        Press(main, Key.D2, KeyModifiers.Alt);
        Assert.Equal("Bulanık", main.Review.SelectedFilter.Label);

        Press(main, Key.NumPad1, KeyModifiers.Alt);
        Assert.Equal("Tümü", main.Review.SelectedFilter.Label);

        Press(main, Key.D9, KeyModifiers.Alt); // Aşama 31
        Assert.Equal("Her andan en iyisi", main.Review.SelectedFilter.Label);
        Press(main, Key.NumPad1, KeyModifiers.Alt);
        Press(main, Key.NumPad9, KeyModifiers.Alt);
        Assert.Equal("Her andan en iyisi", main.Review.SelectedFilter.Label);
    }

    [Fact]
    public async Task Number_keys_rate_and_label_the_selected_photo_like_lightroom()
    {
        var (main, _) = await OpenAsync();
        Press(main, Key.Right);
        var tile = main.Review.SelectedTile!;

        Assert.True(Press(main, Key.D4));
        Press(main, Key.D6);
        Assert.Equal(new PhotoMark(4, ColorLabel.Red), tile.Mark);
        Assert.Equal("★★★★", tile.StarsText);
        Assert.Equal("Tümü", main.Review.SelectedFilter.Label); // filtre değişmez

        Press(main, Key.NumPad9);
        Press(main, Key.D0);
        Assert.Equal(new PhotoMark(0, ColorLabel.Blue), tile.Mark);

        Press(main, Key.D9); // aynı renk: kaldırır
        Assert.Equal(PhotoMark.None, tile.Mark);
        Assert.Equal(string.Empty, tile.StarsText);
    }

    [Fact]
    public async Task Number_keys_rate_the_photo_shown_in_the_loupe()
    {
        var (main, _) = await OpenAsync();
        Press(main, Key.Right);
        Press(main, Key.Enter);
        Press(main, Key.Right);

        Press(main, Key.D2);

        Assert.True(main.Loupe.IsOpen);
        Assert.Equal(2, main.Loupe.Tile!.Mark.Rating);
    }

    [Fact]
    public async Task Rating_alone_enables_apply()
    {
        var (main, actions) = await OpenAsync();
        Assert.False(main.Review.ApplyCommand.CanExecute(null));
        Press(main, Key.Right);

        Press(main, Key.D1);

        Assert.True(main.Review.ApplyCommand.CanExecute(null));
        Assert.True(Press(main, Key.Enter, KeyModifiers.Control));
        await Task.Delay(50);
        Assert.Equal(ActionKind.Mark, Assert.Single(Assert.Single(actions.Applied).Requests).Kind);
    }

    [Fact]
    public async Task Stars_survive_the_folder_reload_after_apply()
    {
        // Aşama 29 incelemesi: taşıma modunda Uygula / Geri al klasörü yeniden tarar; yeni oturum yıldızları siliyordu.
        var (main, _) = await OpenAsync();
        Press(main, Key.Right);
        Press(main, Key.D4);
        Press(main, Key.D8);
        Press(main, Key.Right);
        Press(main, Key.X);

        Press(main, Key.Enter, KeyModifiers.Control);
        await Task.Delay(100); // uygulama + yeniden tarama

        var reloaded = main.Review.VisibleTiles.Single(t => t.Item.BaseName == "IMG_0000");
        Assert.Equal(new PhotoMark(4, ColorLabel.Green), reloaded.Mark);
    }

    [Fact]
    public async Task Another_folder_starts_without_stars()
    {
        var (main, _) = await OpenAsync();
        Press(main, Key.Right);
        Press(main, Key.D4);

        await main.LoadPathsAsync([@"C:\baska"]);

        Assert.All(main.Review.VisibleTiles, t => Assert.Equal(PhotoMark.None, t.Mark));
    }

    [Fact]
    public async Task Rejected_photo_is_rejected_not_rated()
    {
        var (main, actions) = await OpenAsync();
        Press(main, Key.Right);
        Press(main, Key.D5);
        Press(main, Key.Right);
        Press(main, Key.D7);
        Press(main, Key.X); // elenen kare: puanı yazılmaz, elenir

        Press(main, Key.Enter, KeyModifiers.Control);
        await Task.Delay(50);

        var requests = Assert.Single(actions.Applied).Requests;
        Assert.Equal(2, requests.Count);
        var mark = Assert.Single(requests, r => r.Kind == ActionKind.Mark);
        Assert.Equal(new PhotoMark(5, ColorLabel.None), mark.Mark);
        Assert.Equal(main.Review.VisibleTiles[0].Item, mark.Item);
        Assert.Equal(main.Review.VisibleTiles[1].Item, Assert.Single(requests, r => r.Kind == ActionKind.Reject).Item);
    }

    [Fact]
    public async Task Escape_closes_import_overlay_but_works_while_typing()
    {
        var (main, _) = await OpenAsync();
        await main.LoadPathsAsync([@"E:\DCIM"]);
        Assert.True(main.Import.IsOpen);

        Assert.True(Press(main, Key.Escape, text: true));

        Assert.False(main.Import.IsOpen);
    }

    private sealed class EndlessPipeline : IAnalysisPipeline
    {
        public Task RunAsync(IReadOnlyList<PhotoItem> items, Action<AnalysisBatch> onBatch, CancellationToken ct) =>
            Task.Delay(Timeout.Infinite, ct);
    }

    private sealed class EndlessImport : ICardImportService
    {
        public Task<ImportPlan> PlanAsync(IReadOnlyList<string> sources, CancellationToken ct) => Task.FromResult(new ImportPlan(1, 1, 1));

        public async Task<ImportResult> ImportAsync(IReadOnlyList<string> sources, string targetRoot, IProgress<ImportProgress>? progress, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new OperationCanceledException(ct);
        }
    }

    [Fact]
    public async Task Escape_during_copy_does_not_stop_the_running_analysis()
    {
        // Aşama 18: kopyalama sürerken Esc arkadaki klasörün analizini sessizce durduruyordu.
        var main = new MainWindowViewModel(
            new Discovery(10), new NoThumbnails(), new EndlessPipeline(), new ThresholdEngine(), new RecordingActions(), new EndlessImport(), new Drives(), NullAppLog.Instance);
        await main.LoadPathsAsync([@"C:\cekim"]);
        Assert.True(main.IsAnalyzing);
        await main.LoadPathsAsync([@"E:\DCIM"]);
        main.Import.PickTarget = () => Task.FromResult<string?>(@"D:\Arşiv");
        await main.Import.ChooseTargetCommand.ExecuteAsync(null);
        _ = main.Import.StartCommand.ExecuteAsync(null);
        Assert.True(main.Import.IsImporting);

        Press(main, Key.Escape, text: true);
        main.EscapeCommand.Execute(null);
        await Task.Delay(300); // durdurma eşzamansız biter: analiz duracak olsaydı bu sürede dururdu

        Assert.True(main.IsAnalyzing);
        Assert.True(main.Import.IsImporting);
        main.Import.CancelCommand.Execute(null);
    }

    [Fact]
    public async Task Other_shortcuts_are_blocked_while_import_overlay_is_open()
    {
        var (main, _) = await OpenAsync();
        await main.LoadPathsAsync([@"E:\DCIM"]);

        Assert.False(Press(main, Key.Right));
        Assert.Null(main.Review.SelectedTile);
    }

    [Fact]
    public async Task Ctrl_shift_A_approves_all_and_plain_A_does_nothing()
    {
        var (main, _) = await OpenAsync();

        Assert.False(Press(main, Key.A)); // yanlışlıkla basılıp tüm adaylar elenmesin
        Assert.True(Press(main, Key.A, KeyModifiers.Control | KeyModifiers.Shift));
    }

    [Fact]
    public async Task Ctrl_comma_requests_settings()
    {
        var (main, _) = await OpenAsync();
        var opened = 0;
        main.OpenSettingsRequested += () => opened++;

        Assert.True(Press(main, Key.OemComma, KeyModifiers.Control));

        Assert.Equal(1, opened);
    }

    [Fact]
    public async Task Enter_toggles_loupe_on_the_selected_tile()
    {
        var (main, _) = await OpenAsync();
        Press(main, Key.Right);
        Press(main, Key.Right);

        Assert.True(Press(main, Key.Enter));
        Assert.True(main.Loupe.IsOpen);
        Assert.Same(main.Review.VisibleTiles[1], main.Loupe.Tile);

        Assert.True(Press(main, Key.Enter));
        Assert.False(main.Loupe.IsOpen);
    }

    [Fact]
    public async Task Enter_without_selection_opens_the_first_tile()
    {
        var (main, _) = await OpenAsync();

        Press(main, Key.Enter);

        Assert.Same(main.Review.VisibleTiles[0], main.Loupe.Tile);
    }

    [Fact]
    public async Task Space_and_F_work_only_in_loupe()
    {
        var (main, _) = await OpenAsync();
        Press(main, Key.Right);

        Assert.False(Press(main, Key.Space)); // ızgarada odaktaki düğmeye kalır
        Assert.False(Press(main, Key.F));

        Press(main, Key.Enter);
        Assert.True(Press(main, Key.Space));
        Assert.True(Press(main, Key.F));
        Assert.True(main.Loupe.IsZoomed);
        Assert.True(main.Loupe.ShowFocusMap);
    }

    [Fact]
    public async Task Arrows_in_loupe_step_through_frames_and_decisions_apply_to_the_shown_frame()
    {
        var (main, _) = await OpenAsync();
        Press(main, Key.Right);
        Press(main, Key.Enter);

        Press(main, Key.Right);
        Press(main, Key.X);

        Assert.Same(main.Review.VisibleTiles[1], main.Loupe.Tile);
        Assert.Equal(ReviewDecision.Reject, main.Review.VisibleTiles[1].Decision);

        Press(main, Key.Left);
        Assert.Same(main.Review.VisibleTiles[0], main.Loupe.Tile);
    }

    [Fact]
    public async Task Escape_closes_loupe_first()
    {
        var (main, _) = await OpenAsync();
        Press(main, Key.Right);
        Press(main, Key.Enter);

        Assert.True(Press(main, Key.Escape));

        Assert.False(main.Loupe.IsOpen);
    }

    [Fact]
    public async Task Whole_workflow_without_a_mouse()
    {
        var (main, actions) = await OpenAsync(count: 3);

        Press(main, Key.Right); // IMG_0000
        Press(main, Key.X);
        Press(main, Key.Right); // IMG_0001
        Press(main, Key.P);
        Assert.True(Press(main, Key.Enter, KeyModifiers.Control));
        await Task.Delay(50);

        var (requests, mode) = Assert.Single(actions.Applied);
        Assert.Equal(ActionMode.MoveToRejectFolder, mode);
        var request = Assert.Single(requests);
        Assert.Equal("IMG_0000", request.Item.BaseName);
        Assert.Equal(ActionKind.Reject, request.Kind);

        Assert.True(Press(main, Key.Z, KeyModifiers.Control));
        await Task.Delay(50);
        Assert.Equal(1, actions.Undos);
    }
}
