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

        public ActionJournal? LastUndoable() => null;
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
            NullAppLog.Instance, store, saveDelay: TimeSpan.FromMilliseconds(150));

        for (var size = 200; size <= 300; size += 10)
        {
            main.TileSize = size;
        }

        Assert.Equal(0, store.Saves); // sürükleme sırasında diske yazılmaz
        await Task.Delay(600);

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
}
