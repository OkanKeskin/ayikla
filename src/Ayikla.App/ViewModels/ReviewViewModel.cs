using Ayikla.Core.Localization;
using System.Diagnostics;
using Avalonia;
using Avalonia.Media;
using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Analysis;
using Ayikla.Core.Review;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ayikla.App.ViewModels;

/// <summary>
/// İnceleme durumu ile arayüz arasındaki ince katman: karar mantığı <see cref="ReviewSession"/>'dadır. Analiz
/// bitince karolardan metrik toplar, eşik motorunu çalıştırır; sonuçları karolara, filtre sayılarına ve panele yansıtır.
/// </summary>
public sealed partial class ReviewViewModel : ObservableObject
{
    private readonly IThresholdEngine _engine;
    private readonly IAppLog _log;
    private ReviewSession _session;
    private CullSettings _settings = CullSettings.Default;
    private IReadOnlyList<PhotoTileViewModel> _tiles = [];
    private PhotoTileViewModel? _selected;

    /// <summary>Izgarada gösterilen karolar: seçili filtreye uyanlar, klasör sırasıyla.</summary>
    [ObservableProperty]
    private IReadOnlyList<PhotoTileViewModel> _visibleTiles = [];

    /// <summary>Eşik motoru en az bir kez çalıştı (analiz bitti ya da durduruldu).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    private bool _isEvaluated;

    [ObservableProperty]
    private FilterOptionViewModel _selectedFilter;

    /// <summary>Sağ panelin düz listesi: grup başlıkları ve (açık gruplarda) öğeler.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRows), nameof(EmptyText))]
    private IReadOnlyList<ReviewRow> _rows = [];

    /// <summary>"3 bulanık · 4 karanlık · 4 patlak".</summary>
    [ObservableProperty]
    private string _summary = string.Empty;

