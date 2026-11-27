using Ayikla.Core.Review;
using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.Imaging;
using Ayikla.Core.Analysis;
using Ayikla.Core.Imaging;
using Ayikla.Infrastructure.Previews;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ayikla.App.ViewModels;

/// <summary>
/// Büyük önizleme (loupe, Bölüm 9.3): tam boyutlu önizleme, %100 yakınlaştırma (Space) en keskin hücreye / yüze
/// odaklanır, odak haritası (F), histogram ve EXIF özeti. Gezinme ızgaradaki görünen kareler içinde ve seçimi taşır.
/// </summary>
public sealed partial class LoupeViewModel : ObservableObject
{
    public const double HistogramWidth = 256;
    public const double HistogramHeight = 72;

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private readonly ReviewViewModel _review;
    private readonly IPreviewLoader _loader;
    private readonly Func<byte[], Bitmap?> _decode;
    private CancellationTokenSource? _cts;
    private int _version;
    private PhotoTileViewModel? _watched;

    [ObservableProperty]
    private bool _isOpen;

    /// <summary>Gösterilen kare.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    private PhotoTileViewModel? _tile;

    /// <summary>Görüntüsü yüklenmiş kare (geç gelen eski sonuç yeni kareyi ezmez).</summary>
    [ObservableProperty]
    private PhotoTileViewModel? _loadedTile;

    [ObservableProperty]
    private Bitmap? _image;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    private string _exifText = string.Empty;

    [ObservableProperty]
    private IList<Point> _histogramPoints = [];

    /// <summary>6×6 odak haritası hücre fırçaları (satır öncelikli).</summary>
    [ObservableProperty]
    private IReadOnlyList<IBrush> _cells = [];

    [ObservableProperty]
    private int _gridSize = 6;

    /// <summary>Space: %100 yakınlaştırma.</summary>
    [ObservableProperty]
    private bool _isZoomed;

    /// <summary>F: odak haritası katmanı.</summary>
    [ObservableProperty]
    private bool _showFocusMap;

    /// <summary>%100'de ortalanacak nokta (0–1): en büyük yüz ya da en keskin hücre.</summary>
    [ObservableProperty]
    private double _focusX = 0.5;

    [ObservableProperty]
    private double _focusY = 0.5;

    /// <summary>Kameranın odak noktası (Aşama 23): görüntüde çerçevelenir; kamera yazmadıysa null.</summary>
    [ObservableProperty]
    private FocusAnalysis? _cameraFocus;

    /// <summary>Yakın plan şeridi (Aşama 23): kameranın odağı ve yüzler, büyük önizlemeyi yakınlaştırmadan.</summary>
    [ObservableProperty]
    private IReadOnlyList<LoupeCloseupItem> _closeups = [];

    /// <summary>Yüklenen önizlemenin piksel boyutu (yönü düzeltilmiş); yakın plan alanları buna göre.</summary>
    private (int Width, int Height)? _imageSize;

    public LoupeViewModel(ReviewViewModel review, IPreviewLoader loader, Func<byte[], Bitmap?>? decode = null)
    {
        _review = review;
        _loader = loader;
        _decode = decode ?? (bytes => new Bitmap(new MemoryStream(bytes)));
    }

    /// <summary>Süren yükleme (testler bekler); hata fırlatmaz.</summary>
    public Task LoadTask { get; private set; } = Task.CompletedTask;

    public string Title => Tile is { } tile ? $"{tile.Item.BaseName} · {tile.Item.FormatLabel}" : string.Empty;

    public void Open(PhotoTileViewModel tile)
    {
        IsOpen = true;
        Show(tile);
    }

    public void Close()
    {
        Watch(null);
        _cts?.Cancel();
        _version++;
        IsOpen = false;
        IsZoomed = false;
        IsLoading = false;
        Tile = null;
        LoadedTile = null;
        _imageSize = null;
        Closeups = [];
        SetImage(null);
    }

    public void Next() => Step(1);

    public void Previous() => Step(-1);

    public void ToggleZoom() => IsZoomed = !IsZoomed;

    public void ToggleFocusMap() => ShowFocusMap = !ShowFocusMap;

    private void Step(int delta)
    {
        if (Tile is not { } current)
        {
            return;
        }

        var tiles = _review.VisibleTiles;
        var index = -1;
        for (var i = 0; i < tiles.Count; i++)
        {
            if (ReferenceEquals(tiles[i], current))
            {
                index = i;
                break;
            }
        }

        var target = index < 0 ? 0 : index + delta;
        if (target < 0 || target >= tiles.Count || ReferenceEquals(tiles[target], current))
        {
            return; // kenarda durur
        }

        Show(tiles[target]);
    }

    private void Show(PhotoTileViewModel tile)
    {
        _review.Reveal(tile);
        Tile = tile;
        Watch(tile);
        Error = null;

        // Önceki karenin pikselleri yeni karenin adı ve odak haritası altında kalmasın ("→ X" yanlış kareyi elerdi).
        LoadedTile = null;
        _imageSize = null;
        SetImage(null);
        IsLoading = true;
        ShowAnalysis(tile);

        _cts?.Cancel();
        var cts = new CancellationTokenSource();
        _cts = cts;
        var version = ++_version;
        LoadTask = LoadAsync(tile, version, cts.Token);
    }

