using Ayikla.Core.Localization;
using Ayikla.Core.Review;

namespace Ayikla.Core.Actions;

/// <summary>
/// XMP modunda (Bölüm 8.2.1) yazılan anahtar kelimeler (Aşama 33): Lightroom'da "neden elendi" görünsün ve süzülebilsin.
/// Uygulamanın kelimeleri <see cref="Prefix"/> ile başlar; kullanıcının kendi kelimelerine dokunulmaz.
/// </summary>
public static class CullKeywords
{
    /// <summary>Dosyalara yazılmış veri: arayüz diliyle değişmez, önceki sürümlerin kelimeleri bununla tanınır.</summary>
    public const string Prefix = "Ayıkla: ";

    public static string Rejected => Prefix + L.T("Elendi", "Rejected");

    public static string Recommended => Prefix + L.T("Önerilen", "Recommended");

    public static bool IsOwn(string keyword) => keyword.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>"Önerilen" kelimesi (her dilde yazılmış hali); yıldız / renk elenmeyi kaldırırken korunur.</summary>
    public static bool IsRecommended(string keyword) => keyword == Prefix + "Önerilen" || keyword == Prefix + "Recommended";

    /// <returns>Elenen: "Elendi" + sebepler (tekrarsız, verilen sırada); önerilen: "Önerilen"; yıldız / renk: boş.</returns>
    public static IReadOnlyList<string> For(ActionKind kind, IReadOnlyList<CullReason> reasons) => kind switch
    {
        ActionKind.Reject => [Rejected, .. reasons.Distinct().Select(Keyword)],
        ActionKind.Recommend => [Recommended],
        _ => [],
    };

    private static string Keyword(CullReason reason) => Prefix + reason switch
    {
        CullReason.Blurry => L.T("Bulanık", "Blurry"),
        CullReason.Dark => L.T("Karanlık", "Dark"),
        CullReason.Bright => L.T("Patlak", "Overexposed"),
        CullReason.ClosedEyes => L.T("Göz kapalı (olası)", "Eyes closed (possible)"),
        CullReason.Similar => L.T("Benzer kare", "Similar frame"),
        _ => reason.ToString(),
    };
}
