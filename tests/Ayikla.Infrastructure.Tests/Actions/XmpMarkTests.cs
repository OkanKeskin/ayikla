using System.Xml.Linq;
using Ayikla.Core.Actions;
using Ayikla.Core.Files;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Actions;

namespace Ayikla.Infrastructure.Tests.Actions;

/// <summary>Aşama 29: yıldız ve renk XMP'ye yazılır; diğer alanlar korunur; her modda XMP ile, geri alınabilir.</summary>
public class XmpMarkTests : ActionTestBase
{
    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace Xmp = "http://ns.adobe.com/xap/1.0/";
    private static readonly XNamespace Crs = "http://ns.adobe.com/camera-raw-settings/1.0/";
    private static readonly CancellationToken None = CancellationToken.None;

    private const string Existing = """
        <x:xmpmeta xmlns:x="adobe:ns:meta/">
         <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
          <rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/"
            xmlns:crs="http://ns.adobe.com/camera-raw-settings/1.0/"
            xmp:Rating="2" xmp:Label="Yellow" crs:Exposure2012="+0.35" />
         </rdf:RDF>
        </x:xmpmeta>
        """;

    private static XElement Description(string xml) => XDocument.Parse(xml).Descendants(Rdf + "Description").Single();

    private static ActionRequest Mark(PhotoItem item, int rating, ColorLabel label = ColorLabel.None) =>
        new(item, ActionKind.Mark, [], new PhotoMark(rating, label));

    [Fact]
    public void Create_writes_rating_and_lightroom_label_name()
    {
        var description = Description(XmpSidecar.Create(ActionKind.Mark, new PhotoMark(4, ColorLabel.Purple)));

        Assert.Equal("4", (string?)description.Attribute(Xmp + "Rating"));
        Assert.Equal("Purple", (string?)description.Attribute(Xmp + "Label"));
    }

    [Fact]
    public void Rating_only_keeps_the_existing_label_and_settings()
    {
        var description = Description(XmpSidecar.Merge(Existing, ActionKind.Mark, new PhotoMark(5, ColorLabel.None)));

        Assert.Equal("5", (string?)description.Attribute(Xmp + "Rating"));
        Assert.Equal("Yellow", (string?)description.Attribute(Xmp + "Label"));
        Assert.Equal("+0.35", (string?)description.Attribute(Crs + "Exposure2012"));
    }

    [Fact]
    public void Label_only_keeps_the_existing_rating()
    {
        var description = Description(XmpSidecar.Merge(Existing, ActionKind.Mark, new PhotoMark(0, ColorLabel.Blue)));

        Assert.Equal("2", (string?)description.Attribute(Xmp + "Rating"));
        Assert.Equal("Blue", (string?)description.Attribute(Xmp + "Label"));
    }

    private const string EarlierReject = """
        <x:xmpmeta xmlns:x="adobe:ns:meta/">
         <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
          <rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/" xmp:Rating="-1" xmp:Label="Red" />
         </rdf:RDF>
        </x:xmpmeta>
        """;

    [Fact]
    public void Rating_a_photo_clears_an_earlier_reject_marker()
    {
        // Aşama 29 incelemesi: önceki "elendi" (−1, kırmızı) yerinde kalınca yeni yıldızlı kare Lightroom'da elenmiş görünüyordu.
        var description = Description(XmpSidecar.Merge(EarlierReject, ActionKind.Mark, new PhotoMark(3, ColorLabel.None)));

        Assert.Equal("3", (string?)description.Attribute(Xmp + "Rating"));
        Assert.Null(description.Attribute(Xmp + "Label"));
    }

    [Fact]
    public void Labelling_a_photo_clears_an_earlier_reject_rating()
    {
        var description = Description(XmpSidecar.Merge(EarlierReject, ActionKind.Mark, new PhotoMark(0, ColorLabel.Blue)));

        Assert.Null(description.Attribute(Xmp + "Rating"));
        Assert.Equal("Blue", (string?)description.Attribute(Xmp + "Label"));
    }

    [Fact]
    public void Mark_without_a_value_is_refused()
    {
        Assert.Throws<ArgumentException>(() => XmpSidecar.Create(ActionKind.Mark, PhotoMark.None));
    }

    [Theory]
    [InlineData(ActionMode.MoveToRejectFolder)]
    [InlineData(ActionMode.MoveToTrash)]
    [InlineData(ActionMode.TagXmp)]
    public async Task Marked_photo_gets_a_sidecar_in_every_mode_and_stays_in_place(ActionMode mode)
    {
        var raw = Write("IMG_0001.CR2");
        var item = new PhotoItem(In("IMG_0001.CR2"), null);

        var result = await Service().ApplyAsync([Mark(item, 3, ColorLabel.Red)], mode, None);

        Assert.Empty(result.Failures);
        Assert.Equal(0, result.Processed); // taşınan / çöpe giden / elendi etiketlenen yok
        Assert.Equal(1, result.Marked);
        Assert.Equal(raw, File.ReadAllBytes(In("IMG_0001.CR2")));
        Assert.Empty(Trash.Trashed);
        var description = Description(File.ReadAllText(In("IMG_0001.xmp")));
        Assert.Equal("3", (string?)description.Attribute(Xmp + "Rating"));
        Assert.Equal("Red", (string?)description.Attribute(Xmp + "Label"));
    }

    [Fact]
    public async Task Undo_restores_the_previous_sidecar()
    {
        Write("IMG_0001.CR2");
        File.WriteAllText(In("IMG_0001.xmp"), Existing);
        var service = Service();
        var result = await service.ApplyAsync([Mark(new PhotoItem(In("IMG_0001.CR2"), null), 5)], ActionMode.MoveToRejectFolder, None);

        var undo = await service.UndoAsync(result.Journal, None);

        Assert.Empty(undo.Failures);
        Assert.Equal(Existing, File.ReadAllText(In("IMG_0001.xmp")));
    }

    [Fact]
    public async Task Marks_on_a_removable_drive_are_not_written()
    {
        Write("IMG_0001.CR2");
        Drives.Removable = _ => true;

        var result = await Service().ApplyAsync([Mark(new PhotoItem(In("IMG_0001.CR2"), null), 2)], ActionMode.TagXmp, None);

        Assert.Single(result.Failures);
        Assert.False(File.Exists(In("IMG_0001.xmp")));
    }
}
