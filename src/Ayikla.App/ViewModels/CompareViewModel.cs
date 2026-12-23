using Ayikla.Core.Localization;
using Ayikla.Core.Review;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ayikla.App.ViewModels;

/// <summary>
/// Karşılaştırma görünümü (Bölüm 9.3): seri çekim grubundaki kareler yan yana, önerilen kare yeşil çerçeveli.
/// Açıkken karoların küçük resimleri tutulur (Realize), kapanınca bırakılır.
/// </summary>
public sealed partial class CompareViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private IReadOnlyList<CompareItem> _items = [];

    private bool _isScene;

    public string Title => L.T($"{(_isScene ? "Sahne" : "Seri")} karşılaştırma · {Items.Count} kare",
        $"{(_isScene ? "Moment" : "Burst")} comparison · {Items.Count} {(Items.Count == 1 ? "photo" : "photos")}");

    /// <param name="isScene">Seri değil, anın (sahnenin) kareleri (Aşama 31).</param>
    internal void Show(IReadOnlyList<CompareItem> items, bool isScene = false)
    {
        Hide();
        _isScene = isScene;
        Items = items;
        foreach (var item in items)
        {
            item.Tile.Realize();
        }

        OnPropertyChanged(nameof(Title));
        IsOpen = true;
    }

    [RelayCommand]
    public void Close() => Hide();

    private void Hide()
    {
        foreach (var item in Items)
        {
            item.Tile.Release();
        }

        Items = [];
        IsOpen = false;
    }
}

/// <summary>Karşılaştırmadaki bir kare: ad, keskinlik, göz açıklığı ve Tut / Ele.</summary>
public sealed partial class CompareItem
{
    private readonly ReviewViewModel _owner;

    public CompareItem(ReviewViewModel owner, PhotoTileViewModel tile, bool isRecommended)
    {
        _owner = owner;
        Tile = tile;
        IsRecommended = isRecommended;

        var frame = tile.Analysis?.Frame;
        SharpnessText = frame is null ? string.Empty : L.T($"Keskinlik {frame.Sharpness.Score.ToString("N0", L.Culture)}", $"Sharpness {frame.Sharpness.Score.ToString("N0", L.Culture)}");

        var openness = frame?.Faces.Where(f => f.Eyes is not null).Select(f => f.Eyes!.Openness).DefaultIfEmpty(double.NaN).Min() ?? double.NaN;
        EyeText = double.IsNaN(openness)
            ? null
            : L.T($"Göz {openness.ToString("0.00", L.Culture)}{(tile.IsClosedEyes ? " (olası kapalı)" : string.Empty)}",
                $"Eyes {openness.ToString("0.00", L.Culture)}{(tile.IsClosedEyes ? " (possibly closed)" : string.Empty)}");
    }

    public PhotoTileViewModel Tile { get; }

    public bool IsRecommended { get; }

    /// <summary>Ekran okuyucu adları (Aşama 43); inceleme panelindeki aynı karenin düğmelerinden ayırt edilir.</summary>
    public string KeepName => L.T($"Karşılaştırmada tut {Tile.Item.BaseName}", $"Keep in comparison {Tile.Item.BaseName}");

    public string RejectName => L.T($"Karşılaştırmada ele {Tile.Item.BaseName}", $"Reject in comparison {Tile.Item.BaseName}");

    public string SharpnessText { get; }

    /// <summary>En kapalı yüzün açıklığı; göz analizi yoksa null.</summary>
    public string? EyeText { get; }

    public bool HasEyeText => EyeText is not null;

    [RelayCommand]
    private void Keep() => _owner.ToggleDecision(Tile, ReviewDecision.Keep);

    [RelayCommand]
    private void Reject() => _owner.ToggleDecision(Tile, ReviewDecision.Reject);
}
