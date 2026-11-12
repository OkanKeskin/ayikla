namespace Ayikla.Core.Files;

public enum PhotoKind
{
    Raw,
    Jpeg,
    RawPlusJpeg,
}

/// <summary>
/// Kullanıcının tek bir fotoğraf olarak gördüğü öğe. RAW + eşlik eden görüntü (JPEG, yoksa HEIF / PNG) çiftinde iki
/// dosya birlikte taşınır; <see cref="JpegPath"/> bu eşlik eden görüntüdür (adı geriye uyum için korunur);
/// analiz ve işlemler ikisine birden uygulanır (Bölüm 7.1).
/// </summary>
public sealed record PhotoItem
{
    public PhotoItem(string? rawPath, string? jpegPath)
    {
        if (rawPath is null && jpegPath is null)
        {
            throw new ArgumentException("Bir fotoğraf öğesi en az bir dosya içermelidir.");
        }

        RawPath = rawPath;
        JpegPath = jpegPath;
    }

    public string? RawPath { get; }

    public string? JpegPath { get; }

    public PhotoKind Kind => (RawPath, JpegPath) switch
    {
        (not null, not null) => PhotoKind.RawPlusJpeg,
        (not null, null) => PhotoKind.Raw,
        _ => PhotoKind.Jpeg,
    };

    public string PrimaryPath => RawPath ?? JpegPath!;

    public string BaseName => Path.GetFileNameWithoutExtension(PrimaryPath);

    public string DirectoryPath => Path.GetDirectoryName(PrimaryPath) ?? string.Empty;

    public IReadOnlyList<string> Files => Kind switch
    {
        PhotoKind.RawPlusJpeg => [RawPath!, JpegPath!],
        _ => [PrimaryPath],
    };

    /// <summary>Örn. "CR2 + JPG", "NEF", "JPEG".</summary>
    public string FormatLabel => string.Join(" + ", Files.Select(ExtensionLabel));

    private static string ExtensionLabel(string path) => Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
}
