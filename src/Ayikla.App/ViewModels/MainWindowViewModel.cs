using Avalonia.Threading;
using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Analysis;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Analysis;
using Ayikla.Infrastructure.Files;
using Ayikla.Infrastructure.Import;
using Ayikla.Infrastructure.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ayikla.App.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    public const double MinTileSize = 120;
    public const double MaxTileSize = 320;

    private readonly IFileDiscoveryService _discovery;
    private readonly IThumbnailService _thumbnails;
    private readonly AnalysisSession _analysis;
    private CancellationTokenSource? _scanCts;
    private Dictionary<string, PhotoTileViewModel> _tilesByPath = new(StringComparer.OrdinalIgnoreCase);
    private string _discoverySummary = string.Empty;
    private int _analysisRun;

    public MainWindowViewModel(
        IFileDiscoveryService discovery,
        IThumbnailService thumbnails,
        IAnalysisPipeline analysis,
        IThresholdEngine thresholds,
        IFileActionService actions,
        ICardImportService importer,
        IDriveInfoProvider drives,
        IAppLog log,
        ISettingsStore? settings = null,
        TimeSpan? saveDelay = null)
    {
        _discovery = discovery;
        _thumbnails = thumbnails;
        _drives = drives;
        _analysis = new AnalysisSession(analysis);
        _settingsStore = settings;
        _saveDelay = saveDelay ?? TimeSpan.FromMilliseconds(300);
        Review = new ReviewViewModel(thresholds, log);
        Actions = new ActionsViewModel(actions, log);

        // SD kart: kart üzerinde analiz yapılmaz; doğrulanarak kopyalanan gün klasörleri analiz edilir (Bölüm 8.1).
        Import = new ImportViewModel(importer, drives, log);

        RestoreSettings();
        Review.SettingsChanged += ScheduleSave;
        Import.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ImportViewModel.TargetRoot))
            {
                ScheduleSave();
            }
        };
        Actions.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ActionsViewModel.Message))
            {
                Notice = Actions.Message;
            }
        };
        Import.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ImportViewModel.Message) && Import.Message is { } message)
            {
                Notice = message;
            }
        };
        Import.Completed = async folders =>
        {
            await LoadPathsAsync(folders);
        };

        // Uygula (Ctrl+Enter): özet onay → işlem. Taşıma / çöpte dosyalar klasörden çıktığı için klasör yeniden taranır;
        // analiz önbellekten gelir. Geri almada da aynı.
        Review.ApplyHandler = () => Actions.ApplyAsync(Review.BuildRequests(), Review.ActionMode);
        Actions.Applied += mode => AfterFileOperation(mode);
        Actions.Undone += mode => AfterFileOperation(mode);
        Review.Compare.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CompareViewModel.IsOpen))
            {
                EscapeCommand.NotifyCanExecuteChanged();
            }
        };
    }

    /// <summary>Eşik motoru sonuçları, filtreler ve kullanıcı kararları.</summary>
    public ReviewViewModel Review { get; }

    /// <summary>Onaylananları uygula / son işlemi geri al.</summary>
    public ActionsViewModel Actions { get; }

    /// <summary>SD karttan doğrulamalı içe aktarma.</summary>
    public ImportViewModel Import { get; }

    /// <summary>Son dosya işleminin / içe aktarmanın sonucu (durum çubuğunun sağında kalıcı).</summary>
    [ObservableProperty]
    private string? _notice;

    /// <summary>Uygulama / geri alma ya da içe aktarma sürüyor: pencere kapanmamalı.</summary>
    public bool IsFileOperationRunning => Actions.IsBusy || Import.IsImporting;

    private readonly IDriveInfoProvider _drives;

    private readonly ISettingsStore? _settingsStore;
    private readonly TimeSpan _saveDelay;
    private readonly Lock _saveLock = new();
    private AppSettings? _pendingSave;
    private int _saveGeneration;
    private bool _restoring;

    private IReadOnlyList<string> _loadedPaths = [];

    /// <summary>Kaydedilmiş ayarları kaydırıcılara, moda, küçük resim boyutuna ve içe aktarma hedefine uygular.</summary>
    private void RestoreSettings()
    {
        if (_settingsStore is null)
        {
            return;
        }

        var stored = _settingsStore.Load();
        _restoring = true;
        try
        {
            Review.LoadSettings(stored.Cull, stored.Mode, stored.Face);
            TileSize = double.IsFinite(stored.TileSize) ? Math.Clamp(stored.TileSize, MinTileSize, MaxTileSize) : 180;
            Import.TargetRoot = stored.ImportTarget;
        }
        finally
        {
            _restoring = false;
        }
    }

    private AppSettings SnapshotSettings() => new(
        AppSettings.CurrentVersion,
        Review.CurrentSettings,
        Review.ActionMode,
        TileSize,
        Import.TargetRoot,
        Review.FaceOptions);

    partial void OnTileSizeChanged(double value) => ScheduleSave();

    /// <summary>
    /// Kaydırıcı sürüklenirken her adımda diske yazılmaz: son değer <see cref="_saveDelay"/> sonra kaydedilir. Anlık
    /// görüntü arayüz iş parçacığında alınır, yazma arka planda.
    /// </summary>
    private void ScheduleSave()
    {
        if (_settingsStore is null || _restoring)
        {
            return;
        }

        var snapshot = SnapshotSettings();
        if (_saveDelay <= TimeSpan.Zero)
        {
            _settingsStore.Save(snapshot);
            return;
        }

        int generation;
        lock (_saveLock)
        {
            _pendingSave = snapshot;
            generation = ++_saveGeneration;
        }

        _ = Task.Delay(_saveDelay).ContinueWith(_ =>
        {
            lock (_saveLock)
            {
                if (generation != _saveGeneration)
                {
                    return; // arkadan yeni bir değişiklik geldi; o kaydedecek
                }
            }

            FlushSettings();
        }, TaskScheduler.Default);
    }

    /// <summary>Bekleyen kaydı hemen yazar (uygulama kapanırken).</summary>
    public void FlushSettings()
    {
        AppSettings? snapshot;
        lock (_saveLock)
        {
            snapshot = _pendingSave;
            _pendingSave = null;
        }

        if (snapshot is not null)
        {
            _settingsStore?.Save(snapshot);
        }
    }

    private void AfterFileOperation(ActionMode mode)
    {
        if (mode != ActionMode.TagXmp && _loadedPaths.Count > 0)
        {
            _ = LoadPathsAsync(_loadedPaths);
        }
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
    [NotifyCanExecuteChangedFor(nameof(StopAnalysisCommand), nameof(EscapeCommand))]
    private bool _isAnalyzing;

    [ObservableProperty]
    private int _analysisCompleted;

    [ObservableProperty]
    private int _analysisTotal = 1;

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

    [RelayCommand(CanExecute = nameof(IsAnalyzing))]
    private void StopAnalysis() => _analysis.Stop();

    /// <summary>Esc: önce açık karşılaştırmayı kapatır, değilse analizi durdurur.</summary>
    [RelayCommand(CanExecute = nameof(CanEscape))]
    private void Escape()
    {
        if (Review.Compare.IsOpen)
        {
            Review.Compare.Close();
        }
        else
        {
            _analysis.Stop();
        }
    }

    private bool CanEscape() => Review.Compare.IsOpen || IsAnalyzing;

    /// <summary>C: seçili karonun serisini karşılaştır.</summary>
    [RelayCommand]
    private void Compare() => Review.OpenCompareForSelection();

    /// <summary>
    /// Bırakılan yolları tarar ve listeyi yeniler, ardından analizi başlatır. Devam eden tarama ve analiz iptal edilir.
    /// Hiç fotoğraf bulunamazsa mevcut liste korunur, yalnızca durum metni güncellenir.
    /// </summary>
    public async Task LoadPathsAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return;
        }

        if (paths.Any(_drives.IsRemovable))
        {
            await Import.OpenAsync(paths); // karta yazılmaz, kartta analiz yapılmaz
            return;
        }

        _scanCts?.Cancel();
        var cts = new CancellationTokenSource();
        _scanCts = cts;
        _loadedPaths = paths;

        IsScanning = true;
        StatusText = "Klasörler taranıyor…";

        try
        {
            var result = await _discovery.DiscoverAsync(paths, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            _discoverySummary = DiscoverySummary.Format(result);
            StatusText = _discoverySummary;

            if (result.Items.Count > 0)
            {
                var previous = Tiles;
                Tiles = result.Items.Select(item => new PhotoTileViewModel(item, _thumbnails)).ToList();
                _tilesByPath = Tiles.ToDictionary(t => t.Item.PrimaryPath, StringComparer.OrdinalIgnoreCase);
                Review.Load(Tiles);
                foreach (var tile in previous)
                {
                    tile.ReleaseAll(); // eski listenin bekleyen istekleri ve bitmap'leri bırakılır
                }

                _ = RunAnalysisAsync(result.Items);
            }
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

    /// <summary>
    /// Analiz hattını çalıştırır. Bildirimler arka plandan gelir ve arayüz iş parçacığına aktarılır; yeni bir
    /// bırakma eski çalıştırmayı iptal eder, eskiye ait geç kalmış bildirimler (sürüm sayacıyla) yok sayılır.
    /// </summary>
    private async Task RunAnalysisAsync(IReadOnlyList<PhotoItem> items)
    {
        var run = ++_analysisRun;

        AnalysisCompleted = 0;
        AnalysisTotal = Math.Max(1, items.Count);
        IsAnalyzing = true;
        StatusText = $"{_discoverySummary} · Analiz başlıyor…";

        try
        {
            var outcome = await Task.Run(() => _analysis.RunAsync(items, batch => Dispatcher.UIThread.Post(() => Apply(run, batch))));
            if (outcome == AnalysisRunOutcome.Cancelled && run == _analysisRun)
            {
                StatusText = $"{_discoverySummary} · Analiz durduruldu ({AnalysisCompleted:N0}/{items.Count:N0})";

                // Durdurulan çalıştırma son bildirimi göndermez; o ana kadar gelenlerle değerlendir. Aynı öncelikle
                // kuyruğa girdiği için bekleyen bildirimlerin arkasından çalışır.
                Dispatcher.UIThread.Post(() =>
                {
                    if (run == _analysisRun)
                    {
                        Review.Evaluate();
                    }
                });
            }
        }
        catch (Exception ex)
        {
            if (run == _analysisRun)
            {
                StatusText = $"{_discoverySummary} · Analiz başarısız: {ex.Message}";
            }
        }
        finally
        {
            if (run == _analysisRun)
            {
                IsAnalyzing = false;
            }
        }
    }

    private void Apply(int run, AnalysisBatch batch)
    {
        if (run != _analysisRun)
        {
            return; // yerini yeni bir analiz aldı
        }

        foreach (var result in batch.Results)
        {
            if (_tilesByPath.TryGetValue(result.Item.PrimaryPath, out var tile))
            {
                tile.ApplyAnalysis(result.Analysis, result.Metadata, result.Error);
            }
        }

        AnalysisCompleted = batch.Progress.Completed;
        StatusText = batch.IsFinal
            ? $"{_discoverySummary} · {AnalysisProgressFormatter.Format(batch.Progress)}"
            : AnalysisProgressFormatter.Format(batch.Progress);

        if (batch.IsFinal)
        {
            // Analiz sürerken değerlendirme yapılmaz: sonuçlar her bildirimde oynamasın.
            Review.Evaluate();
        }
    }
}