    /// <summary>"2 kare elenecek".</summary>
    [ObservableProperty]
    private string _rejectedText = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApproveAllCommand))]
    private bool _hasUndecidedCandidates;

    // Hassasiyet ayarları (Bölüm 9.3): kaydırıcı 0 = Düşük, 1 = Orta, 2 = Yüksek. Değişiklik yalnızca eşik motorunu
    // yeniden çalıştırır (Bölüm 6.7). Kalıcıdır: ana görünüm modeli SettingsChanged ile kaydeder.
    [ObservableProperty]
    private bool _blurEnabled = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BlurLevelText))]
    private double _blurSensitivity = 1;

    [ObservableProperty]
    private bool _darkEnabled = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DarkLevelText))]
    private double _darkSensitivity = 1;

    [ObservableProperty]
    private bool _brightEnabled = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BrightLevelText))]
    private double _brightSensitivity = 1;

    [ObservableProperty]
    private bool _closedEyesEnabled = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ClosedEyesLevelText))]
    private double _closedEyesSensitivity = 1;

    /// <summary>Benzer kare: fotoğrafçı seriden birden fazla kare tutmak isteyebilir, varsayılan kapalı (Bölüm 5.6).</summary>
    [ObservableProperty]
    private bool _similarEnabled;

    /// <summary>Eleme işlem modu (Bölüm 8.2); varsayılan "_Elenenler" klasörüne taşı.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsModeXmp), nameof(IsModeMove), nameof(IsModeTrash))]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private ActionMode _actionMode = ActionMode.MoveToRejectFolder;

    /// <summary>Segment boşluğu (dk): 1–240, varsayılan 15 (Bölüm 6.1).</summary>
    [ObservableProperty]
    private decimal? _segmentGapMinutes = 15;

    // Ten maskesi eşikleri (Bölüm 5.4: "ayarlardan değiştirilebilir olmalı"). Yüz / göz sonuçları analiz sırasında
    // üretildiği için değişiklik uygulama yeniden açıldığında geçerli olur (önbellek anahtarı değişir, yeniden analiz).
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FaceOptions), nameof(SkinChangedSinceStart), nameof(SkinRangeError), nameof(HasSkinRangeError))]
    private int _skinCrMin = 133;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FaceOptions), nameof(SkinChangedSinceStart), nameof(SkinRangeError), nameof(HasSkinRangeError))]
    private int _skinCrMax = 173;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FaceOptions), nameof(SkinChangedSinceStart), nameof(SkinRangeError), nameof(HasSkinRangeError))]
    private int _skinCbMin = 77;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FaceOptions), nameof(SkinChangedSinceStart), nameof(SkinRangeError), nameof(HasSkinRangeError))]
    private int _skinCbMax = 127;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FaceOptions), nameof(SkinChangedSinceStart))]
    private int _skinYMin = 50;

    /// <summary>Açılışta yürürlükte olan yüz seçenekleri (analiz bunlarla yapılıyor); ten alanları dışındakiler korunur.</summary>
    private FaceDetectionOptions _startupFace = new();

    /// <summary>LoadSettings sırasında değişiklik bildirimi (kaydetme) üretilmez.</summary>
    private bool _loadingSettings;

    private int _metricsCount;

    /// <summary>Değerlendirme sürümü: yeni klasör ya da yeni değerlendirme, arka planda süren eskisini geçersiz kılar.</summary>
    private int _evaluation;

    private readonly HashSet<ReviewGroupKind> _collapsed = [];

    /// <summary>Bu çekimde kapatılan hassasiyet önerileri (Aşama 25): yeniden sorulmaz; yeni klasörde sıfırlanır.</summary>
    private readonly HashSet<CullReason> _dismissedSuggestions = [];

    private SensitivitySuggestion? _suggestion;

    /// <summary>Kararlardan hassasiyet önerisi (Aşama 25); yoksa null. Ayar kullanıcı onaylamadan değişmez.</summary>
    [ObservableProperty]
    private string? _suggestionText;

    /// <summary>Onaylanan kamera saat düzeltmeleri (Aşama 30): kamera → çekim zamanına eklenen süre. Dosyalara dokunulmaz.</summary>
    private readonly Dictionary<string, TimeSpan> _clockOffsets = new(StringComparer.Ordinal);

    /// <summary>Düzeltilen kameranın hangi kameraya göre düzeltildiği (durum metnindeki ad için).</summary>
    private readonly Dictionary<string, string> _clockReferences = new(StringComparer.Ordinal);

    /// <summary>Bu klasörde kapatılan saat önerileri (kamera); yeniden sorulmaz.</summary>
    private readonly HashSet<string> _dismissedClocks = new(StringComparer.Ordinal);

    private ClockSuggestion? _clock;

    /// <summary>
    /// Son değerlendirmenin (düzeltilmiş) metrikleri: saat önerisi bunlardan hesaplanır, yeni fark var olana eklenir
    /// (Aşama 30 incelemesi: referans kamera değişince aynı fark ters yönde yeniden önerilmesin).
    /// </summary>
    private List<PhotoMetrics> _clockMetrics = [];

    /// <summary>İki kameranın saat farkı önerisi (Aşama 30); yoksa null. Onaylanmadan hiçbir zaman değişmez.</summary>
    [ObservableProperty]
    private string? _clockSuggestionText;

    /// <summary>Uygulanan saat düzeltmeleri; yoksa null ("Geri al" bununla görünür).</summary>
    [ObservableProperty]
    private string? _clockStatusText;
    private Dictionary<string, PhotoTileViewModel> _tilesByPath = new(StringComparer.OrdinalIgnoreCase);

    public bool HasRows => Rows.Count > 0;

    /// <summary>Ayarlardaki ten maskesi alanlarından kurulan yüz seçenekleri (kaydedilen değer).</summary>
    /// <remarks>Ters aralık (alt &gt; üst, Aşama 19) kaydedilmez: o eksende açılıştaki aralık kalır.</remarks>
    public FaceDetectionOptions FaceOptions => _startupFace with
    {
        CrMin = SkinCrMin <= SkinCrMax ? SkinCrMin : _startupFace.CrMin,
        CrMax = SkinCrMin <= SkinCrMax ? SkinCrMax : _startupFace.CrMax,
        CbMin = SkinCbMin <= SkinCbMax ? SkinCbMin : _startupFace.CbMin,
        CbMax = SkinCbMin <= SkinCbMax ? SkinCbMax : _startupFace.CbMax,
        YMin = SkinYMin,
    };

    /// <summary>Ten aralığında alt sınır üst sınırdan büyükse ayarlarda gösterilen uyarı; geçerliyse null.</summary>
    public string? SkinRangeError
    {
        get
        {
            var axes = new List<string>(2);
            if (SkinCrMin > SkinCrMax)
            {
                axes.Add("Cr");
            }

            if (SkinCbMin > SkinCbMax)
            {
                axes.Add("Cb");
            }

            return axes.Count == 0
                ? null
                : L.T($"{string.Join(" ve ", axes)}: alt sınır üst sınırdan büyük. Düzeltilene kadar açılıştaki aralık kullanılır.",
                    $"{string.Join(" and ", axes)}: the lower bound is greater than the upper bound. The startup range is used until this is fixed.");
        }
    }

    public bool HasSkinRangeError => SkinRangeError is not null;

    /// <summary>Ten maskesi açılıştakinden farklı: "yeniden açınca geçerli olur" notu gösterilir.</summary>
    public bool SkinChangedSinceStart => FaceOptions != _startupFace;

    /// <summary>Kalıcı bir ayar değişti (kaydırıcı, mod, ten maskesi); ana görünüm modeli kaydeder.</summary>
    public event Action? SettingsChanged;

    /// <summary>Eşik motorunun kullandığı ayarlar (kaydedilen değer).</summary>
    public CullSettings CurrentSettings => _settings;

    /// <summary>Açılışta kaydedilmiş ayarları yükler; <paramref name="face"/> bu çalıştırmada yürürlükteki seçeneklerdir.</summary>
    public void LoadSettings(CullSettings cull, ActionMode mode, FaceDetectionOptions face)
    {
        _loadingSettings = true;
        try
        {
            BlurEnabled = cull.Blurry.Enabled;
            BlurSensitivity = ToSlider(cull.Blurry.Sensitivity);
            DarkEnabled = cull.Dark.Enabled;
            DarkSensitivity = ToSlider(cull.Dark.Sensitivity);
            BrightEnabled = cull.Bright.Enabled;
            BrightSensitivity = ToSlider(cull.Bright.Sensitivity);
            ClosedEyesEnabled = cull.ClosedEyes.Enabled;
            ClosedEyesSensitivity = ToSlider(cull.ClosedEyes.Sensitivity);
            SimilarEnabled = cull.SimilarEnabled;
            SegmentGapMinutes = (decimal)Math.Clamp(cull.SegmentGap.TotalMinutes, 1, 240);
            ActionMode = Enum.IsDefined(mode) ? mode : ActionMode.MoveToRejectFolder;

            _startupFace = face;
            SkinCrMin = face.CrMin;
            SkinCrMax = face.CrMax;
            SkinCbMin = face.CbMin;
            SkinCbMax = face.CbMax;
            SkinYMin = face.YMin;
            OnPropertyChanged(nameof(SkinChangedSinceStart));
        }
        finally
        {
            _loadingSettings = false;
        }
    }

    /// <summary>"Varsayılana dön": ten maskesi Bölüm 5.4 değerlerine.</summary>
    [RelayCommand]
    private void ResetSkin()
    {
        var defaults = new FaceDetectionOptions();
        SkinCrMin = defaults.CrMin;
        SkinCrMax = defaults.CrMax;
        SkinCbMin = defaults.CbMin;
        SkinCbMax = defaults.CbMax;
        SkinYMin = defaults.YMin;
    }

    partial void OnSkinCrMinChanged(int value) => RaiseSettingsChanged();

    partial void OnSkinCrMaxChanged(int value) => RaiseSettingsChanged();

    partial void OnSkinCbMinChanged(int value) => RaiseSettingsChanged();

    partial void OnSkinCbMaxChanged(int value) => RaiseSettingsChanged();

    partial void OnSkinYMinChanged(int value) => RaiseSettingsChanged();

    partial void OnActionModeChanged(ActionMode value) => RaiseSettingsChanged();

    private void RaiseSettingsChanged()
    {
        if (!_loadingSettings)
        {
            SettingsChanged?.Invoke();
        }
    }

    private static double ToSlider(Sensitivity sensitivity) => sensitivity switch
    {
        Sensitivity.Low => 0,
        Sensitivity.High => 2,
        _ => 1,
    };

    public string BlurLevelText => LevelText(BlurSensitivity);

    public string DarkLevelText => LevelText(DarkSensitivity);

    public string BrightLevelText => LevelText(BrightSensitivity);

    public string ClosedEyesLevelText => LevelText(ClosedEyesSensitivity);

    // Ayarlardaki üç radyo düğmesi için.
    public bool IsModeXmp
    {
        get => ActionMode == ActionMode.TagXmp;
        set { if (value) { ActionMode = ActionMode.TagXmp; } }
    }

    public bool IsModeMove
    {
        get => ActionMode == ActionMode.MoveToRejectFolder;
        set { if (value) { ActionMode = ActionMode.MoveToRejectFolder; } }
    }

    public bool IsModeTrash
    {
        get => ActionMode == ActionMode.MoveToTrash;
        set { if (value) { ActionMode = ActionMode.MoveToTrash; } }
    }

    /// <summary>"Uygula" (Ctrl+Enter): ana görünüm modeli atar (onay, uygulama, yeniden tarama).</summary>
    public Func<Task>? ApplyHandler { get; set; }

    /// <summary>
    /// Uygulanacak istekler: "Ele" denmiş kareler (sebepleriyle); yıldız / rengi dosyadakinden farklı elenmemiş kareler (her
    /// modda XMP, Aşama 29, 36); XMP modunda ayrıca elenmemiş önerilen kareler (yeşil etiket; kullanıcının rengi önce gelir). Kararı olmayan
    /// aday işlenmez — kullanıcı onayı şart (Bölüm 2.5).
    /// </summary>
    public IReadOnlyList<ActionRequest> BuildRequests()
    {
        var requests = new List<ActionRequest>();
        foreach (var tile in _tiles)
        {
            var path = tile.Item.PrimaryPath;
            var recommended = ActionMode == ActionMode.TagXmp && tile.IsRecommended && !_greenDeclined.Contains(path);
            var mark = _session.GetMark(path);
            if (tile.Decision == ReviewDecision.Reject)
            {
                var reasons = tile.Verdict?.Findings.Select(f => f.Reason).Distinct().ToList() ?? [];
                requests.Add(new ActionRequest(tile.Item, ActionKind.Reject, reasons));
            }
            else if (_session.HasPendingMark(path))
            {
                // Rengi yoksa otomatik yeşili XmpSidecar ekler (dosyada başka etiket yoksa).
                requests.Add(new ActionRequest(tile.Item, ActionKind.Mark, [], mark, recommended, _session.GetFileMark(path)));
            }
            else if (recommended && TakesGreen(mark))
            {
                requests.Add(new ActionRequest(tile.Item, ActionKind.Recommend, []));
            }
        }

        return requests;
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private Task Apply() => ApplyHandler?.Invoke() ?? Task.CompletedTask;

    private bool CanApply() =>
        _session.RejectedCount > 0 || _session.PendingMarkCount > 0
        || (ActionMode == ActionMode.TagXmp && _tiles.Any(t => t.IsRecommended && TakesGreen(t.Mark) && !_greenDeclined.Contains(t.Item.PrimaryPath)));

    /// <summary>Dosyadaki rengi bu klasörde elle kaldırılan kareler: otomatik yeşil geri yazılmaz (Aşama 36).</summary>
    private readonly HashSet<string> _greenDeclined = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Otomatik yeşil, dosyada ya da kullanıcıda başka renk varsa yazılmaz (Aşama 36: Lightroom etiketi ezilmez).</summary>
    private static bool TakesGreen(PhotoMark mark) => mark.Label is ColorLabel.None or ColorLabel.Green;

    /// <summary>Dosyalardaki yıldız ve renkler yeniden okundu; yazılmamış değişiklikler korunur.</summary>
    public void SetFileMarks(IReadOnlyDictionary<string, PhotoMark> marks)
    {
        _session.SetFileMarks(marks);
        ShowMarks();
    }

    /// <summary>Bu isteklerin işaretleri dosyaya yazıldı: bekleyen değişiklik olmaktan çıkar.</summary>
    public void MarksWritten(IReadOnlyList<ActionRequest> written)
    {
        foreach (var request in written)
        {
            _session.MarkWritten(request.Item.PrimaryPath, request.Mark ?? PhotoMark.None);
        }

        ShowMarks();
    }

    private void ShowMarks()
    {
        foreach (var tile in _tiles)
        {
            tile.Mark = _session.GetMark(tile.Item.PrimaryPath);
        }

        RebuildVisibleTiles();
        ApplyCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Göreceli eşiğin bilinen sınırı (Bölüm 6, Aşama 11): bulanık grubunda ve ayarlarda gösterilir. Kullanıcının düğün setinde
    /// bulanık kareler net kareler arasında Orta'da yakalanıyor, farklı çekimlerden seçilmiş karışık klasörde yakalanmıyordu.
    /// </summary>
    public static string RelativeLimitationsText => L.T(
        "Eşikler her bölümün kendi karelerine göre hesaplanır: bir karenin bulanık sayılması aynı bölümdeki diğer karelere " +
        "bağlıdır. Farklı çekimlerden seçilmiş ya da çoğunluğu sorunlu karelerden oluşan bir klasörde sorunlu kareler daha az " +
        "işaretlenir; en iyi sonuç için çekimin tamamını birlikte açın.",
        "Thresholds are calculated relative to the photos of each segment: whether a photo counts as blurry depends on the " +
        "other photos in the same segment. In a folder of hand-picked shots from different sessions, or one where most photos " +
        "have problems, fewer problem photos are flagged; for best results open the whole shoot together.");

    /// <summary>Bilinen sınırlamalar (Bölüm 5.5.5): ayarlarda ve panelde gösterilir.</summary>
    public static string EyeLimitationsText => L.T(
        "Gözler bilgisayarda çalışan küçük bir yüz modeli ve kurallarla ölçülür (fotoğraflar dışarı gönderilmez); sonuçlar " +
        "\"olası\"dır ve tek başına eleme sebebi sayılmaz. En güvenilir sonuç seri çekimde aynı kişinin karelerini " +
        "karşılaştırmaktır; tek karede kişinin çekimdeki olağan göz açıklığıyla karşılaştırılır (kişi görünümünden tanınır, " +
        "benzer giyinenler karışabilir; kahkahada kısılan gözler de işaretlenebilir). Güneş gözlüğü, profil yüz, aşağı bakma " +
        "ve çok küçük yüz sonucu bozabilir.",
        "Eyes are measured with a small face model and rules running on this computer (photos never leave it); results are " +
        "\"possible\" only and never a reason to reject on their own. The most reliable result comes from comparing the same " +
        "person across a burst; in a single photo the eyes are compared with the person's usual eye openness in the shoot " +
        "(people are recognized by appearance, so similarly dressed people may get mixed up; squinting from laughter may also " +
        "be flagged). Sunglasses, profile faces, looking down and very small faces can skew the result.");

    /// <summary>Liste boşken gösterilen metin.</summary>
    public string EmptyText => !IsEvaluated
        ? L.T("Analiz bitince sorunlu kareler burada listelenir.", "Problem photos are listed here when the analysis finishes.")
        : L.T("Sorunlu kare bulunamadı. Hassasiyeti artırmayı deneyebilirsiniz.", "No problem photos found. You can try raising the sensitivity.");

    public ReviewViewModel(IThresholdEngine engine, IAppLog log)
    {
        _engine = engine;
        _log = log;
        _session = NewSession();

        Filters =
        [
            new FilterOptionViewModel(L.T("Tümü", "All"), Icon("IconLayoutGrid"), null, isAvailable: true),
            new FilterOptionViewModel(L.T("Bulanık", "Blurry"), Icon("IconFocus"), CullReason.Blurry, isAvailable: true),
            new FilterOptionViewModel(L.T("Karanlık", "Dark"), Icon("IconMoon"), CullReason.Dark, isAvailable: true),
            new FilterOptionViewModel(L.T("Patlak", "Overexposed"), Icon("IconSun"), CullReason.Bright, isAvailable: true),
            new FilterOptionViewModel(L.T("Göz kapalı", "Eyes closed"), Icon("IconEye"), CullReason.ClosedEyes, hasSeparatorBefore: true),
            new FilterOptionViewModel(L.T("Benzer", "Similar"), Icon("IconLayers"), CullReason.Similar),
            new FilterOptionViewModel(L.T("Önerilen", "Recommended"), Icon("IconStar"), null, isRecommendedFilter: true),
            new FilterOptionViewModel(L.T("Önemli kişiler", "Key people"), Icon("IconUsers"), null, isPeopleFilter: true),
            new FilterOptionViewModel(L.T("Her andan en iyisi", "Best of each moment"), Icon("IconClock"), null, isSceneFilter: true),
        ];

        _selectedFilter = Filters[0];
        _selectedFilter.IsSelected = true;
    }

    public IReadOnlyList<FilterOptionViewModel> Filters { get; }

    /// <summary>Yıldız filtresi (Aşama 36): seçili filtreyle birlikte "en az N yıldız"; 0 kapalı.</summary>
    [ObservableProperty]
    private int _minRating;

    /// <summary>Sol paneldeki beş yıldız düğmesi.</summary>
    public IReadOnlyList<StarFilterViewModel> StarFilters { get; } = Enumerable.Range(1, 5).Select(n => new StarFilterViewModel(n)).ToList();

    /// <summary>Yıldıza tıklama: en az o kadar yıldız; etkin olana yeniden tıklamak filtreyi kapatır.</summary>
    [RelayCommand]
    private void SetMinRating(int rating) => MinRating = MinRating == rating ? 0 : rating;

    partial void OnMinRatingChanged(int value)
    {
        foreach (var star in StarFilters)
        {
            star.IsActive = star.Rating <= value;
        }

        RebuildVisibleTiles();
    }

    /// <summary>Seri karşılaştırma görünümü.</summary>
    public CompareViewModel Compare { get; } = new();

    /// <summary>
    /// Kare bir seri grubundaysa seriyi, değilse (Aşama 31) birden çok kareli sahnesini karşılaştırır (üyeler zaman
    /// sırasıyla; önerilen: serinin önerileni ya da sahnenin en iyisi); ikisi de yoksa false.
    /// </summary>
    public bool OpenCompare(PhotoTileViewModel tile)
    {
        var path = tile.Item.PrimaryPath;
        var burst = _session.BurstOf(path);
        if ((burst ?? _session.SceneOf(path)) is not { } paths)
        {
            return false;
        }

        var items = paths
            .Select(p => _tilesByPath.GetValueOrDefault(p))
            .OfType<PhotoTileViewModel>()
            .Select(t => new CompareItem(this, t, burst is not null ? _session.IsRecommended(t.Item.PrimaryPath) : _session.IsSceneBest(t.Item.PrimaryPath)))
            .ToList();
        Select(tile);
        Compare.Show(items, isScene: burst is null);
        return true;
    }

    /// <summary>Seçili karonun serisini karşılaştırır (C kısayolu).</summary>
    public bool OpenCompareForSelection() => VisibleSelection is { } tile && OpenCompare(tile);

    /// <summary>Panel satırında "Karşılaştır" düğmesi: kare bir seride mi?</summary>
    public bool IsInBurst(PhotoTileViewModel tile) => _session.BurstOf(tile.Item.PrimaryPath) is not null;

    /// <summary>Izgaranın bir karoyu görünür alana kaydırması istenir (panelden seçimde).</summary>
    public event Action<PhotoTileViewModel>? BringIntoViewRequested;

    /// <summary>Yeni klasör: önceki kararlar ve sonuçlar bırakılır, ayarlar korunur.</summary>
    /// <param name="sameFolder">
    /// Aynı klasör yeniden yüklendi (Uygula / Geri al sonrası tarama): yıldız ve renkler yerinde kalan karelere taşınır
    /// (Aşama 29 incelemesi: yazılmamış değişiklikler kaybolmasın), saat düzeltmeleri (Aşama 30) kalır.
    /// </param>
    /// <param name="fileMarks">Dosyalarda yazılı yıldız ve renkler (Aşama 36); okunamadıysa null.</param>
    /// <param name="keepStarFilter">Uygula sonrası yıldız süzgeci açık kalır (Aşama 43); uyan kare kalmadıysa kapanır.</param>
    public void Load(IReadOnlyList<PhotoTileViewModel> tiles, bool sameFolder = false, IReadOnlyDictionary<string, PhotoMark>? fileMarks = null, bool keepStarFilter = false)
    {
        var marks = sameFolder ? _session.PendingMarks.ToList() : [];
        var previousFileMarks = sameFolder ? _session.FileMarks : null;
        if (!sameFolder)
        {
            _clockOffsets.Clear();
            _clockReferences.Clear();
            _dismissedClocks.Clear();
            _greenDeclined.Clear();
        }

        _clockMetrics = [];
        _clock = null;
        ClockSuggestionText = null;
        ClockStatusText = null;
        _tiles = tiles;
        _tilesByPath = tiles.ToDictionary(t => t.Item.PrimaryPath, StringComparer.OrdinalIgnoreCase);
        Compare.Close();
        _session = NewSession();
        if (previousFileMarks is not null)
        {
            _session.SetFileMarks(previousFileMarks); // değişiklikler verildikleri değere göre taşınır
        }

        foreach (var (path, mark) in marks.Where(m => _tilesByPath.ContainsKey(m.Key)))
        {
            _session.SetMark(path, mark);
        }

        if (fileMarks is not null)
        {
            _session.SetFileMarks(fileMarks);
        }

        _dismissedSuggestions.Clear();
        _metricsCount = 0;
        _evaluation++;
        _selected = null;
        OnPropertyChanged(nameof(SelectedTile));
        IsEvaluated = false;

        // Yeni klasörde sebep sayıları analiz bitene kadar yok; sebep filtresi açık kalırsa ızgara boş görünür.
        SelectedFilter = Filters[0];
        if (!keepStarFilter || !tiles.Any(t => _session.GetMark(t.Item.PrimaryPath).Rating >= MinRating))
        {
            MinRating = 0;
        }

        Refresh();
    }

    /// <summary>Analizi olan karolardan metrik toplanır, eşik motoru çalışır (aynı iş parçacığında).</summary>
    public void Evaluate()
    {
        _evaluation++;
        Apply(CollectMetrics(), Stopwatch.StartNew());
    }

    /// <summary>
    /// Analiz bitti ya da durduruldu (Aşama 28): yüz × kişi sayısıyla büyüyen kişi tabanı arka planda hesaplanır, eşik motoru
    /// sonra arayüz iş parçacığında aynı listeyle (taban saklı) çalışır. Bu arada yeni klasör ya da değerlendirme gelirse
    /// sonuç bırakılır.
    /// </summary>
    public async Task EvaluateInBackgroundAsync()
    {
        var watch = Stopwatch.StartNew();
        var version = ++_evaluation;
        var metrics = CollectMetrics();
        await Task.Run(() =>
        {
            PersonBaselines.For(metrics);
            CameraClock.Suggest(metrics); // liste başına saklanır; Apply arayüz iş parçacığında hazır sonucu alır
        }).ConfigureAwait(true);
        if (version == _evaluation)
        {
            Apply(metrics, watch);
        }
    }

    /// <summary>Analizi olan karoların metrikleri; onaylanan saat düzeltmeleri çekim zamanına uygulanır (Aşama 30).</summary>
    private List<PhotoMetrics> CollectMetrics()
    {
        var raw = _tiles
            .Where(t => t.Analysis is not null)
            .Select(t => PhotoMetrics.From(t.Item.PrimaryPath, t.Analysis!.Frame, t.Metadata?.CaptureTime, t.Metadata?.CameraKey))
            .ToList();
        _clockMetrics = _clockOffsets.Count == 0 ? raw : CameraClock.Apply(raw, _clockOffsets);
        return _clockMetrics;
    }

    private void Apply(List<PhotoMetrics> metrics, Stopwatch watch)
    {
        _session.SetMetrics(metrics);
        _metricsCount = metrics.Count;
        IsEvaluated = true;
        Refresh();
        UpdateClock();
        _log.Info($"Eşikler değerlendirildi: {metrics.Count} kare, {_session.Verdicts.Count} aday, {watch.Elapsed.TotalMilliseconds:F0} ms");
    }

    /// <summary>Seçili karo (klavye kararları, karşılaştırma ve büyük önizleme bunun üzerinde çalışır).</summary>
    public PhotoTileViewModel? SelectedTile => _selected;

    public void Select(PhotoTileViewModel tile)
    {
        if (_selected is not null)
        {
            _selected.IsSelected = false;
        }

        _selected = tile;
        tile.IsSelected = true;
        OnPropertyChanged(nameof(SelectedTile));
    }

    /// <summary>
    /// Ok tuşları (Bölüm 9.4): görünen karolar içinde yatayda bir, dikeyde <paramref name="columns"/> kadar ilerler;
    /// kenarda durur. Seçim yoksa (ya da seçili karo filtre dışındaysa) ilk karo seçilir.
    /// </summary>
    public void MoveSelection(int dx, int dy, int columns)
    {
        var tiles = VisibleTiles;
        if (tiles.Count == 0)
        {
            return;
        }

        columns = Math.Max(1, columns);
        var index = _selected is null ? -1 : IndexOf(tiles, _selected);
        var last = tiles.Count - 1;
        var target = (index, dy) switch
        {
            (< 0, _) => 0,
            (_, 0) => Math.Clamp(index + dx, 0, last),
            _ when index + (dy * columns) < 0 => index, // ilk satırda yukarı: yerinde kalır
            _ when index + (dy * columns) > last => last / columns > index / columns ? last : index, // son (kısmi) satıra iner
            _ => index + (dy * columns),
        };
        if (index != target)
        {
            Reveal(tiles[target]);
        }
    }

    /// <summary>P / X / U: seçili kareye kararı atar (tersine çevirmez; aynı tuşa tekrar basmak kararı korur).</summary>
    public void SetSelectedDecision(ReviewDecision decision)
    {
        if (VisibleSelection is { } tile)
        {
            SetDecision(tile, decision);
        }
    }

    /// <summary>1–5 yıldız, 0 kaldırır (Aşama 29, Lightroom kısayolu): seçili kareye.</summary>
    public void RateSelected(int rating)
    {
        if (VisibleSelection is { } tile)
        {
            _session.SetRating(tile.Item.PrimaryPath, rating);
            ShowMark(tile);
        }
    }

    /// <summary>6–9 renk etiketi (Aşama 29); aynı renk yeniden kaldırır.</summary>
    public void ToggleSelectedLabel(ColorLabel label)
    {
        if (VisibleSelection is { } tile)
        {
            var path = tile.Item.PrimaryPath;
            _session.ToggleLabel(path, label);
            if (_session.GetMark(path).Label != ColorLabel.None)
            {
                _greenDeclined.Remove(path);
            }
            else if (_session.GetFileMark(path).Label != ColorLabel.None)
            {
                _greenDeclined.Add(path);
            }

            ShowMark(tile);
        }
    }

    private void ShowMark(PhotoTileViewModel tile)
    {
        tile.Mark = _session.GetMark(tile.Item.PrimaryPath);
        ApplyCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Büyük önizlemede açık kare: liste arkada yenilenip onu gizlese de ekranda durur, tuşlar ona çalışır (Aşama 40).
    /// </summary>
    public PhotoTileViewModel? LoupeTile { get; set; }

    /// <summary>
    /// Seçili kare ızgarada ya da büyük önizlemede görünüyorsa o; filtre onu gizlediyse null (görünmeyen kareye karar verilmez).
    /// </summary>
    private PhotoTileViewModel? VisibleSelection =>
        _selected is { } tile && (ReferenceEquals(tile, LoupeTile) || IndexOf(VisibleTiles, tile) >= 0) ? tile : null;

    /// <summary>Büyük önizleme kapanıyor: listeden düşmüş kare orada yeniden puanlanıp filtreye uymuş olabilir.</summary>
    public void RefreshIfHidden(PhotoTileViewModel tile)
    {
        if (IndexOf(VisibleTiles, tile) < 0)
        {
            RebuildVisibleTiles();
        }
    }

    /// <summary>
    /// Görünen karelerde bir sonraki (+1) / önceki (−1); kenarda null. Kare listeden düştüyse çekimdeki yerinden devam eder.
    /// </summary>
    public PhotoTileViewModel? Neighbor(PhotoTileViewModel tile, int delta)
    {
        var index = IndexOf(VisibleTiles, tile);
        if (index >= 0)
        {
            return VisibleTiles.ElementAtOrDefault(index + delta);
        }

        var visible = VisibleTiles.ToHashSet();
        for (var i = IndexOf(_tiles, tile) + delta; i >= 0 && i < _tiles.Count; i += delta)
        {
            if (visible.Contains(_tiles[i]))
            {
                return _tiles[i];
            }
        }

        return null;
    }

    /// <summary>Alt+1–9: sol paneldeki filtre (sırasıyla; 8 = Önemli kişiler, 9 = Her andan en iyisi).</summary>
    public void SelectFilterAt(int index)
    {
        if (index >= 0 && index < Filters.Count)
        {
            SelectFilter(Filters[index]);
        }
    }

    private static int IndexOf(IReadOnlyList<PhotoTileViewModel> tiles, PhotoTileViewModel tile)
    {
        for (var i = 0; i < tiles.Count; i++)
        {
            if (ReferenceEquals(tiles[i], tile))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Karoyu seçer ve ızgarada gösterir; seçili filtre karoyu gizliyorsa filtre "Tümü"ne döner.</summary>
    public void Reveal(PhotoTileViewModel tile)
    {
        Select(tile);
        if (!VisibleTiles.Contains(tile))
        {
            SelectedFilter = Filters[0];
            MinRating = 0;
        }

        BringIntoViewRequested?.Invoke(tile);
    }

    /// <summary>Panel satırındaki Tut / Ele: etkin karara tekrar basmak kararı kaldırır.</summary>
    public void ToggleDecision(PhotoTileViewModel tile, ReviewDecision decision)
    {
        var next = _session.GetDecision(tile.Item.PrimaryPath) == decision ? ReviewDecision.None : decision;
        SetDecision(tile, next);
    }

    private void SetDecision(PhotoTileViewModel tile, ReviewDecision next)
    {
        var path = tile.Item.PrimaryPath;
        var otherBefore = OtherRejectedCount();

        _session.SetDecision(path, next);
        tile.Decision = next;

        // Liste yalnızca "Elle elenen" grubu değiştiyse yeniden kurulur; aksi halde kaydırma konumu korunur.
        if (OtherRejectedCount() != otherBefore)
        {
            RebuildRows();
        }

        UpdateSummary();
    }

    public void SetGroupDecision(ReviewGroupKind kind, ReviewDecision decision)
    {
        _session.SetGroupDecision(kind, decision);
        ApplyDecisions();
    }

    public void ToggleGroup(ReviewGroupKind kind)
    {
        if (!_collapsed.Remove(kind))
        {
            _collapsed.Add(kind);
        }

        RebuildRows();
    }

    /// <summary>"Tümünü onayla": kararsız tüm adaylar elenir (Bölüm 9.2). Dosyalara işlem Aşama 6'da.</summary>
    [RelayCommand(CanExecute = nameof(HasUndecidedCandidates))]
    private void ApproveAll()
    {
        var count = _session.ApproveAll();
        ApplyDecisions();
        _log.Info($"Tümünü onayla: {count} kare elenecek olarak işaretlendi");
    }

    [RelayCommand]
    private void SelectFilter(FilterOptionViewModel option)
    {
        if (option.IsAvailable)
        {
            SelectedFilter = option;
        }
    }

    partial void OnSelectedFilterChanged(FilterOptionViewModel? oldValue, FilterOptionViewModel newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsSelected = false;
        }

        newValue.IsSelected = true;
        RebuildVisibleTiles();
    }

    partial void OnBlurEnabledChanged(bool value) => ApplySettings();

    partial void OnBlurSensitivityChanged(double value) => ApplySettings();

    partial void OnDarkEnabledChanged(bool value) => ApplySettings();

    partial void OnDarkSensitivityChanged(double value) => ApplySettings();

    partial void OnBrightEnabledChanged(bool value) => ApplySettings();

    partial void OnBrightSensitivityChanged(double value) => ApplySettings();

    partial void OnClosedEyesEnabledChanged(bool value) => ApplySettings();

    partial void OnClosedEyesSensitivityChanged(double value) => ApplySettings();

    partial void OnSimilarEnabledChanged(bool value) => ApplySettings();

    partial void OnSegmentGapMinutesChanged(decimal? value) => ApplySettings();

    private IReadOnlyList<ImportantPerson> _focus = [];

    /// <summary>Karede önemli kişilerden biriyle (olası) eşleşen yüz var mı (Aşama 15).</summary>
    private bool ShowsImportantPerson(PhotoTileViewModel tile) =>
        _focus.Count > 0 && tile.Analysis?.Frame.Faces.Any(f => People.Match(f.Appearance, _focus) is not null) == true;

    /// <summary>Kişi eşlemenin bilinen sınırı (Aşama 15): göz grubunda, odak varken gösterilir.</summary>
    public static string PeopleLimitationsText => L.T(
        "Önemli kişiler kıyafet, saç ve ten rengine göre tanınır (yüz tanıma yoktur): benzer giyinmiş kişiler (farklı ten " +
        "tonlarında da) karışabilir; çok bulanık ya da çok farklı ışıktaki karede aynı kişi tanınmayabilir.",
        "Key people are recognized by clothing, hair and skin tone (there is no face recognition): similarly dressed people " +
        "(including of different skin tones) may get mixed up; the same person may not be recognized in a very blurry photo " +
        "or one with very different lighting.");

    /// <summary>Önemli kişiler (Aşama 15); seçim değişince yeniden analiz olmadan eşik motoru yeniden çalışır.</summary>
    public IReadOnlyList<ImportantPerson> Focus => _focus;

    public void SetFocus(IReadOnlyList<ImportantPerson> people)
    {
        ArgumentNullException.ThrowIfNull(people);
        _focus = people;
        OnPropertyChanged(nameof(Focus));
        ApplySettings(save: false); // odak çekime özeldir, ayar dosyasına yazılmaz
    }

    /// <summary>Ayar değişti: yalnızca eşik motoru önbellekteki metriklerle yeniden çalışır, analiz yapılmaz.</summary>
    private void ApplySettings(bool save = true)
    {
        var minutes = (double)Math.Clamp(SegmentGapMinutes ?? 15, 1, 240);
        var settings = new CullSettings(
            new CategorySettings(BlurEnabled, ToSensitivity(BlurSensitivity)),
            new CategorySettings(DarkEnabled, ToSensitivity(DarkSensitivity)),
            new CategorySettings(BrightEnabled, ToSensitivity(BrightSensitivity)),
            TimeSpan.FromMinutes(minutes))
        {
            ClosedEyes = new CategorySettings(ClosedEyesEnabled, ToSensitivity(ClosedEyesSensitivity)),
            SimilarEnabled = SimilarEnabled,
            Focus = _focus,
        };

        if (settings == _settings)
        {
            return; // kaydırıcı aynı konumda kaldı
        }

        var watch = Stopwatch.StartNew();
        _settings = settings;
        _session.UpdateSettings(settings);
        Refresh();
        _log.Info($"Eşikler güncellendi: {_metricsCount} kare, {_session.Verdicts.Count} aday, {watch.Elapsed.TotalMilliseconds:F0} ms");
        if (save)
        {
            RaiseSettingsChanged();
        }
    }

    private static Sensitivity ToSensitivity(double slider) => Math.Round(slider) switch
    {
        <= 0 => Sensitivity.Low,
        >= 2 => Sensitivity.High,
        _ => Sensitivity.Medium,
    };

    private static string LevelText(double slider) => ToSensitivity(slider) switch
    {
        Sensitivity.Low => L.T("Düşük", "Low"),
        Sensitivity.High => L.T("Yüksek", "High"),
        _ => L.T("Orta", "Medium"),
    };

    private ReviewSession NewSession()
    {
        var session = new ReviewSession(_engine);
        session.UpdateSettings(_settings);
        return session;
    }

    /// <summary>Oturumdaki sonuç ve kararları karolara, filtre sayılarına ve ızgaraya yansıtır.</summary>
    private void Refresh()
    {
        foreach (var tile in _tiles)
        {
            var path = tile.Item.PrimaryPath;
            tile.Verdict = _session.GetVerdict(path);
            tile.Decision = _session.GetDecision(path);
            tile.IsRecommended = _session.IsRecommended(path);
            tile.Mark = _session.GetMark(path);
        }

        foreach (var filter in Filters)
        {
            filter.Count = filter switch
            {
                { IsAvailable: false } => null,
                { IsRecommendedFilter: true } => IsEvaluated ? _session.RecommendedCount : null,
                { IsSceneFilter: true } => IsEvaluated ? _session.SceneBestCount : null,
                { IsPeopleFilter: true } => _focus.Count == 0 ? null : _tiles.Count(ShowsImportantPerson),
                { Reason: CullReason.Similar } when !SimilarEnabled => null,
                { Reason: null } => _tiles.Count,
                { Reason: { } reason } => IsEvaluated ? _session.Count(reason) : null,
            };

            if (filter.Reason == CullReason.Similar)
            {
                filter.ToolTip = SimilarEnabled ? null : L.T("Kapalı: Ayarlar'dan açılabilir", "Off: can be enabled in Settings");
            }

            if (filter.IsPeopleFilter)
            {
                filter.ToolTip = _focus.Count == 0 ? L.T("\"Önemli kişilere odaklan\" akışında kişi seçince", "When you pick people in the \"Focus on key people\" workflow") : null;
            }
        }

        RebuildVisibleTiles();
        RebuildRows();
        UpdateSummary();
    }

    /// <summary>Kararlar toplu değişti: karolar, "Elle elenen" grubu ve özet yenilenir.</summary>
    private void ApplyDecisions()
    {
        foreach (var tile in _tiles)
        {
            tile.Decision = _session.GetDecision(tile.Item.PrimaryPath);
        }

        RebuildRows();
        UpdateSummary();
    }

    private int OtherRejectedCount() =>
        _session.Groups.FirstOrDefault(g => g.Kind == ReviewGroupKind.OtherRejected)?.Entries.Count ?? 0;

    private void RebuildRows()
    {
        var rows = new List<ReviewRow>();
        foreach (var group in _session.Groups)
        {
            var expanded = !_collapsed.Contains(group.Kind);
            rows.Add(new ReviewHeaderRow(this, group.Kind, group.Entries.Count, expanded));
            if (!expanded)
            {
                continue;
            }

            foreach (var entry in group.Entries)
            {
                if (_tilesByPath.TryGetValue(entry.Path, out var tile))
                {
                    rows.Add(new ReviewItemRow(this, tile, entry.Finding));
                }
            }
        }

        Rows = rows;
    }

    private void UpdateSummary()
    {
        var culture = L.Culture;
        var parts = new List<string>
        {
            L.T($"{_session.Count(CullReason.Blurry).ToString("N0", culture)} bulanık", $"{_session.Count(CullReason.Blurry).ToString("N0", culture)} blurry"),
            L.T($"{_session.Count(CullReason.Dark).ToString("N0", culture)} karanlık", $"{_session.Count(CullReason.Dark).ToString("N0", culture)} dark"),
            L.T($"{_session.Count(CullReason.Bright).ToString("N0", culture)} patlak", $"{_session.Count(CullReason.Bright).ToString("N0", culture)} overexposed"),
            L.T($"{_session.Count(CullReason.ClosedEyes).ToString("N0", culture)} göz kapalı", $"{_session.Count(CullReason.ClosedEyes).ToString("N0", culture)} eyes closed"),
        };
        if (SimilarEnabled)
        {
            parts.Add(L.T($"{_session.Count(CullReason.Similar).ToString("N0", culture)} benzer", $"{_session.Count(CullReason.Similar).ToString("N0", culture)} similar"));
        }

        Summary = IsEvaluated ? string.Join(" · ", parts) : string.Empty;

        var rejected = _session.RejectedCount;
        RejectedText = rejected > 0
            ? L.T($"{rejected.ToString("N0", culture)} kare elenecek", $"{rejected.ToString("N0", culture)} {(rejected == 1 ? "photo" : "photos")} to reject")
            : L.T("Henüz elenen yok", "Nothing rejected yet");

        // "Tümünü onayla" yalnız göz bulgusu olan kareyi elemez; bu yüzden onlar düğmeyi etkin tutmaz.
        HasUndecidedCandidates = _session.Verdicts.Any(v =>
            _session.GetDecision(v.Path) == ReviewDecision.None && v.Findings.Any(f => f.Reason != CullReason.ClosedEyes));
        ApplyCommand.NotifyCanExecuteChanged();

        _suggestion = IsEvaluated ? SensitivityAdvisor.Suggest(_session.Verdicts, _session.DecisionFor, _settings, _dismissedSuggestions) : null;
        SuggestionText = _suggestion?.Text;
    }

    /// <summary>Öneriyi uygular: ilgili kaydırıcı bir düzey iner (eşik motoru yeniden çalışır, kararlar korunur).</summary>
    [RelayCommand]
    private void AcceptSuggestion()
    {
        if (_suggestion is not { } suggestion)
        {
            return;
        }

        _dismissedSuggestions.Add(suggestion.Category); // bu çekimde kategori başına bir öneri: elle geri alınca yeniden sorulmaz
        var slider = ToSlider(suggestion.To);
        switch (suggestion.Category)
        {
            case CullReason.Blurry:
                BlurSensitivity = slider;
                break;
            case CullReason.Dark:
                DarkSensitivity = slider;
                break;
            case CullReason.Bright:
                BrightSensitivity = slider;
                break;
            default:
                ClosedEyesSensitivity = slider;
                break;
        }

        _log.Info($"Hassasiyet önerisi uygulandı: {suggestion.Category} {suggestion.From} → {suggestion.To} ({suggestion.Kept}/{suggestion.Decided} tutuldu)");
        UpdateSummary();
    }

    private void UpdateClock()
    {
        _clock = CameraClock.Suggest(_clockMetrics).FirstOrDefault(c => !_dismissedClocks.Contains(c.Camera));
        ClockSuggestionText = _clock is { } c
            ? L.T($"{CameraName(c.Camera, c.Reference)} saati, {CameraName(c.Reference, c.Camera)} saatine göre {Duration(c.Offset)} {(c.Offset < TimeSpan.Zero ? "ileri" : "geri")} görünüyor. Düzeltilirse seri ve bölümler doğru kurulur (dosyalara dokunulmaz).",
                $"The clock of {CameraName(c.Camera, c.Reference)} appears {Duration(c.Offset)} {(c.Offset < TimeSpan.Zero ? "ahead of" : "behind")} the clock of {CameraName(c.Reference, c.Camera)}. If corrected, bursts and segments are built correctly (files are not touched).")
            : null;
        ClockStatusText = _clockOffsets.Count == 0
            ? null
            : string.Join(" ", _clockOffsets.Select(a =>
                L.T($"{CameraName(a.Key, _clockReferences[a.Key])} kareleri {Duration(a.Value)} {(a.Value < TimeSpan.Zero ? "geri" : "ileri")} alındı (yalnız uygulama içinde, dosyalara dokunulmadı).",
                    $"{CameraName(a.Key, _clockReferences[a.Key])} photos shifted {Duration(a.Value)} {(a.Value < TimeSpan.Zero ? "back" : "forward")} (in the app only, files not touched).")));
    }

    /// <summary>Kamera kimliği "model#seri": model; iki gövde aynı modelse seri numarası da yazılır.</summary>
    private static string CameraName(string camera, string other)
    {
        var model = camera.Split('#')[0];
        var serial = camera.Length > model.Length ? camera[(model.Length + 1)..] : null;
        return serial is not null && model == other.Split('#')[0] ? $"{model} ({serial})" : model;
    }

    private static string Duration(TimeSpan offset)
    {
        var total = (long)Math.Round(Math.Abs(offset.TotalSeconds));
        var parts = new List<string>();
        if (total >= 3600)
        {
            parts.Add(L.T($"{total / 3600} sa", $"{total / 3600} h"));
        }

        if (total % 3600 >= 60)
        {
            parts.Add(L.T($"{total % 3600 / 60} dk", $"{total % 3600 / 60} min"));
        }

        if (total % 60 > 0 || parts.Count == 0)
        {
            parts.Add(L.T($"{total % 60} sn", $"{total % 60} s"));
        }

        return string.Join(" ", parts);
    }

    /// <summary>Saat önerisini uygular: kameranın kareleri yalnız uygulama içinde kaydırılır, eşikler yeniden hesaplanır.</summary>
    [RelayCommand]
    private Task AcceptClockAsync()
    {
        if (_clock is not { } clock)
        {
            return Task.CompletedTask;
        }

        // Öneri düzeltilmiş zamanlardan: kameranın önceki düzeltmesine eklenir.
        var total = _clockOffsets.GetValueOrDefault(clock.Camera) + clock.Offset;
        if (Math.Abs(total.TotalSeconds) < 1)
        {
            _clockOffsets.Remove(clock.Camera);
            _clockReferences.Remove(clock.Camera);
        }
        else
        {
            _clockOffsets[clock.Camera] = total;
            _clockReferences.TryAdd(clock.Camera, clock.Reference);
        }

        _log.Info($"Saat farkı düzeltildi: {clock.Camera} {clock.Offset.TotalSeconds:+0;-0} sn ({clock.Reference} referans, {clock.Matches} ortak an)");
        return EvaluateInBackgroundAsync(); // büyük çekimde kişi tabanı ve saat önerisi arayüzü dondurmasın
    }

    [RelayCommand]
    private void DismissClock()
    {
        if (_clock is { } clock)
        {
            _dismissedClocks.Add(clock.Camera);
            UpdateClock();
        }
    }

    /// <summary>Saat düzeltmelerini geri alır (öneri yeniden gösterilir).</summary>
    [RelayCommand]
    private Task ResetClockAsync()
    {
        if (_clockOffsets.Count == 0)
        {
            return Task.CompletedTask;
        }

        _clockOffsets.Clear();
        _clockReferences.Clear();
        _log.Info("Saat düzeltmeleri geri alındı");
        return EvaluateInBackgroundAsync();
    }

    [RelayCommand]
    private void DismissSuggestion()
    {
        if (_suggestion is { } suggestion)
        {
            _dismissedSuggestions.Add(suggestion.Category);
            UpdateSummary();
        }
    }

    private void RebuildVisibleTiles()
    {
        if (SelectedFilter.IsAll && MinRating == 0)
        {
            VisibleTiles = _tiles;
            return;
        }

        var matching = SelectedFilter.IsAll ? _tiles
            : SelectedFilter.IsRecommendedFilter ? _tiles.Where(t => t.IsRecommended)
            : SelectedFilter.IsSceneFilter ? _tiles.Where(t => _session.IsSceneBest(t.Item.PrimaryPath))
            : SelectedFilter.IsPeopleFilter ? _tiles.Where(ShowsImportantPerson)
            : _tiles.Where(t => t.Verdict?.Findings.Any(f => f.Reason == SelectedFilter.Reason) == true);
        var visible = matching.Where(t => t.Mark.Rating >= MinRating).ToList();
        if (!visible.SequenceEqual(VisibleTiles))
        {
            VisibleTiles = visible; // aynı içerikte yeniden atama ızgarayı baştan kurar, kaydırma konumu kaybolur
        }
    }

    private static Geometry? Icon(string key) =>
        Application.Current?.TryGetResource(key, null, out var value) == true ? value as Geometry : null;
}
