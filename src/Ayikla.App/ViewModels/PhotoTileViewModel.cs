using System.Globalization;
using Avalonia.Media.Imaging;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ayikla.App.ViewModels;

/// <summary>
/// Izgaradaki tek hücre. Küçük resim yalnızca hücre görünürken bellekte tutulur: 5.000 karede
/// hepsini tutmak gigabaytlarca bellek demektir (Bölüm 7.4).
/// </summary>
public sealed partial class PhotoTileViewModel : ObservableObject
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private readonly IThumbnailService _thumbnails;
    private CancellationTokenSource? _request;
    private int _version;

    [ObservableProperty]
    private Bitmap? _thumbnail;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    [ObservableProperty]
    private string _toolTip;

    public PhotoTileViewModel(PhotoItem item, IThumbnailService thumbnails)
    {
        Item = item;
        _thumbnails = thumbnails;
        _toolTip = Title;
    }

    public PhotoItem Item { get; }

    public bool HasError => Error is not null;

    private string Title => $"{Item.BaseName} · {Item.FormatLabel}";

    /// <summary>Hücre ekrana geldi: küçük resmi iste (zaten varsa ya da yükleniyorsa bir şey yapma).</summary>
    public void Realize()
    {
        if (Thumbnail is not null || _request is not null)
        {
            return;
        }

        var version = ++_version;
        var request = new CancellationTokenSource();
        _request = request;
        IsLoading = true;
        _ = LoadAsync(version, request);
    }

    /// <summary>Hücre ekrandan çıktı: bekleyen isteği iptal et, bitmap'i serbest bırak.</summary>
    public void Release()
    {
        _version++; // sürmekte olan yüklemenin sonucu artık atanmaz
        _request?.Cancel();
        _request = null;
        IsLoading = false;

        var old = Thumbnail;
        Thumbnail = null;
        old?.Dispose();
    }

    private async Task LoadAsync(int version, CancellationTokenSource request)
    {
        var retry = false;
        try
        {
            var result = await _thumbnails.GetAsync(Item, request.Token);
            var bitmap = result.ThumbnailPath is { } path
                ? await Task.Run(() => LoadBitmap(path), request.Token)
                : null;

            if (version != _version)
            {
                bitmap?.Dispose();
                return;
            }

            Thumbnail = bitmap;
            Error = result.Error;
            ToolTip = BuildToolTip(result.Metadata);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // Hücre ekrandan çıktı.
        }
        catch (OperationCanceledException)
        {
            // Biz iptal etmedik ama iş iptal edildi: hücre boş kalmasın, bir kez daha iste.
            retry = true;
        }
        catch (Exception)
        {
            if (version == _version)
            {
                Error = "Önizleme alınamadı";
            }
        }
        finally
        {
            if (version == _version)
            {
                IsLoading = false;
                _request = null;
            }

            request.Dispose();
        }

        if (retry && version == _version)
        {
            Realize();
        }
    }

    private static Bitmap LoadBitmap(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return new Bitmap(stream);
    }

    private string BuildToolTip(PhotoMetadata metadata)
    {
        var lines = new List<string> { Title };

        var exposure = PhotoMetadataFormatter.Format(metadata);
        if (exposure.Length > 0)
        {
            lines.Add(exposure);
        }

        if (metadata.CaptureTime is { } time)
        {
            lines.Add(time.ToString("dd.MM.yyyy HH:mm:ss", Turkish));
        }

        if (metadata.CameraModel is { } camera)
        {
            lines.Add(camera);
        }

        return string.Join(Environment.NewLine, lines);
    }
}
