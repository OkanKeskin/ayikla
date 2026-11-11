using Ayikla.Core.Imaging;

namespace Ayikla.Core.Tests.Imaging;

public class PhotoMetadataFormatterTests
{
    private static PhotoMetadata Meta(double? exposure = null, double? fNumber = null, int? iso = null, double? focal = null) =>
        PhotoMetadata.Empty with { ExposureSeconds = exposure, FNumber = fNumber, Iso = iso, FocalLengthMm = focal };

    [Fact]
    public void Formats_all_values_in_turkish()
    {
        Assert.Equal("1/5000 sn · f/2,8 · ISO 100 · 40 mm", PhotoMetadataFormatter.Format(Meta(1.0 / 5000, 2.8, 100, 40)));
    }

    [Theory]
    [InlineData(0.25, "1/4 sn")]
    [InlineData(1.0 / 3, "1/3 sn")]
    [InlineData(1.0, "1 sn")]
    [InlineData(2.5, "2,5 sn")]
    [InlineData(30.0, "30 sn")]
    public void Formats_shutter_speed(double seconds, string expected)
    {
        Assert.Equal(expected, PhotoMetadataFormatter.Format(Meta(exposure: seconds)));
    }

    [Fact]
    public void Formats_fractional_focal_length()
    {
        Assert.Equal("f/11 · 5,6 mm", PhotoMetadataFormatter.Format(Meta(fNumber: 11, focal: 5.6)));
    }

    [Fact]
    public void Skips_missing_values()
    {
        Assert.Equal("ISO 400", PhotoMetadataFormatter.Format(Meta(iso: 400)));
        Assert.Equal(string.Empty, PhotoMetadataFormatter.Format(PhotoMetadata.Empty));
    }
}
