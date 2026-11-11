using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ayikla.App.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    public const double MinTileSize = 120;
    public const double MaxTileSize = 320;

    private readonly IFileDiscoveryService _discovery;
    private readonly IThumbnailService _thumbnails;
    private CancellationTokenSource? _scanCts;

    public MainWindowViewModel(IFileDiscoveryService discovery, IThumbnailService thumbnails)
    {
        _discovery = discovery;
        _thumbnails = thumbnails;
    }

    /// <summary>Her taramada tek seferde atanır; binlerce öğede tek tek koleksiyon bildirimi üretilmez.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasItems), nameof(ShowDropOverlay))]
    private IReadOnlyList<PhotoTileViewModel> _tiles = [];

    /// <summary>Izgara hücresinin küçük resim alanı (px), kaydırıcıdan gelir.</summary>
    [ObservableProperty]
    private double _tileSize = 180;

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDropOverlay))]
    private bool _isDragOver;

    [ObservableProperty]
    private string _statusText = "Hazır";

    public bool HasItems => Tiles.Count > 0;

    /// <summary>Liste görünürken sürükleme yapılıyorsa "bırakın" katmanı gösterilir.</summary>
    public bool ShowDropOverlay => IsDragOver && HasItems;

    /// <summary>Klasör seçme penceresini açan görünüm tarafından atanır (platform API'si View'da kalır).</summary>
    public Func<Task<IReadOnlyList<string>>>? PickFolders { get; set; }

    [RelayCommand]
    private async Task ImportAsync()
    {
        if (PickFolders is null)
        {
            return;
        }

        await LoadPathsAsync(await PickFolders());
    }

    /// <summary>
    /// Bırakılan yolları tarar ve listeyi yeniler. Devam eden bir tarama varsa iptal edilir.
    /// Hiç fotoğraf bulunamazsa mevcut liste korunur, yalnızca durum metni güncellenir.
    /// </summary>
    public async Task LoadPathsAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return;
        }

        _scanCts?.Cancel();
        var cts = new CancellationTokenSource();
        _scanCts = cts;

        IsScanning = true;
        StatusText = "Klasörler taranıyor…";

        try
        {
            var result = await _discovery.DiscoverAsync(paths, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            if (result.Items.Count > 0)
            {
                var previous = Tiles;
                Tiles = result.Items.Select(item => new PhotoTileViewModel(item, _thumbnails)).ToList();
                foreach (var tile in previous)
                {
                    tile.Release(); // eski listenin bekleyen istekleri ve bitmap'leri bırakılır
                }
            }

            StatusText = DiscoverySummary.Format(result);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Yeni bir bırakma bu taramanın yerini aldı.
        }
        catch (Exception ex)
        {
            StatusText = $"Tarama başarısız: {ex.Message}";
        }
        finally
        {
            if (ReferenceEquals(_scanCts, cts))
            {
                IsScanning = false;
            }
        }
    }
}
