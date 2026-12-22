using Ayikla.Core.Actions;
using Ayikla.Core.Analysis;
using Ayikla.Core.Files;
using Ayikla.Core.Localization;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Localization;

/// <summary>Aşama 34: çekirdek kütüphane metinlerinin İngilizcesi; Türkçe metinler mevcut testlerde doğrulanır.</summary>
public class EnglishCoreTextTests
{
    private static ActionRequest Reject(params CullReason[] reasons) =>
        new(new PhotoItem($@"C:\shoot\IMG_{Guid.NewGuid():N}.CR3", null), ActionKind.Reject, reasons);

    [Fact]
    public void Confirmation_text_is_english_with_plurals()
    {
        using var _ = L.Use(UiLanguage.English);

        var one = ConfirmationText.Format([Reject(CullReason.Blurry)], ActionMode.MoveToRejectFolder);
        var many = ConfirmationText.Format([Reject(CullReason.Blurry), Reject(CullReason.Dark), Reject(CullReason.Blurry)], ActionMode.MoveToTrash);

        Assert.Equal($"1 photo will be moved to the {AppConstants.RejectFolderName} folder (1 blurry). Continue?", one);
        Assert.Equal("3 photos will be sent to the Recycle Bin (2 blurry, 1 dark). Continue?", many);
    }

    [Fact]
    public void Turkish_confirmation_text_is_unchanged()
    {
        var text = ConfirmationText.Format([Reject(CullReason.Blurry)], ActionMode.MoveToTrash);

        Assert.Equal("1 fotoğraf çöp kutusuna gönderilecek (1 bulanık). Devam edilsin mi?", text);
    }

    [Fact]
    public void Sharpness_explanation_uses_english_percent()
    {
        var start = new DateTime(2026, 6, 13, 14, 0, 0);
        double Sharp(double log) => Math.Exp(log) - 1;
        var set = Enumerable.Range(0, 198)
            .Select(i => new PhotoMetrics($"f{i:D5}.NEF", start.AddSeconds(i), Sharp(Math.Log(500) + (((i % 11) - 5) * 0.1)), BlurKind.Defocus, 120 + (((i % 11) - 5) * 2), 0, 0, ExposureFlag.None))
            .ToList();
        set.Add(new PhotoMetrics("f01002.NEF", start.AddSeconds(1002), Sharp(Math.Log(500) - (4 * 1.4826 * 0.3)), BlurKind.Defocus, 120, 0, 0, ExposureFlag.None));
        var settings = CullSettings.Default with { Blurry = new CategorySettings(true, Sensitivity.High) };

        using var _ = L.Use(UiLanguage.English);
        var finding = new ThresholdEngine().Evaluate(set, settings).Single(v => v.Path == "f01002.NEF").Findings.Single(f => f.Reason == CullReason.Blurry);

        Assert.Equal("Sharpness is lower than 100% of this segment", finding.Explanation);
        Assert.Equal("Blurry · out of focus", FindingText.Title(finding));
        Assert.Equal("High confidence", FindingText.Confidence(Confidence.High));
    }

    [Fact]
    public void Horizon_note_uses_decimal_point()
    {
        using (L.Use(UiLanguage.English))
        {
            Assert.Equal("Horizon tilted 2.3° (right side lower) · can be straightened", HorizonTilt.Describe(2.3));
            Assert.Equal("Horizon tilted 2.3° (left side lower) · can be straightened", HorizonTilt.Describe(-2.3));
        }

        Assert.Equal("Ufuk 2,3° eğik (sağ taraf aşağıda) · düzeltilebilir", HorizonTilt.Describe(2.3));
    }

    [Fact]
    public void Keywords_follow_language_but_keep_the_prefix()
    {
        using (L.Use(UiLanguage.English))
        {
            var keywords = CullKeywords.For(ActionKind.Reject, [CullReason.Blurry, CullReason.Bright, CullReason.ClosedEyes, CullReason.Similar]);

            Assert.Equal(
                ["Ayıkla: Rejected", "Ayıkla: Blurry", "Ayıkla: Overexposed", "Ayıkla: Eyes closed (possible)", "Ayıkla: Similar frame"],
                keywords);
            Assert.Equal(["Ayıkla: Recommended"], CullKeywords.For(ActionKind.Recommend, []));
        }

        Assert.Equal(["Ayıkla: Elendi", "Ayıkla: Bulanık"], CullKeywords.For(ActionKind.Reject, [CullReason.Blurry]));
    }

    [Fact]
    public void IsRecommended_recognises_both_languages()
    {
        Assert.True(CullKeywords.IsRecommended("Ayıkla: Önerilen"));
        Assert.True(CullKeywords.IsRecommended("Ayıkla: Recommended"));
        Assert.False(CullKeywords.IsRecommended("Ayıkla: Rejected"));
    }

    [Fact]
    public void Progress_and_metadata_follow_language()
    {
        using var _ = L.Use(UiLanguage.English);

        var progress = AnalysisProgressFormatter.Format(new AnalysisProgress(642, 1200, 0, 38, TimeSpan.FromSeconds(15)));
        var summary = DiscoverySummary.Format(new DiscoveryResult([new PhotoItem(@"C:\a.CR3", null)], 0, []));

        Assert.Equal("642/1,200 analyzed · 38 photos/s · ~15 s left", progress);
        Assert.StartsWith("1 photo", summary);
    }

    [Fact]
    public void Sensitivity_suggestion_uses_lower_case_category_in_english()
    {
        using (L.Use(UiLanguage.English))
        {
            Assert.Contains("Lower eyes closed sensitivity to Low?", new SensitivitySuggestion(CullReason.ClosedEyes, Sensitivity.Medium, Sensitivity.Low, 7, 9).Text);
        }

        Assert.Contains("Göz kapalı hassasiyeti Düşük'e", new SensitivitySuggestion(CullReason.ClosedEyes, Sensitivity.Medium, Sensitivity.Low, 7, 9).Text);
    }
}
