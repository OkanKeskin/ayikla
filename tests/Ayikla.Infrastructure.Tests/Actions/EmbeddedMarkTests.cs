using System.Text;
using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Files;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Actions;

namespace Ayikla.Infrastructure.Tests.Actions;

/// <summary>Aşama 37: JPEG'in içindeki yıldız / renk okunur, fotoğraf dosyasına hiç yazılmaz.</summary>
public class EmbeddedMarkTests : ActionTestBase
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly PhotoMark FourBlue = new(4, ColorLabel.Blue);

    /// <summary>Kapak bölümü, (verilirse) XMP bölümü ve görüntü verisi olan en küçük JPEG iskeleti.</summary>
    public static byte[] Jpeg(string? xmp)
    {
        static byte[] Segment(byte marker, byte[] body) => [0xFF, marker, (byte)((body.Length + 2) >> 8), (byte)(body.Length + 2), .. body];
        byte[] exif = Segment(0xE1, [.. "Exif\0\0"u8, 1, 2, 3]);
        byte[] packet = xmp is null ? [] : Segment(0xE1, [.. "http://ns.adobe.com/xap/1.0/\0"u8, .. Encoding.UTF8.GetBytes(xmp)]);
        return [0xFF, 0xD8, .. Segment(0xE0, new byte[14]), .. exif, 0xFF, .. packet, .. Segment(0xDA, [0, 0]), 9, 9, 9, 0xFF, 0xD9];
    }

    private static string Packet(string attributes) =>
        "<?xpacket begin=\"\uFEFF\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?><x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">"
        + $"<rdf:Description rdf:about=\"\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\" {attributes}/></rdf:RDF></x:xmpmeta>\n   \n<?xpacket end=\"w\"?>\0";

    private PhotoItem Photo(string name, string attributes = "xmp:Rating=\"4\" xmp:Label=\"Blue\"")
    {
        File.WriteAllBytes(In(name + ".jpg"), Jpeg(Packet(attributes)));
        return new PhotoItem(null, In(name + ".jpg"));
    }

    private static PhotoMark Read(PhotoItem item, bool embedded = true) =>
        new XmpMarkReader(NullAppLog.Instance).Read([item], embedded, None).GetValueOrDefault(item.PrimaryPath) ?? PhotoMark.None;

    private async Task<ActionResult> Mark(PhotoItem item, PhotoMark mark) =>
        await Service().ApplyAsync([new ActionRequest(item, ActionKind.Mark, [], mark, OnFile: Read(item))], ActionMode.TagXmp, None);

    [Fact]
    public void Embedded_mark_is_read_only_when_asked()
    {
        var item = Photo("a");

        Assert.Equal(FourBlue, Read(item));
        Assert.Equal(PhotoMark.None, Read(item, embedded: false));
        Assert.Equal(PhotoMark.None, Read(Photo("b", "xmp:Rating=\"-1\" xmp:Label=\"Red\"")));
        Assert.Equal(PhotoMark.None, Read(Photo("c", "xmp:Rating=\"0\""))); // Nikon: puansız kareye 0 yazar
    }

    [Fact]
    public void Jpeg_beside_a_raw_is_read_for_the_pair()
    {
        Write("a.NEF");
        var pair = new PhotoItem(In("a.NEF"), Photo("a").JpegPath);

        Assert.Equal(FourBlue, Read(pair));
    }

    [Fact]
    public void Broken_or_plain_jpegs_have_no_mark()
    {
        var whole = Jpeg(Packet("xmp:Rating=\"4\""));
        byte[][] contents = [[], [0xFF], [1, 2, 3], Jpeg(null), Jpeg("<yarım"), whole[..60], [0xFF, 0xD8, 0xFF, 0xE1, 0, 0], [0xFF, 0xD8, 0xFF, 0xFF, 0xFF]];
        foreach (var content in contents)
        {
            File.WriteAllBytes(In("x.jpg"), content);
            Assert.Equal(PhotoMark.None, Read(new PhotoItem(null, In("x.jpg"))));
        }
    }

    [Theory]
    [InlineData("xmp:Rating=\"2\"", 2, ColorLabel.Blue)]
    [InlineData("xmp:Rating=\"0\"", 0, ColorLabel.Blue)]
    [InlineData("xmp:Label=\"\"", 4, ColorLabel.None)]
    [InlineData("xmp:Label=\"Rot\"", 4, ColorLabel.None)]
    [InlineData("xmp:Rating=\"-1\" xmp:Label=\"Red\"", 0, ColorLabel.None)]
    public void Field_in_the_sidecar_wins_over_the_photo(string sidecar, int rating, ColorLabel label)
    {
        var item = Photo("a");
        File.WriteAllText(In("a.xmp"), Packet(sidecar).TrimEnd('\0'));

        Assert.Equal(new PhotoMark(rating, label), Read(item));
    }

    [Fact]
    public async Task Removing_an_embedded_mark_survives_rereading_and_never_touches_the_photo()
    {
        var item = Photo("a");
        var photo = File.ReadAllBytes(item.PrimaryPath);

        var result = await Mark(item, PhotoMark.None);

        Assert.Empty(result.Failures);
        Assert.Equal(PhotoMark.None, Read(item));
        Assert.Equal(photo, File.ReadAllBytes(item.PrimaryPath));

        await Mark(item, new PhotoMark(5, ColorLabel.None)); // var olan sidecar ile birleşir
        Assert.Equal(new PhotoMark(5, ColorLabel.None), Read(item));
        await Mark(item, PhotoMark.None);
        Assert.Equal(PhotoMark.None, Read(item));

        await Service().UndoAsync(result.Journal, None);
        Assert.Equal(photo, File.ReadAllBytes(item.PrimaryPath));
    }

    [Fact]
    public async Task Only_the_field_that_differs_from_the_photo_is_written()
    {
        var item = Photo("a");

        await Mark(item, FourBlue with { Label = ColorLabel.Red });

        Assert.DoesNotContain("xmp:Rating", File.ReadAllText(In("a.xmp")));
        Assert.Equal(new PhotoMark(4, ColorLabel.Red), Read(item));

        var same = Photo("b");
        var result = await Service().ApplyAsync([new ActionRequest(same, ActionKind.Mark, [], FourBlue)], ActionMode.TagXmp, None);
        Assert.Empty(result.Failures);
        Assert.False(File.Exists(In("b.xmp"))); // fotoğrafta zaten yazılı
    }

    [Fact]
    public async Task Untouched_field_is_not_written_when_the_photo_changed_or_was_not_read_yet()
    {
        var item = Photo("a"); // Lightroom'da 4 / mavi olmuş
        async Task<PhotoMark> Apply(PhotoMark mark, PhotoMark? onFile)
        {
            var result = await Service().ApplyAsync([new ActionRequest(item, ActionKind.Mark, [], mark, OnFile: onFile)], ActionMode.TagXmp, None);
            Assert.Empty(result.Failures);
            var shown = Read(item);
            await Service().UndoAsync(result.Journal, None);
            return shown;
        }

        Assert.Equal(new PhotoMark(4, ColorLabel.Red), await Apply(new PhotoMark(2, ColorLabel.Red), new PhotoMark(2, ColorLabel.None)));
        Assert.Equal(new PhotoMark(4, ColorLabel.Red), await Apply(new PhotoMark(0, ColorLabel.Red), null));
        Assert.Equal(new PhotoMark(3, ColorLabel.Blue), await Apply(new PhotoMark(3, ColorLabel.None), null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Automatic_green_does_not_hide_the_label_inside_the_photo(bool withSidecar)
    {
        var item = Photo("a");
        if (withSidecar)
        {
            File.WriteAllText(In("a.xmp"), Packet("xmp:Rating=\"4\"").TrimEnd('\0'));
        }

        await Service().ApplyAsync([Recommend(item)], ActionMode.TagXmp, None);

        Assert.Equal(FourBlue, Read(item));
        Assert.Contains("Ayıkla: Önerilen", File.ReadAllText(In("a.xmp")));
    }

    [Fact]
    public async Task Clearing_a_recommended_frame_whose_sidecar_is_gone_is_not_an_error()
    {
        Write("a.NEF");
        var request = new ActionRequest(new PhotoItem(In("a.NEF"), null), ActionKind.Mark, [], PhotoMark.None, Recommended: true, OnFile: new PhotoMark(4, ColorLabel.None));

        var result = await Service().ApplyAsync([request], ActionMode.TagXmp, None);

        Assert.Empty(result.Failures);
        Assert.Contains("xmp:Label=\"Green\"", File.ReadAllText(In("a.xmp")));
    }
}
