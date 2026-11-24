using System.Globalization;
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
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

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
        ? "Hedef klasör seçilmedi"
        : $"{Path.Combine(TargetRoot, "YYYY-MM-DD")}{Path.DirectorySeparatorChar} (çekim tarihine göre)";

    /// <summary>İlerleme çubuğunun çözünürlüğü (binde bir).</summary>
    private const int ProgressSteps = 1000;

    public async Task OpenAsync(IReadOnlyList<string> sources)
    {
        _sources = sources;
        ProgressText = string.Empty;
        ProgressValue = 0;
        SourceSummary = "SD kart algılandı · sayılıyor…";
        IsOpen = true;

        try
        {
            var plan = await importer.PlanAsync(sources, CancellationToken.None);
            SourceSummary = $"SD kart algılandı · {plan.Photos.ToString("N0", Turkish)} fotoğraf · {(plan.Bytes / 1073741824.0).ToString("0.0", Turkish)} GB";
            ProgressMax = Math.Max(1, plan.Files);
        }
        catch (Exception ex)
        {
            SourceSummary = $"SD kart okunamadı: {ex.Message}";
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
        $"{(p.Copied + p.Skipped + p.Failed).ToString("N0", Turkish)}/{p.Total.ToString("N0", Turkish)} · " +
        (p.BytesCopied > 0 ? $"{p.MegabytesPerSecond.ToString("N0", Turkish)} MB/sn · " : string.Empty) +
        $"{p.Skipped.ToString("N0", Turkish)} atlandı · {p.Failed.ToString("N0", Turkish)} hata";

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
                Message = "Hedef SD kartta ya da kaynak klasörün içinde olamaz; karta yazılmaz.";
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
                Message = $"İçe aktarma başarısız: {ex.Message}";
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
                var which = result.Cancelled ? "Aşağıdaki dosyalar ve durdurulduğu için denenmeyen dosyalar" : "Aşağıdaki dosyalar";
                await Report(
                    $"{Message}. {which} kopyalanmadı, kartta duruyor; kartı biçimlendirmeden önce kontrol edin.",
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
        var parts = new List<string> { $"{result.Copied.ToString("N0", Turkish)} kopyalandı" };
        if (result.Skipped > 0)
        {
            parts.Add($"{result.Skipped.ToString("N0", Turkish)} zaten vardı");
        }

        if (result.Failures.Count > 0)
        {
            parts.Add($"{result.Failures.Count.ToString("N0", Turkish)} hata");
        }

        return $"{(result.Cancelled ? "İçe aktarma durduruldu" : "İçe aktarıldı")}: {string.Join(" · ", parts)}";
    }
}
