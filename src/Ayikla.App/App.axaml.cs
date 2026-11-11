using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Ayikla.App.Services;
using Ayikla.App.ViewModels;
using Ayikla.App.Views;
using Ayikla.Core;
using Ayikla.Core.Imaging;
using Ayikla.Imaging.Metadata;
using Ayikla.Imaging.Preview;
using Ayikla.Infrastructure.Caching;
using Ayikla.Infrastructure.Files;

namespace Ayikla.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var paths = AppDataPaths.Default;
            var log = new FileAppLog(paths.LogDirectory);
            var cache = new SqlitePhotoCache(paths.CacheDatabase);
            var thumbnails = new ThumbnailService(
                CreatePreviewExtractor(log),
                new MetadataReader(),
                new ThumbnailRenderer(),
                cache,
                new FileThumbnailStore(paths.ThumbnailDirectory),
                log);

            var viewModel = new MainWindowViewModel(new FileDiscoveryService(), thumbnails);
            desktop.MainWindow = new MainWindow { DataContext = viewModel };
            desktop.Exit += (_, _) => cache.Dispose();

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