    /// <summary>
    /// Gösterilen karenin analizi sonradan gelirse (Aşama 19: büyük önizleme analiz bitmeden açıldı) odak haritası,
    /// histogram ve EXIF yenilenir; görüntü yeniden yüklenmez.
    /// </summary>
    private void Watch(PhotoTileViewModel? tile)
    {
        if (ReferenceEquals(_watched, tile))
        {
            return;
        }

        if (_watched is not null)
        {
            _watched.PropertyChanged -= OnWatchedChanged;
        }

        _watched = tile;
        if (tile is not null)
        {
            tile.PropertyChanged += OnWatchedChanged;
        }
    }

    private void OnWatchedChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (!ReferenceEquals(sender, Tile) || sender is not PhotoTileViewModel tile)
        {
            return;
        }

        if (e.PropertyName == nameof(PhotoTileViewModel.Analysis))
        {
            ShowAnalysis(tile);
        }
        else if (e.PropertyName == nameof(PhotoTileViewModel.Metadata))
        {
            ExifText = FormatExif(tile.Metadata); // yalnız meta veri geldi (analiz sürüyor)
        }
    }

    private void ShowAnalysis(PhotoTileViewModel tile)
    {
        ExifText = FormatExif(tile.Metadata);

        var frame = tile.Analysis?.Frame;
        var focus = _review.Focus;
        Func<FaceAnalysis, bool>? important = focus.Count == 0 ? null : f => People.Match(f.Appearance, focus) is not null;
        (FocusX, FocusY) = frame is null ? (0.5, 0.5) : LoupeMath.FocusPoint(frame, important);
        CameraFocus = frame?.Focus;
        UpdateCloseups();
        GridSize = frame?.Sharpness.GridSize is > 0 and var grid ? grid : 6;
        Cells = frame is null ? [] : HeatBrushes(frame.Sharpness.CellScores);
        HistogramPoints = frame is null
            ? []
            : HistogramPolygon(LoupeMath.HistogramPoints(frame.Exposure.Histogram, HistogramWidth, HistogramHeight));
    }

    private async Task LoadAsync(PhotoTileViewModel tile, int version, CancellationToken ct)
    {
        Bitmap? bitmap = null;
        (int Width, int Height)? size = null;
        string? error = null;
        try
        {
            var bytes = await _loader.LoadAsync(tile.Item, ct);
            size = JpegInfo.TryReadSize(bytes, out var width, out var height) ? (width, height) : null;
            bitmap = await Task.Run(() => _decode(bytes), ct);
            size ??= bitmap is { } decoded ? (decoded.PixelSize.Width, decoded.PixelSize.Height) : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            error = "Önizleme alınamadı";
        }

        if (version != _version)
        {
            bitmap?.Dispose(); // yerini başka kare aldı
            return;
        }

        IsLoading = false;
        Error = error;
        LoadedTile = error is null ? tile : null;
        _imageSize = error is null ? size : null;
        SetImage(bitmap);
        UpdateCloseups();
    }

    /// <summary>Gösterilen kare yüklendiyse ve analizi varsa yakın plan kırpıntıları; görüntü çözülemediyse (test) kırpıntısız.</summary>
    private void UpdateCloseups()
    {
        if (Tile is not { } tile || !ReferenceEquals(tile, LoadedTile) || _imageSize is not var (width, height) || tile.Analysis?.Frame is not { } frame)
        {
            Closeups = [];
            return;
        }

        var focus = _review.Focus;
        Func<FaceAnalysis, bool>? important = focus.Count == 0 ? null : f => People.Match(f.Appearance, focus) is not null;
        var image = Image;
        Closeups = LoupeMath.Closeups(frame, width, height, important)
            .Select(c => new LoupeCloseupItem(
                c.Label,
                c,
                image is null ? null : new CroppedBitmap(image, new PixelRect(c.X, c.Y, c.Size, c.Size))))
            .ToList();
    }

    private void SetImage(Bitmap? bitmap)
    {
        var previous = Image;
        Image = bitmap;
        if (!ReferenceEquals(previous, bitmap))
        {
            previous?.Dispose();
        }
    }

    /// <summary>Dolu histogram alanı: eğri noktaları + iki alt köşe (Polygon kapatır).</summary>
    private static IList<Point> HistogramPolygon(IReadOnlyList<(double X, double Y)> curve)
    {
        var points = new List<Point>(curve.Count + 2) { new(0, HistogramHeight) };
        points.AddRange(curve.Select(p => new Point(p.X, p.Y)));
        points.Add(new Point(HistogramWidth, HistogramHeight));
        return points;
    }

    private static IReadOnlyList<IBrush> HeatBrushes(IReadOnlyList<double> scores)
    {
        var max = scores.Count > 0 ? scores.Max() : 0;
        return scores.Select(s =>
        {
            var (a, r, g, b) = LoupeMath.HeatColor(s, max);
            return (IBrush)new ImmutableSolidColorBrush(Color.FromArgb(a, r, g, b));
        }).ToList();
    }

    /// <summary>"1/250 sn · f/2,8 · ISO 400 · 50 mm · 13.06.2026 14:05:09".</summary>
    private static string FormatExif(PhotoMetadata? metadata)
    {
        if (metadata is null)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        var exposure = PhotoMetadataFormatter.Format(metadata);
        if (exposure.Length > 0)
        {
            parts.Add(exposure);
        }

        if (metadata.CaptureTime is { } time)
        {
            parts.Add(time.ToString("dd.MM.yyyy HH:mm:ss", Turkish));
        }

        return string.Join(" · ", parts);
    }
}

/// <summary>Yakın plan şeridinin bir öğesi: etiket, önizleme pikselindeki alan ve kırpılmış görüntü.</summary>
public sealed record LoupeCloseupItem(string Label, LoupeCloseup Area, IImage? Image);
