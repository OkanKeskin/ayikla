using System.Globalization;
using Ayikla.Core.Files;

namespace Ayikla.Core.Tests.Files;

public class PhotoGrouperTests
{
    // Dosyaların diskte var olması gerekmez: gruplama yalnızca yollar üzerinde çalışır.
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ayikla-grouper");

    private static string P(params string[] parts) => Path.Combine([Root, .. parts]);

    [Fact]
    public void Pairs_raw_and_jpeg_with_same_base_name()
    {
        var cr2 = P("a", "IMG_0001.CR2");
        var jpg = P("a", "IMG_0001.JPG");

        var items = PhotoGrouper.Group([jpg, cr2]);

        var item = Assert.Single(items);
        Assert.Equal(PhotoKind.RawPlusJpeg, item.Kind);
        Assert.Equal("CR2 + JPG", item.FormatLabel);
        Assert.Equal([cr2, jpg], item.Files);
        Assert.Equal(cr2, item.PrimaryPath);
        Assert.Equal("IMG_0001", item.BaseName);
        Assert.Equal(P("a"), item.DirectoryPath);
    }

    [Fact]
    public void Pairing_ignores_extension_and_name_case_under_turkish_culture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            // Türkçe kültürde "I".ToLower() == "ı" olduğundan kültüre duyarlı karşılaştırma bu çifti kaçırır.
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");

            var items = PhotoGrouper.Group([P("a", "IMG_0001.CR2"), P("a", "img_0001.jpeg")]);

            var item = Assert.Single(items);
            Assert.Equal(PhotoKind.RawPlusJpeg, item.Kind);
            Assert.Equal("CR2 + JPEG", item.FormatLabel);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void Does_not_pair_across_directories()
    {
        // Canon numaralandırması 100CANON → 101CANON geçişinde aynı dosya adını tekrar üretebilir.
        var items = PhotoGrouper.Group([P("100CANON", "IMG_0001.CR2"), P("101CANON", "IMG_0001.JPG")]);

        Assert.Equal(2, items.Count);
        Assert.Contains(items, i => i.Kind == PhotoKind.Raw);
        Assert.Contains(items, i => i.Kind == PhotoKind.Jpeg);
    }

    [Fact]
    public void Ignores_unsupported_extensions()
    {
        var items = PhotoGrouper.Group([P("a", "clip.MP4"), P("a", "notes.txt"), P("a", "IMG_1.nef")]);

        var item = Assert.Single(items);
        Assert.Equal("NEF", item.FormatLabel);
    }

    [Fact]
    public void Deduplicates_same_path_given_twice()
    {
        var path = P("a", "IMG_0001.CR2");

        var items = PhotoGrouper.Group([path, path, P("A", "img_0001.cr2")]);

        Assert.Single(items);
    }

    [Fact]
    public void Extra_files_with_same_base_name_become_separate_items()
    {
        var cr2 = P("a", "X.CR2");
        var dng = P("a", "X.DNG");
        var jpg = P("a", "X.JPG");

        var items = PhotoGrouper.Group([dng, jpg, cr2]);

        Assert.Equal(2, items.Count);
        var pair = Assert.Single(items, i => i.Kind == PhotoKind.RawPlusJpeg);
        Assert.Equal([cr2, jpg], pair.Files);
        var single = Assert.Single(items, i => i.Kind == PhotoKind.Raw);
        Assert.Equal(dng, single.PrimaryPath);
    }

    [Fact]
    public void Orders_by_directory_then_base_name()
    {
        var items = PhotoGrouper.Group([
            P("b", "IMG_0001.JPG"),
            P("a", "IMG_0002.CR2"),
            P("a", "img_0001.CR2"),
        ]);

        Assert.Equal(
            [P("a", "img_0001.CR2"), P("a", "IMG_0002.CR2"), P("b", "IMG_0001.JPG")],
            items.Select(i => i.PrimaryPath));
    }

    [Fact]
    public void PhotoItem_requires_at_least_one_file()
    {
        Assert.Throws<ArgumentException>(() => new PhotoItem(null, null));
    }

    [Fact]
    public void Pairs_raw_with_heif_companion()
    {
        var cr3 = P("a", "IMG_1.CR3");
        var hif = P("a", "IMG_1.HIF");

        var item = Assert.Single(PhotoGrouper.Group([hif, cr3]));

        Assert.Equal(PhotoKind.RawPlusJpeg, item.Kind);
        Assert.Equal("CR3 + HIF", item.FormatLabel);
        Assert.Equal([cr3, hif], item.Files);
    }

    [Fact]
    public void Prefers_jpeg_companion_over_heif_and_keeps_the_rest()
    {
        var nef = P("a", "IMG_2.NEF");
        var jpg = P("a", "IMG_2.JPG");
        var heic = P("a", "IMG_2.HEIC");

        var items = PhotoGrouper.Group([heic, nef, jpg]);

        Assert.Equal(2, items.Count);
        Assert.Contains(items, i => i.RawPath == nef && i.JpegPath == jpg);
        Assert.Contains(items, i => i.RawPath is null && i.JpegPath == heic);
    }

    [Fact]
    public void Png_and_heif_alone_are_items()
    {
        var items = PhotoGrouper.Group([P("a", "ekran.png"), P("a", "telefon.heic")]);

        Assert.Equal(["HEIC", "PNG"], items.Select(i => i.FormatLabel).Order(StringComparer.Ordinal));
    }
}
