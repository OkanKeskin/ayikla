using Ayikla.Core.Imaging;

namespace Ayikla.Core.Tests.Imaging;

public class PhotoMetadataTests
{
    private static readonly DateTime Shot = new(2017, 1, 26, 9, 36, 26);

    [Theory]
    [InlineData("83", 830)]
    [InlineData("806", 806)]
    [InlineData("5", 500)]
    [InlineData("99", 990)]
    [InlineData(" 45 ", 450)]
    public void Adds_subsecond_digits_as_fraction(string subSec, int expectedMs)
    {
        Assert.Equal(Shot.AddMilliseconds(expectedMs), PhotoMetadata.CombineCaptureTime(Shot, subSec));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ab")]
    public void Ignores_missing_or_invalid_subseconds(string? subSec)
    {
        Assert.Equal(Shot, PhotoMetadata.CombineCaptureTime(Shot, subSec));
    }

    [Fact]
    public void Returns_null_without_capture_time()
    {
        Assert.Null(PhotoMetadata.CombineCaptureTime(null, "83"));
    }

    [Fact]
    public void Empty_has_normal_orientation_and_no_values()
    {
        var empty = PhotoMetadata.Empty;

        Assert.Equal(ExifOrientation.Normal, empty.Orientation);
        Assert.Null(empty.CaptureTime);
        Assert.Null(empty.CameraModel);
        Assert.Null(empty.Iso);
    }
}
