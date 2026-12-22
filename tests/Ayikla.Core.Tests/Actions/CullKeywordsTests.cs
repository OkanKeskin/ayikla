using Ayikla.Core.Actions;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Actions;

/// <summary>Aşama 33: eleme sebepleri XMP anahtar kelimesi olarak.</summary>
public class CullKeywordsTests
{
    [Fact]
    public void Reject_lists_every_reason_once()
    {
        Assert.Equal(
            ["Ayıkla: Elendi", "Ayıkla: Bulanık", "Ayıkla: Göz kapalı (olası)", "Ayıkla: Benzer kare"],
            CullKeywords.For(ActionKind.Reject, [CullReason.Blurry, CullReason.ClosedEyes, CullReason.Similar, CullReason.Blurry]));
        Assert.Equal(["Ayıkla: Elendi", "Ayıkla: Karanlık", "Ayıkla: Patlak"], CullKeywords.For(ActionKind.Reject, [CullReason.Dark, CullReason.Bright]));
    }

    [Fact]
    public void Manual_reject_and_recommend()
    {
        Assert.Equal(["Ayıkla: Elendi"], CullKeywords.For(ActionKind.Reject, []));
        Assert.Equal(["Ayıkla: Önerilen"], CullKeywords.For(ActionKind.Recommend, []));
        Assert.Empty(CullKeywords.For(ActionKind.Mark, []));
    }

    [Theory]
    [InlineData("Ayıkla: Bulanık", true)]
    [InlineData("Ayıkla: Önerilen", true)]
    [InlineData("ayıkla: bulanık", false)]
    [InlineData("düğün", false)]
    [InlineData("Ayıkla", false)]
    public void Own_keywords_are_recognised_by_prefix(string keyword, bool own) =>
        Assert.Equal(own, CullKeywords.IsOwn(keyword));

    [Fact]
    public void Prefix_is_stored_data_and_never_changes()
    {
        // Aşama 33 incelemesi: önceki sürümlerin yazdığı kelimeler önekten tanınır; önek arayüz diliyle değişmez.
        Assert.Equal("Ayıkla: ", CullKeywords.Prefix);
        Assert.True(CullKeywords.IsRecommended("Ayıkla: Önerilen"));
        Assert.False(CullKeywords.IsRecommended("Ayıkla: Elendi"));
    }

    [Fact]
    public void Every_reason_has_a_written_keyword()
    {
        // Yeni bir sebep eklenip kelimesi unutulursa dosyalara enum adı yazılırdı.
        Assert.All(Enum.GetValues<CullReason>(), r => Assert.NotEqual(CullKeywords.Prefix + r, CullKeywords.For(ActionKind.Reject, [r])[1]));
    }
}
