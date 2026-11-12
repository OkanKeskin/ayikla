using Ayikla.Core.Analysis;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

public class FindingTextTests
{
    private static Finding Of(CullReason reason, BlurKind? blur = null) => new(reason, 1, -3, 0.9, Confidence.Medium, false, blur, "x");

    [Fact]
    public void Title_names_reason_and_blur_kind()
    {
        Assert.Equal("Bulanık · hareket", FindingText.Title(Of(CullReason.Blurry, BlurKind.Motion)));
        Assert.Equal("Bulanık · odak dışı", FindingText.Title(Of(CullReason.Blurry, BlurKind.Defocus)));
        Assert.Equal("Karanlık", FindingText.Title(Of(CullReason.Dark)));
        Assert.Equal("Patlak", FindingText.Title(Of(CullReason.Bright)));
        Assert.Equal("Göz kapalı (olası)", FindingText.Title(Of(CullReason.ClosedEyes)));
        Assert.Equal("Benzer", FindingText.Title(Of(CullReason.Similar)));
        Assert.Equal("Göz kapalı (olası)", FindingText.GroupTitle(CullReason.ClosedEyes));
        Assert.Equal("Benzer", FindingText.GroupTitle(CullReason.Similar));
    }

    [Fact]
    public void Confidence_labels()
    {
        Assert.Equal("Yüksek güven", FindingText.Confidence(Confidence.High));
        Assert.Equal("Orta güven", FindingText.Confidence(Confidence.Medium));
        Assert.Equal("Düşük güven", FindingText.Confidence(Confidence.Low));
    }

    [Fact]
    public void Group_titles()
    {
        Assert.Equal("Bulanık", FindingText.GroupTitle(CullReason.Blurry));
        Assert.Equal("Karanlık", FindingText.GroupTitle(CullReason.Dark));
        Assert.Equal("Patlak", FindingText.GroupTitle(CullReason.Bright));
    }
}
