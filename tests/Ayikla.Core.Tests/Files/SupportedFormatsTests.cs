using Ayikla.Core.Files;

namespace Ayikla.Core.Tests.Files;

public class SupportedFormatsTests
{
    [Theory]
    [InlineData("a.cr2"), InlineData("a.CR3"), InlineData("a.nef"), InlineData("a.ARW"), InlineData("a.raf"),
     InlineData("a.ORF"), InlineData("a.rw2"), InlineData("a.DNG"), InlineData("a.Pef")]
    public void Recognizes_all_raw_extensions_in_any_case(string path)
    {
        Assert.True(SupportedFormats.IsRaw(path));
        Assert.False(SupportedFormats.IsJpeg(path));
        Assert.True(SupportedFormats.IsSupported(path));
    }

    [Theory]
    [InlineData("a.jpg"), InlineData("a.JPEG"), InlineData("a.Jpg")]
    public void Recognizes_jpeg_extensions_in_any_case(string path)
    {
        Assert.True(SupportedFormats.IsJpeg(path));
        Assert.False(SupportedFormats.IsRaw(path));
    }

    [Theory]
    [InlineData("a.heic"), InlineData("a.tif"), InlineData("README"), InlineData("a.mp4")]
    public void Rejects_other_files(string path)
    {
        Assert.False(SupportedFormats.IsSupported(path));
    }

    [Fact]
    public void Exposes_exactly_nine_raw_and_two_jpeg_extensions()
    {
        Assert.Equal(9, SupportedFormats.RawExtensions.Count);
        Assert.Equal(2, SupportedFormats.JpegExtensions.Count);
    }
}
