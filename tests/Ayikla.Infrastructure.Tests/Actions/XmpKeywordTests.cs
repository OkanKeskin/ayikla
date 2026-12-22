using System.Text;
using System.Xml.Linq;
using Ayikla.Core.Actions;
using Ayikla.Core.Files;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Actions;

namespace Ayikla.Infrastructure.Tests.Actions;

/// <summary>Aşama 33: eleme sebepleri dc:subject anahtar kelimesi; kullanıcının kelimeleri korunur, geri alınabilir.</summary>
public class XmpKeywordTests : ActionTestBase
{
    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly CancellationToken None = CancellationToken.None;

    private const string WithKeywords = """
        <x:xmpmeta xmlns:x="adobe:ns:meta/">
         <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
          <rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/" xmlns:dc="http://purl.org/dc/elements/1.1/" xmp:Rating="-1" xmp:Label="Red">
           <dc:subject>
            <rdf:Bag>
             <rdf:li>düğün</rdf:li>
             <rdf:li>Ayıkla: Elendi</rdf:li>
             <rdf:li>Ayıkla: Karanlık</rdf:li>
             <rdf:li>R&amp;D &lt;özel&gt;</rdf:li>
            </rdf:Bag>
           </dc:subject>
          </rdf:Description>
         </rdf:RDF>
        </x:xmpmeta>
        """;

    private static List<string> Keywords(string xml) =>
        XDocument.Parse(xml).Descendants(Dc + "subject").SelectMany(s => s.Descendants(Rdf + "li")).Select(li => li.Value).ToList();

    [Fact]
    public void New_sidecar_lists_the_reasons()
    {
        var xml = XmpSidecar.Create(ActionKind.Reject, reasons: [CullReason.Blurry, CullReason.ClosedEyes]);

        Assert.Equal(["Ayıkla: Elendi", "Ayıkla: Bulanık", "Ayıkla: Göz kapalı (olası)"], Keywords(xml));
        Assert.NotNull(XDocument.Parse(xml).Descendants(Dc + "subject").Single().Element(Rdf + "Bag"));
    }

    [Fact]
    public void Recommended_frame_gets_its_keyword()
    {
        Assert.Equal(["Ayıkla: Önerilen"], Keywords(XmpSidecar.Create(ActionKind.Recommend)));
    }

    [Fact]
    public void Reculling_replaces_stale_reasons_and_keeps_the_users_keywords()
    {
        var merged = XmpSidecar.Merge(WithKeywords, ActionKind.Reject, reasons: [CullReason.Blurry]);

        Assert.Equal(["düğün", "R&D <özel>", "Ayıkla: Elendi", "Ayıkla: Bulanık"], Keywords(merged));
        Assert.Single(XDocument.Parse(merged).Descendants(Dc + "subject"));
    }

    [Fact]
    public void Rating_a_rejected_frame_removes_the_cull_keywords_only()
    {
        var merged = XmpSidecar.Merge(WithKeywords, ActionKind.Mark, new PhotoMark(4, ColorLabel.None));

        Assert.Equal(["düğün", "R&D <özel>"], Keywords(merged));
    }

    [Fact]
    public void Rating_a_frame_that_was_not_rejected_leaves_keywords_alone()
    {
        const string recommended = """
            <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
            <rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/" xmlns:dc="http://purl.org/dc/elements/1.1/" xmp:Label="Green">
            <dc:subject><rdf:Bag><rdf:li>Ayıkla: Önerilen</rdf:li></rdf:Bag></dc:subject></rdf:Description></rdf:RDF></x:xmpmeta>
            """;

        Assert.Equal(["Ayıkla: Önerilen"], Keywords(XmpSidecar.Merge(recommended, ActionKind.Mark, new PhotoMark(5, ColorLabel.None))));
    }

