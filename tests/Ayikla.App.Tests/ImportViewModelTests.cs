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

public class ImportViewModelTests
{
    private const string Card = @"E:\DCIM\100CANON";
    private const string Disk = @"D:\Fotoğraflar\2026";

    private sealed class Drives : IDriveInfoProvider
    {
        public bool IsRemovable(string path) => path.StartsWith(@"E:\", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class RecordingDiscovery : IFileDiscoveryService
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public Task<DiscoveryResult> DiscoverAsync(IReadOnlyList<string> paths, CancellationToken ct)
        {
            Calls.Add(paths);
            return Task.FromResult(DiscoveryResult.Empty);
        }
    }

    private sealed class FakeImporter : ICardImportService
    {
        public ImportResult Result { get; set; } = new([@"D:\Arşiv\2026-06-13"], 3, 1, [], false);

        public List<(IReadOnlyList<string> Sources, string Target)> Imports { get; } = [];

        public Task<ImportPlan> PlanAsync(IReadOnlyList<string> sources, CancellationToken ct) =>
            Task.FromResult(new ImportPlan(412, 640, 19_756_849_152));

        public Exception? Throw { get; set; }

        public Task<ImportResult> ImportAsync(IReadOnlyList<string> sources, string targetRoot, IProgress<ImportProgress>? progress, CancellationToken ct)
        {
            if (Throw is not null)
            {
                return Task.FromException<ImportResult>(Throw);
            }

            Imports.Add((sources, targetRoot));
            return Task.FromResult(Result);
        }
    }

    private sealed class NoThumbnails : IThumbnailService
    {
        public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct) =>
            Task.FromResult(new ThumbnailResult(null, PhotoMetadata.Empty, null));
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

    private static (MainWindowViewModel Main, RecordingDiscovery Discovery, FakeImporter Importer) Create()
    {
        var discovery = new RecordingDiscovery();
        var importer = new FakeImporter();
        var main = new MainWindowViewModel(
            discovery, new NoThumbnails(), new NoPipeline(), new ThresholdEngine(), new NoActions(), importer, new Drives(), NullAppLog.Instance);
        return (main, discovery, importer);
    }

    [Fact]
    public async Task Removable_source_opens_import_instead_of_analysis()
    {
        var (main, discovery, _) = Create();

        await main.LoadPathsAsync([Card]);

        Assert.True(main.Import.IsOpen);
        Assert.Empty(discovery.Calls);
        Assert.Equal("SD kart algılandı · 412 fotoğraf · 18,4 GB", main.Import.SourceSummary);
    }

    [Fact]
    public async Task Fixed_disk_source_is_analyzed_directly()
    {
        var (main, discovery, _) = Create();

        await main.LoadPathsAsync([Disk]);

        Assert.False(main.Import.IsOpen);
        Assert.Single(discovery.Calls);
    }

