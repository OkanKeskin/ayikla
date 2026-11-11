namespace Ayikla.Core.Imaging;

/// <summary>JPEG başlığından görüntüyü çözmeden boyut okur.</summary>
public static class JpegInfo
{
    public static bool TryReadSize(ReadOnlySpan<byte> jpeg, out int width, out int height)
    {
        width = 0;
        height = 0;

        if (jpeg.Length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8)
        {
            return false;
        }

        var position = 2;
        while (position + 4 <= jpeg.Length)
        {
            if (jpeg[position] != 0xFF)
            {
                return false;
            }

            var marker = jpeg[position + 1];
            if (marker == 0xFF)
            {
                position++; // dolgu baytı
                continue;
            }

            if (marker is 0xD8 or 0x01 || marker is >= 0xD0 and <= 0xD7)
            {
                position += 2; // uzunluk alanı olmayan işaretler
                continue;
            }

            var length = (jpeg[position + 2] << 8) | jpeg[position + 3];
            if (length < 2)
            {
                return false;
            }

            if (IsStartOfFrame(marker))
            {
                if (length < 7 || position + 2 + length > jpeg.Length)
                {
                    return false; // segment kesik
                }

                height = (jpeg[position + 5] << 8) | jpeg[position + 6];
                width = (jpeg[position + 7] << 8) | jpeg[position + 8];
                return width > 0 && height > 0;
            }

            if (marker is 0xDA or 0xD9)
            {
                return false; // görüntü verisine ulaşıldı, SOF yok
            }

            position += 2 + length;
        }

        return false;
    }

    /// <summary>SOF0–SOF15; 0xC4 (DHT), 0xC8 (JPG) ve 0xCC (DAC) çerçeve başlığı değildir.</summary>
    private static bool IsStartOfFrame(byte marker) =>
        marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC;
}
