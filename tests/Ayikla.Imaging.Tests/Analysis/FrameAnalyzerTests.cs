using Ayikla.Core;
using Ayikla.Core.Imaging;
using Ayikla.Imaging.Analysis;
using Ayikla.Imaging.Preview;
using Ayikla.Imaging.Tests.Samples;

namespace Ayikla.Imaging.Tests.Analysis;

public class FrameAnalyzerTests
{
    private readonly FrameAnalyzer _analyzer = FrameAnalyzer.CreateDefault();

    public static TheoryData<string> AllRaw => SampleFiles.AllRaw;

    [SampleTheory]
    [MemberData(nameof(AllRaw))]
    public async Task Analyzes_every_raw_format_at_1024(string file)
    {
        var preview = await new LibRawPreviewExtractor(NullAppLog.Instance).ExtractAsync(SampleFiles.Path(file), CancellationToken.None);

        var result = _analyzer.Analyze(preview, ExifOrientation.Normal);
        var frame = result.Analysis;

        Assert.Equal(Math.Min(1024, preview.LongEdge), Math.Max(frame.Width, frame.Height));
        Assert.Equal(36, frame.Sharpness.CellScores.Count);
        Assert.Equal(frame.Width * frame.Height, frame.Exposure.Histogram.Sum());
        Assert.True(JpegInfo.TryReadSize(result.ThumbnailJpeg, out var w, out var h));
        Assert.Equal(320, Math.Max(w, h));
    }

    [Fact]
    public void Applies_orientation_to_analysis_and_thumbnail()
    {
        var jpeg = TestImages.Jpeg(1600, 1200);
        Assert.True(JpegInfo.TryReadSize(jpeg, out var pw, out var ph));

        var result = _analyzer.Analyze(new PreviewImage(jpeg, pw, ph, PreviewSource.JpegFile), ExifOrientation.Rotate90);

        Assert.Equal((768, 1024), (result.Analysis.Width, result.Analysis.Height));
        Assert.True(JpegInfo.TryReadSize(result.ThumbnailJpeg, out var tw, out var th));
        Assert.Equal((240, 320), (tw, th));
    }

    [Theory]
    [InlineData(4, 4)]
    [InlineData(1, 1)]
    [InlineData(3, 200)]
    public void Tiny_or_extreme_aspect_preview_is_analyzed(int width, int height)
    {
        var jpeg = TestImages.Jpeg(width, height);
        Assert.True(JpegInfo.TryReadSize(jpeg, out var w, out var h));

        var result = _analyzer.Analyze(new PreviewImage(jpeg, w, h, PreviewSource.JpegFile), ExifOrientation.Normal);

        Assert.Equal((width, height), (result.Analysis.Width, result.Analysis.Height));
    }

    [Fact]
    public void Undecodable_preview_throws_preview_extraction_exception()
    {
        var broken = new PreviewImage([0xFF, 0xD8, 0x00], 100, 100, PreviewSource.JpegFile);

        Assert.Throws<PreviewExtractionException>(() => _analyzer.Analyze(broken, ExifOrientation.Normal));
    }
}
