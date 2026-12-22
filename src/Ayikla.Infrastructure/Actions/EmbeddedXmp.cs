using System.Buffers.Binary;
using System.Text;

namespace Ayikla.Infrastructure.Actions;

/// <summary>
/// JPEG'in içindeki XMP paketi (Aşama 37): Lightroom JPEG'in puanını buraya yazar, fotoğraf makineleri de. Dosya yalnız okunur;
/// görüntü çözülmez, görüntü verisine (SOS) kadar olan başlık bölümleri gezilir.
/// </summary>
internal static class EmbeddedXmp
{
    private static ReadOnlySpan<byte> Signature => "http://ns.adobe.com/xap/1.0/\0"u8;

    /// <returns>XMP metni; paket yoksa ya da dosya JPEG değilse null.</returns>
    /// <exception cref="IOException">Dosya okunamadı.</exception>
    public static string? Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096);
        Span<byte> head = stackalloc byte[2];
        if (stream.ReadAtLeast(head, 2, throwOnEndOfStream: false) < 2 || head[0] != 0xFF || head[1] != 0xD8)
        {
            return null;
        }

        while (NextMarker(stream) is { } marker and not (0xDA or 0xD9))
        {
            if (marker is 0x01 or (>= 0xD0 and <= 0xD7))
            {
                continue; // uzunluğu olmayan işaretler
            }

            if (stream.ReadAtLeast(head, 2, throwOnEndOfStream: false) < 2)
            {
                return null;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(head) - 2;
            if (length < 0)
            {
                return null;
            }

            if (marker != 0xE1 || length <= Signature.Length)
            {
                stream.Seek(length, SeekOrigin.Current);
                continue;
            }

            var body = new byte[length];
            if (stream.ReadAtLeast(body, length, throwOnEndOfStream: false) < length)
            {
                return null;
            }

            if (body.AsSpan().StartsWith(Signature))
            {
                return Encoding.UTF8.GetString(body.AsSpan(Signature.Length)).TrimEnd('\0');
            }
        }

        return null;
    }

    /// <summary>Sıradaki bölüm işareti; aradaki 0xFF dolguları atlanır. Dosya bitti ya da yapı bozuksa null.</summary>
    private static int? NextMarker(FileStream stream)
    {
        if (stream.ReadByte() != 0xFF)
        {
            return null;
        }

        int marker;
        do
        {
            marker = stream.ReadByte();
        }
        while (marker == 0xFF);

        return marker > 0 ? marker : null;
    }
}
