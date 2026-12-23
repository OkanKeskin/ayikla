using Ayikla.Core.Localization;
using Ayikla.Core.Review;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ayikla.App.ViewModels;

/// <summary>Sağ inceleme panelinin düz (sanallaştırılmış) listesindeki satır: grup başlığı ya da öğe.</summary>
public abstract class ReviewRow : ObservableObject
{
}

/// <summary>Grup başlığı: "Bulanık (87)", aç / kapa, "Tümünü ele" / "Tümünü tut" (Bölüm 9.3).</summary>
public sealed partial class ReviewHeaderRow : ReviewRow
{
    private readonly ReviewViewModel _owner;

    public ReviewHeaderRow(ReviewViewModel owner, ReviewGroupKind kind, int count, bool isExpanded)
    {
        _owner = owner;
        Kind = kind;
        Count = count;
        IsExpanded = isExpanded;
    }

    public ReviewGroupKind Kind { get; }

    /// <summary>Liste satırının ekran okuyucu adı (Aşama 43).</summary>
    public override string ToString() => Title;

    public string RejectAllName => L.T($"{Title}: tümünü ele", $"{Title}: reject all");

    public string KeepAllName => L.T($"{Title}: tümünü tut", $"{Title}: keep all");

    public int Count { get; }

    public bool IsExpanded { get; }

    public string Title => $"{TitleOf(Kind)} ({Count.ToString("N0", L.Culture)})";

    /// <summary>Grubun altında gösterilen bilgi metni (göz için bilinen sınırlamalar, Bölüm 5.5.5; bulanık için göreceli eşik).</summary>
    public string? InfoText => Kind switch
    {
        ReviewGroupKind.ClosedEyes => _owner.Focus.Count > 0
            ? $"{ReviewViewModel.EyeLimitationsText} {ReviewViewModel.PeopleLimitationsText}"
            : ReviewViewModel.EyeLimitationsText,
        ReviewGroupKind.Blurry => ReviewViewModel.RelativeLimitationsText,
        _ => null,
    };

    public bool HasInfo => InfoText is not null && IsExpanded;

    public static string TitleOf(ReviewGroupKind kind) => kind switch
    {
        ReviewGroupKind.Blurry => FindingText.GroupTitle(CullReason.Blurry),
        ReviewGroupKind.Dark => FindingText.GroupTitle(CullReason.Dark),
        ReviewGroupKind.Bright => FindingText.GroupTitle(CullReason.Bright),
        ReviewGroupKind.ClosedEyes => FindingText.GroupTitle(CullReason.ClosedEyes),
        ReviewGroupKind.Similar => FindingText.GroupTitle(CullReason.Similar),
        _ => L.T("Elle elenen", "Rejected manually"),
    };

    [RelayCommand]
    private void Toggle() => _owner.ToggleGroup(Kind);

    [RelayCommand]
    private void RejectAll() => _owner.SetGroupDecision(Kind, ReviewDecision.Reject);

    [RelayCommand]
    private void KeepAll() => _owner.SetGroupDecision(Kind, ReviewDecision.Keep);
}

/// <summary>
/// Bir aday: küçük resim, sebep, skor çubuğu, güven, açıklama ve Tut / Ele (Bölüm 9.3). Karar durumu karodan
/// (<see cref="PhotoTileViewModel.Decision"/>) okunur; aynı kare iki grupta görünse de tek karardır.
/// </summary>
public sealed partial class ReviewItemRow : ReviewRow
{
    private readonly ReviewViewModel _owner;

    public ReviewItemRow(ReviewViewModel owner, PhotoTileViewModel tile, Finding? finding)
    {
        _owner = owner;
        Tile = tile;
        Finding = finding;
    }

    public PhotoTileViewModel Tile { get; }

    public Finding? Finding { get; }

    public string Name => Tile.Item.BaseName;

    /// <summary>Liste satırının ekran okuyucu adı (Aşama 43).</summary>
    public override string ToString() => $"{Name}: {Title}";

    /// <summary>Ekran okuyucu adları (Aşama 34 incelemesi: XAML StringFormat içinde Türkçe kalıyordu).</summary>
    public string KeepName => L.T($"Tut {Name}", $"Keep {Name}");

    public string RejectName => L.T($"Ele {Name}", $"Reject {Name}");

    public string CompareName => L.T($"Karşılaştır {Name}", $"Compare {Name}");

    public string Title => Finding is { } f ? FindingText.Title(f) : L.T("Elle elenen", "Rejected manually");

    public string? ConfidenceLabel => Finding is { } f ? FindingText.Confidence(f.Confidence) : null;

    /// <summary>Segmentteki diğer karelerin ne kadarının bu kareden iyi olduğu (0–1).</summary>
    public double Severity => Finding?.Severity ?? 0;

    public bool HasFinding => Finding is not null;

    public string Explanation => Finding?.Explanation ?? L.T("Artık eşiğe takılmıyor; elle elendi.", "No longer flagged by the threshold; rejected manually.");

    /// <summary>Kare bir seri grubundaysa "Karşılaştır" gösterilir.</summary>
    public bool CanCompare => _owner.IsInBurst(Tile);

    [RelayCommand]
    private void Compare() => _owner.OpenCompare(Tile);

    [RelayCommand]
    private void Keep() => _owner.ToggleDecision(Tile, ReviewDecision.Keep);

    [RelayCommand]
    private void Reject() => _owner.ToggleDecision(Tile, ReviewDecision.Reject);
}
