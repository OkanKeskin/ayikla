using Ayikla.Core.Analysis;

namespace Ayikla.Core.Review;

/// <summary>Bulguların arayüzde gösterilen Türkçe başlıkları.</summary>
public static class FindingText
{
    public static string Title(Finding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        return finding.Reason switch
        {
            CullReason.Blurry => finding.BlurKind == BlurKind.Motion ? "Bulanık · hareket" : "Bulanık · odak dışı",
            _ => GroupTitle(finding.Reason),
        };
    }

    public static string Confidence(Confidence confidence) => confidence switch
    {
        Review.Confidence.High => "Yüksek güven",
        Review.Confidence.Medium => "Orta güven",
        _ => "Düşük güven",
    };

    public static string GroupTitle(CullReason reason) => reason switch
    {
        CullReason.Blurry => "Bulanık",
        CullReason.Dark => "Karanlık",
        CullReason.Bright => "Patlak",
        CullReason.ClosedEyes => "Göz kapalı (olası)",
        CullReason.Similar => "Benzer",
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };
}
