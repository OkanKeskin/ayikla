using System.Xml.Linq;
using Ayikla.Core.Actions;
using Ayikla.Core.Files;
using Ayikla.Infrastructure.Actions;

namespace Ayikla.Infrastructure.Tests.Actions;

public class XmpSidecarTests
{
    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace Xmp = "http://ns.adobe.com/xap/1.0/";
    private static readonly XNamespace Crs = "http://ns.adobe.com/camera-raw-settings/1.0/";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";

    /// <summary>Lightroom'un yazdığına benzer sidecar: geliştirme ayarları, anahtar kelimeler, 3 yıldız.</summary>
    private const string LightroomSidecar = """
        <x:xmpmeta xmlns:x="adobe:ns:meta/" x:xmptk="Adobe XMP Core 7.0-c000 1.000000">
         <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
          <rdf:Description rdf:about=""
            xmlns:xmp="http://ns.adobe.com/xap/1.0/"
            xmlns:crs="http://ns.adobe.com/camera-raw-settings/1.0/"
            xmlns:dc="http://purl.org/dc/elements/1.1/"
           xmp:Rating="3"
           crs:Exposure2012="+0.35"
           crs:WhiteBalance="As Shot">
           <dc:subject>
            <rdf:Bag>
             <rdf:li>düğün</rdf:li>
             <rdf:li>nikah</rdf:li>
            </rdf:Bag>
           </dc:subject>
          </rdf:Description>
         </rdf:RDF>
        </x:xmpmeta>
        """;

    private static XElement Description(string xml) => XDocument.Parse(xml).Descendants(Rdf + "Description").Single();

    [Fact]
    public void Create_reject_writes_rating_minus_one_and_red_label()
    {
        var description = Description(XmpSidecar.Create(ActionKind.Reject));

        Assert.Equal("-1", (string?)description.Attribute(Xmp + "Rating"));
        Assert.Equal("Red", (string?)description.Attribute(Xmp + "Label"));
        Assert.Equal("adobe:ns:meta/", XDocument.Parse(XmpSidecar.Create(ActionKind.Reject)).Root!.Name.NamespaceName);
    }

    [Fact]
    public void Create_recommend_writes_green_label_only()
    {
        var description = Description(XmpSidecar.Create(ActionKind.Recommend));

        Assert.Equal("Green", (string?)description.Attribute(Xmp + "Label"));
        Assert.Null(description.Attribute(Xmp + "Rating"));
    }

    [Fact]
    public void Merge_keeps_develop_settings_and_keywords()
    {
        var merged = XmpSidecar.Merge(LightroomSidecar, ActionKind.Reject);
        var description = Description(merged);

        Assert.Equal("-1", (string?)description.Attribute(Xmp + "Rating"));
        Assert.Equal("Red", (string?)description.Attribute(Xmp + "Label"));
        Assert.Equal("+0.35", (string?)description.Attribute(Crs + "Exposure2012"));
        Assert.Equal("As Shot", (string?)description.Attribute(Crs + "WhiteBalance"));
        Assert.Equal(["düğün", "nikah", "Ayıkla: Elendi"], description.Element(Dc + "subject")!.Descendants(Rdf + "li").Select(li => li.Value)); // Aşama 33
        Assert.Contains("x:xmptk=\"Adobe XMP Core 7.0-c000 1.000000\"", merged);
    }

    [Fact]
    public void Merge_replaces_element_form_rating_with_attribute()
    {
        var xml = LightroomSidecar.Replace("xmp:Rating=\"3\"", string.Empty)
            .Replace("<dc:subject>", "<xmp:Rating>4</xmp:Rating><xmp:Label>Blue</xmp:Label><dc:subject>");

        var description = Description(XmpSidecar.Merge(xml, ActionKind.Reject));

        Assert.Empty(description.Elements(Xmp + "Rating"));
        Assert.Empty(description.Elements(Xmp + "Label"));
        Assert.Equal("-1", (string?)description.Attribute(Xmp + "Rating"));
        Assert.Equal("Red", (string?)description.Attribute(Xmp + "Label"));
    }

    [Fact]
    public void Merge_recommend_leaves_the_rating_alone()
    {
        var description = Description(XmpSidecar.Merge(LightroomSidecar, ActionKind.Recommend));

        Assert.Equal("3", (string?)description.Attribute(Xmp + "Rating"));
        Assert.Equal("Green", (string?)description.Attribute(Xmp + "Label"));
    }

    [Fact]
    public void Merge_adds_a_description_when_missing()
    {
        const string bare = """<x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"/></x:xmpmeta>""";

        var description = Description(XmpSidecar.Merge(bare, ActionKind.Reject));

        Assert.Equal("Red", (string?)description.Attribute(Xmp + "Label"));
    }

    [Theory]
    [InlineData("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF")]
    [InlineData("bu bir XMP değil")]
    [InlineData("")]
    public void Invalid_xml_is_refused(string xml)
    {
        Assert.Throws<XmpFormatException>(() => XmpSidecar.Merge(xml, ActionKind.Reject));
    }

    [Fact]
    public void Sidecar_path_uses_the_primary_file_name()
    {
        var pair = new PhotoItem(@"C:\cekim\IMG_0001.CR2", @"C:\cekim\IMG_0001.JPG");

        Assert.Equal(@"C:\cekim\IMG_0001.xmp", XmpSidecar.SidecarPath(pair));
        Assert.Equal(@"C:\cekim\telefon.xmp", XmpSidecar.SidecarPath(new PhotoItem(null, @"C:\cekim\telefon.heic")));
    }
}
