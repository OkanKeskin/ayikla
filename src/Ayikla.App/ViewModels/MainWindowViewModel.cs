using Avalonia.Input;
using Avalonia.Threading;
using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Analysis;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Localization;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Analysis;
using Ayikla.Infrastructure.Files;
using Ayikla.Core.Imaging;
using Ayikla.Infrastructure.Import;
using Ayikla.Infrastructure.Previews;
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
    private readonly IMarkReader? _markReader;
    private readonly IAppLog _log;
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
        TimeSpan? saveDelay = null,
        IPreviewLoader? previews = null,
        ICacheMaintenance? cacheMaintenance = null,
        IMarkReader? marks = null)
    {
        _markReader = marks;
        _log = log;
        _discovery = discovery;
        _thumbnails = thumbnails;
        _drives = drives;
        _analysis = new AnalysisSession(analysis);
        _settingsStore = settings;
        _saveDelay = saveDelay ?? TimeSpan.FromMilliseconds(300);
        Review = new ReviewViewModel(thresholds, log);
        Loupe = new LoupeViewModel(Review, previews ?? NoPreviews.Instance);
        People = new PeopleViewModel(Review, previews is null ? null : FaceCropLoader(previews));
        People.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PeopleViewModel.IsOpen))
            {
                EscapeCommand.NotifyCanExecuteChanged();
            }
        };
        Loupe.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LoupeViewModel.IsOpen))
            {
                EscapeCommand.NotifyCanExecuteChanged();
            }
        };
        Actions = new ActionsViewModel(actions, log);
        Cache = new CacheViewModel(cacheMaintenance, log) { KeepPhotos = () => Tiles.Select(t => t.Item.PrimaryPath).ToList() };

        // SD kart: kart üzerinde analiz yapılmaz; doğrulanarak kopyalanan gün klasörleri analiz edilir (Bölüm 8.1).
        Import = new ImportViewModel(importer, drives, log);
        Cache.PropertyChanged += (_, e) =>
        {
            // Onay penceresi açılınca ayarlar paneli kapanır: sonuç bildirimde görünsün.
            if (e.PropertyName == nameof(CacheViewModel.Message) && Cache.Message is { } message)
            {
                Notice = message;
            }

            // Son inceleme: temizlik sürerken başka iş başlamaz (çöpün yer kontrolü boşa çıkmasın, taşınan karelerin
            // kayıtları silinmesin).
            if (e.PropertyName == nameof(CacheViewModel.IsBusy))
            {
                Actions.IsBlocked = Cache.IsBusy;
                Import.IsBlocked = Cache.IsBusy;
                if (Cache.IsBusy)
                {
                    Notice = L.T("Önbellek temizleniyor…", "Clearing the cache…");
                }
            }
        };

        RestoreSettings(log);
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

            if (e.PropertyName == nameof(ActionsViewModel.IsBusy))
            {
                UpdateCacheBlocked();
            }
        };
        Import.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ImportViewModel.Message) && Import.Message is { } message)
            {
                Notice = message;
            }

            if (e.PropertyName is nameof(ImportViewModel.IsOpen) or nameof(ImportViewModel.IsImporting))
            {
                Actions.IsImportOpen = Import.IsOpen;
                EscapeCommand.NotifyCanExecuteChanged();
                UpdateCacheBlocked();
            }
        };
        Import.Completed = async folders =>
        {
            await LoadPathsAsync(folders);
        };

        // Uygula (Ctrl+Enter): özet onay → işlem. Taşıma / çöpte dosyalar klasörden çıktığı için klasör yeniden taranır;
        // analiz önbellekten gelir. Geri almada da aynı.
        Review.ApplyHandler = () => Actions.ApplyAsync(Review.BuildRequests(), Review.ActionMode);
        Actions.MarksWritten += Review.MarksWritten;
        Actions.Applied += mode => AfterFileOperation(mode, applied: true);
        Actions.Undone += mode => AfterFileOperation(mode, applied: false);
        Review.Compare.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CompareViewModel.IsOpen))
            {
                EscapeCommand.NotifyCanExecuteChanged();
            }
        };
    }

    /// <summary>Önbelleğe yazan ya da dosya taşıyan bir iş sürerken önbellek temizlenmez (Aşama 21).</summary>
    private void UpdateCacheBlocked() => Cache.IsBlocked = IsAnalyzing || IsScanning || Actions.IsBusy || Import.IsImporting;

    partial void OnIsAnalyzingChanged(bool value) => UpdateCacheBlocked();

    partial void OnIsScanningChanged(bool value) => UpdateCacheBlocked();

    /// <summary>Eşik motoru sonuçları, filtreler ve kullanıcı kararları.</summary>
    public ReviewViewModel Review { get; }

    /// <summary>Onaylananları uygula / son işlemi geri al.</summary>
    public ActionsViewModel Actions { get; }

    /// <summary>Ayarlardaki önbellek bölümü (Aşama 21).</summary>
    public CacheViewModel Cache { get; }

    /// <summary>Büyük önizleme (Enter / çift tık).</summary>
    public LoupeViewModel Loupe { get; }

    /// <summary>Önizleme yükleyici verilmediyse (testler) loupe "Önizleme alınamadı" gösterir.</summary>
    private sealed class NoPreviews : IPreviewLoader
    {
        public static readonly NoPreviews Instance = new();

        public Task<byte[]> LoadAsync(PhotoItem item, CancellationToken ct) =>
            Task.FromException<byte[]>(new PreviewExtractionException("Önizleme yükleyici yok."));
    }

    /// <summary>Üst çubuktaki "Büyük önizleme" düğmesi.</summary>
    [RelayCommand]
    private void OpenLoupeForSelection() => OpenLoupe();

    /// <summary>Enter / çift tık: seçili kareyi (seçim yoksa ilk görünen kareyi) büyük önizlemede açar.</summary>
    public void OpenLoupe(PhotoTileViewModel? tile = null)
    {
        if (tile is null && Review.SelectedTile is null)
        {
            Review.MoveSelection(0, 0, GridColumns); // ilk karo
        }

        if ((tile ?? Review.SelectedTile) is { } target)
        {
            Review.Compare.Close();
            Loupe.Open(target);
        }
    }

    /// <summary>Loupe açıkken kısayollar: oklar kareler arasında, Space %100, F odak haritası.</summary>
    private bool HandleLoupeKey(Key key)
    {
        switch (key)
        {
            case Key.Enter:
                Loupe.Close();
                return true;
            case Key.Left:
            case Key.Up:
                Loupe.Previous();
                return true;
            case Key.Right:
            case Key.Down:
                Loupe.Next();
                return true;
            case Key.Space:
                Loupe.ToggleZoom();
                return true;
            case Key.F:
                Loupe.ToggleFocusMap();
                return true;
            case Key.C:
                var shown = Loupe.Tile; // listeden düşmüş olabilir (Aşama 40)
                Loupe.Close();
                if (shown is not null)
                {
                    Review.OpenCompare(shown);
                }

                return true;
            default:
                return false;
        }
    }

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
    private void RestoreSettings(IAppLog log)
    {
        if (_settingsStore is null)
        {
            return;
        }

        _restoring = true;
        try
        {
            Apply(_settingsStore.Load());
        }
        catch (Exception ex)
        {
            // Kullanılamayan ayar her açılışta çökerse kullanıcı uygulamaya hiç giremez: varsayılanlarla açılır.
            log.Warn("Kayıtlı ayarlar uygulanamadı; varsayılan ayarlar kullanılıyor.", ex);
            Apply(AppSettings.Default);
        }
        finally
        {
            _restoring = false;
        }

        void Apply(AppSettings stored)
        {
            Review.LoadSettings(stored.Cull, stored.Mode, stored.Face);
            TileSize = double.IsFinite(stored.TileSize) ? Math.Clamp(stored.TileSize, MinTileSize, MaxTileSize) : 180;
            Import.TargetRoot = stored.ImportTarget;
            Workflow = Workflows.Find(stored.Workflow).Id;
            LanguageIndex = stored.Language == UiLanguage.English ? 1 : 0;
        }
    }

    private AppSettings SnapshotSettings() => new(
        AppSettings.CurrentVersion,
        Review.CurrentSettings,
        Review.ActionMode,
        TileSize,
        Import.TargetRoot,
        Review.FaceOptions,
        Workflow,
        LanguageIndex == 1 ? UiLanguage.English : UiLanguage.Turkish);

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

    private void AfterFileOperation(ActionMode mode, bool applied)
    {
        if (mode != ActionMode.TagXmp && _loadedPaths.Count > 0)
        {
            ReloadTask = LoadAsync(_loadedPaths, keepStarFilter: applied); // geri alınan kare süzgecin arkasında kalmasın
        }
        else if (mode == ActionMode.TagXmp)
        {
            MarksTask = RefreshMarksAsync();
        }
    }

    /// <summary>Son Uygula / Geri al sonrası yeniden tarama (testler bekler).</summary>
    public Task ReloadTask { get; private set; } = Task.CompletedTask;

    /// <summary>Son yıldız / renk okuması (Aşama 36; testler bekler).</summary>
    public Task MarksTask { get; private set; } = Task.CompletedTask;

    private CancellationTokenSource? _marksCts;

    /// <summary>
    /// Sidecar'ları ve JPEG'lerin içini okur: klasör açıldıktan sonra arka planda (Aşama 37) ve klasörün yeniden taranmadığı XMP
    /// modunda uygulama / geri alma sonrası. Yeni okuma ya da yeni klasör süreni iptal eder; eski sonuç yenisini ezmez.
    /// </summary>
    private async Task RefreshMarksAsync()
    {
        _marksCts?.Cancel();
        if (_markReader is null)
        {
            return;
        }

        var cts = _marksCts = new CancellationTokenSource();
        try
        {
            var marks = await ReadMarksAsync(Tiles.Select(t => t.Item).ToList(), embedded: true, cts.Token);
            if (marks is not null && !cts.IsCancellationRequested)
            {
                Review.SetFileMarks(marks);
            }
        }
        catch (OperationCanceledException)
        {
            // Yerini yeni bir okuma ya da klasör aldı.
        }
    }

    /// <summary>Dosyalardaki yıldız ve renkler; okuyucu yoksa ya da beklenmeyen hatada null (klasör yine açılır).</summary>
    private async Task<IReadOnlyDictionary<string, PhotoMark>?> ReadMarksAsync(IReadOnlyList<PhotoItem> items, bool embedded, CancellationToken ct)
    {
        if (_markReader is null)
        {
            return null;
        }

        try
        {
            return await Task.Run(() => _markReader.Read(items, embedded, ct), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn("Dosyalardaki yıldız ve renkler okunamadı.", ex);
            return null;
        }
    }

    /// <summary>Her taramada tek seferde atanır; binlerce öğede tek tek koleksiyon bildirimi üretilmez.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasItems), nameof(ShowDropOverlay), nameof(ShowStart))]
    [NotifyCanExecuteChangedFor(nameof(ChoosePeopleCommand))]
    private IReadOnlyList<PhotoTileViewModel> _tiles = [];

    /// <summary>Seçili iş akışının kimliği (Aşama 15, <see cref="Workflows"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorkflowTitle), nameof(IsPeopleWorkflow))]
    private string _workflow = Workflows.Cull;

    /// <summary>Açılış ekranının seçenekleri.</summary>
    public IReadOnlyList<WorkflowOption> WorkflowOptions => Workflows.All;

    /// <summary>Açılış ekranının kartları (seçili olan vurgulanır).</summary>
    public IReadOnlyList<WorkflowCard> WorkflowCards { get; } =
        Workflows.All.Select(o => new WorkflowCard(o) { IsSelected = o.Id == Workflows.Cull }).ToList();

    public string WorkflowTitle => Workflows.Find(Workflow).Title;

    /// <summary>Klasör yüklü değilken açılış ekranı (iş akışı kartları ve sürükle-bırak alanı) gösterilir.</summary>
    public bool ShowStart => !HasItems;

    [RelayCommand]
    private void ChooseWorkflow(string? id) => Workflow = Workflows.Find(id).Id;

    partial void OnWorkflowChanged(string value)
    {
        foreach (var card in WorkflowCards)
        {
            card.IsSelected = card.Option.Id == value;
        }

        // Yüklü klasörde akış değişirse: kişilere geçişte seçim ekranı açılır, ayıklamaya dönüşte odak kalkar.
        if (HasItems && !_restoring)
        {
            if (value == Workflows.People)
            {
                _peopleOffered = true;
                _ = People.OpenAsync(Tiles);
            }
            else
            {
                People.Cancel();
                Review.SetFocus([]);
            }
        }

        ScheduleSave();
    }

    /// <summary>Kişi seçimi ekranı (Aşama 15, "Önemli kişilere odaklan").</summary>
    public PeopleViewModel People { get; }

    /// <summary>Bu klasör için kişi seçimi ekranı bir kez önerildi mi (Uygula / Geri al sonrası yeniden yüklemede tekrar açılmaz).</summary>
    private bool _peopleOffered;

    /// <summary>"Kişiler" akışında, bu klasör için daha önce önerilmediyse analiz bitince seçim ekranı açılır.</summary>
    /// <summary>Son arka plan değerlendirmesi (Aşama 28; testler bekler).</summary>
    public Task EvaluationTask { get; private set; } = Task.CompletedTask;

    public void OfferPeople()
    {
        if (Workflow == Workflows.People && HasItems && !People.IsOpen && !_peopleOffered && Review.Focus.Count == 0)
        {
            _peopleOffered = true;
            _ = People.OpenAsync(Tiles);
        }
    }

    /// <summary>
    /// Analiz durduruldu (Esc / Durdur): o ana kadar gelen sonuçlarla değerlendirilir. "Kişiler" akışında (Aşama 19) en az
    /// bir kare analiz edildiyse kişi seçimi de önerilir; durdurulan çalıştırma son bildirimi göndermez.
    /// </summary>
    public void OnAnalysisStopped()
    {
        EvaluationTask = Review.EvaluateInBackgroundAsync();
        if (Tiles.Any(t => t.Analysis is not null))
        {
            OfferPeople();
        }
    }

    /// <summary>
    /// Üst çubuktaki "Kişiler" düğmesi: ayıklama akışındaysa önemli kişiler akışına geçer (seçim ekranı açılır), zaten
    /// oradaysa seçimi değiştirmek için ekranı yeniden açar.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasItems))]
    private void ChoosePeople()
    {
        if (Workflow != Workflows.People)
        {
            Workflow = Workflows.People;
        }
        else
        {
            _peopleOffered = true;
            _ = People.OpenAsync(Tiles);
        }
    }

    public bool IsPeopleWorkflow => Workflow == Workflows.People;

    private static Func<PhotoItem, OpenCvSharp.Rect, int, CancellationToken, Task<Avalonia.Media.Imaging.Bitmap?>> FaceCropLoader(IPreviewLoader previews) =>
        async (item, bounds, analysisWidth, ct) =>
        {
            var preview = await previews.LoadAsync(item, ct);
            var jpeg = await Task.Run(() => Ayikla.Imaging.Analysis.FaceCrop.Crop(preview, bounds, analysisWidth, 160), ct);
            return jpeg is null ? null : new Avalonia.Media.Imaging.Bitmap(new MemoryStream(jpeg));
        };

    /// <summary>Izgara hücresinin küçük resim alanı (px), kaydırıcıdan gelir.</summary>
    [ObservableProperty]
    private double _tileSize = 180;

    /// <summary>Arayüz dili (Aşama 34): 0 Türkçe, 1 English; yeniden açılışta geçerli.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LanguageRestartPending))]
    private int _languageIndex;

    /// <summary>Seçilen dil şu anki dilden farklı: yeniden açılınca geçerli olacak.</summary>
    public bool LanguageRestartPending => (LanguageIndex == 1 ? UiLanguage.English : UiLanguage.Turkish) != L.Current;

    partial void OnLanguageIndexChanged(int value) => ScheduleSave();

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
    private string _statusText = L.T("Hazır", "Ready");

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

    /// <summary>Esc sırası: karşılaştırma → içe aktarma katmanı (kopyalama sürmüyorsa) → analizi durdur.</summary>
    [RelayCommand(CanExecute = nameof(CanEscape))]
    private void Escape()
    {
        if (People.IsOpen)
        {
            People.Cancel(); // odak değişmez; "Kişi seçmeden devam" odağı açıkça temizler
        }
        else if (Loupe.IsOpen)
        {
            Loupe.Close();
        }
        else if (Review.Compare.IsOpen)
        {
            Review.Compare.Close();
        }
        else if (CanCloseImport)
        {
            Import.CancelCommand.Execute(null);
        }
        else if (!Import.IsOpen)
        {
            _analysis.Stop(); // içe aktarma ekranındayken arkadaki analiz Esc ile durmaz (Aşama 18)
        }
    }

    private bool CanEscape() =>
        People.IsOpen || Loupe.IsOpen || Review.Compare.IsOpen || CanCloseImport || (IsAnalyzing && !Import.IsOpen);

    /// <summary>Kopyalama sürerken Esc katmanı kapatmaz: yarım içe aktarma yanlışlıkla kesilmesin (Durdur düğmesi var).</summary>
    private bool CanCloseImport => Import.IsOpen && !Import.IsImporting;

    /// <summary>Izgaradaki sütun sayısı (görünüm genişliğe göre atar): aşağı / yukarı ok bu kadar ilerler.</summary>
    public int GridColumns { get; set; } = 1;

    /// <summary>Ctrl+, : ayarlar açılsın (görünüm açılır paneli gösterir).</summary>
    public event Action? OpenSettingsRequested;

    /// <summary>
    /// Klavye kısayolları (Bölüm 9.4). Görünüm tüneldeki KeyDown'ı buraya yönlendirir; true = tuş işlendi. Metin
    /// kutusu odaktayken yalnız Esc çalışır; içe aktarma katmanı açıkken yalnız Esc (katman ızgarayı örter).
    /// </summary>
    private static string? ShortcutOf(Key key) => key switch
    {
        >= Key.D1 and <= Key.D9 => ((int)(key - Key.D1) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
        >= Key.NumPad1 and <= Key.NumPad9 => ((int)(key - Key.NumPad1) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => null,
    };

    public bool HandleKey(Key key, KeyModifiers modifiers, bool textInputFocused, bool inPopup = false)
    {
        // Açılır panel (ayarlar) ayrı bir kök ama olayları ana pencereden tünelleşir: odaktaki anahtar, kaydırıcı ve
        // düğme tuşlarını kendisi kullanır; Esc paneli kapatır.
        if (inPopup)
        {
            return false;
        }

        if (key == Key.Escape && modifiers == KeyModifiers.None)
        {
            if (!EscapeCommand.CanExecute(null))
            {
                return false;
            }

            EscapeCommand.Execute(null);
            return true;
        }

        // Kişi seçimi açıkken altındaki ızgaranın kısayolları çalışmaz; Enter devam eder (ad kutusundan da).
        if (People.IsOpen)
        {
            if (key == Key.Enter && modifiers == KeyModifiers.None && !People.IsBusy)
            {
                People.ContinueCommand.Execute(null);
                return true;
            }

            return false;
        }

        if (textInputFocused || Import.IsOpen)
        {
            return false;
        }

        // Açılış ekranında 1 / 2 … iş akışını seçer (Aşama 15).
        if (ShowStart && modifiers == KeyModifiers.None
            && WorkflowOptions.FirstOrDefault(w => w.Shortcut == ShortcutOf(key)) is { } option)
        {
            ChooseWorkflow(option.Id);
            return true;
        }

        switch (modifiers)
        {
            case KeyModifiers.Control:
                return key switch
                {
                    Key.O => Run(ImportCommand),
                    Key.Z => Run(Actions.UndoCommand),
                    Key.Enter => Run(Review.ApplyCommand),
                    Key.OemComma => Raise(OpenSettingsRequested),
                    _ => false,
                };

            case KeyModifiers.Control | KeyModifiers.Shift:
                return key == Key.A && Run(Review.ApproveAllCommand);

            // Alt+1–9: sol paneldeki filtre (Aşama 29: rakamlar yıldız / renk için; 9 = Her andan en iyisi, Aşama 31).
            // Büyük önizlemede çalışmaz: açık kareyi gizlerdi (Aşama 40).
            case KeyModifiers.Alt when !Review.Compare.IsOpen && !Loupe.IsOpen && key is >= Key.D1 and <= Key.D9:
                Review.SelectFilterAt(key - Key.D1);
                return true;

            case KeyModifiers.Alt when !Review.Compare.IsOpen && !Loupe.IsOpen && key is >= Key.NumPad1 and <= Key.NumPad9:
                Review.SelectFilterAt(key - Key.NumPad1);
                return true;

            // Shift+1–5: en az N yıldız, Shift+0: yıldız filtresi kapalı (Aşama 36). Büyük önizlemede çalışmaz: açık kareyi gizlerdi.
            case KeyModifiers.Shift when !Review.Compare.IsOpen && !Loupe.IsOpen && key is >= Key.D0 and <= Key.D5:
                Review.MinRating = key - Key.D0;
                return true;

            case KeyModifiers.None:
                break;

            default:
                return false;
        }

        if (Loupe.IsOpen && HandleLoupeKey(key))
        {
            return true;
        }

        // Karşılaştırma ızgarayı örter: altındaki görünmeyen seçim taşınmaz, ona karar verilmez. Tuşlar
        // karşılaştırmadaki odaklı düğmeye kalır.
        if (Review.Compare.IsOpen)
        {
            return false;
        }

        switch (key)
        {
            case Key.Enter:
                OpenLoupe();
                return true;
            case Key.Left:
                Review.MoveSelection(-1, 0, GridColumns);
                return true;
            case Key.Right:
                Review.MoveSelection(1, 0, GridColumns);
                return true;
            case Key.Up:
                Review.MoveSelection(0, -1, GridColumns);
                return true;
            case Key.Down:
                Review.MoveSelection(0, 1, GridColumns);
                return true;
            case Key.P:
                Review.SetSelectedDecision(ReviewDecision.Keep);
                return true;
            case Key.X:
                Review.SetSelectedDecision(ReviewDecision.Reject);
                return true;
            case Key.U:
                Review.SetSelectedDecision(ReviewDecision.None);
                return true;
            case Key.C:
                Review.OpenCompareForSelection();
                return true;
            case >= Key.D0 and <= Key.D9:
                return Mark(key - Key.D0);
            case >= Key.NumPad0 and <= Key.NumPad9:
                return Mark(key - Key.NumPad0);
            default:
                return false;
        }
    }

    /// <summary>Lightroom kısayolları (Aşama 29): 0–5 yıldız, 6 kırmızı, 7 sarı, 8 yeşil, 9 mavi.</summary>
    private bool Mark(int digit)
    {
        if (digit <= 5)
        {
            Review.RateSelected(digit);
        }
        else
        {
            Review.ToggleSelectedLabel(digit switch
            {
                6 => ColorLabel.Red,
                7 => ColorLabel.Yellow,
                8 => ColorLabel.Green,
                _ => ColorLabel.Blue,
            });
        }

        return true;
    }

    /// <summary>Kısayol eşlendi: komut şu an çalışamasa da tuş yutulur (odaktaki düğmeye düşmesin).</summary>
    private static bool Run(System.Windows.Input.ICommand command)
    {
        if (command.CanExecute(null))
        {
            command.Execute(null);
        }

        return true;
    }

    private static bool Raise(Action? handler)
    {
        handler?.Invoke();
        return true;
    }

    /// <summary>C: seçili karonun serisini karşılaştır.</summary>
    [RelayCommand]
    private void Compare() => Review.OpenCompareForSelection();

    /// <summary>
    /// Bırakılan yolları tarar ve listeyi yeniler, ardından analizi başlatır. Devam eden tarama ve analiz iptal edilir.
    /// Yeni klasörde hiç fotoğraf bulunamazsa mevcut liste korunur; açık klasörün boşalan listesi temizlenir.
    /// </summary>
    public Task LoadPathsAsync(IReadOnlyList<string> paths) => LoadAsync(paths, keepStarFilter: false);

    private async Task LoadAsync(IReadOnlyList<string> paths, bool keepStarFilter)
    {
        if (paths.Count == 0)
        {
            return;
        }

        if (Cache.IsBusy)
        {
            Notice = L.T("Önbellek temizleniyor; bitince klasörü yeniden açın.", "Clearing the cache; reopen the folder when it finishes.");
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
        var sameFolder = _loadedPaths.SequenceEqual(paths, StringComparer.OrdinalIgnoreCase);

        IsScanning = true;
        StatusText = L.T("Klasörler taranıyor…", "Scanning folders…");

        try
        {
            var result = await _discovery.DiscoverAsync(paths, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            // Yeni klasör JPEG'lerin içini beklemez (aşağıda arka planda); yeniden yüklemede beklenir ki içteki yıldızın bekleyen
            // kaldırması kaybolmasın.
            var fileMarks = await ReadMarksAsync(result.Items, embedded: sameFolder, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            StatusText = DiscoverySummary.Format(result);

            // İlk açılan klasör yarım taşıma yüzünden boş olabilir. Onu da hatırla ki kurtarılan
            // fotoğraflar geri alma sonrasında yeniden taranıp görünsün.
            if (result.Items.Count > 0 || sameFolder || _loadedPaths.Count == 0)
            {
                // Görünen liste ile yeniden tarama / geri alma hedefi birlikte değişir.
                _loadedPaths = paths.ToArray();
                Actions.SetFolders(paths.Select(p => Directory.Exists(p) ? p : Path.GetDirectoryName(p) ?? p).ToList());
                _discoverySummary = StatusText;
                var previous = Tiles;
                Loupe.Close(); // eski listenin karesi gösterilmesin
                Tiles = result.Items.Select(item => new PhotoTileViewModel(item, _thumbnails)).ToList();
                _tilesByPath = Tiles.ToDictionary(t => t.Item.PrimaryPath, StringComparer.OrdinalIgnoreCase);
                if (!sameFolder)
                {
                    // Yeni çekim: önceki kişiler geçerli değil. Aynı klasörün yeniden yüklenmesinde (Uygula / Geri al) kalır.
                    People.Cancel();
                    Review.SetFocus([]);
                    _peopleOffered = false;
                }

                _marksCts?.Cancel();
                Review.Load(Tiles, sameFolder: sameFolder, fileMarks, keepStarFilter);
                if (!sameFolder)
                {
                    MarksTask = RefreshMarksAsync();
                }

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
            StatusText = L.T($"Tarama başarısız: {ex.Message}", $"Scan failed: {ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(_scanCts, cts))
            {
                _scanCts = null;
                IsScanning = false;
            }

            cts.Dispose();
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
        StatusText = L.T($"{_discoverySummary} · Analiz başlıyor…", $"{_discoverySummary} · Starting analysis…");

        try
        {
            var outcome = await Task.Run(() => _analysis.RunAsync(items, batch => Dispatcher.UIThread.Post(() => Apply(run, batch))));
            if (outcome == AnalysisRunOutcome.Cancelled && run == _analysisRun)
            {
                StatusText = L.T(
                    $"{_discoverySummary} · Analiz durduruldu ({AnalysisCompleted.ToString("N0", L.Culture)}/{items.Count.ToString("N0", L.Culture)})",
                    $"{_discoverySummary} · Analysis stopped ({AnalysisCompleted.ToString("N0", L.Culture)}/{items.Count.ToString("N0", L.Culture)})");

                // Durdurulan çalıştırma son bildirimi göndermez; o ana kadar gelenlerle değerlendir. Aynı öncelikle
                // kuyruğa girdiği için bekleyen bildirimlerin arkasından çalışır.
                Dispatcher.UIThread.Post(() =>
                {
                    if (run == _analysisRun)
                    {
                        OnAnalysisStopped();
                    }
                });
            }
        }
        catch (Exception ex)
        {
            if (run == _analysisRun)
            {
                StatusText = L.T($"{_discoverySummary} · Analiz başarısız: {ex.Message}", $"{_discoverySummary} · Analysis failed: {ex.Message}");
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
            EvaluationTask = Review.EvaluateInBackgroundAsync();
            OfferPeople();
        }
    }
}
