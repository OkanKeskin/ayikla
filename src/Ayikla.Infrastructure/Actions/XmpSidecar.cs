using System.Xml;
using System.Xml.Linq;
using Ayikla.Core.Actions;
using Ayikla.Core.Files;
using Ayikla.Core.Review;

namespace Ayikla.Infrastructure.Actions;

/// <summary>
/// XMP sidecar etiketleme (Bölüm 8.2.1). Elenen: <c>xmp:Rating="-1"</c> ve <c>xmp:Label="Red"</c>; önerilen:
/// <c>xmp:Label="Green"</c>. Var olan sidecar'ın üzerine yazılmaz, birleştirilir: yalnız puan ve etiket değişir,
/// geliştirme ayarları, anahtar kelimeler ve diğer ad alanları aynen kalır. Lightroom'un "Reject" bayrağı XMP'de
/// saklanmadığı için en güvenilir yol renk etiketidir.
/// </summary>
public static class XmpSidecar
{
    private static readonly XNamespace X = "adobe:ns:meta/";
    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace Xmp = "http://ns.adobe.com/xap/1.0/";

    /// <summary>Birincil dosyanın adı + .xmp (Lightroom / Bridge kuralı); RAW + JPEG çiftinde tek sidecar.</summary>
    public static string SidecarPath(PhotoItem item) => Path.ChangeExtension(item.PrimaryPath, ".xmp");

    /// <param name="mark"><see cref="ActionKind.Mark"/> için yazılacak yıldız / renk (Aşama 29); boş olamaz.</param>
    public static string Create(ActionKind kind, PhotoMark? mark = null)
    {
        Check(kind, mark);
        var description = new XElement(
            Rdf + "Description",
            new XAttribute(Rdf + "about", string.Empty),
            new XAttribute(XNamespace.Xmlns + "xmp", Xmp.NamespaceName));
        Apply(description, kind, mark);

        var document = new XDocument(
            new XElement(
                X + "xmpmeta",
                new XAttribute(XNamespace.Xmlns + "x", X.NamespaceName),
                new XAttribute(X + "xmptk", "Ayikla"),
                new XElement(Rdf + "RDF", new XAttribute(XNamespace.Xmlns + "rdf", Rdf.NamespaceName), description)));
        return document.ToString();
    }

    /// <exception cref="XmpFormatException">İçerik geçerli bir XMP değil; dosyaya dokunulmamalı.</exception>
    public static string Merge(string existing, ActionKind kind, PhotoMark? mark = null)
    {
        Check(kind, mark);
        XDocument document;
        try
        {
            document = XDocument.Parse(existing, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException ex)
        {
            throw new XmpFormatException($"XMP okunamadı: {ex.Message}", ex);
        }

        var rdf = document.Descendants(Rdf + "RDF").FirstOrDefault()
            ?? throw new XmpFormatException("XMP içinde rdf:RDF yok.");

        // Yazılacak alanlar birden çok Description'da ya da öğe biçiminde olabilir: hepsi kaldırılır, ilkine yazılır.
        // Önerilen karede yalnız etiket yazılır; var olan puana dokunulmaz. Yıldız / renkte yalnız verilen alan değişir.
        // Önceki "elendi" işareti (−1 puan, kırmızı) yıldız / renk verilen tutulan karede kalmaz (Aşama 29 incelemesi):
        // yoksa kare Lightroom'da elenmiş görünür.
        var rejected = kind == ActionKind.Mark && Values(rdf, Xmp + "Rating").Contains("-1");
        var rejectRed = rejected && Values(rdf, Xmp + "Label").Contains("Red");
        XName[] replaced = kind switch
        {
            ActionKind.Reject => [Xmp + "Rating", Xmp + "Label"],
            ActionKind.Mark => [.. (mark!.Rating > 0 || rejected ? [Xmp + "Rating"] : Array.Empty<XName>()),
                .. (mark.Label != ColorLabel.None || rejectRed ? [Xmp + "Label"] : Array.Empty<XName>())],
            _ => [Xmp + "Label"],
        };
        foreach (var node in rdf.Elements(Rdf + "Description"))
        {
            node.Attributes().Where(a => replaced.Contains(a.Name)).Remove();
            node.Elements().Where(e => replaced.Contains(e.Name)).Remove();
        }

        var description = rdf.Element(Rdf + "Description");
        if (description is null)
        {
            description = new XElement(Rdf + "Description", new XAttribute(Rdf + "about", string.Empty));
            rdf.Add(description);
        }

        if (description.GetPrefixOfNamespace(Xmp) is null)
        {
            description.Add(new XAttribute(XNamespace.Xmlns + "xmp", Xmp.NamespaceName));
        }

        Apply(description, kind, mark);
        var body = document.ToString(SaveOptions.DisableFormatting);
        return document.Declaration is { } declaration ? $"{declaration}{body}" : body;
    }

    /// <summary>Alanın tüm Description'lardaki değerleri (öznitelik ya da öğe biçiminde).</summary>
    private static List<string> Values(XElement rdf, XName name) =>
        rdf.Elements(Rdf + "Description")
            .SelectMany(d => new[] { (string?)d.Attribute(name), (string?)d.Element(name) })
            .Where(v => v is not null)
            .Select(v => v!.Trim())
            .ToList();

    private static void Check(ActionKind kind, PhotoMark? mark)
    {
        if (kind == ActionKind.Mark && (mark is null || mark.IsEmpty))
        {
            throw new ArgumentException("Yıldız / renk isteğinde yazılacak değer yok.", nameof(mark));
        }
    }

    private static void Apply(XElement description, ActionKind kind, PhotoMark? mark)
    {
        switch (kind)
        {
            case ActionKind.Reject:
                description.SetAttributeValue(Xmp + "Rating", "-1");
                description.SetAttributeValue(Xmp + "Label", "Red");
                break;
            case ActionKind.Mark:
                if (mark!.Rating > 0)
                {
                    description.SetAttributeValue(Xmp + "Rating", mark.Rating.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }

                if (mark.Label != ColorLabel.None)
                {
                    description.SetAttributeValue(Xmp + "Label", mark.Label.ToString()); // Lightroom varsayılan adları
                }

                break;
            default:
                description.SetAttributeValue(Xmp + "Label", "Green");
                break;
        }
    }
}

public sealed class XmpFormatException(string message, Exception? inner = null) : Exception(message, inner);
