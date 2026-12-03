using System.Globalization;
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

    public string Title => $"{(_isScene ? "Sahne" : "Seri")} karşılaştırma · {Items.Count} kare";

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
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");
    private readonly ReviewViewModel _owner;

    public CompareItem(ReviewViewModel owner, PhotoTileViewModel tile, bool isRecommended)
    {
        _owner = owner;
        Tile = tile;
        IsRecommended = isRecommended;

        var frame = tile.Analysis?.Frame;
        SharpnessText = frame is null ? string.Empty : $"Keskinlik {frame.Sharpness.Score.ToString("N0", Turkish)}";

        var openness = frame?.Faces.Where(f => f.Eyes is not null).Select(f => f.Eyes!.Openness).DefaultIfEmpty(double.NaN).Min() ?? double.NaN;
        EyeText = double.IsNaN(openness)
            ? null
            : $"Göz {openness.ToString("0.00", Turkish)}{(tile.IsClosedEyes ? " (olası kapalı)" : string.Empty)}";
    }

    public PhotoTileViewModel Tile { get; }

    public bool IsRecommended { get; }

    public string SharpnessText { get; }

    /// <summary>En kapalı yüzün açıklığı; göz analizi yoksa null.</summary>
    public string? EyeText { get; }

    public bool HasEyeText => EyeText is not null;

    [RelayCommand]
    private void Keep() => _owner.ToggleDecision(Tile, ReviewDecision.Keep);

    [RelayCommand]
    private void Reject() => _owner.ToggleDecision(Tile, ReviewDecision.Reject);
}
