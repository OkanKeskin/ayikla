using Ayikla.Core.Review;

namespace Ayikla.Core.Actions;

/// <summary>
/// XMP modunda (Bölüm 8.2.1) yazılan anahtar kelimeler (Aşama 33): Lightroom'da "neden elendi" görünsün ve süzülebilsin.
/// Uygulamanın kelimeleri <see cref="Prefix"/> ile başlar; kullanıcının kendi kelimelerine dokunulmaz.
/// </summary>
public static class CullKeywords
{
    public const string Prefix = "Ayıkla: ";

    public const string Rejected = Prefix + "Elendi";

    public const string Recommended = Prefix + "Önerilen";

    public static bool IsOwn(string keyword) => keyword.StartsWith(Prefix, StringComparison.Ordinal);

    /// <returns>Elenen: "Elendi" + sebepler (tekrarsız, verilen sırada); önerilen: "Önerilen"; yıldız / renk: boş.</returns>
    public static IReadOnlyList<string> For(ActionKind kind, IReadOnlyList<CullReason> reasons) => kind switch
    {
        ActionKind.Reject => [Rejected, .. reasons.Distinct().Select(Keyword)],
        ActionKind.Recommend => [Recommended],
        _ => [],
    };

    private static string Keyword(CullReason reason) => Prefix + reason switch
    {
        CullReason.Blurry => "Bulanık",
        CullReason.Dark => "Karanlık",
        CullReason.Bright => "Patlak",
        CullReason.ClosedEyes => "Göz kapalı (olası)",
        CullReason.Similar => "Benzer kare",
        _ => reason.ToString(),
    };
}
