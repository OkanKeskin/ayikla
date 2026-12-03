using Ayikla.Core.Localization;
using Ayikla.Core;
using Ayikla.Core.Caching;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ayikla.App.ViewModels;

/// <summary>
/// Ayarlardaki önbellek bölümü (Aşama 21; kullanıcı kararı: elle, çöp kutusuna). Boyut gösterilir; temizlik yalnız onayla
/// yapılır, kendiliğinden hiçbir şey olmaz. Analiz, içe aktarma ya da dosya işlemi sürerken kapalıdır.
/// </summary>
/// <param name="maintenance">Yoksa (testler, eski kurulum) bölüm gizlenir.</param>
public sealed partial class CacheViewModel(ICacheMaintenance? maintenance, IAppLog log) : ObservableObject
{
    private CacheUsage? _usage;

    [ObservableProperty]
    private string _usageText = string.Empty;

    [ObservableProperty]
    private string? _message;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CleanCommand))]
    private bool _isBusy;

    /// <summary>Analiz / içe aktarma / dosya işlemi sürüyor: önbelleğe yazılırken temizlenmez.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CleanCommand))]
    private bool _isBlocked;

    public bool IsAvailable => maintenance is not null;

    /// <summary>Onay penceresi (görünüm atar); yoksa temizlik yapılmaz.</summary>
    public Func<string, Task<bool>>? Confirm { get; set; }

    /// <summary>Açık klasörün fotoğrafları: küçük resimleri korunur.</summary>
    public Func<IReadOnlyCollection<string>> KeepPhotos { get; set; } = () => [];

    public static string FormatSize(long bytes) => bytes >= 1L << 30
        ? $"{(bytes / (double)(1L << 30)).ToString("N1", L.Culture)} GB"
        : $"{(bytes / 1048576.0).ToString("N0", L.Culture)} MB";

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (maintenance is null)
        {
            return;
        }

        try
        {
            _usage = await maintenance.MeasureAsync(CancellationToken.None);
            UsageText = L.T(
                $"Küçük resimler {FormatSize(_usage.ThumbnailBytes)} ({_usage.ThumbnailCount.ToString("N0", L.Culture)} dosya) · "
                + $"analiz kayıtları {FormatSize(_usage.DatabaseBytes)}",
                $"Thumbnails {FormatSize(_usage.ThumbnailBytes)} ({_usage.ThumbnailCount.ToString("N0", L.Culture)} files) · "
                + $"analysis records {FormatSize(_usage.DatabaseBytes)}");
        }
        catch (Exception ex)
        {
            // Panel açılışında çalışır: hiçbir hata uygulamayı düşürmesin (Aşama 22). Eski ölçü onay metninde kullanılmaz.
            _usage = null;
            UsageText = L.T("Önbellek boyutu okunamadı.", "Could not read the cache size.");
            log.Warn(UsageText, ex);
        }
    }

    [RelayCommand(CanExecute = nameof(CanClean))]
    private async Task CleanAsync()
    {
        if (maintenance is null || Confirm is null)
        {
            return;
        }

        IsBusy = true;
        Message = null; // aynı sonuç art arda gelse de bildirim yenilensin
        try
        {
            await RefreshAsync();
            var size = _usage is { } usage ? $" ({FormatSize(usage.ThumbnailBytes)})" : string.Empty;
            var question = L.T(
                $"Küçük resim önbelleği{size} çöp kutusuna gönderilecek. "
                + "Açık klasörün küçük resimleri korunur; diğer klasörlerinkiler açılınca yeniden üretilir. "
                + "Diskte artık bulunmayan fotoğrafların analiz kayıtları da çıkarılacak. Devam edilsin mi?",
                $"The thumbnail cache{size} will be sent to the Recycle Bin. "
                + "Thumbnails of the open folder are kept; those of other folders are regenerated when opened. "
                + "Analysis records of photos no longer on disk will also be removed. Continue?");
            if (!await Confirm(question))
            {
                return;
            }

            CacheCleanResult result;
            try
            {
                result = await maintenance.CleanAsync(KeepPhotos(), CancellationToken.None);
            }
            catch (Exception ex)
            {
                // Uygulama çökmesin; önbellek yeniden üretilebilir, hiçbir fotoğrafa dokunulmadı.
                Message = L.T($"Önbellek temizlenemedi: {ex.Message}", $"Could not clear the cache: {ex.Message}");
                log.Warn(Message, ex);
                return;
            }

            var records = L.T(
                $"{result.RecordsRemoved.ToString("N0", L.Culture)} kayıt çıkarıldı",
                $"{result.RecordsRemoved.ToString("N0", L.Culture)} {(result.RecordsRemoved == 1 ? "record" : "records")} removed");
            Message = result.ThumbnailBytesTrashed == 0 && result.Warning is { } refused
                ? L.T($"{records}; küçük resimler çöp kutusuna gönderilmedi. {refused}", $"{records}; thumbnails were not sent to the Recycle Bin. {refused}")
                : L.T($"Önbellek temizlendi: {FormatSize(result.ThumbnailBytesTrashed)} çöp kutusuna gönderildi · {records}",
                        $"Cache cleared: {FormatSize(result.ThumbnailBytesTrashed)} sent to the Recycle Bin · {records}")
                    + (result.Warning is { } warning ? $". {warning}" : string.Empty);
            log.Info(Message);
            await RefreshAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanClean() => IsAvailable && !IsBusy && !IsBlocked;
}
