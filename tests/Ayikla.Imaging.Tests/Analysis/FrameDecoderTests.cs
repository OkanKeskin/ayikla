using Ayikla.Core.Imaging;
using Ayikla.Imaging.Analysis;
using static Ayikla.Imaging.Tests.TestImages;

namespace Ayikla.Imaging.Tests.Analysis;

public class FrameDecoderTests
{
    private static PreviewImage Preview(byte[] jpeg)
    {
        Assert.True(JpegInfo.TryReadSize(jpeg, out var w, out var h));
        return new PreviewImage(jpeg, w, h, PreviewSource.JpegFile);
    }

    [Fact]
    public void Decodes_to_requested_long_edge()
    {
        using var frame = FrameDecoder.Decode(Preview(Jpeg(4000, 3000)), ExifOrientation.Normal, 1024);

        Assert.Equal((1024, 768), (frame.Width, frame.Height));
        Assert.Equal(3, frame.Channels());
    }

    [Fact]
    public void Applies_orientation()
    {
        using var frame = FrameDecoder.Decode(Preview(Jpeg(4000, 3000)), ExifOrientation.Rotate90, 1024);

        Assert.Equal((768, 1024), (frame.Width, frame.Height));
        Assert.True(CornerIsMarker(frame, Corner.TopRight));
    }

    [Theory]
    [InlineData(ExifOrientation.Normal)]
    [InlineData(ExifOrientation.Rotate90)]
    [InlineData(ExifOrientation.Transverse)]
    public void Reduced_decode_resized_matches_the_direct_decode(ExifOrientation orientation)
    {
        // Aşama 23: analiz karesi ve odak ölçüsü tek çözmeyi paylaşır; analiz metrikleri eskisiyle aynı kalmalı.
        var preview = Preview(Jpeg(6240, 4160));

        using var direct = FrameDecoder.Decode(preview, orientation, 1024);
        using var reduced = FrameDecoder.DecodeReduced(preview, orientation, 1024);
        using var shared = FrameDecoder.Resize(reduced, 1024);

        Assert.Equal(1560, Math.Max(reduced.Width, reduced.Height)); // JPEG 1/4 ölçekte çözülür, büyütülmez
        Assert.Equal((direct.Width, direct.Height), (shared.Width, shared.Height));
        using var diff = new OpenCvSharp.Mat();
        OpenCvSharp.Cv2.Absdiff(direct, shared, diff);
        OpenCvSharp.Cv2.MinMaxLoc(diff.Reshape(1), out _, out double max);
        Assert.True(max <= 1, $"en büyük piksel farkı {max}");
    }

    [Fact]
    public void Never_upscales()
    {
        using var frame = FrameDecoder.Decode(Preview(Jpeg(800, 600)), ExifOrientation.Normal, 1024);

        Assert.Equal((800, 600), (frame.Width, frame.Height));
    }

    [Fact]
    public void Throws_preview_extraction_exception_for_undecodable_data()
    {
        var broken = new PreviewImage([0xFF, 0xD8, 0x00, 0x01], 100, 100, PreviewSource.JpegFile);

        Assert.Throws<PreviewExtractionException>(() => FrameDecoder.Decode(broken, ExifOrientation.Normal, 1024));
    }

    [Fact]
    public void Resize_scales_down_only()
    {
        using var frame = FrameDecoder.Decode(Preview(Jpeg(1024, 768)), ExifOrientation.Normal, 1024);
        using var small = FrameDecoder.Resize(frame, 320);
        using var same = FrameDecoder.Resize(frame, 2000);

        Assert.Equal((320, 240), (small.Width, small.Height));
        Assert.Equal((1024, 768), (same.Width, same.Height));
    }

    [Fact]
    public void Encodes_jpeg()
    {
        using var frame = FrameDecoder.Decode(Preview(Jpeg(400, 300)), ExifOrientation.Normal, 1024);

        var jpeg = FrameDecoder.EncodeJpeg(frame, 85);

        Assert.True(JpegInfo.TryReadSize(jpeg, out var w, out var h));
        Assert.Equal((400, 300), (w, h));
    }
}
