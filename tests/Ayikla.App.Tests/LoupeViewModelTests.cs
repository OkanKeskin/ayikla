using Avalonia.Media.Imaging;
using Ayikla.App.ViewModels;
using Ayikla.Core;
using Ayikla.Core.Analysis;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Previews;

namespace Ayikla.App.Tests;

public class LoupeViewModelTests
{
    private sealed class NoThumbnails : IThumbnailService
    {
        public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct) => Task.FromResult(new ThumbnailResult(null, PhotoMetadata.Empty, null));
    }

    /// <summary>Her kare için elle tamamlanan yükleme.</summary>
    private sealed class ManualLoader : IPreviewLoader
    {
        public Dictionary<string, TaskCompletionSource<byte[]>> Pending { get; } = [];

        public Task<byte[]> LoadAsync(PhotoItem item, CancellationToken ct)
        {
            var source = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            Pending[item.BaseName] = source;
            return source.Task;
        }
    }

    private static readonly DateTime Shot = new(2026, 6, 13, 14, 5, 9);

    private static PhotoTileViewModel Tile(string name, FocusAnalysis? focus = null)
    {
        var tile = new PhotoTileViewModel(new PhotoItem(null, $@"C:\cekim\{name}.JPG"), new NoThumbnails());
        var frame = new FrameAnalysis(
            new SharpnessResult(100, Enumerable.Repeat(100.0, 36).ToArray(), 6, null, 0, 0, BlurKind.Defocus),
            new ExposureResult(120, 0, 0, 0, 0, 0, Enumerable.Range(0, 256).ToArray(), ExposureFlag.None),
            0,
            1024,
            683,
            [],
            focus);
        var metadata = new PhotoMetadata(Shot, ExifOrientation.Normal, "Canon EOS R6", 400, 1.0 / 250, 2.8, 50);
        tile.ApplyAnalysis(new PhotoAnalysis(new FileStamp(tile.Item.PrimaryPath, 1, 1), frame), metadata, null);
        return tile;
    }

    private static (LoupeViewModel Loupe, ManualLoader Loader, List<PhotoTileViewModel> Tiles) Create()
    {
        List<PhotoTileViewModel> tiles = [Tile("a"), Tile("b"), Tile("c")];
        var review = new ReviewViewModel(new ThresholdEngine(), NullAppLog.Instance);
        review.Load(tiles);
        var loader = new ManualLoader();

        // Testte Avalonia çizim altyapısı yok: çözücü yalnızca hangi baytların atandığını kaydeder.
        var loupe = new LoupeViewModel(review, loader, decode: _ => null);
        return (loupe, loader, tiles);
    }

    [Fact]
    public async Task Opens_selected_tile_with_exif_and_histogram()
    {
        var (loupe, loader, tiles) = Create();

        loupe.Open(tiles[1]);
        loader.Pending["b"].SetResult([1, 2, 3]);
        await loupe.LoadTask;

        Assert.True(loupe.IsOpen);
        Assert.Same(tiles[1], loupe.Tile);
        Assert.Same(tiles[1], loupe.LoadedTile);
        Assert.Null(loupe.Error);
        Assert.Equal("1/250 sn · f/2,8 · ISO 400 · 50 mm · 13.06.2026 14:05:09", loupe.ExifText);
        Assert.Equal(256 + 2, loupe.HistogramPoints.Count); // eğri + iki alt köşe (dolu alan)
        Assert.Equal(36, loupe.Cells.Count);
    }

    [Fact]
    public async Task Load_failure_shows_message_and_navigation_continues()
    {
        var (loupe, loader, tiles) = Create();

        loupe.Open(tiles[0]);
        loader.Pending["a"].SetException(new PreviewExtractionException("bozuk"));
        await loupe.LoadTask;

        Assert.Equal("Önizleme alınamadı", loupe.Error);

        loupe.Next();
        Assert.Same(tiles[1], loupe.Tile);
        Assert.Null(loupe.Error);
    }

    [Fact]
    public async Task Late_result_of_a_previous_tile_is_ignored()
    {
        var (loupe, loader, tiles) = Create();

        loupe.Open(tiles[0]);
        loupe.Next(); // a hâlâ yükleniyor
        loader.Pending["b"].SetResult([2]);
        await loupe.LoadTask;
        loader.Pending["a"].SetResult([1]); // geç kalan sonuç
        await Task.Delay(50);

        Assert.Same(tiles[1], loupe.Tile);
        Assert.Same(tiles[1], loupe.LoadedTile);
    }

    [Fact]
    public async Task Moving_on_hides_the_previous_frame_until_the_new_one_loads()
    {
        // Önceki karenin pikselleri yeni karenin adı ve odak haritası altında kalırsa "→ X" yanlış kareyi eler.
        var (loupe, loader, tiles) = Create();
        loupe.Open(tiles[0]);
        loader.Pending["a"].SetResult([1]);
        await loupe.LoadTask;
        Assert.Same(tiles[0], loupe.LoadedTile);

        loupe.Next();

        Assert.Null(loupe.LoadedTile);
        Assert.Null(loupe.Image);
        Assert.True(loupe.IsLoading);
    }

    [Fact]
    public void Navigation_stops_at_edges_and_moves_grid_selection()
    {
        var (loupe, _, tiles) = Create();

        loupe.Open(tiles[0]);
        loupe.Previous();
        Assert.Same(tiles[0], loupe.Tile);

        loupe.Next();
        loupe.Next();
        loupe.Next();
        Assert.Same(tiles[2], loupe.Tile);
        Assert.True(tiles[2].IsSelected);
    }

    [Fact]
    public void Camera_focus_point_is_framed_and_zoom_centres_on_it()
    {
        // Aşama 23: kameranın odaklandığı yer çerçevelenir; Space oraya yakınlaşır (odak kontrolü).
        var focus = new FocusAnalysis(0.3, 0.65, 0.125, false, 20);
        var (loupe, _, tiles) = Create();
        var tile = Tile("odak", focus);

        loupe.Open(tile);

        Assert.Equal(focus, loupe.CameraFocus);
        Assert.Equal((0.3, 0.65), (loupe.FocusX, loupe.FocusY));

        loupe.Open(tiles[0]);

        Assert.Null(loupe.CameraFocus);
    }

    /// <summary>Yalnız boyut başlığı olan JPEG (SOI + SOF0): yakın plan alanları önizleme pikselinde hesaplanır.</summary>
    private static byte[] JpegHeader(int width, int height) =>
    [
        0xFF, 0xD8, 0xFF, 0xC0, 0x00, 0x11, 0x08,
        (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width,
        0x03, 0x01, 0x22, 0x00, 0x02, 0x11, 0x01, 0x03, 0x11, 0x01,
    ];

    [Fact]
    public async Task Closeups_of_the_camera_focus_and_faces_follow_the_loaded_preview()
    {
        // Aşama 23: yakın plan şeridi; alanlar yüklenen (yönü düzeltilmiş) önizlemenin pikselinde, analiz 1024×683.
        var (loupe, loader, _) = Create();
        var tile = Tile("yakin", new FocusAnalysis(0.5, 0.5, 0.125, false, 20));

        loupe.Open(tile);
        Assert.Empty(loupe.Closeups); // önizleme gelmeden alan bilinmez

        loader.Pending["yakin"].SetResult(JpegHeader(4096, 2732));
        await loupe.LoadTask;

        var closeup = Assert.Single(loupe.Closeups);
        Assert.Equal("Kamera odağı", closeup.Label);
        Assert.Equal(new LoupeCloseup("Kamera odağı", 1792, 1110, 512), closeup.Area);
    }

    [Fact]
    public void Zoom_focus_and_focus_map_toggle_and_reset_on_close()
    {
        var (loupe, _, tiles) = Create();
        loupe.Open(tiles[0]);

        loupe.ToggleZoom();
        loupe.ToggleFocusMap();
        Assert.True(loupe.IsZoomed);
        Assert.True(loupe.ShowFocusMap);
        Assert.InRange(loupe.FocusX, 0, 1);
        Assert.InRange(loupe.FocusY, 0, 1);

        loupe.Close();

        Assert.False(loupe.IsOpen);
        Assert.False(loupe.IsZoomed);
    }

    [Fact]
    public async Task Analysis_arriving_while_open_fills_focus_map_and_histogram_without_reloading()
    {
        // Aşama 19: analiz bitmeden açılan karede odak haritası ve histogram boştu, kapatıp açana kadar öyle kalıyordu.
        var (loupe, loader, _) = Create();
        var pending = new PhotoTileViewModel(new PhotoItem(null, @"C:\cekim\d.JPG"), new NoThumbnails());
        loupe.Open(pending);
        loader.Pending["d"].SetResult([1]);
        await loupe.LoadTask;
        Assert.Empty(loupe.Cells);
        Assert.Empty(loupe.HistogramPoints);

        var analyzed = Tile("d");
        pending.ApplyAnalysis(analyzed.Analysis, analyzed.Metadata!, null);

        Assert.Equal(36, loupe.Cells.Count);
        Assert.Equal(256 + 2, loupe.HistogramPoints.Count);
        Assert.Contains("ISO 400", loupe.ExifText, StringComparison.Ordinal);
        Assert.Same(pending, loupe.LoadedTile); // görüntü yeniden yüklenmez
        Assert.Single(loader.Pending);
    }

    /// <summary>Küçük resmi olmayan ama meta veriyi döndüren küçük resim servisi (karo yüklenince EXIF gelir).</summary>
    private sealed class MetadataOnlyThumbnails : IThumbnailService
    {
        public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct) =>
            Task.FromResult(new ThumbnailResult(null, new PhotoMetadata(Shot, ExifOrientation.Normal, "Sony", 800, 1.0 / 125, 1.8, 85), null));
    }

    [Fact]
    public async Task Exif_follows_metadata_that_arrives_without_analysis()
    {
        // Aşama 19 küçük bulgusu: büyük önizleme yalnız analiz değişince EXIF'i yeniliyordu; küçük resimle gelen meta veri
        // (analiz sürerken) görünmüyordu.
        var (loupe, _, _) = Create();
        var tile = new PhotoTileViewModel(new PhotoItem(null, @"C:\cekim\m.JPG"), new MetadataOnlyThumbnails());
        loupe.Open(tile);
        Assert.Equal(string.Empty, loupe.ExifText);

        tile.Realize();
        await Task.Delay(200); // küçük resim isteği arka planda

        Assert.Contains("ISO 800", loupe.ExifText, StringComparison.Ordinal);
    }

    /// <summary>Küçük resim işi geçici olarak başarısız: boş meta veri döner.</summary>
    private sealed class FailingThumbnails : IThumbnailService
    {
        public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct) =>
            Task.FromResult(new ThumbnailResult(null, PhotoMetadata.Empty, "geçici hata"));
    }

    [Fact]
    public async Task Failed_thumbnail_load_does_not_blank_known_exif()
    {
        // Aşama 27 incelemesi: Metadata artık bildirildiği için geçici küçük resim hatasının boş meta verisi açık büyük
        // önizlemedeki doğru EXIF'i siliyordu.
        var (loupe, _, _) = Create();
        var tile = new PhotoTileViewModel(new PhotoItem(null, @"C:\cekim\f.JPG"), new FailingThumbnails());
        var analyzed = Tile("f");
        tile.ApplyAnalysis(analyzed.Analysis, analyzed.Metadata!, null);
        loupe.Open(tile);
        Assert.Contains("ISO 400", loupe.ExifText, StringComparison.Ordinal);

        tile.Realize();
        await Task.Delay(200);

        Assert.Contains("ISO 400", loupe.ExifText, StringComparison.Ordinal);
    }

    [Fact]
    public void Analysis_of_a_tile_that_is_no_longer_shown_does_not_change_the_loupe()
    {
        var (loupe, _, tiles) = Create();
        var pending = new PhotoTileViewModel(new PhotoItem(null, @"C:\cekim\d.JPG"), new NoThumbnails());
        loupe.Open(pending);
        loupe.Open(tiles[0]);
        var shownCells = loupe.Cells;

        var analyzed = Tile("d");
        pending.ApplyAnalysis(analyzed.Analysis, analyzed.Metadata!, null);
        Assert.Same(shownCells, loupe.Cells);

        loupe.Close();
        tiles[0].ApplyAnalysis(analyzed.Analysis, analyzed.Metadata!, null);
        Assert.Same(shownCells, loupe.Cells);
    }
}
