using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Ayikla.App.Services;
using Ayikla.App.ViewModels;
using Ayikla.App.Views;
using Ayikla.Core.Localization;
using Ayikla.Core;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;
using Ayikla.Imaging.Analysis;
using Ayikla.Imaging.Metadata;
using Ayikla.Imaging.Preview;
using Ayikla.Infrastructure.Actions;
using Ayikla.Infrastructure.Analysis;
using Ayikla.Infrastructure.Caching;
using Ayikla.Infrastructure.Files;
using Ayikla.Infrastructure.Import;
using Ayikla.Infrastructure.Previews;
using Ayikla.Infrastructure.Settings;
using OpenCvSharp;

namespace Ayikla.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Paralellik analiz hattının işçilerinden gelir; OpenCV'nin kendi iş parçacıkları aşırı abonelik yaratır.
            Cv2.SetNumThreads(1);

            var paths = AppDataPaths.Resolve(Environment.GetEnvironmentVariable);
            var log = new SessionDiagnostics(new FileAppLog(paths.LogDirectory));

            // Ten maskesi eşikleri analizi değiştirir: önbellek anahtarı ve analizör aynı seçeneklerle kurulur.
            var settings = new SettingsStore(paths.SettingsFile, log);
            // Aşama 26: yerel yüz / göz modelleri (Kural 1 istisnası); dosyalar yoksa kural tabanlı analiz. Model durumu önbellek
            // anahtarına girer: modelle ve modelsiz yapılan analizler karışmaz.
            var (models, modelProblem) = LocalFaceModels.Load(LocalFaceModels.DefaultDirectory);
            log.LocalModels = models is not null;
            var stored = settings.Load();
            L.SetDefault(stored.Language); // Aşama 34: pencereler ve görünüm modelleri kurulmadan önce
            var face = stored.Face with { LocalModels = models is not null };
            var cache = new SqlitePhotoCache(paths.CacheDatabase, face);
            if (cache.SetAsidePath is { } setAside)
            {
                log.Warn($"Önbellek bozuktu, kenara ayrıldı ve yeniden oluşturuldu: {setAside}");
            }
            else if (cache.TemporaryPath is { } temporary)
            {
                log.Warn($"Önbellek bozuk ve kenara ayrılamadı; bu oturumda geçici önbellek kullanılıyor: {temporary}");
            }

            cache.Recovered += message => log.Warn(message);

            var store = new FileThumbnailStore(paths.ThumbnailDirectory);
            var extractor = CreatePreviewExtractor(log);
            var metadata = new MetadataReader();
            var thumbnails = new ThumbnailService(extractor, metadata, new ThumbnailRenderer(), cache, store, log);
            if (modelProblem is not null)
            {
                log.Warn($"{modelProblem} Kural tabanlı yüz ve göz bulma kullanılıyor.");
            }

            var analysis = new AnalysisPipeline(extractor, metadata, FrameAnalyzer.CreateDefault(face, models), cache, cache, store, log, measured: log.Record);

            var actions = new FileActionService(new OperationJournalStore(paths.JournalDirectory), TrashServiceFactory.Create(), new DriveInfoProvider(), log);
            var importer = new CardImportService(new FileDiscoveryService(), metadata, new FileCopier(), TrashServiceFactory.Create(), log);
            // Aşama 21: elle önbellek temizliği; Windows'ta çöp kutusunda yer yoksa küçük resimler gönderilmez.
            var maintenance = new CacheMaintenance(
                paths.ThumbnailDirectory, store, cache, TrashServiceFactory.Create(), log, TrashServiceFactory.CreateRoomCheck());
            var viewModel = new MainWindowViewModel(new FileDiscoveryService(), thumbnails, analysis, new ThresholdEngine(), actions, importer, new DriveInfoProvider(), log, settings,
                previews: new PreviewLoader(extractor, metadata, new ThumbnailRenderer()), cacheMaintenance: maintenance, marks: new XmpMarkReader(log));
            viewModel.CreateDiagnosticReport = log.CreateReport;
            desktop.MainWindow = new MainWindow { DataContext = viewModel };
            desktop.Exit += (_, _) =>
            {
                viewModel.FlushSettings();
                cache.Dispose();
                models?.Dispose();
            };

            // "Birlikte aç" ve geliştirme için: komut satırında verilen klasör/dosyalar açılışta taranır.
            if (desktop.Args is { Length: > 0 } args)
            {
                desktop.MainWindow.Opened += async (_, _) => await viewModel.LoadPathsAsync(args);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>JPEG doğrudan; RAW önce LibRaw, başarısız olursa paketli ExifTool (Bölüm 7.1).</summary>
    private static IPreviewExtractor CreatePreviewExtractor(IAppLog log)
    {
        var exifTool = Path.Combine(AppContext.BaseDirectory, "exiftool", "exiftool.exe");
        IPreviewExtractor? fallback = null;
        if (File.Exists(exifTool))
        {
            fallback = new ExifToolPreviewExtractor(exifTool);
        }
        else
        {
            log.Warn($"ExifTool bulunamadı ({exifTool}); LibRaw başarısız olursa yedek yok.");
        }

        return new CompositePreviewExtractor(new JpegFilePreviewExtractor(), new LibRawPreviewExtractor(log), fallback, log);
    }
}
