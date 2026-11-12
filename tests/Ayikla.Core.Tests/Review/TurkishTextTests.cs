using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

public class TurkishTextTests
{
    [Theory]
    [InlineData(94, "%94'ünden")]
    [InlineData(96, "%96'sından")]
    [InlineData(99, "%99'undan")]
    [InlineData(100, "%100'ünden")]
    [InlineData(0, "%0'ından")]
    [InlineData(10, "%10'undan")]
    [InlineData(40, "%40'ından")]
    [InlineData(50, "%50'sinden")]
    [InlineData(63, "%63'ünden")]
    [InlineData(70, "%70'inden")]
    [InlineData(72, "%72'sinden")]
    [InlineData(81, "%81'inden")]
    [InlineData(85, "%85'inden")]
    public void PercentAblative_follows_vowel_harmony(int percent, string expected)
    {
        Assert.Equal(expected, TurkishText.PercentAblative(percent));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void PercentAblative_rejects_out_of_range(int percent)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TurkishText.PercentAblative(percent));
    }
}
