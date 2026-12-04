using Ayikla.Core.Localization;
using Ayikla.Core;
using Ayikla.Infrastructure.Files;
using Ayikla.Infrastructure.Import;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ayikla.App.ViewModels;

/// <summary>
/// "Kopyala ve içe aktar" (Bölüm 8.1): kaynak çıkarılabilir sürücüdeyse kart üzerinde analiz yapılmaz; kullanıcı hedef
/// klasör seçer, fotoğraflar <c>Hedef/YYYY-MM-DD/</c> altına doğrulanarak kopyalanır, bitince hedef klasörler analiz edilir.
/// </summary>
public sealed partial class ImportViewModel(ICardImportService importer, IDriveInfoProvider drives, IAppLog log) : ObservableObject
{
    private IReadOnlyList<string> _sources = [];
    private CancellationTokenSource? _cts;

    [ObservableProperty]
    private bool _isOpen;

    /// <summary>"SD kart algılandı · 412 fotoğraf · 18,4 GB".</summary>
    [ObservableProperty]
    private string _sourceSummary = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StructurePreview), nameof(HasTarget))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    private string? _targetRoot;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(ChooseTargetCommand))]
    private bool _isImporting;

    [ObservableProperty]
    private int _progressValue;

    [ObservableProperty]
    private int _progressMax = 1;

    /// <summary>"214/412 · 87 MB/sn · 12 atlandı · 0 hata".</summary>
    [ObservableProperty]
    private string _progressText = string.Empty;

    /// <summary>Son içe aktarmanın sonucu.</summary>
    [ObservableProperty]
    private string? _message;

    /// <summary>Hedef klasör seçicisi (görünüm atar).</summary>
    public Func<Task<string?>>? PickTarget { get; set; }

    /// <summary>İçe aktarma bitti: hedef gün klasörleri analiz edilsin.</summary>
    public Func<IReadOnlyList<string>, Task>? Completed { get; set; }

    /// <summary>
    /// Kopyalanamayan dosyaların listesi (özet, satırlar; Aşama 20). Yalnız "N hata" yazsa fotoğrafçı hangi karenin kartta
    /// kaldığını bilmeden kartı biçimlendirebilirdi.
    /// </summary>
    public Func<string, IReadOnlyList<string>, Task>? Report { get; set; }

    public bool HasTarget => TargetRoot is not null;

    public string StructurePreview => TargetRoot is null
        ? L.T("Hedef klasör seçilmedi", "No destination folder selected")
        : L.T($"{Path.Combine(TargetRoot, "YYYY-MM-DD")}{Path.DirectorySeparatorChar} (çekim tarihine göre)",
            $"{Path.Combine(TargetRoot, "YYYY-MM-DD")}{Path.DirectorySeparatorChar} (by capture date)");

    /// <summary>İlerleme çubuğunun çözünürlüğü (binde bir).</summary>
    private const int ProgressSteps = 1000;

    public async Task OpenAsync(IReadOnlyList<string> sources)
    {
        _sources = sources;
        ProgressText = string.Empty;
        ProgressValue = 0;
        SourceSummary = L.T("SD kart algılandı · sayılıyor…", "SD card detected · counting…");
        IsOpen = true;

        try
        {
            var plan = await importer.PlanAsync(sources, CancellationToken.None);
            SourceSummary = L.T(
                $"SD kart algılandı · {plan.Photos.ToString("N0", L.Culture)} fotoğraf · {(plan.Bytes / 1073741824.0).ToString("0.0", L.Culture)} GB",
                $"SD card detected · {plan.Photos.ToString("N0", L.Culture)} {(plan.Photos == 1 ? "photo" : "photos")} · {(plan.Bytes / 1073741824.0).ToString("0.0", L.Culture)} GB");
            ProgressMax = Math.Max(1, plan.Files);
        }
        catch (Exception ex)
        {
            SourceSummary = L.T($"SD kart okunamadı: {ex.Message}", $"Could not read the SD card: {ex.Message}");
            log.Warn(SourceSummary, ex);
        }
    }

    /// <summary>Hedef kartta ya da kaynak klasörün içinde olamaz (karta asla yazılmaz, Bölüm 2.2).</summary>
    private bool IsAllowedTarget(string folder)
    {
        if (drives.IsRemovable(folder))
        {
            return false;
        }

        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        return !_sources.Any(source =>
            target.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(source)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }

    /// <remarks>Henüz bayt kopyalanmadıysa (hepsi zaten arşivde) hız gösterilmez: "0 MB/sn" durmuş gibi görünür.</remarks>
    public static string FormatProgress(ImportProgress p) =>
        $"{(p.Copied + p.Skipped + p.Failed).ToString("N0", L.Culture)}/{p.Total.ToString("N0", L.Culture)} · " +
        (p.BytesCopied > 0 ? $"{p.MegabytesPerSecond.ToString("N0", L.Culture)} {L.T("MB/sn", "MB/s")} · " : string.Empty) +
        L.T($"{p.Skipped.ToString("N0", L.Culture)} atlandı · {p.Failed.ToString("N0", L.Culture)} hata",
            $"{p.Skipped.ToString("N0", L.Culture)} skipped · {p.Failed.ToString("N0", L.Culture)} {(p.Failed == 1 ? "error" : "errors")}");

    [RelayCommand(CanExecute = nameof(CanChooseTarget))]
    private async Task ChooseTargetAsync()
    {
        if (PickTarget is not null && await PickTarget() is { } folder)
        {
            if (IsAllowedTarget(folder))
            {
                TargetRoot = folder;
                Message = null;
            }
            else
            {
                Message = L.T("Hedef SD kartta ya da kaynak klasörün içinde olamaz; karta yazılmaz.", "The destination cannot be on the SD card or inside the source folder; nothing is written to the card.");
            }
        }
    }

    private bool CanChooseTarget() => !IsImporting;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        if (TargetRoot is not { } target)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        IsImporting = true;
        try
        {
            var progress = new Progress<ImportProgress>(p =>
            {
                ProgressMax = ProgressSteps;
                ProgressValue = (int)Math.Round(p.Fraction * ProgressSteps); // baytla: büyük dosyada da ilerler
                ProgressText = FormatProgress(p);
            });

            ImportResult result;
            try
            {
                result = await importer.ImportAsync(_sources, target, progress, _cts.Token);
            }
            catch (Exception ex)
            {
                // Uygulama çökmesin; katman açık kalır, kullanıcı yeniden deneyebilir.
                Message = L.T($"İçe aktarma başarısız: {ex.Message}", $"Import failed: {ex.Message}");
                log.Warn(Message, ex);
                return;
            }

            Message = Describe(result);
            log.Info(Message);
            IsOpen = false;

            if (result.Failures.Count > 0 && Report is not null)
            {
                // Analiz başlamadan: liste kapanınca kopyalananlar açılır. Kartta klasörler aynı adlı dosya içerebilir, tam yol.
                // Durdurulduysa liste eksiktir: denenmeyen dosyalar da kartta (Aşama 22).
                var which = result.Cancelled
                    ? L.T("Aşağıdaki dosyalar ve durdurulduğu için denenmeyen dosyalar", "The files below and the files not attempted because the import was stopped")
                    : L.T("Aşağıdaki dosyalar", "The files below");
                await Report(
                    L.T($"{Message}. {which} kopyalanmadı, kartta duruyor; kartı biçimlendirmeden önce kontrol edin.",
                        $"{Message}. {which} were not copied and are still on the card; check them before formatting the card."),
                    result.Failures.Select(f => $"{f.Source}: {f.Message}").ToList());
            }

            if (result.Copied + result.Skipped > 0 && Completed is not null)
            {
                await Completed(result.DestinationFolders);
            }
        }
        finally
        {
            IsImporting = false;
            _cts.Dispose();
            _cts = null;
        }
    }

    /// <summary>Önbellek temizleniyor (Aşama 21): kopyalama başlamaz.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    private bool _isBlocked;

    private bool CanStart() => TargetRoot is not null && !IsImporting && !IsBlocked;

    /// <summary>Kopyalama sürüyorsa durdurur; sürmüyorsa içe aktarmadan vazgeçer.</summary>
    [RelayCommand]
    private void Cancel()
    {
        if (IsImporting)
        {
            _cts?.Cancel();
        }
        else
        {
            IsOpen = false;
        }
    }

    private static string Describe(ImportResult result)
    {
        var parts = new List<string> { L.T($"{result.Copied.ToString("N0", L.Culture)} kopyalandı", $"{result.Copied.ToString("N0", L.Culture)} copied") };
        if (result.Skipped > 0)
        {
            parts.Add(L.T($"{result.Skipped.ToString("N0", L.Culture)} zaten vardı", $"{result.Skipped.ToString("N0", L.Culture)} already present"));
        }

        if (result.Failures.Count > 0)
        {
            parts.Add(L.T($"{result.Failures.Count.ToString("N0", L.Culture)} hata", $"{result.Failures.Count.ToString("N0", L.Culture)} {(result.Failures.Count == 1 ? "error" : "errors")}"));
        }

        return $"{(result.Cancelled ? L.T("İçe aktarma durduruldu", "Import stopped") : L.T("İçe aktarıldı", "Imported"))}: {string.Join(" · ", parts)}";
    }
}
