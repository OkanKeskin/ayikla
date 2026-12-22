using Ayikla.Core.Localization;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Ayikla.Core.Analysis;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ayikla.App.ViewModels;

/// <summary>
/// Izgaradaki tek hücre. Küçük resim yalnızca hücre görünürken bellekte tutulur: 5.000 karede
/// hepsini tutmak gigabaytlarca bellek demektir (Bölüm 7.4). Aynı karo hem ızgarada hem inceleme panelinde
/// görünebildiği için <see cref="Realize"/> / <see cref="Release"/> sayaçlıdır; son görünüm bırakınca bitmap serbest kalır.
/// </summary>
public sealed partial class PhotoTileViewModel : ObservableObject
{
    private readonly IThumbnailService _thumbnails;
    private CancellationTokenSource? _request;
    private int _version;
    private int _realizeCount;

    private bool _missingRetried;

    [ObservableProperty]
    private Bitmap? _thumbnail;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    [ObservableProperty]
    private string _toolTip;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HorizonText), nameof(HasHorizonNote))]
    private PhotoAnalysis? _analysis;

    /// <summary>Eğik ufuk notu (Aşama 32; eleme sebebi değil, "düzeltilebilir"); yoksa null.</summary>
    public string? HorizonText => HorizonTilt.Describe(Analysis?.Frame.Horizon);

    public bool HasHorizonNote => HorizonText is not null;

    /// <summary>Eşik motorunun bu kare için kararı; aday değilse null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBlurry), nameof(IsDark), nameof(IsBright), nameof(IsClosedEyes), nameof(IsSimilar), nameof(HasIssues))]
    private Verdict? _verdict;

    /// <summary>Seri grubunun önerilen karesi (⭐ Önerilen).</summary>
    [ObservableProperty]
    private bool _isRecommended;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRejected), nameof(IsKept))]
    private ReviewDecision _decision;

    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Yıldız ve renk (Aşama 29); dosyaya "Uygula" ile yazılır.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StarsText), nameof(HasLabel), nameof(LabelBrush), nameof(LabelText))]
    private PhotoMark _mark = PhotoMark.None;

    /// <summary>"★★★" (puan yoksa boş).</summary>
    public string StarsText => new('★', Mark.Rating);

    public bool HasLabel => Mark.Label != ColorLabel.None;

    public IBrush? LabelBrush => Mark.Label switch
    {
        ColorLabel.Red => Brushes.Get("#E5484D"),
        ColorLabel.Yellow => Brushes.Get("#F5D90A"),
        ColorLabel.Green => Brushes.Get("#30A46C"),
        ColorLabel.Blue => Brushes.Get("#4C8DFF"),
        ColorLabel.Purple => Brushes.Get("#8E4EC6"),
        _ => null,
    };

    public string LabelText => Mark.Label switch
    {
        ColorLabel.Red => L.T("Kırmızı etiket", "Red label"),
        ColorLabel.Yellow => L.T("Sarı etiket", "Yellow label"),
        ColorLabel.Green => L.T("Yeşil etiket", "Green label"),
        ColorLabel.Blue => L.T("Mavi etiket", "Blue label"),
        ColorLabel.Purple => L.T("Mor etiket", "Purple label"),
        _ => string.Empty,
    };

    /// <summary>Renk fırçaları bir kez oluşturulur (5.000 karoda karo başına fırça olmasın).</summary>
    private static class Brushes
    {
        private static readonly Dictionary<string, IBrush> Cache = [];

        public static IBrush Get(string hex)
        {
            lock (Cache)
            {
                if (!Cache.TryGetValue(hex, out var brush))
                {
                    brush = new SolidColorBrush(Color.Parse(hex)).ToImmutable();
                    Cache[hex] = brush;
                }

                return brush;
            }
        }
    }

    public PhotoTileViewModel(PhotoItem item, IThumbnailService thumbnails)
    {
        Item = item;
        _thumbnails = thumbnails;
        _toolTip = Title;
    }

    public PhotoItem Item { get; }

    /// <summary>EXIF özeti; değişince bildirilir (Aşama 27: büyük önizleme analiz beklemeden EXIF'i gösterir).</summary>
    public PhotoMetadata? Metadata
    {
        get => _metadata;
        private set => SetProperty(ref _metadata, value);
    }

    private PhotoMetadata? _metadata;

    public bool HasError => Error is not null;

    public bool IsBlurry => Has(CullReason.Blurry);

    public bool IsDark => Has(CullReason.Dark);

    public bool IsBright => Has(CullReason.Bright);

    public bool IsClosedEyes => Has(CullReason.ClosedEyes);

    public bool IsSimilar => Has(CullReason.Similar);

    public bool HasIssues => Verdict is not null;

    public bool IsRejected => Decision == ReviewDecision.Reject;

    public bool IsKept => Decision == ReviewDecision.Keep;

    private string Title => $"{Item.BaseName} · {Item.FormatLabel}";

    /// <summary>Bir görünüm (ızgara hücresi veya panel satırı) karoyu gösteriyor: küçük resmi iste.</summary>
    public void Realize()
    {
        _realizeCount++;
        EnsureLoaded();
    }

    /// <summary>Bir görünüm karoyu bıraktı. Son görünüm de bırakınca bekleyen istek iptal edilir, bitmap serbest kalır.</summary>
    public void Release()
    {
        if (_realizeCount == 0)
        {
            return;
        }

        if (--_realizeCount == 0)
        {
            Unload();
        }
    }

    /// <summary>Liste değişti: tüm görünümlerden bağımsız olarak bitmap serbest bırakılır.</summary>
    public void ReleaseAll()
    {
        _realizeCount = 0;
        Unload();
    }

    private void EnsureLoaded()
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

    private void Unload()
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
            _missingRetried = false;
            Error = result.Error;
            if (Metadata is null || result.Metadata != PhotoMetadata.Empty)
            {
                Metadata = result.Metadata; // geçici hatanın boş meta verisi bilinen EXIF'i silmesin (Aşama 27)
            }

            ToolTip = BuildToolTip();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // Karo ekrandan çıktı.
        }
        catch (OperationCanceledException)
        {
            // Biz iptal etmedik ama iş iptal edildi: hücre boş kalmasın, bir kez daha iste.
            retry = true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException && !_missingRetried)
        {
            // Küçük resim dosyası o an yok (önbellek temizliği klasörü yeni ada aldı, Aşama 21): bir kez daha iste,
            // servis dosyayı bulamazsa yeniden üretir. Sonsuz döngü olmasın diye yalnız bir kez.
            _missingRetried = true;
            retry = true;
        }
        catch (Exception)
        {
            if (version == _version)
            {
                Error = L.T("Önizleme alınamadı", "Preview could not be read");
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

        if (retry && version == _version && _realizeCount > 0)
        {
            EnsureLoaded();
        }
    }

    private static Bitmap LoadBitmap(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return new Bitmap(stream);
    }

    /// <summary>Analiz hattından gelen sonuç (arayüz iş parçacığında çağrılır).</summary>
    public void ApplyAnalysis(PhotoAnalysis? analysis, PhotoMetadata metadata, string? error)
    {
        Metadata = metadata; // önce: Analysis değişikliğini dinleyen (büyük önizleme) yeni meta veriyi görür
        Analysis = analysis;
        if (error is not null && Thumbnail is null)
        {
            Error = error;
        }

        ToolTip = BuildToolTip();
    }

    partial void OnVerdictChanged(Verdict? value) => ToolTip = BuildToolTip();

    private bool Has(CullReason reason) => Verdict?.Findings.Any(f => f.Reason == reason) == true;

    private string BuildToolTip()
    {
        var metadata = Metadata ?? PhotoMetadata.Empty;
        var lines = new List<string> { Title };

        var exposure = PhotoMetadataFormatter.Format(metadata);
        if (exposure.Length > 0)
        {
            lines.Add(exposure);
        }

        if (metadata.CaptureTime is { } time)
        {
            lines.Add(time.ToString(L.IsEnglish ? "yyyy-MM-dd HH:mm:ss" : "dd.MM.yyyy HH:mm:ss", L.Culture));
        }

        if (metadata.CameraModel is { } camera)
        {
            lines.Add(camera);
        }

        if (Analysis?.Frame is { } frame)
        {
            lines.Add(L.T(
                $"Keskinlik {frame.Sharpness.Score.ToString("N0", L.Culture)} · Parlaklık {frame.Exposure.MeanLuma.ToString("N0", L.Culture)} · Patlak %{(frame.Exposure.ClippedRatio * 100).ToString("0.0", L.Culture)}",
                $"Sharpness {frame.Sharpness.Score.ToString("N0", L.Culture)} · Brightness {frame.Exposure.MeanLuma.ToString("N0", L.Culture)} · Clipped {(frame.Exposure.ClippedRatio * 100).ToString("0.0", L.Culture)}%"));
        }

        if (HorizonText is { } horizon)
        {
            lines.Add(horizon);
        }

        // Bulanıklık türü yalnızca kare bulanık sayıldığında anlamlıdır (Bölüm 5.2.5); başlık onu taşır.
        foreach (var finding in Verdict?.Findings ?? [])
        {
            lines.Add($"{FindingText.Title(finding)} — {finding.Explanation}");
        }

        return string.Join(Environment.NewLine, lines);
    }
}
