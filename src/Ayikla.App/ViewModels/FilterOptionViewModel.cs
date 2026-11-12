using System.Globalization;
using Avalonia.Media;
using Ayikla.Core.Review;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ayikla.App.ViewModels;

/// <summary>Sol filtre panelindeki seçenek (Bölüm 9.2): Tümü, Bulanık, Karanlık, Patlak; Aşama 5'in seçenekleri pasif.</summary>
public sealed partial class FilterOptionViewModel : ObservableObject
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountText))]
    private int? _count;

    [ObservableProperty]
    private bool _isSelected;

    public FilterOptionViewModel(string label, Geometry? icon, CullReason? reason, bool isAvailable, bool hasSeparatorBefore = false)
    {
        Label = label;
        Icon = icon;
        Reason = reason;
        IsAvailable = isAvailable;
        HasSeparatorBefore = hasSeparatorBefore;
    }

    public string Label { get; }

    public Geometry? Icon { get; }

    /// <summary>Null: "Tümü" (ya da henüz olmayan bir kategori, bkz. <see cref="IsAvailable"/>).</summary>
    public CullReason? Reason { get; }

    public bool IsAvailable { get; }

    public bool HasSeparatorBefore { get; }

    public string? ToolTip => IsAvailable ? null : "Yakında";

    public string CountText => Count?.ToString("N0", Turkish) ?? string.Empty;
}
