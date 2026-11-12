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

    /// <summary>HEIF: iPhone (.heic) ve Canon / Sony / Fuji gövdelerinin HEIF çıktısı (.heif, .hif).</summary>
    public static IReadOnlySet<string> HeifExtensions { get; } = new[]
    {
        ".heic", ".heif", ".hif",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlySet<string> PngExtensions { get; } = new[]
    {
        ".png",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static bool IsRaw(string path) => RawExtensions.Contains(Path.GetExtension(path));

    public static bool IsJpeg(string path) => JpegExtensions.Contains(Path.GetExtension(path));

    public static bool IsHeif(string path) => HeifExtensions.Contains(Path.GetExtension(path));

    public static bool IsPng(string path) => PngExtensions.Contains(Path.GetExtension(path));

    /// <summary>RAW olmayan görüntü: JPEG, HEIF veya PNG. RAW ile aynı adlıysa ona eşlik eder.</summary>
    public static bool IsImage(string path) => IsJpeg(path) || IsHeif(path) || IsPng(path);

    public static bool IsSupported(string path) => IsRaw(path) || IsImage(path);

    /// <summary>Eşlik eden görüntü önceliği: JPEG, sonra HEIF, sonra PNG.</summary>
    public static int CompanionRank(string path) => IsJpeg(path) ? 0 : IsHeif(path) ? 1 : 2;
}
