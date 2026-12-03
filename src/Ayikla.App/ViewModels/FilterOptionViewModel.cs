using System.Globalization;
using Avalonia.Media;
using Ayikla.Core.Review;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ayikla.App.ViewModels;

/// <summary>Sol filtre panelindeki seçenek (Bölüm 9.2): Tümü, sebepler ve Önerilen.</summary>
public sealed partial class FilterOptionViewModel : ObservableObject
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountText))]
    private int? _count;

    [ObservableProperty]
    private bool _isSelected;

    /// <summary>İpucu: kategori kapalıyken nasıl açılacağını söyler.</summary>
    [ObservableProperty]
    private string? _toolTip;

    public FilterOptionViewModel(
        string label,
        Geometry? icon,
        CullReason? reason,
        bool isAvailable = true,
        bool hasSeparatorBefore = false,
        bool isRecommendedFilter = false,
        bool isPeopleFilter = false,
        bool isSceneFilter = false)
    {
        IsPeopleFilter = isPeopleFilter;
        IsSceneFilter = isSceneFilter;
        Label = label;
        Icon = icon;
        Reason = reason;
        IsAvailable = isAvailable;
        HasSeparatorBefore = hasSeparatorBefore;
        IsRecommendedFilter = isRecommendedFilter;
        _toolTip = isAvailable ? null : "Yakında";
    }

    public string Label { get; }

    public Geometry? Icon { get; }

    /// <summary>Sebep filtresi; null ve <see cref="IsRecommendedFilter"/> değilse "Tümü".</summary>
    public CullReason? Reason { get; }

    public bool IsAvailable { get; }

    public bool HasSeparatorBefore { get; }

    /// <summary>Seri gruplarının önerilen kareleri (⭐).</summary>
    public bool IsRecommendedFilter { get; }

    /// <summary>Önemli kişilerin göründüğü kareler (Aşama 15).</summary>
    public bool IsPeopleFilter { get; }

    /// <summary>Her sahnenin (anın) en iyi karesi (Aşama 31).</summary>
    public bool IsSceneFilter { get; }

    public bool IsAll => Reason is null && !IsRecommendedFilter && !IsPeopleFilter && !IsSceneFilter;

    public string CountText => Count?.ToString("N0", Turkish) ?? string.Empty;
}
