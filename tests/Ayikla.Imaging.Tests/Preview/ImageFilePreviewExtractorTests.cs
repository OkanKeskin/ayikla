using Ayikla.Core.Imaging;
using Ayikla.Imaging.Analysis;
using Ayikla.Imaging.Preview;
using Ayikla.Imaging.Tests.Samples;
using OpenCvSharp;

namespace Ayikla.Imaging.Tests.Preview;

public sealed class ImageFilePreviewExtractorTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ayikla-image").FullName;
    private readonly ImageFilePreviewExtractor _extractor = new();

    public void Dispose() => Directory.Delete(_dir, recursive: true); // yalnızca testin geçici klasörü

    private string Png(Mat image, string name = "a.png")
    {
        var path = Path.Combine(_dir, name);
        Cv2.ImWrite(path, image);
        return path;
    }

    [Fact]
    public async Task Png_is_its_own_preview()
    {
        using var image = TestImages.Texture(640, 480);
        var path = Png(image);

        var preview = await _extractor.ExtractAsync(path, CancellationToken.None);

        Assert.Equal(PreviewSource.ImageFile, preview.Source);
        Assert.Equal((640, 480), (preview.Width, preview.Height));
        Assert.False(preview.IsOriented);
        var frame = FrameAnalyzer.CreateDefault().Analyze(preview, ExifOrientation.Normal).Analysis;
        Assert.Equal((640, 480), (frame.Width, frame.Height));
    }

    [Fact]
    public async Task Sixteen_bit_png_with_alpha_is_decoded()
    {
        using var image = new Mat(300, 400, MatType.CV_16UC4, new Scalar(30000, 40000, 50000, 65535));
        var path = Png(image, "derin.png");

        var preview = await _extractor.ExtractAsync(path, CancellationToken.None);
        using var frame = FrameDecoder.Decode(preview, ExifOrientation.Normal, 1024);

        Assert.Equal((400, 300), (frame.Width, frame.Height));
        Assert.Equal(MatType.CV_8UC3, frame.Type());
    }

    [SampleFact]
    public async Task Heic_is_decoded_to_an_oriented_preview()
    {
        var preview = await _extractor.ExtractAsync(SampleFiles.Path("libheif_example.heic"), CancellationToken.None);

        Assert.Equal(PreviewSource.HeifDecoded, preview.Source);
        Assert.True(preview.IsOriented);
        Assert.Equal((1280, 854), (preview.Width, preview.Height));
        using var frame = FrameDecoder.Decode(preview, ExifOrientation.Rotate90, 1024);
        Assert.Equal((1024, 683), (frame.Width, frame.Height)); // HEIF'te yön zaten uygulandı: EXIF yönü yok sayılır
    }

    [Fact]
    public async Task Corrupt_heic_is_a_permanent_failure()
    {
        var path = Path.Combine(_dir, "bozuk.heic");
        await File.WriteAllBytesAsync(path, [0, 0, 0, 24, 0x66, 0x74, 0x79, 0x70, 1, 2, 3, 4, 5, 6, 7, 8]);

        var ex = await Assert.ThrowsAsync<PreviewExtractionException>(() => _extractor.ExtractAsync(path, CancellationToken.None));

        Assert.False(ex.IsTransient);
    }

    [Fact]
    public async Task Missing_file_is_a_transient_failure()
    {
        var ex = await Assert.ThrowsAsync<PreviewExtractionException>(
            () => _extractor.ExtractAsync(Path.Combine(_dir, "yok.png"), CancellationToken.None));

        Assert.True(ex.IsTransient);
    }

    [Fact]
    public async Task Composite_routes_png_and_heif_to_the_image_extractor()
    {
        using var image = TestImages.Texture(320, 240);
        var path = Png(image);
        var composite = new CompositePreviewExtractor(
            new JpegFilePreviewExtractor(), new LibRawPreviewExtractor(Ayikla.Core.NullAppLog.Instance), null, Ayikla.Core.NullAppLog.Instance);

        var preview = await composite.ExtractAsync(path, CancellationToken.None);

        Assert.Equal(PreviewSource.ImageFile, preview.Source);
    }
}