    [Fact]
    public void Empty_bag_is_removed()
    {
        const string onlyOurs = """
            <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
            <rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/" xmlns:dc="http://purl.org/dc/elements/1.1/" xmp:Rating="-1" xmp:Label="Red">
            <dc:subject><rdf:Bag><rdf:li>Ayıkla: Elendi</rdf:li></rdf:Bag></dc:subject></rdf:Description></rdf:RDF></x:xmpmeta>
            """;

        var merged = XmpSidecar.Merge(onlyOurs, ActionKind.Mark, new PhotoMark(3, ColorLabel.None));

        Assert.Empty(XDocument.Parse(merged).Descendants(Dc + "subject"));
    }

    [Fact]
    public void Keywords_in_a_second_description_are_merged_into_one_bag()
    {
        const string split = """
            <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
            <rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/" xmp:Rating="2" />
            <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/">
            <dc:subject><rdf:Seq><rdf:li>nikah</rdf:li><rdf:li>Ayıkla: Patlak</rdf:li></rdf:Seq></dc:subject></rdf:Description></rdf:RDF></x:xmpmeta>
            """;

        var merged = XmpSidecar.Merge(split, ActionKind.Reject, reasons: [CullReason.Dark]);

        Assert.Equal(["nikah", "Ayıkla: Elendi", "Ayıkla: Karanlık"], Keywords(merged));
        Assert.Single(XDocument.Parse(merged).Descendants(Dc + "subject"));
    }

    [Fact]
    public void Attribute_form_keyword_is_kept_as_a_list_item()
    {
        const string attribute = """
            <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
            <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/" dc:subject="gelin" /></rdf:RDF></x:xmpmeta>
            """;

        var merged = XmpSidecar.Merge(attribute, ActionKind.Reject, reasons: [CullReason.Blurry]);

        Assert.Equal(["gelin", "Ayıkla: Elendi", "Ayıkla: Bulanık"], Keywords(merged));
        Assert.Null(XDocument.Parse(merged).Descendants(Rdf + "Description").Single().Attribute(Dc + "subject"));
    }

    private static readonly XNamespace Lr = "http://ns.adobe.com/lightroom/1.0/";
    private static readonly XNamespace Xmp = "http://ns.adobe.com/xap/1.0/";

    [Fact]
    public void Plain_text_subject_becomes_a_list_item()
    {
        // Aşama 33 incelemesi: <dc:subject>gelin</dc:subject> karışık içeriğe dönüşüyordu (katı XMP okuyucular reddeder).
        const string plain = """
            <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
            <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:subject>gelin</dc:subject></rdf:Description></rdf:RDF></x:xmpmeta>
            """;

        var merged = XmpSidecar.Merge(plain, ActionKind.Reject, reasons: [CullReason.Blurry]);

        Assert.Equal(["gelin", "Ayıkla: Elendi", "Ayıkla: Bulanık"], Keywords(merged));
        Assert.DoesNotContain(XDocument.Parse(merged).Descendants(Dc + "subject").Single().Nodes(), n => n is XText t && t.Value.Trim().Length > 0);
    }

    [Fact]
    public void Stale_keywords_are_removed_from_the_lightroom_hierarchy_too()
    {
        // Aşama 33 incelemesi: Lightroom geri yazınca kelime lr:hierarchicalSubject'e de girer; oradan bayat sebep geri gelir.
        const string lightroom = """
            <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
            <rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:lr="http://ns.adobe.com/lightroom/1.0/" xmp:Rating="-1" xmp:Label="Red">
            <dc:subject><rdf:Bag><rdf:li>Ayıkla: Elendi</rdf:li><rdf:li>Ayıkla: Karanlık</rdf:li><rdf:li>Yer|İzmir</rdf:li></rdf:Bag></dc:subject>
            <lr:hierarchicalSubject><rdf:Bag><rdf:li>Ayıkla: Elendi</rdf:li><rdf:li>Ayıkla: Karanlık</rdf:li><rdf:li>Yer|İzmir</rdf:li></rdf:Bag></lr:hierarchicalSubject>
            </rdf:Description></rdf:RDF></x:xmpmeta>
            """;

        var hierarchy = XDocument.Parse(XmpSidecar.Merge(lightroom, ActionKind.Reject, reasons: [CullReason.Blurry]))
            .Descendants(Lr + "hierarchicalSubject").SelectMany(h => h.Descendants(Rdf + "li")).Select(li => li.Value).ToList();
        Assert.Equal(["Yer|İzmir"], hierarchy);

        var cleared = XDocument.Parse(XmpSidecar.Merge(lightroom, ActionKind.Mark, new PhotoMark(4, ColorLabel.None)));
        Assert.Equal(["Yer|İzmir"], cleared.Descendants(Lr + "hierarchicalSubject").SelectMany(h => h.Descendants(Rdf + "li")).Select(li => li.Value));
    }

