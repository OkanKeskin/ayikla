using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Ayikla.Core.Analysis;
using Ayikla.Core.Files;
using Ayikla.Core.Review;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenCvSharp;

namespace Ayikla.App.ViewModels;

/// <summary>Kişi seçimi ekranında bir kişi adayı: görünümü benzeyen yüzlerin kümesi ve temsilcisi (en büyük yüz).</summary>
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

    public PhotoItem Item { get; }

    /// <summary>Temsilci yüzün analiz karesindeki (1024) sınırları.</summary>
    public Rect Bounds { get; }

    public int FrameWidth { get; }

    public FaceAppearance Appearance { get; }

    /// <summary>Bu kişinin göründüğü yüz sayısı.</summary>
    public int Count { get; }

    public int Index { get; }

    public string CountText => $"{Count} karede";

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
/// (<see cref="People.Cluster"/>), en sık görünenler başta listelenir; seçilenler <see cref="CullSettings.Focus"/> olur ve
/// eşik motoru yeniden analiz olmadan yeniden çalışır. Eşleşme renge dayalıdır, "olası"dır.
/// </summary>
public sealed partial class PeopleViewModel(ReviewViewModel review, Func<PhotoItem, Rect, int, CancellationToken, Task<Bitmap?>>? loadCrop = null)
    : ObservableObject
{
    /// <summary>Ekranda en çok bu kadar kişi listelenir.</summary>
    public const int MaxCandidates = 24;

    /// <summary>Ad önerileri.</summary>
    public static IReadOnlyList<string> NameSuggestions { get; } = ["Gelin", "Damat"];

    private CancellationTokenSource? _crops;

    public ObservableCollection<PersonCandidate> Candidates { get; } = [];

    [ObservableProperty]
    private bool _isOpen;

    public bool HasCandidates => Candidates.Count > 0;

    public string Hint => HasCandidates
        ? "Önemli kişileri seçin (ör. gelin ve damat). Gözü kapalı kontrolü yalnız onlara bakar. Kişiler kıyafet, saç ve ten " +
          "rengine göre tanınır; benzer giyinmiş kişiler karışabilir."
        : "Bu fotoğraflarda kişi seçmeye yetecek yüz bulunamadı. Devam ederseniz tüm kişiler değerlendirilir.";

    /// <summary>Yüklü karelerden adayları kurar ve ekranı açar; seçili kişiler korunmaz (yeni çekim).</summary>
    public void Open(IReadOnlyList<PhotoTileViewModel> tiles)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        _crops?.Cancel();
        Candidates.Clear();

        var faces = tiles
            .Where(t => t.Analysis is not null)
            .SelectMany(t => t.Analysis!.Frame.Faces
                .Where(f => f.Appearance is not null)
                .Select(f => (Tile: t, Face: f, Width: t.Analysis!.Frame.Width)))
            .ToList();
        var clusters = People.Cluster(faces.Select(f => f.Face.Appearance!).ToList());
        foreach (var cluster in clusters.Take(MaxCandidates))
        {
            var best = cluster.Select(i => faces[i]).MaxBy(f => f.Face.Bounds.Width * f.Face.Bounds.Height);
            Candidates.Add(new PersonCandidate(best.Tile.Item, best.Face.Bounds, best.Width, best.Face.Appearance!, cluster.Count, Candidates.Count + 1));
        }

        OnPropertyChanged(nameof(HasCandidates));
        OnPropertyChanged(nameof(Hint));
        IsOpen = true;
        _ = LoadCropsAsync();
    }

    [RelayCommand]
    private void Continue()
    {
        var people = Candidates
            .Where(c => c.IsSelected)
            .Select(c => new ImportantPerson(string.IsNullOrWhiteSpace(c.Name) ? $"Kişi {c.Index}" : c.Name.Trim(), c.Appearance))
            .ToList();
        review.SetFocus(people);
        IsOpen = false;
    }

    /// <summary>Kişi seçmeden devam: tüm kişiler değerlendirilir.</summary>
    [RelayCommand]
    private void Skip()
    {
        review.SetFocus([]);
        IsOpen = false;
    }

    private async Task LoadCropsAsync()
    {
        if (loadCrop is null)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _crops = cts;
        foreach (var candidate in Candidates.ToList())
        {
            if (cts.IsCancellationRequested)
            {
                return;
            }

            try
            {
                candidate.Crop = await loadCrop(candidate.Item, candidate.Bounds, candidate.FrameWidth, cts.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Önizleme alınamayan kişi kesitsiz gösterilir.
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
