using Ayikla.Core.Localization;
using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Ayikla.Core.Analysis;
using Ayikla.Core.Files;
using Ayikla.Core.Review;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenCvSharp;

namespace Ayikla.App.ViewModels;

/// <summary>Kişi seçimi ekranında bir kişi adayı: görünümü benzeyen yüzlerin kümesi.</summary>
public sealed partial class PersonCandidate : ObservableObject
{
    public PersonCandidate(PhotoItem item, Rect bounds, int frameWidth, FaceAppearance appearance, int count, int index)
    {
        Item = item;
        Bounds = bounds;
        FrameWidth = frameWidth;
        Appearance = appearance;
        Count = count;
        Index = index;
    }

    /// <summary>Kesitin alındığı kare (kümenin en büyük yüzü).</summary>
    public PhotoItem Item { get; }

    /// <summary>Kesitin alındığı yüzün analiz karesindeki (1024) sınırları.</summary>
    public Rect Bounds { get; }

    public int FrameWidth { get; }

    /// <summary>Eşleme referansı: kümenin kıyafeti görünen, diğerlerine en yakın üyesi (medoid).</summary>
    public FaceAppearance Appearance { get; }

    /// <summary>Bu kişinin göründüğü kare sayısı.</summary>
    public int Count { get; }

    public int Index { get; }

    public string CountText => L.T($"{Count} karede", $"In {Count} {(Count == 1 ? "photo" : "photos")}");

    public string AccessibleName => L.T($"Kişi {Index}, {CountText}", $"Person {Index}, {CountText}");

    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Kullanıcının verdiği ad (ör. "Gelin"); boşsa "Kişi N".</summary>
    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private Bitmap? _crop;

    [RelayCommand]
    private void Toggle() => IsSelected = !IsSelected;
}

