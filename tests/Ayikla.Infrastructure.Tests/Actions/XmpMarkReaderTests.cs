using Ayikla.Core.Actions;
using Ayikla.Core.Files;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Actions;

namespace Ayikla.Infrastructure.Tests.Actions;

/// <summary>Aşama 36: sidecar'daki yıldız ve renk okunur; kaldırılan değer dosyadan da silinir.</summary>
public class XmpMarkReaderTests : ActionTestBase
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static string Xmp(string attributes, string body = "") => $"""
        <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
        <rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/" xmlns:crs="http://ns.adobe.com/camera-raw-settings/1.0/" crs:Exposure2012="+0.35" {attributes}>{body}</rdf:Description></rdf:RDF></x:xmpmeta>
        """;

    private IReadOnlyDictionary<string, PhotoMark> Read(params PhotoItem[] items) => new XmpMarkReader(NullAppLogForTests).Read(items, embedded: true, None);

    private static Ayikla.Core.IAppLog NullAppLogForTests => Ayikla.Core.NullAppLog.Instance;

    private PhotoItem Raw(string name) => new(In(name), null);

    [Theory]
    [InlineData("xmp:Rating=\"4\" xmp:Label=\"Yellow\"", "", 4, ColorLabel.Yellow)]
    [InlineData("", "<xmp:Rating> 3 </xmp:Rating><xmp:Label>blue</xmp:Label>", 3, ColorLabel.Blue)]
    [InlineData("xmp:Rating=\"2\" xmp:Label=\"Müşteri seçti\"", "", 2, ColorLabel.None)]
    [InlineData("xmp:Rating=\"-1\" xmp:Label=\"Green\"", "", 0, ColorLabel.Green)]
    public void Rating_and_label_are_read(string attributes, string body, int rating, ColorLabel label)
    {
        Write("A.NEF");
        File.WriteAllText(In("A.xmp"), Xmp(attributes, body));

        Assert.Equal(new PhotoMark(rating, label), Read(Raw("A.NEF"))[In("A.NEF")]);
    }

    [Theory]
    [InlineData("xmp:Rating=\"-1\" xmp:Label=\"Red\"")]
    [InlineData("xmp:Rating=\"0\"")]
    [InlineData("xmp:Rating=\"99\"")]
    [InlineData("xmp:Rating=\"çok\"")]
    public void Reject_marker_and_invalid_ratings_are_not_stars(string attributes)
    {
        Write("A.NEF");
        File.WriteAllText(In("A.xmp"), Xmp(attributes));

        Assert.Empty(Read(Raw("A.NEF")));
    }

    [Fact]
    public void Unreadable_and_missing_sidecars_do_not_stop_the_others()
    {
        Write("A.NEF");
        Write("B.NEF");
        Write("C.NEF");
        File.WriteAllText(In("A.xmp"), "<yarım");
        File.WriteAllText(In("C.xmp"), Xmp("xmp:Rating=\"5\""));

        var marks = Read(Raw("A.NEF"), Raw("B.NEF"), Raw("C.NEF"), new PhotoItem(null, Path.Combine(Root, "yok", "d.jpg")));

        Assert.Equal(In("C.NEF"), Assert.Single(marks).Key);
    }

    [Fact]
    public void Sidecar_goes_to_its_owner_only()
    {
        // RAW + JPEG çifti alır; aynı adlı HEIC almaz; aynı adlı iki RAW'da kimin olduğu bilinemez.
        foreach (var name in new[] { "A.NEF", "A.JPG", "A.HEIC", "B.NEF", "B.ARW" })
        {
            Write(name);
        }

        File.WriteAllText(In("A.xmp"), Xmp("xmp:Rating=\"4\""));
        File.WriteAllText(In("B.xmp"), Xmp("xmp:Rating=\"4\""));

        var marks = Read(new PhotoItem(In("A.NEF"), In("A.JPG")), new PhotoItem(null, In("A.HEIC")), Raw("B.NEF"), Raw("B.ARW"));

        Assert.Equal(In("A.NEF"), Assert.Single(marks).Key);
    }

    [Fact]
    public async Task Removed_star_is_removed_from_the_sidecar_and_undo_brings_it_back()
    {
        Write("A.NEF");
        var before = Xmp("xmp:Rating=\"4\" xmp:Label=\"Yellow\"");
        File.WriteAllText(In("A.xmp"), before);
        var item = Raw("A.NEF");
        var onFile = Read(item)[item.PrimaryPath];

        var result = await Service().ApplyAsync(
            [new ActionRequest(item, ActionKind.Mark, [], new PhotoMark(0, ColorLabel.Yellow), OnFile: onFile)], ActionMode.MoveToRejectFolder, None);

        Assert.Empty(result.Failures);
        Assert.Equal(new PhotoMark(0, ColorLabel.Yellow), Read(item)[item.PrimaryPath]);
        Assert.DoesNotContain("xmp:Rating", File.ReadAllText(In("A.xmp")));
        Assert.Contains("crs:Exposure2012=\"+0.35\"", File.ReadAllText(In("A.xmp")));
        await Service().UndoAsync(result.Journal, None);
        Assert.Equal(before, File.ReadAllText(In("A.xmp")));
    }

    [Fact]
    public async Task Removing_all_marks_keeps_the_rest_and_needs_no_sidecar()
    {
        Write("A.NEF");
        Write("B.NEF");
        File.WriteAllText(In("A.xmp"), Xmp("xmp:Rating=\"4\" xmp:Label=\"Yellow\""));
        ActionRequest Clear(string name) => new(Raw(name), ActionKind.Mark, [], PhotoMark.None, OnFile: new PhotoMark(4, ColorLabel.Yellow));

        var result = await Service().ApplyAsync([Clear("A.NEF"), Clear("B.NEF")], ActionMode.TagXmp, None);

        Assert.Empty(result.Failures);
        Assert.Empty(Read(Raw("A.NEF")));
        Assert.Contains("Exposure2012", File.ReadAllText(In("A.xmp")));
        Assert.False(File.Exists(In("B.xmp"))); // sidecar arada kaybolmuş: boş dosya oluşturulmaz
    }

    private static PhotoMark Merged(string attributes, PhotoMark mark, PhotoMark onFile) =>
        XmpSidecar.ReadMark(XmpSidecar.Merge(Xmp(attributes), ActionKind.Mark, mark, onFile: onFile));

    [Fact]
    public void Only_the_changed_field_is_written_over_a_newer_edit()
    {
        // İnceleme: klasör açıldıktan sonra Lightroom'da 3 → 5 yıldız; Ayıkla'da yalnız renk değişti.
        Assert.Equal(new PhotoMark(5, ColorLabel.Red),
            Merged("xmp:Rating=\"5\"", new PhotoMark(3, ColorLabel.Red), new PhotoMark(3, ColorLabel.None)));
        Assert.Equal(new PhotoMark(4, ColorLabel.Blue),
            Merged("xmp:Rating=\"3\" xmp:Label=\"Blue\"", new PhotoMark(4, ColorLabel.Yellow), new PhotoMark(3, ColorLabel.Yellow)));
    }

    [Theory]
    [InlineData("xmp:Label=\"Rot\"", "Rot")]
    [InlineData("xmp:Label=\"Blue\"", "Blue")]
    [InlineData("xmp:Label=\"\"", "Green")]
    [InlineData("", "Green")]
    [InlineData("xmp:Rating=\"-1\" xmp:Label=\"Red\"", "Green")]
    public void Automatic_green_only_fills_a_free_label(string attributes, string expected)
    {
        Assert.Contains($"xmp:Label=\"{expected}\"", XmpSidecar.Merge(Xmp(attributes), ActionKind.Recommend));
        Assert.Contains($"xmp:Label=\"{expected}\"", XmpSidecar.Merge(Xmp(attributes), ActionKind.Mark, new PhotoMark(3, ColorLabel.None), recommended: true));
    }

    [Fact]
    public void Explicit_green_replaces_an_unknown_label()
    {
        Assert.Contains("xmp:Label=\"Green\"", XmpSidecar.Merge(Xmp("xmp:Label=\"Rot\""), ActionKind.Mark, new PhotoMark(0, ColorLabel.Green), recommended: true));
    }
}
