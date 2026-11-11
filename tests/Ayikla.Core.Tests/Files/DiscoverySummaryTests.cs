using Ayikla.Core.Files;

namespace Ayikla.Core.Tests.Files;

public class DiscoverySummaryTests
{
    private static PhotoItem Jpeg(int i) => new(null, $@"C:\a\IMG_{i:0000}.JPG");

    private static PhotoItem Pair(int i) => new($@"C:\a\IMG_{i:0000}.CR2", $@"C:\a\IMG_{i:0000}.JPG");

    [Fact]
    public void Lists_photos_pairs_and_skipped_files()
    {
        var result = new DiscoveryResult([Pair(1), Pair(2), Jpeg(3), Jpeg(4), Jpeg(5)], SkippedFileCount: 1, MissingPaths: []);

        Assert.Equal("5 fotoğraf · 2 RAW+JPEG çifti · 1 desteklenmeyen dosya atlandı", DiscoverySummary.Format(result));
    }

    [Fact]
    public void Omits_zero_parts()
    {
        var result = new DiscoveryResult([Jpeg(1), Jpeg(2), Jpeg(3)], 0, []);

        Assert.Equal("3 fotoğraf", DiscoverySummary.Format(result));
    }

    [Fact]
    public void Uses_turkish_thousands_separator()
    {
        var items = Enumerable.Range(1, 1200).Select(Jpeg).ToList();

        Assert.Equal("1.200 fotoğraf", DiscoverySummary.Format(new DiscoveryResult(items, 0, [])));
    }

    [Fact]
    public void Explains_when_nothing_was_found()
    {
        var result = new DiscoveryResult([], SkippedFileCount: 3, MissingPaths: [@"C:\yok"]);

        Assert.Equal(
            "Desteklenen fotoğraf bulunamadı · 3 desteklenmeyen dosya atlandı · 1 yol bulunamadı",
            DiscoverySummary.Format(result));
    }
}
