using Ayikla.Core.Imaging;
using Ayikla.Imaging.Preview;
using OpenCvSharp;
using static Ayikla.Imaging.Tests.TestImages;

namespace Ayikla.Imaging.Tests.Preview;

public class ThumbnailRendererTests
{
    private readonly ThumbnailRenderer _renderer = new();

    private static PreviewImage Preview(byte[] jpeg)
    {
        Assert.True(JpegInfo.TryReadSize(jpeg, out var w, out var h));
        return new PreviewImage(jpeg, w, h, PreviewSource.JpegFile);
    }

    private static Mat Decode(byte[] jpeg) => Cv2.ImDecode(jpeg, ImreadModes.Color);

    [Fact]
    public void Scales_long_edge_to_requested_size()
    {
        using var thumb = Decode(_renderer.Render(Preview(Jpeg(4000, 3000)), ExifOrientation.Normal, 320));

        Assert.Equal((320, 240), (thumb.Width, thumb.Height));
    }

    [Fact]
    public void Never_upscales()
    {
        using var thumb = Decode(_renderer.Render(Preview(Jpeg(200, 150)), ExifOrientation.Normal, 320));

        Assert.Equal((200, 150), (thumb.Width, thumb.Height));
    }

    [Theory]
    [InlineData(ExifOrientation.Normal, 320, 240, Corner.TopLeft)]
    [InlineData(ExifOrientation.FlipHorizontal, 320, 240, Corner.TopRight)]
    [InlineData(ExifOrientation.Rotate180, 320, 240, Corner.BottomRight)]
    [InlineData(ExifOrientation.FlipVertical, 320, 240, Corner.BottomLeft)]
    [InlineData(ExifOrientation.Transpose, 240, 320, Corner.TopLeft)]
    [InlineData(ExifOrientation.Rotate90, 240, 320, Corner.TopRight)]
    [InlineData(ExifOrientation.Transverse, 240, 320, Corner.BottomRight)]
    [InlineData(ExifOrientation.Rotate270, 240, 320, Corner.BottomLeft)]
    public void Applies_orientation(ExifOrientation orientation, int width, int height, Corner markerCorner)
    {
        using var thumb = Decode(_renderer.Render(Preview(Jpeg(400, 300)), orientation, 320));

        Assert.Equal((width, height), (thumb.Width, thumb.Height));
        Assert.True(CornerIsMarker(thumb, markerCorner), $"{orientation}: işaret {markerCorner} köşesinde değil");
    }

    [Fact]
    public void Does_not_apply_embedded_exif_orientation_twice()
    {
        // JPEG'in içinde de Rotate90 var; OpenCV bunu kendiliğinden uygularsa görüntü iki kez döner.
        var jpeg = Jpeg(400, 300, ExifOrientation.Rotate90);

        using var thumb = Decode(_renderer.Render(Preview(jpeg), ExifOrientation.Rotate90, 320));

        Assert.Equal((240, 320), (thumb.Width, thumb.Height));
        Assert.True(CornerIsMarker(thumb, Corner.TopRight));
    }

    [Fact]
    public void Uses_reduced_decoding_for_large_previews()
    {
        // 6000 px önizleme 1/8 ölçekte çözülse bile 320 px'e yeter; sonuç yine 320 px olmalı.
        using var thumb = Decode(_renderer.Render(Preview(Jpeg(6000, 4000)), ExifOrientation.Normal, 320));

        Assert.Equal((320, 213), (thumb.Width, thumb.Height));
        Assert.True(CornerIsMarker(thumb, Corner.TopLeft));
    }

    [Fact]
    public void Output_is_jpeg()
    {
        var bytes = _renderer.Render(Preview(Jpeg(400, 300)), ExifOrientation.Normal, 320);

        Assert.Equal(0xFF, bytes[0]);
        Assert.Equal(0xD8, bytes[1]);
    }

    [Fact]
    public void Throws_preview_extraction_exception_for_undecodable_data()
    {
        var broken = new PreviewImage([0xFF, 0xD8, 0x00, 0x01], 100, 100, PreviewSource.JpegFile);

        Assert.Throws<PreviewExtractionException>(() => _renderer.Render(broken, ExifOrientation.Normal, 320));
    }
}
