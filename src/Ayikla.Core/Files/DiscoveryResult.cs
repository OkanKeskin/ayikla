namespace Ayikla.Core.Files;

/// <summary>Bir sürükle-bırak veya klasör seçimi taramasının sonucu.</summary>
/// <param name="Items">Bulunan fotoğraflar (RAW + JPEG çiftleri tek öğe).</param>
/// <param name="SkippedFileCount">Desteklenmeyen uzantılı dosya sayısı (video, metin vb.; .xmp sayılmaz).</param>
/// <param name="MissingPaths">Bırakılan ama diskte bulunamayan yollar.</param>
public sealed record DiscoveryResult(IReadOnlyList<PhotoItem> Items, int SkippedFileCount, IReadOnlyList<string> MissingPaths)
{
    public static DiscoveryResult Empty { get; } = new([], 0, []);

    public int PairCount => Items.Count(i => i.Kind == PhotoKind.RawPlusJpeg);
}
