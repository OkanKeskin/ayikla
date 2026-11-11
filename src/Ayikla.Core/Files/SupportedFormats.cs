using System.Collections.Frozen;

namespace Ayikla.Core.Files;

/// <summary>Uygulamanın tanıdığı dosya uzantıları. Karşılaştırmalar kültürden bağımsız ve büyük/küçük harf duyarsızdır.</summary>
public static class SupportedFormats
{
    public static IReadOnlySet<string> RawExtensions { get; } = new[]
    {
        ".cr2", ".cr3", ".nef", ".arw", ".raf", ".orf", ".rw2", ".dng", ".pef",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlySet<string> JpegExtensions { get; } = new[]
    {
        ".jpg", ".jpeg",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static bool IsRaw(string path) => RawExtensions.Contains(Path.GetExtension(path));

    public static bool IsJpeg(string path) => JpegExtensions.Contains(Path.GetExtension(path));

    public static bool IsSupported(string path) => IsRaw(path) || IsJpeg(path);
}