    [Fact]
    public void Recommending_an_earlier_rejected_frame_clears_the_reject()
    {
        // Aşama 33 incelemesi: önceki oturumda elenen kare bu kez serinin önerileni; −1 puan ile "Önerilen" çelişiyordu.
        var merged = XmpSidecar.Merge(WithKeywords, ActionKind.Recommend);
        var description = XDocument.Parse(merged).Descendants(Rdf + "Description").Single();

        Assert.Null(description.Attribute(Xmp + "Rating"));
        Assert.Equal("Green", (string?)description.Attribute(Xmp + "Label"));
        Assert.Equal(["düğün", "R&D <özel>", "Ayıkla: Önerilen"], Keywords(merged));
    }

    [Fact]
    public async Task Tagging_writes_keywords_and_undo_restores_the_sidecar_byte_for_byte()
    {
        Write("IMG_0001.CR2");
        var sidecar = In("IMG_0001.xmp");
        await File.WriteAllTextAsync(sidecar, WithKeywords, new UTF8Encoding(false));
        var before = await File.ReadAllBytesAsync(sidecar);
        var service = Service();

        var result = await service.ApplyAsync([Reject(new PhotoItem(In("IMG_0001.CR2"), null), CullReason.Bright)], ActionMode.TagXmp, None);

        Assert.Contains("Ayıkla: Patlak", Keywords(await File.ReadAllTextAsync(sidecar)));
        Assert.DoesNotContain("Ayıkla: Karanlık", Keywords(await File.ReadAllTextAsync(sidecar)));
        await service.UndoAsync(result.Journal, None);
        Assert.Equal(before, await File.ReadAllBytesAsync(sidecar));
    }

    [Fact]
    public void Starred_recommended_frame_keeps_the_recommended_keyword()
    {
        // Aşama 35: önerilen kareye yıldız verilince yeşil etiket yazılıyor ama "Önerilen" kelimesi yazılmıyordu.
        var mark = new PhotoMark(5, ColorLabel.Green);

        Assert.Equal(["Ayıkla: Önerilen"], Keywords(XmpSidecar.Create(ActionKind.Mark, mark, recommended: true)));
        var merged = XmpSidecar.Merge(WithKeywords, ActionKind.Mark, mark, recommended: true);
        Assert.Equal(["düğün", "R&D <özel>", "Ayıkla: Önerilen"], Keywords(merged));
        Assert.Equal(Keywords(merged), Keywords(XmpSidecar.Merge(merged, ActionKind.Mark, mark, recommended: true)));
    }

    [Fact]
    public void Plain_text_subject_in_a_second_description_is_kept()
    {
        const string split = """
            <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
            <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:subject><rdf:Bag><rdf:li>nikah</rdf:li></rdf:Bag></dc:subject></rdf:Description>
            <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:subject>gelin</dc:subject></rdf:Description></rdf:RDF></x:xmpmeta>
            """;

        Assert.Equal(["nikah", "gelin", "Ayıkla: Önerilen"], Keywords(XmpSidecar.Merge(split, ActionKind.Recommend)));
    }

    [Fact]
    public void Attribute_form_keyword_is_trimmed()
    {
        const string attribute = """
            <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
            <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/" dc:subject=" Ayıkla: Elendi " /></rdf:RDF></x:xmpmeta>
            """;

        Assert.Equal(["Ayıkla: Elendi", "Ayıkla: Bulanık"], Keywords(XmpSidecar.Merge(attribute, ActionKind.Reject, reasons: [CullReason.Blurry])));
    }
}
