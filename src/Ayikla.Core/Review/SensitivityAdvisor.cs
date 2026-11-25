namespace Ayikla.Core.Review;

/// <summary>Bir kategorinin hassasiyetini bir düzey düşürme önerisi (Aşama 25).</summary>
/// <param name="Kept">Bu kategorinin önerilerinden "Tut" denenlerin sayısı.</param>
/// <param name="Decided">Bu kategorinin önerilerinden karar verilenlerin (Tut + Ele) sayısı.</param>
public sealed record SensitivitySuggestion(CullReason Category, Sensitivity From, Sensitivity To, int Kept, int Decided)
{
    /// <summary>"Bulanık önerilerinin 7 / 9'unu tuttunuz. Bu çekim için bulanık hassasiyeti Düşük'e alınsın mı?"</summary>
    public string Text
    {
        get
        {
            var title = FindingText.GroupTitle(Category);
            var lower = title.ToLower(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"));
            return $"{title} önerilerinin {Kept} / {TurkishText.PossessiveAccusative(Decided)} tuttunuz. "
                + $"Bu çekim için {lower} hassasiyeti {Level(To)} alınsın mı?";
        }
    }

    private static string Level(Sensitivity sensitivity) => sensitivity switch
    {
        Sensitivity.Low => "Düşük'e",
        Sensitivity.Medium => "Orta'ya",
        _ => "Yüksek'e",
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

    /// <summary>En çok "Tut" denen uygun kategori için öneri; yoksa null.</summary>
    /// <param name="dismissed">Kullanıcının bu çekimde kapattığı öneriler: yeniden sorulmaz.</param>
    public static SensitivitySuggestion? Suggest(
        IReadOnlyList<Verdict> verdicts, Func<string, ReviewDecision> decisionOf, CullSettings settings, IReadOnlySet<CullReason> dismissed)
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
            foreach (var verdict in verdicts.Where(v => v.Findings.Any(f => f.Reason == category)))
            {
                switch (decisionOf(verdict.Path))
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
