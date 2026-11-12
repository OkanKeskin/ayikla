using System.Diagnostics;
using Avalonia;
using Avalonia.Media;
using Ayikla.Core;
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
    private bool _isEvaluated;

    [ObservableProperty]
    private FilterOptionViewModel _selectedFilter;

    public ReviewViewModel(IThresholdEngine engine, IAppLog log)
    {
        _engine = engine;
        _log = log;
        _session = NewSession();

        Filters =
        [
            new FilterOptionViewModel("Tümü", Icon("IconLayoutGrid"), null, isAvailable: true),
            new FilterOptionViewModel("Bulanık", Icon("IconFocus"), CullReason.Blurry, isAvailable: true),
            new FilterOptionViewModel("Karanlık", Icon("IconMoon"), CullReason.Dark, isAvailable: true),
            new FilterOptionViewModel("Patlak", Icon("IconSun"), CullReason.Bright, isAvailable: true),
            new FilterOptionViewModel("Göz kapalı", Icon("IconEye"), null, isAvailable: false, hasSeparatorBefore: true),
            new FilterOptionViewModel("Benzer", Icon("IconLayers"), null, isAvailable: false),
            new FilterOptionViewModel("Önerilen", Icon("IconStar"), null, isAvailable: false),
        ];

        _selectedFilter = Filters[0];
        _selectedFilter.IsSelected = true;
    }

    public IReadOnlyList<FilterOptionViewModel> Filters { get; }

    /// <summary>Izgaranın bir karoyu görünür alana kaydırması istenir (panelden seçimde).</summary>
    public event Action<PhotoTileViewModel>? BringIntoViewRequested;

    /// <summary>Yeni klasör: önceki kararlar ve sonuçlar bırakılır, ayarlar korunur.</summary>
    public void Load(IReadOnlyList<PhotoTileViewModel> tiles)
    {
        _tiles = tiles;
        _session = NewSession();
        _selected = null;
        IsEvaluated = false;
        Refresh();
    }

    /// <summary>Analiz bitti ya da durduruldu: analizi olan karolardan metrik toplanır, eşik motoru çalışır.</summary>
    public void Evaluate()
    {
        var watch = Stopwatch.StartNew();
        var metrics = _tiles
            .Where(t => t.Analysis is not null)
            .Select(t => PhotoMetrics.From(t.Item.PrimaryPath, t.Analysis!.Frame, t.Metadata?.CaptureTime))
            .ToList();

        _session.SetMetrics(metrics);
        IsEvaluated = true;
        Refresh();
        _log.Info($"Eşikler değerlendirildi: {metrics.Count} kare, {_session.Verdicts.Count} aday, {watch.Elapsed.TotalMilliseconds:F0} ms");
    }

    public void Select(PhotoTileViewModel tile)
    {
        if (_selected is not null)
        {
            _selected.IsSelected = false;
        }

        _selected = tile;
        tile.IsSelected = true;
    }

    /// <summary>Karoyu seçer ve ızgarada gösterir; seçili filtre karoyu gizliyorsa filtre "Tümü"ne döner.</summary>
    public void Reveal(PhotoTileViewModel tile)
    {
        Select(tile);
        if (!VisibleTiles.Contains(tile))
        {
            SelectedFilter = Filters[0];
        }

        BringIntoViewRequested?.Invoke(tile);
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
        }

        foreach (var filter in Filters)
        {
            filter.Count = filter switch
            {
                { IsAvailable: false } => null,
                { Reason: null } => _tiles.Count,
                { Reason: { } reason } => IsEvaluated ? _session.Count(reason) : null,
            };
        }

        RebuildVisibleTiles();
    }

    private void RebuildVisibleTiles()
    {
        if (SelectedFilter.Reason is not { } reason)
        {
            VisibleTiles = _tiles;
            return;
        }

        var visible = _tiles.Where(t => t.Verdict?.Findings.Any(f => f.Reason == reason) == true).ToList();
        if (!visible.SequenceEqual(VisibleTiles))
        {
            VisibleTiles = visible; // aynı içerikte yeniden atama ızgarayı baştan kurar, kaydırma konumu kaybolur
        }
    }

    private static Geometry? Icon(string key) =>
        Application.Current?.TryGetResource(key, null, out var value) == true ? value as Geometry : null;
}
