using Ayikla.Core.Localization;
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
            CullReason.Blurry => finding.BlurKind == BlurKind.Motion ? L.T("Bulanık · hareket", "Blurry · motion") : L.T("Bulanık · odak dışı", "Blurry · out of focus"),
            _ => GroupTitle(finding.Reason),
        };
    }

    public static string Confidence(Confidence confidence) => confidence switch
    {
        Review.Confidence.High => L.T("Yüksek güven", "High confidence"),
        Review.Confidence.Medium => L.T("Orta güven", "Medium confidence"),
        _ => L.T("Düşük güven", "Low confidence"),
    };

    public static string GroupTitle(CullReason reason) => reason switch
    {
        CullReason.Blurry => L.T("Bulanık", "Blurry"),
        CullReason.Dark => L.T("Karanlık", "Dark"),
        CullReason.Bright => L.T("Patlak", "Overexposed"),
        CullReason.ClosedEyes => L.T("Göz kapalı (olası)", "Eyes closed (possible)"),
        CullReason.Similar => L.T("Benzer", "Similar"),
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };
}