    [Fact]
    public async Task Start_needs_a_target_folder()
    {
        var (main, _, _) = Create();
        await main.LoadPathsAsync([Card]);

        Assert.False(main.Import.StartCommand.CanExecute(null));

        main.Import.PickTarget = () => Task.FromResult<string?>(@"D:\Arşiv");
        await main.Import.ChooseTargetCommand.ExecuteAsync(null);

        Assert.Equal(@"D:\Arşiv", main.Import.TargetRoot);
        Assert.Equal(@"D:\Arşiv\YYYY-MM-DD\ (çekim tarihine göre)", main.Import.StructurePreview);
        Assert.True(main.Import.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task Finished_import_analyzes_the_destination_folders()
    {
        var (main, discovery, importer) = Create();
        await main.LoadPathsAsync([Card]);
        main.Import.PickTarget = () => Task.FromResult<string?>(@"D:\Arşiv");
        await main.Import.ChooseTargetCommand.ExecuteAsync(null);

        await main.Import.StartCommand.ExecuteAsync(null);

        var import = Assert.Single(importer.Imports);
        Assert.Equal([Card], import.Sources);
        Assert.Equal(@"D:\Arşiv", import.Target);
        Assert.False(main.Import.IsOpen);
        Assert.Equal([@"D:\Arşiv\2026-06-13"], discovery.Calls.Single());
        Assert.Equal("İçe aktarıldı: 3 kopyalandı · 1 zaten vardı", main.Import.Message);
    }

    [Fact]
    public async Task Cancelled_import_reports_and_still_shows_what_was_copied()
    {
        var (main, discovery, importer) = Create();
        importer.Result = new ImportResult([@"D:\Arşiv\2026-06-13"], 2, 0, [new ImportFailure(@"E:\x.CR3", "bozuk")], Cancelled: true);
        await main.LoadPathsAsync([Card]);
        main.Import.PickTarget = () => Task.FromResult<string?>(@"D:\Arşiv");
        await main.Import.ChooseTargetCommand.ExecuteAsync(null);

        await main.Import.StartCommand.ExecuteAsync(null);

        Assert.Equal("İçe aktarma durduruldu: 2 kopyalandı · 1 hata", main.Import.Message);
        Assert.Single(discovery.Calls);
    }

    [Theory]
    [InlineData(@"E:\Arşiv")]                    // hedef SD kartın kendisi
    [InlineData(@"E:\DCIM\100CANON\kopya")]      // kaynağın içi
    public async Task Target_on_the_card_is_refused(string target)
    {
        var (main, _, importer) = Create();
        await main.LoadPathsAsync([Card]);
        main.Import.PickTarget = () => Task.FromResult<string?>(target);

        await main.Import.ChooseTargetCommand.ExecuteAsync(null);

        Assert.Null(main.Import.TargetRoot);
        Assert.Equal("Hedef SD kartta ya da kaynak klasörün içinde olamaz; karta yazılmaz.", main.Import.Message);
        Assert.False(main.Import.StartCommand.CanExecute(null));
        Assert.Empty(importer.Imports);
    }

    [Fact]
    public async Task Import_crash_is_reported_and_the_overlay_stays()
    {
        var (main, _, importer) = Create();
        importer.Throw = new IOException("ağ koptu");
        await main.LoadPathsAsync([Card]);
        main.Import.PickTarget = () => Task.FromResult<string?>(@"D:\Arşiv");
        await main.Import.ChooseTargetCommand.ExecuteAsync(null);

        await main.Import.StartCommand.ExecuteAsync(null);

        Assert.Equal("İçe aktarma başarısız: ağ koptu", main.Import.Message);
        Assert.True(main.Import.IsOpen);
        Assert.False(main.Import.IsImporting);
    }

    [Fact]
    public void Progress_text_shows_counts_speed_skips_and_errors()
    {
        var text = ImportViewModel.FormatProgress(new ImportProgress(200, 12, 2, 412, 1_000_000_000, 87.4, null));

        Assert.Equal("214/412 · 87 MB/sn · 12 atlandı · 2 hata", text);
    }

    [Fact]
    public void Progress_text_has_no_speed_when_nothing_was_copied()
    {
        // Aşama 19: hepsi zaten arşivdeyken "0 MB/sn" kopyalama durmuş gibi görünüyordu.
        var text = ImportViewModel.FormatProgress(new ImportProgress(0, 12, 0, 412, 0, 0, null));

        Assert.Equal("12/412 · 12 atlandı · 0 hata", text);
    }

    [Fact]
    public async Task Import_failures_are_listed_for_the_user()
    {
        // Aşama 20: yalnız "1 hata" yazıyordu; fotoğrafçı hangi karenin kartta kaldığını bilmeden kartı biçimlendirebilir.
        var (main, discovery, importer) = Create();
        importer.Result = new ImportResult(
            [@"D:\Arşiv\2026-06-13"], 2, 0, [new ImportFailure(@"E:\DCIM\100CANON\IMG_0002.CR3", "Kartta okunamadı: G/Ç hatası")], false);
        (string Summary, IReadOnlyList<string> Lines)? shown = null;
        main.Import.Report = (summary, lines) =>
        {
            shown = (summary, lines);
            return Task.CompletedTask;
        };
        await main.LoadPathsAsync([Card]);
        main.Import.PickTarget = () => Task.FromResult<string?>(@"D:\Arşiv");
        await main.Import.ChooseTargetCommand.ExecuteAsync(null);

        await main.Import.StartCommand.ExecuteAsync(null);

        Assert.NotNull(shown);
        Assert.Equal(
            "İçe aktarıldı: 2 kopyalandı · 1 hata. Aşağıdaki dosyalar kopyalanmadı, kartta duruyor; kartı biçimlendirmeden önce kontrol edin.",
            shown.Value.Summary);
        Assert.Equal([@"E:\DCIM\100CANON\IMG_0002.CR3: Kartta okunamadı: G/Ç hatası"], shown.Value.Lines);
        Assert.Single(discovery.Calls); // kopyalananlar yine açılır
    }

    [Fact]
    public async Task Import_without_failures_shows_no_report()
    {
        var (main, _, _) = Create();
        var shown = false;
        main.Import.Report = (_, _) =>
        {
            shown = true;
            return Task.CompletedTask;
        };
        await main.LoadPathsAsync([Card]);
        main.Import.PickTarget = () => Task.FromResult<string?>(@"D:\Arşiv");
        await main.Import.ChooseTargetCommand.ExecuteAsync(null);

        await main.Import.StartCommand.ExecuteAsync(null);

        Assert.False(shown);
    }

    [Fact]
    public async Task Start_waits_while_the_cache_is_being_cleaned()
    {
        var (main, _, _) = Create();
        await main.LoadPathsAsync([Card]);
        main.Import.PickTarget = () => Task.FromResult<string?>(@"D:\Arşiv");
        await main.Import.ChooseTargetCommand.ExecuteAsync(null);
        Assert.True(main.Import.StartCommand.CanExecute(null));

        main.Cache.IsBusy = true;

        Assert.False(main.Import.StartCommand.CanExecute(null));

        main.Cache.IsBusy = false;

        Assert.True(main.Import.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task Stopped_import_report_says_untried_files_stay_on_the_card()
    {
        // Aşama 22: durdurulan içe aktarmada liste tam sanılıyordu; denenmeyen dosyalar da kartta.
        var (main, _, importer) = Create();
        importer.Result = new ImportResult([@"D:\Arşiv\2026-06-13"], 2, 0, [new ImportFailure(@"E:\DCIM\IMG_0002.CR3", "bozuk")], Cancelled: true);
        string? summary = null;
        main.Import.Report = (s, _) =>
        {
            summary = s;
            return Task.CompletedTask;
        };
        await main.LoadPathsAsync([Card]);
        main.Import.PickTarget = () => Task.FromResult<string?>(@"D:\Arşiv");
        await main.Import.ChooseTargetCommand.ExecuteAsync(null);

        await main.Import.StartCommand.ExecuteAsync(null);

        Assert.Equal(
            "İçe aktarma durduruldu: 2 kopyalandı · 1 hata. Aşağıdaki dosyalar ve durdurulduğu için denenmeyen dosyalar kopyalanmadı, "
            + "kartta duruyor; kartı biçimlendirmeden önce kontrol edin.",
            summary);
    }
}
