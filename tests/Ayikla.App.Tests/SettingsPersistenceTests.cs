using Ayikla.App.ViewModels;
using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Analysis;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Analysis;
using Ayikla.Infrastructure.Files;
using Ayikla.Infrastructure.Import;
using Ayikla.Infrastructure.Settings;

namespace Ayikla.App.Tests;

public class SettingsPersistenceTests
{
    private sealed class MemoryStore(AppSettings initial) : ISettingsStore
    {
        public AppSettings Current { get; private set; } = initial;

        public int Saves { get; private set; }

        public AppSettings Load() => Current;

        public void Save(AppSettings settings)
        {
            Current = settings;
            Saves++;
        }
    }

    private sealed class NoDiscovery : IFileDiscoveryService
    {
        public Task<DiscoveryResult> DiscoverAsync(IReadOnlyList<string> paths, CancellationToken ct) => Task.FromResult(DiscoveryResult.Empty);
    }

    private sealed class NoThumbnails : IThumbnailService
    {
        public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct) => Task.FromResult(new ThumbnailResult(null, PhotoMetadata.Empty, null));
    }

    private sealed class NoPipeline : IAnalysisPipeline
    {
        public Task RunAsync(IReadOnlyList<PhotoItem> items, Action<AnalysisBatch> onBatch, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class NoActions : IFileActionService
    {
        public Task<ActionResult> ApplyAsync(IReadOnlyList<ActionRequest> approved, ActionMode mode, CancellationToken ct) => throw new NotSupportedException();

        public Task<UndoResult> UndoAsync(ActionJournal journal, CancellationToken ct) => throw new NotSupportedException();

        public ActionJournal? LastUndoable(IReadOnlyList<string> folders) => null;
    }

    private sealed class NoImport : ICardImportService
    {
        public Task<ImportPlan> PlanAsync(IReadOnlyList<string> sources, CancellationToken ct) => throw new NotSupportedException();

        public Task<ImportResult> ImportAsync(IReadOnlyList<string> sources, string targetRoot, IProgress<ImportProgress>? progress, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class NoDrives : IDriveInfoProvider
    {
        public bool IsRemovable(string path) => false;
    }

    private static MainWindowViewModel Create(ISettingsStore store) => new(
        new NoDiscovery(), new NoThumbnails(), new NoPipeline(), new ThresholdEngine(), new NoActions(), new NoImport(), new NoDrives(),
        NullAppLog.Instance, store, saveDelay: TimeSpan.Zero);

    private static readonly AppSettings Stored = AppSettings.Default with
    {
        Cull = CullSettings.Default with
        {
            Blurry = new CategorySettings(true, Sensitivity.High),
            Dark = new CategorySettings(false, Sensitivity.Low),
            SegmentGap = TimeSpan.FromMinutes(30),
            SimilarEnabled = true,
        },
        Mode = ActionMode.MoveToTrash,
        TileSize = 250,
        ImportTarget = @"D:\Arşiv",
        Face = new FaceDetectionOptions(CrMin: 140),
    };

    [Fact]
    public void Stored_settings_are_restored_on_start()
    {
        var main = Create(new MemoryStore(Stored));

        Assert.Equal(2, main.Review.BlurSensitivity);
        Assert.False(main.Review.DarkEnabled);
        Assert.Equal(0, main.Review.DarkSensitivity);
        Assert.Equal(30m, main.Review.SegmentGapMinutes);
        Assert.True(main.Review.SimilarEnabled);
        Assert.Equal(ActionMode.MoveToTrash, main.Review.ActionMode);
        Assert.Equal(250, main.TileSize);
        Assert.Equal(@"D:\Arşiv", main.Import.TargetRoot);
        Assert.Equal(140, main.Review.SkinCrMin);
    }

    [Fact]
    public async Task Language_choice_is_saved_and_applies_after_restart()
    {
        // Aşama 34: dil yeniden açılışta geçerli; seçim kaydedilir, not gösterilir.
        var store = new MemoryStore(AppSettings.Default);
        var main = Create(store);
        Assert.Equal(0, main.LanguageIndex);
        Assert.False(main.LanguageRestartPending);

        main.LanguageIndex = 1;
        await Task.Delay(100);

        Assert.Equal(Ayikla.Core.Localization.UiLanguage.English, store.Current.Language);
        Assert.True(main.LanguageRestartPending);
        Assert.Equal(1, Create(new MemoryStore(store.Current)).LanguageIndex);
    }

    [Fact]
    public async Task Changes_are_saved()
    {
        var store = new MemoryStore(AppSettings.Default);
        var main = Create(store);

        main.Review.BrightSensitivity = 0;
        main.Review.ActionMode = ActionMode.TagXmp;
        main.TileSize = 300;
        main.Review.SkinYMin = 45;
        await Task.Delay(100);

        Assert.Equal(Sensitivity.Low, store.Current.Cull.Bright.Sensitivity);
        Assert.Equal(ActionMode.TagXmp, store.Current.Mode);
        Assert.Equal(300, store.Current.TileSize);
        Assert.Equal(45, store.Current.Face.YMin);
    }

    [Fact]
    public async Task Slider_drag_is_saved_once_with_the_last_value()
    {
        var store = new MemoryStore(AppSettings.Default);
        var main = new MainWindowViewModel(
            new NoDiscovery(), new NoThumbnails(), new NoPipeline(), new ThresholdEngine(), new NoActions(), new NoImport(), new NoDrives(),
            NullAppLog.Instance, store, saveDelay: TimeSpan.FromMilliseconds(500));

        for (var size = 200; size <= 300; size += 10)
        {
            main.TileSize = size;
        }

        Assert.Equal(0, store.Saves); // sürükleme sırasında diske yazılmaz

        // Koşula göre bekle (Aşama 18): yük altında sabit bir bekleme süresi yetmeyebiliyordu.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (store.Saves == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        await Task.Delay(700); // ikinci bir kayıt gelecekse bu sürede gelirdi
        Assert.Equal(1, store.Saves);
        Assert.Equal(300, store.Current.TileSize);
    }

    [Fact]
    public void Pending_save_is_flushed_on_exit()
    {
        var store = new MemoryStore(AppSettings.Default);
        var main = new MainWindowViewModel(
            new NoDiscovery(), new NoThumbnails(), new NoPipeline(), new ThresholdEngine(), new NoActions(), new NoImport(), new NoDrives(),
            NullAppLog.Instance, store, saveDelay: TimeSpan.FromMinutes(1));

        main.Review.ActionMode = ActionMode.TagXmp;
        main.FlushSettings();

        Assert.Equal(ActionMode.TagXmp, store.Current.Mode);
    }

    [Fact]
    public void Unusable_stored_settings_fall_back_to_defaults()
    {
        // Depo ne döndürürse döndürsün pencere açılmalı (her açılışta çöken uygulama kullanıcıyı kilitler).
        var broken = AppSettings.Default with { Cull = CullSettings.Default with { Blurry = null! } };

        var main = Create(new MemoryStore(broken));

        Assert.Equal(1, main.Review.BlurSensitivity);
        Assert.True(main.Review.BlurEnabled);
    }

    [Fact]
    public void Skin_defaults_can_be_restored()
    {
        var main = Create(new MemoryStore(Stored));

        main.Review.ResetSkinCommand.Execute(null);

        Assert.Equal(new FaceDetectionOptions(), main.Review.FaceOptions);
        Assert.True(main.Review.SkinChangedSinceStart); // açılıştaki 140'tan farklı: yeniden başlatma notu görünür
    }

    [Fact]
    public void Reversed_skin_range_is_reported_and_not_saved()
    {
        // Aşama 19: alt > üst girilince uyarı görünür; kaydedilen değer o eksende açılıştaki aralıktır (maske boşalmaz).
        var main = Create(new MemoryStore(Stored));

        main.Review.SkinCbMin = 130;

        Assert.True(main.Review.HasSkinRangeError);
        Assert.Contains("Cb", main.Review.SkinRangeError, StringComparison.Ordinal);
        Assert.Equal((77, 127), (main.Review.FaceOptions.CbMin, main.Review.FaceOptions.CbMax));
        Assert.Equal(140, main.Review.FaceOptions.CrMin); // doğru eksen etkilenmez

        main.Review.SkinCbMax = 140;

        Assert.False(main.Review.HasSkinRangeError);
        Assert.Null(main.Review.SkinRangeError);
        Assert.Equal((130, 140), (main.Review.FaceOptions.CbMin, main.Review.FaceOptions.CbMax));
    }

    [Fact]
    public void Start_lists_both_workflows_and_defaults_to_cull()
    {
        // Aşama 15: açılışta iki iş akışı; liste genişletilebilir (yeni seçenek = Workflows.All'a yeni kayıt).
        var main = Create(new MemoryStore(AppSettings.Default));

        Assert.Equal([Workflows.Cull, Workflows.People], main.WorkflowOptions.Select(w => w.Id));
        Assert.Equal(Workflows.Cull, main.Workflow);
        Assert.True(main.ShowStart);
    }

    [Fact]
    public void Choosing_a_workflow_is_saved_and_restored()
    {
        var store = new MemoryStore(AppSettings.Default);
        var main = Create(store);

        main.ChooseWorkflowCommand.Execute(Workflows.People);

        Assert.Equal(Workflows.People, store.Current.Workflow);
        Assert.Equal(Workflows.People, Create(store).Workflow);
    }

    [Fact]
    public void Unknown_stored_workflow_falls_back_to_cull()
    {
        var main = Create(new MemoryStore(AppSettings.Default with { Workflow = "yok-boyle-bir-akis" }));

        Assert.Equal(Workflows.Cull, main.Workflow);
    }

    [Fact]
    public void Number_keys_choose_a_workflow_on_the_start_screen()
    {
        var main = Create(new MemoryStore(AppSettings.Default));

        Assert.True(main.HandleKey(Avalonia.Input.Key.D2, Avalonia.Input.KeyModifiers.None, textInputFocused: false));

        Assert.Equal(Workflows.People, main.Workflow);
        Assert.Equal([false, true], main.WorkflowCards.Select(c => c.IsSelected));
    }

    private static readonly Ayikla.Core.Analysis.FaceAppearance BrideLook = new([0.9f, 0.1f, 0f, 0f], [0f, 0.1f, 0.9f, 0f], [0.60f, 0.42f]);

    private static List<PhotoTileViewModel> AnalyzedTiles()
    {
        var tiles = new List<PhotoTileViewModel>();
        for (var i = 0; i < 2; i++)
        {
            var tile = new PhotoTileViewModel(new PhotoItem($@"C:\cekim\k{i}.NEF", null), new NoThumbnails());
            var frame = new FrameAnalysis(
                new SharpnessResult(500, Enumerable.Repeat(500.0, 36).ToArray(), 6, null, 0, 0, BlurKind.Defocus),
                new ExposureResult(120, 0, 0, 0, 0, 0, new int[256], ExposureFlag.None),
                (ulong)(i + 1) * 0x9E3779B97F4A7C15UL, 1024, 683,
                [new FaceAnalysis(new OpenCvSharp.Rect(300, 150, 120, 156), new EyeResult(0.8, []), BrideLook)]);
            tile.ApplyAnalysis(new PhotoAnalysis(new FileStamp(tile.Item.PrimaryPath, 1, 1), frame), PhotoMetadata.Empty, null);
            tiles.Add(tile);
        }

        return tiles;
    }

    private static MainWindowViewModel Loaded(string workflow)
    {
        var main = Create(new MemoryStore(AppSettings.Default with { Workflow = workflow }));
        var tiles = AnalyzedTiles();
        main.Tiles = tiles;
        main.Review.Load(tiles);
        main.Review.Evaluate();
        return main;
    }

    [Fact]
    public async Task People_workflow_offers_the_people_screen_after_analysis()
    {
        var main = Loaded(Workflows.People);

        main.OfferPeople();
        await main.People.LoadTask;

        Assert.True(main.People.IsOpen);
        Assert.Single(main.People.Candidates);
    }

    [Fact]
    public async Task Stopping_the_analysis_still_offers_the_people_screen()
    {
        // Aşama 19: büyük klasörde analizi yarıda durduran kullanıcıya kişi seçimi hiç açılmıyordu (yalnız tam bitişte).
        var main = Loaded(Workflows.People);

        main.OnAnalysisStopped();
        await main.People.LoadTask;

        Assert.True(main.People.IsOpen);
        Assert.Single(main.People.Candidates);
    }

    [Fact]
    public void Stopping_before_any_frame_is_analyzed_does_not_offer_the_people_screen()
    {
        var main = Create(new MemoryStore(AppSettings.Default with { Workflow = Workflows.People }));
        List<PhotoTileViewModel> tiles = [new PhotoTileViewModel(new PhotoItem(@"C:\cekim\x.NEF", null), new NoThumbnails())];
        main.Tiles = tiles;
        main.Review.Load(tiles);

        main.OnAnalysisStopped();

        Assert.False(main.People.IsOpen);
    }

    [Fact]
    public void Cull_workflow_does_not_offer_the_people_screen()
    {
        var main = Loaded(Workflows.Cull);

        main.OfferPeople();

        Assert.False(main.People.IsOpen);
    }

    [Fact]
    public async Task Switching_workflow_on_a_loaded_folder_opens_people_or_clears_focus()
    {
        var main = Loaded(Workflows.Cull);

        main.ChooseWorkflowCommand.Execute(Workflows.People);
        await main.People.LoadTask;
        Assert.True(main.People.IsOpen);
        main.People.Candidates[0].IsSelected = true;
        main.People.ContinueCommand.Execute(null);
        Assert.Single(main.Review.Focus);

        main.ChooseWorkflowCommand.Execute(Workflows.Cull);
        Assert.Empty(main.Review.Focus);
    }

    [Fact]
    public void Escape_closes_the_people_screen_without_choosing()
    {
        var main = Loaded(Workflows.People);
        main.OfferPeople();

        Assert.True(main.HandleKey(Avalonia.Input.Key.Escape, Avalonia.Input.KeyModifiers.None, textInputFocused: false));

        Assert.False(main.People.IsOpen);
        Assert.Empty(main.Review.Focus);
    }

    private sealed class FixedDiscovery : IFileDiscoveryService
    {
        public Task<DiscoveryResult> DiscoverAsync(IReadOnlyList<string> paths, CancellationToken ct) =>
            Task.FromResult(new DiscoveryResult([new PhotoItem($@"{paths[0]}\a.NEF", null), new PhotoItem($@"{paths[0]}\b.NEF", null)], 0, []));
    }

    private sealed class NoCacheWork : ICacheMaintenance
    {
        public Task<CacheUsage> MeasureAsync(CancellationToken ct) => Task.FromResult(new CacheUsage(0, 0, 0));

        public Task<CacheCleanResult> CleanAsync(IReadOnlyCollection<string> keepPhotos, CancellationToken ct) =>
            Task.FromResult(new CacheCleanResult(0, 0, null));
    }

    [Fact]
    public async Task Opening_a_folder_or_a_file_action_waits_while_the_cache_is_being_cleaned()
    {
        // Son inceleme (Aşama 21): temizlik yalnız başlarken engelleniyordu; sürerken klasör açma, uygulama ve içe
        // aktarma serbestti (çöpün yer kontrolü boşa çıkar, taşınan karelerin kayıtları silinebilirdi).
        var main = new MainWindowViewModel(
            new FixedDiscovery(), new NoThumbnails(), new NoPipeline(), new ThresholdEngine(), new NoActions(), new NoImport(), new NoDrives(),
            NullAppLog.Instance, new MemoryStore(AppSettings.Default), saveDelay: TimeSpan.Zero, cacheMaintenance: new NoCacheWork());
        await main.LoadPathsAsync([@"C:\cekim"]);

        main.Cache.IsBusy = true;

        Assert.Equal("Önbellek temizleniyor…", main.Notice);
        Assert.True(main.Actions.IsBlocked);
        await main.LoadPathsAsync([@"C:\baska"]);
        Assert.All(main.Tiles, t => Assert.StartsWith(@"C:\cekim", t.Item.PrimaryPath, StringComparison.Ordinal));

        main.Cache.IsBusy = false;

        Assert.False(main.Actions.IsBlocked);
    }

    [Fact]
    public async Task Cache_cleaning_keeps_the_open_folder_and_waits_for_running_work()
    {
        // Aşama 21: açık klasörün küçük resimleri korunur; analiz / içe aktarma / dosya işlemi sürerken temizlenmez.
        var main = new MainWindowViewModel(
            new FixedDiscovery(), new NoThumbnails(), new NoPipeline(), new ThresholdEngine(), new NoActions(), new NoImport(), new NoDrives(),
            NullAppLog.Instance, new MemoryStore(AppSettings.Default), saveDelay: TimeSpan.Zero, cacheMaintenance: new NoCacheWork());
        await main.LoadPathsAsync([@"C:\cekim"]);
        main.IsAnalyzing = false;

        Assert.True(main.Cache.IsAvailable);
        Assert.Equal([@"C:\cekim\a.NEF", @"C:\cekim\b.NEF"], main.Cache.KeepPhotos());
        Assert.True(main.Cache.CleanCommand.CanExecute(null));

        main.IsAnalyzing = true;

        Assert.True(main.Cache.IsBlocked);
        Assert.False(main.Cache.CleanCommand.CanExecute(null));

        main.IsAnalyzing = false;

        Assert.False(main.Cache.IsBlocked);

        // Onay penceresi açılınca ayarlar paneli kapanır: sonuç ana penceredeki bildirimde de görünür.
        main.Cache.Confirm = _ => Task.FromResult(true);
        await main.Cache.CleanCommand.ExecuteAsync(null);

        Assert.NotNull(main.Cache.Message);
        Assert.Equal(main.Cache.Message, main.Notice);
    }

    [Fact]
    public async Task Reloading_the_same_folder_keeps_people_and_does_not_reopen_the_picker()
    {
        // Son inceleme (kritik): Uygula / Geri al klasörü yeniden yükler; seçilen kişiler kalmalı, seçim ekranı yeniden açılmamalı.
        var main = new MainWindowViewModel(
            new FixedDiscovery(), new NoThumbnails(), new NoPipeline(), new ThresholdEngine(), new NoActions(), new NoImport(), new NoDrives(),
            NullAppLog.Instance, new MemoryStore(AppSettings.Default with { Workflow = Workflows.People }), saveDelay: TimeSpan.Zero);
        await main.LoadPathsAsync([@"C:\cekim"]);
        main.OfferPeople();
        await main.People.LoadTask;
        main.People.SkipCommand.Execute(null);
        main.Review.SetFocus([new ImportantPerson("Gelin", BrideLook)]);

        await main.LoadPathsAsync([@"C:\cekim"]);
        main.OfferPeople();

        Assert.False(main.People.IsOpen);
        Assert.Single(main.Review.Focus);

        await main.LoadPathsAsync([@"C:\baska"]);
        Assert.Empty(main.Review.Focus);
    }

    [Fact]
    public async Task Grid_shortcuts_are_blocked_while_the_people_screen_is_open_and_enter_continues()
    {
        var main = Loaded(Workflows.People);
        main.OfferPeople();
        await main.People.LoadTask;

        Assert.False(main.HandleKey(Avalonia.Input.Key.P, Avalonia.Input.KeyModifiers.None, textInputFocused: false));
        Assert.False(main.HandleKey(Avalonia.Input.Key.Enter, Avalonia.Input.KeyModifiers.Control, textInputFocused: false));
        Assert.False(main.HandleKey(Avalonia.Input.Key.Z, Avalonia.Input.KeyModifiers.Control, textInputFocused: false));
        Assert.True(main.People.IsOpen);

        Assert.True(main.HandleKey(Avalonia.Input.Key.Enter, Avalonia.Input.KeyModifiers.None, textInputFocused: true));
        Assert.False(main.People.IsOpen);
    }

    [Fact]
    public async Task People_button_switches_a_loaded_cull_folder_to_people()
    {
        var main = Loaded(Workflows.Cull);

        Assert.True(main.ChoosePeopleCommand.CanExecute(null));
        main.ChoosePeopleCommand.Execute(null);
        await main.People.LoadTask;

        Assert.Equal(Workflows.People, main.Workflow);
        Assert.True(main.People.IsOpen);
    }

    [Fact]
    public void People_button_is_disabled_without_a_folder()
    {
        Assert.False(Create(new MemoryStore(AppSettings.Default)).ChoosePeopleCommand.CanExecute(null));
    }

    [Fact]
    public void Alt_8_selects_the_important_people_filter()
    {
        var main = Loaded(Workflows.Cull);

        Assert.True(main.HandleKey(Avalonia.Input.Key.D8, Avalonia.Input.KeyModifiers.Alt, textInputFocused: false));
        Assert.True(main.Review.SelectedFilter.IsPeopleFilter);

        main.HandleKey(Avalonia.Input.Key.D1, Avalonia.Input.KeyModifiers.Alt, textInputFocused: false);
        Assert.True(main.HandleKey(Avalonia.Input.Key.NumPad8, Avalonia.Input.KeyModifiers.Alt, textInputFocused: false));
        Assert.True(main.Review.SelectedFilter.IsPeopleFilter);
    }

    [Fact]
    public void Choosing_people_does_not_rewrite_the_settings_file()
    {
        // Odak ayar dosyasına yazılmaz; seçim değişince dosya boşuna yeniden yazılmasın.
        var store = new MemoryStore(AppSettings.Default);
        var main = Create(store);
        var saves = store.Saves;

        main.Review.SetFocus([new ImportantPerson("Gelin", BrideLook)]);

        Assert.Equal(saves, store.Saves);
    }
}
