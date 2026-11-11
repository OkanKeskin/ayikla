using Ayikla.Core.Imaging;

namespace Ayikla.Core.Tests.Imaging;

public class JpegInfoTests
{
    /// <summary>SOI + APP0 (JFIF) + SOFn başlığı; görüntü verisi gerekmez.</summary>
    private static byte[] Header(byte sofMarker, int width, int height)
    {
        byte[] app0 = [0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00];
        byte[] sof =
        [
            0xFF, sofMarker, 0x00, 0x11, 0x08,
            (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width,
            0x03, 0x01, 0x22, 0x00, 0x02, 0x11, 0x01, 0x03, 0x11, 0x01,
        ];
        return [0xFF, 0xD8, .. app0, .. sof];
    }

    [Fact]
    public void Reads_baseline_size()
    {
        Assert.True(JpegInfo.TryReadSize(Header(0xC0, 1920, 1080), out var w, out var h));
        Assert.Equal((1920, 1080), (w, h));
    }

    [Fact]
    public void Reads_progressive_size()
    {
        Assert.True(JpegInfo.TryReadSize(Header(0xC2, 6048, 4024), out var w, out var h));
        Assert.Equal((6048, 4024), (w, h));
    }

    [Fact]
    public void Skips_huffman_table_marker_that_looks_like_sof()
    {
        // 0xC4 (DHT) bir SOF değildir; boyut onun içinden okunmamalı.
        byte[] dht = [0xFF, 0xC4, 0x00, 0x07, 0x00, 0x00, 0x00, 0x00, 0x00];
        byte[] data = [.. Header(0xC0, 800, 600)[..2], .. dht, .. Header(0xC0, 800, 600)[2..]];

        Assert.True(JpegInfo.TryReadSize(data, out var w, out var h));
        Assert.Equal((800, 600), (w, h));
    }

    [Fact]
    public void Rejects_data_without_soi()
    {
        Assert.False(JpegInfo.TryReadSize([0x00, 0x01, 0x02, 0x03], out _, out _));
    }

    [Fact]
    public void Rejects_truncated_header_without_throwing()
    {
        var header = Header(0xC0, 1920, 1080);

        for (var length = 0; length < header.Length; length++)
        {
            Assert.False(JpegInfo.TryReadSize(header.AsSpan(0, length), out _, out _));
        }
    }
}