/// <summary>
/// Kişi seçimi ekranı (Aşama 15, "Önemli kişilere odaklan" iş akışı). Karelerdeki yüzler görünüm imzasına göre kümelenir
/// (<see cref="People.Cluster"/>, arka planda), en sık görünenler başta listelenir; seçilenler
/// <see cref="CullSettings.Focus"/> olur ve eşik motoru yeniden analiz olmadan yeniden çalışır. Eşleşme renge dayalıdır,
/// "olası"dır.
/// </summary>
public sealed partial class PeopleViewModel(ReviewViewModel review, Func<PhotoItem, Rect, int, CancellationToken, Task<Bitmap?>>? loadCrop = null)
    : ObservableObject
{
    /// <summary>Ekranda en çok bu kadar kişi listelenir.</summary>
    public const int MaxCandidates = 24;

    /// <summary>Göz analizine girmeyen ve bundan dar (analiz karesinde px) yüzler listelenmez: arka plandaki küçük yüzler.</summary>
    public const int MinFaceWidth = 60;

    /// <summary>Referans (medoid) bu kadar üyeden örneklenerek seçilir.</summary>
    private const int MedoidSample = 40;

    private CancellationTokenSource? _cts;

    public ObservableCollection<PersonCandidate> Candidates { get; } = [];

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private bool _isBusy;

    /// <summary>Son <see cref="OpenAsync"/> çalışması (testler ve bekleyenler için).</summary>
    public Task LoadTask { get; private set; } = Task.CompletedTask;

    public bool HasCandidates => Candidates.Count > 0;

    public string Hint => IsBusy
        ? L.T("Kişiler hazırlanıyor…", "Preparing people…")
        : HasCandidates
            ? L.T("Önemli kişileri seçin (ör. gelin ve damat). Gözü kapalı kontrolü yalnız onlara bakar. Kişiler kıyafet, saç ve ten " +
                  "rengine göre tanınır; benzer giyinmiş kişiler karışabilir. Enter: devam · Esc: vazgeç.",
                  "Select the key people (e.g. bride and groom). The closed-eyes check looks only at them. People are recognized by " +
                  "clothing, hair and skin tone; similarly dressed people may get mixed up. Enter: continue · Esc: cancel.")
            : L.T("Bu fotoğraflarda kişi seçmeye yetecek yüz bulunamadı. Devam ederseniz tüm kişiler değerlendirilir.",
                  "Not enough faces were found in these photos to pick people. If you continue, everyone is evaluated.");

    /// <summary>Ekranı açar ve adayları arka planda kurar; mevcut odaktaki kişiler seçili ve adlı gelir.</summary>
    public Task OpenAsync(IReadOnlyList<PhotoTileViewModel> tiles)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        Reset();
        var cts = new CancellationTokenSource();
        _cts = cts;
        IsOpen = true;
        IsBusy = true;
        RaiseState();
        LoadTask = BuildAsync(tiles, review.Focus, cts.Token);
        return LoadTask;
    }

    /// <summary>Esc: odağı değiştirmeden kapatır.</summary>
    public void Cancel() => Close();

    [RelayCommand]
    private void Continue()
    {
        var people = Candidates
            .Where(c => c.IsSelected)
            .Select(c => new ImportantPerson(string.IsNullOrWhiteSpace(c.Name) ? L.T($"Kişi {c.Index}", $"Person {c.Index}") : c.Name.Trim(), c.Appearance))
            .ToList();
        review.SetFocus(people);
        Close();
    }

    /// <summary>Kişi seçmeden devam: tüm kişiler değerlendirilir.</summary>
    [RelayCommand]
    private void Skip()
    {
        review.SetFocus([]);
        Close();
    }

    private void Close()
    {
        IsOpen = false;
        Reset();
        RaiseState();
    }

    /// <summary>Bekleyen kesit yüklemesini keser, eski kesitleri bırakır.</summary>
    private void Reset()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        foreach (var candidate in Candidates)
        {
            candidate.Crop?.Dispose();
        }

        Candidates.Clear();
    }

    private void RaiseState()
    {
        OnPropertyChanged(nameof(HasCandidates));
        OnPropertyChanged(nameof(Hint));
    }

    private sealed record Built(PhotoItem Item, Rect Bounds, int Width, FaceAppearance Reference, int Count);

    private async Task BuildAsync(IReadOnlyList<PhotoTileViewModel> tiles, IReadOnlyList<ImportantPerson> focus, CancellationToken ct)
    {
        var faces = tiles
            .Where(t => t.Analysis is not null)
            .SelectMany(t => t.Analysis!.Frame.Faces
                .Where(f => f.Appearance is not null && (f.Eyes is not null || f.Bounds.Width >= MinFaceWidth))
                .Select(f => (Tile: t, Face: f, Width: t.Analysis!.Frame.Width)))
            .ToList();

        // Kümeleme yüz sayısıyla büyür: arayüz iş parçacığı bloklanmaz (Bölüm 7.2).
        var built = await Task.Run(() => Build(faces), ct).ConfigureAwait(true);
        if (ct.IsCancellationRequested)
        {
            return;
        }

        foreach (var b in built)
        {
            var candidate = new PersonCandidate(b.Item, b.Bounds, b.Width, b.Reference, b.Count, Candidates.Count + 1);
            if (focus.Count > 0 && People.Match(b.Reference, focus) is { } person)
            {
                candidate.IsSelected = true;
                candidate.Name = person.Name;
            }

            Candidates.Add(candidate);
        }

        IsBusy = false;
        RaiseState();
        await LoadCropsAsync(ct).ConfigureAwait(true);
    }

    private static List<Built> Build(List<(PhotoTileViewModel Tile, FaceAnalysis Face, int Width)> faces)
    {
        var clusters = People.Cluster(faces.Select(f => f.Face.Appearance!).ToList());
        return clusters.Take(MaxCandidates).Select(cluster =>
        {
            var members = cluster.Select(i => faces[i]).ToList();
            var largest = members.MaxBy(f => f.Face.Bounds.Width * f.Face.Bounds.Height);
            return new Built(largest.Tile.Item, largest.Face.Bounds, largest.Width, Medoid(members.Select(m => m.Face.Appearance!).ToList()),
                members.Select(m => m.Tile).Distinct().Count());
        })
        .OrderByDescending(b => b.Count)
        .ToList();
    }

    /// <summary>Kıyafeti görünen üyeler arasında diğerlerine toplam uzaklığı en küçük olan (yoksa tüm üyeler arasında).</summary>
    private static FaceAppearance Medoid(List<FaceAppearance> members)
    {
        var pool = members.Where(m => m.Clothing.Length > 0).ToList();
        if (pool.Count == 0)
        {
            pool = members;
        }

        var sample = pool.Count > MedoidSample ? pool.Take(MedoidSample).ToList() : pool;
        return sample.MinBy(a => sample.Sum(b => People.Distance(a, b)))!;
    }

    private async Task LoadCropsAsync(CancellationToken ct)
    {
        if (loadCrop is null)
        {
            return;
        }

        foreach (var candidate in Candidates.ToList())
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            try
            {
                var crop = await loadCrop(candidate.Item, candidate.Bounds, candidate.FrameWidth, ct).ConfigureAwait(true);
                if (ct.IsCancellationRequested)
                {
                    crop?.Dispose();
                    return;
                }

                candidate.Crop = crop;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                // Önizleme alınamayan kişi kesitsiz gösterilir.
            }
        }
    }
}
