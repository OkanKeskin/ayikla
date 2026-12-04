using Ayikla.Core.Localization;
namespace Ayikla.Core.Review;

/// <summary>Bir kategorinin hassasiyetini bir düzey düşürme önerisi (Aşama 25).</summary>
/// <param name="Kept">Bu kategorinin önerilerinden "Tut" denenlerin sayısı.</param>
/// <param name="Decided">Bu kategorinin önerilerinden karar verilenlerin (Tut + Ele) sayısı.</param>
public sealed record SensitivitySuggestion(CullReason Category, Sensitivity From, Sensitivity To, int Kept, int Decided)
{
    /// <summary>
    /// "Karar verdiğiniz 9 bulanık öneriden 7'sini tuttunuz. Bulanık hassasiyeti Düşük'e alınsın mı? Ayar kaydedilir, sonraki
    /// çekimlerde de geçerli olur." Kaydırıcı kalıcı ayardır (son inceleme: "bu çekim için" yanıltıcıydı).
    /// </summary>
    public string Text
    {
        get
        {
            var name = Category switch
            {
                CullReason.Blurry => L.T("bulanık", "blurry"),
                CullReason.Dark => L.T("karanlık", "dark"),
                CullReason.Bright => L.T("patlak", "overexposed"),
                _ => L.T("göz kapalı", "eyes closed"), // ayarlardaki ad
            };
            var title = char.ToUpper(name[0], L.Culture) + name[1..];
            return L.T(
                $"Karar verdiğiniz {Decided} {name} öneriden {TurkishText.PossessiveAccusative(Kept)} tuttunuz. "
                + $"{title} hassasiyeti {Level(To)} alınsın mı? Ayar kaydedilir, sonraki çekimlerde de geçerli olur.",
                $"Of the {Decided} {name} suggestions you decided on, you kept {Kept}. "
                + $"Lower {title} sensitivity to {Level(To)}? The setting is saved and applies to future shoots too.");
        }
    }

    private static string Level(Sensitivity sensitivity) => sensitivity switch
    {
        Sensitivity.Low => L.T("Düşük'e", "Low"),
        Sensitivity.Medium => L.T("Orta'ya", "Medium"),
        _ => L.T("Yüksek'e", "High"),
    };
}

/// <summary>
/// Kararlarınızdan hassasiyet önerisi (Aşama 25, öneri sırası madde 6). Bir kategorinin önerilerinin çoğunu "Tut" diyorsanız
/// eşik bu çekim için fazla hassastır. Yalnız sayımdır: eğitilmiş model, öğrenilen ağırlık yoktur (kural 1); ayar kullanıcı
/// onaylamadan değişmez (kural 5).
/// </summary>
public static class SensitivityAdvisor
{
    /// <summary>Bundan az karar verilmiş kategoride öneri yapılmaz (birkaç tesadüfi "Tut" ayarı oynatmasın).</summary>
    public const int MinDecisions = 8;

    /// <summary>Karar verilen önerilerin en az bu oranı "Tut" ise bir düzey düşük önerilir.</summary>
    public const double KeptShare = 0.7;

    private static readonly CullReason[] Categories = [CullReason.Blurry, CullReason.Dark, CullReason.Bright, CullReason.ClosedEyes];

    /// <summary>
    /// En çok "Tut" denen uygun kategori için öneri; yoksa null. Yalnız tek sebebi o kategori olan kareler sayılır (benzer kare
    /// işareti hariç): bulanık + göz kapalı kare hangi sebeple tutulduğunu söylemez (son inceleme).
    /// </summary>
    /// <param name="decisionOf">Karenin o sebep için kararı (<see cref="ReviewSession.DecisionFor"/>).</param>
    /// <param name="dismissed">Kullanıcının bu çekimde kapattığı öneriler: yeniden sorulmaz.</param>
    public static SensitivitySuggestion? Suggest(
        IReadOnlyList<Verdict> verdicts, Func<string, CullReason, ReviewDecision> decisionOf, CullSettings settings, IReadOnlySet<CullReason> dismissed)
    {
        ArgumentNullException.ThrowIfNull(verdicts);
        ArgumentNullException.ThrowIfNull(decisionOf);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(dismissed);

        SensitivitySuggestion? best = null;
        foreach (var category in Categories)
        {
            var current = Of(settings, category);
            if (dismissed.Contains(category) || !current.Enabled || current.Sensitivity == Sensitivity.Low)
            {
                continue;
            }

            var (kept, decided) = (0, 0);
            foreach (var verdict in verdicts.Where(v => v.Findings.All(f => f.Reason == category || f.Reason == CullReason.Similar)
                && v.Findings.Any(f => f.Reason == category)))
            {
                switch (decisionOf(verdict.Path, category))
                {
                    case ReviewDecision.Keep:
                        kept++;
                        decided++;
                        break;
                    case ReviewDecision.Reject:
                        decided++;
                        break;
                }
            }

            if (decided < MinDecisions || kept < KeptShare * decided)
            {
                continue;
            }

            var suggestion = new SensitivitySuggestion(category, current.Sensitivity, current.Sensitivity - 1, kept, decided);
            if (best is null || (double)kept / decided > (double)best.Kept / best.Decided)
            {
                best = suggestion;
            }
        }

        return best;
    }

    private static CategorySettings Of(CullSettings settings, CullReason category) => category switch
    {
        CullReason.Blurry => settings.Blurry,
        CullReason.Dark => settings.Dark,
        CullReason.Bright => settings.Bright,
        _ => settings.ClosedEyes,
    };
}
