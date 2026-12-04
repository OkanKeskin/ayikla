using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

/// <summary>Aşama 32: eğik ufuk notu; eleme sebebi değil, yalnız "düzeltilebilir" bilgisi.</summary>
public class HorizonTiltTests
{
    [Theory]
    [InlineData(2.34, "Ufuk 2,3° eğik (sağ taraf aşağıda) · düzeltilebilir")]
    [InlineData(-4.0, "Ufuk 4,0° eğik (sol taraf aşağıda) · düzeltilebilir")]
    [InlineData(1.0, "Ufuk 1,0° eğik (sağ taraf aşağıda) · düzeltilebilir")]
    [InlineData(-10.0, "Ufuk 10,0° eğik (sol taraf aşağıda) · düzeltilebilir")]
    public void Noticeable_tilt_is_described(double angle, string expected)
    {
        Assert.True(HorizonTilt.IsTilted(angle));
        Assert.Equal(expected, HorizonTilt.Describe(angle));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.9)]
    [InlineData(-0.6)]
    [InlineData(10.5)]
    [InlineData(-25.0)]
    [InlineData(null)]
    public void Level_unmeasured_or_deliberate_angle_has_no_note(double? angle)
    {
        Assert.False(HorizonTilt.IsTilted(angle));
        Assert.Null(HorizonTilt.Describe(angle));
    }
}
