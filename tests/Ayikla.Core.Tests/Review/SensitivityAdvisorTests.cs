using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

/// <summary>
/// Aşama 25: kararlarınızdan hassasiyet önerisi. Bir kategorinin önerilerinin çoğunu "Tut" diyorsanız eşik bu çekim için
/// fazla hassastır; bir düzey düşük önerilir. Yalnız sayımdır (eğitilmiş model yok) ve kullanıcı onaylamadan değişmez.
/// </summary>
public class SensitivityAdvisorTests
{
    private static Finding Of(CullReason reason) => new(reason, 1, -3, 0.9, Confidence.Medium, false, null, "test");

    private static (List<Verdict> Verdicts, Dictionary<string, ReviewDecision> Decisions) Shoot(
        CullReason reason, int kept, int rejected, int undecided = 0)
    {
        var verdicts = new List<Verdict>();
        var decisions = new Dictionary<string, ReviewDecision>();
        var i = 0;
        foreach (var (count, decision) in new[] { (kept, ReviewDecision.Keep), (rejected, ReviewDecision.Reject), (undecided, ReviewDecision.None) })
        {
            for (var n = 0; n < count; n++, i++)
            {
                var path = $"IMG_{i:0000}.CR3";
                verdicts.Add(new Verdict(path, 0, [Of(reason)]));
                decisions[path] = decision;
            }
        }

        return (verdicts, decisions);
    }

    private static SensitivitySuggestion? Suggest(
        (List<Verdict> Verdicts, Dictionary<string, ReviewDecision> Decisions) shoot, CullSettings? settings = null, params CullReason[] dismissed) =>
        SensitivityAdvisor.Suggest(
            shoot.Verdicts,
            p => shoot.Decisions.GetValueOrDefault(p),
            settings ?? CullSettings.Default,
            dismissed.ToHashSet());

    [Fact]
    public void Mostly_kept_blur_suggestions_suggest_one_level_lower()
    {
        var suggestion = Suggest(Shoot(CullReason.Blurry, kept: 7, rejected: 2, undecided: 5));

        Assert.Equal(new SensitivitySuggestion(CullReason.Blurry, Sensitivity.Medium, Sensitivity.Low, 7, 9), suggestion);
        Assert.Equal(
            "Bulanık önerilerinin 7 / 9'unu tuttunuz. Bu çekim için bulanık hassasiyeti Düşük'e alınsın mı?",
            suggestion!.Text);
    }

    [Fact]
    public void Too_few_decisions_suggest_nothing()
    {
        Assert.Null(Suggest(Shoot(CullReason.Blurry, kept: 7, rejected: 0)));
    }

    [Fact]
    public void Agreeing_with_the_suggestions_suggests_nothing()
    {
        Assert.Null(Suggest(Shoot(CullReason.Dark, kept: 4, rejected: 8)));
    }

    [Fact]
    public void Already_low_or_disabled_category_is_not_lowered()
    {
        var low = CullSettings.Default with { Bright = new CategorySettings(true, Sensitivity.Low) };
        var off = CullSettings.Default with { Bright = new CategorySettings(false, Sensitivity.Medium) };

        Assert.Null(Suggest(Shoot(CullReason.Bright, kept: 9, rejected: 1), low));
        Assert.Null(Suggest(Shoot(CullReason.Bright, kept: 9, rejected: 1), off));
    }

    [Fact]
    public void High_steps_down_to_medium()
    {
        var high = CullSettings.Default with { ClosedEyes = new CategorySettings(true, Sensitivity.High) };

        var suggestion = Suggest(Shoot(CullReason.ClosedEyes, kept: 8, rejected: 0), high);

        Assert.Equal(Sensitivity.Medium, suggestion!.To);
        Assert.Equal("Göz kapalı (olası) önerilerinin 8 / 8'ini tuttunuz. Bu çekim için göz kapalı (olası) hassasiyeti Orta'ya alınsın mı?", suggestion.Text);
    }

    [Fact]
    public void Dismissed_category_is_not_suggested_again()
    {
        Assert.Null(Suggest(Shoot(CullReason.Blurry, kept: 9, rejected: 1), null, CullReason.Blurry));
    }

    [Fact]
    public void Similar_frames_are_never_suggested()
    {
        // Benzer kare zaten varsayılan kapalı ve "tut" seriden birden çok kare tutmak demek; eşik meselesi değil.
        Assert.Null(Suggest(Shoot(CullReason.Similar, kept: 20, rejected: 0)));
    }
}
