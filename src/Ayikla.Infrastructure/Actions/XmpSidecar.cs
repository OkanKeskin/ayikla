using Ayikla.Core.Localization;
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
/// saklanmadığı için en güvenilir yol renk etiketidir. Aşama 33: eleme sebepleri ve "önerilen" <c>dc:subject</c> anahtar
/// kelimeleri olarak da yazılır (<see cref="CullKeywords"/>); kullanıcının kelimeleri korunur, uygulamanın önceki
/// kelimeleri yenisiyle değişir.
/// </summary>
public static class XmpSidecar
{
    private static readonly XNamespace X = "adobe:ns:meta/";
    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace Xmp = "http://ns.adobe.com/xap/1.0/";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Lr = "http://ns.adobe.com/lightroom/1.0/";

    /// <summary>Birincil dosyanın adı + .xmp (Lightroom / Bridge kuralı); RAW + JPEG çiftinde tek sidecar.</summary>
    public static string SidecarPath(PhotoItem item) => Path.ChangeExtension(item.PrimaryPath, ".xmp");

    /// <param name="mark"><see cref="ActionKind.Mark"/> için yazılacak yıldız / renk (Aşama 29); boş olamaz.</param>
    /// <param name="reasons"><see cref="ActionKind.Reject"/> için eleme sebepleri (anahtar kelime olur).</param>
    /// <param name="recommended"><see cref="ActionKind.Mark"/> için: kare önerilen karedir, "Önerilen" kelimesi de yazılır (Aşama 35).</param>
    public static string Create(ActionKind kind, PhotoMark? mark = null, IReadOnlyList<CullReason>? reasons = null, bool recommended = false)
    {
        Check(kind, mark);
        var description = new XElement(
            Rdf + "Description",
            new XAttribute(Rdf + "about", string.Empty),
            new XAttribute(XNamespace.Xmlns + "xmp", Xmp.NamespaceName));
        Apply(description, kind, mark);
        var rdf = new XElement(Rdf + "RDF", new XAttribute(XNamespace.Xmlns + "rdf", Rdf.NamespaceName), description);
        ApplyKeywords(rdf, description, kind, reasons ?? [], clearsReject: false, recommended);

        var document = new XDocument(
            new XElement(
                X + "xmpmeta",
                new XAttribute(XNamespace.Xmlns + "x", X.NamespaceName),
                new XAttribute(X + "xmptk", "Ayikla"),
                rdf));
        return document.ToString();
    }

    /// <exception cref="XmpFormatException">İçerik geçerli bir XMP değil; dosyaya dokunulmamalı.</exception>
    public static string Merge(string existing, ActionKind kind, PhotoMark? mark = null, IReadOnlyList<CullReason>? reasons = null, bool recommended = false)
    {
        Check(kind, mark);
        XDocument document;
        try
        {
            document = XDocument.Parse(existing, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException ex)
        {
            throw new XmpFormatException(L.T($"XMP okunamadı: {ex.Message}", $"Could not read XMP: {ex.Message}"), ex);
        }

        var rdf = document.Descendants(Rdf + "RDF").FirstOrDefault()
            ?? throw new XmpFormatException(L.T("XMP içinde rdf:RDF yok.", "The XMP has no rdf:RDF element."));

        // Yazılacak alanlar birden çok Description'da ya da öğe biçiminde olabilir: hepsi kaldırılır, ilkine yazılır.
        // Önerilen karede yalnız etiket yazılır; var olan puana dokunulmaz. Yıldız / renkte yalnız verilen alan değişir.
        // Önceki "elendi" işareti (−1 puan, kırmızı) yıldız / renk verilen tutulan karede kalmaz (Aşama 29 incelemesi):
        // yoksa kare Lightroom'da elenmiş görünür.
        // Aşama 33 incelemesi: önceki oturumda elenen kare bu kez önerilense −1 puan da kalkar (yoksa "Önerilen" ile çelişir).
        var rejected = kind is ActionKind.Mark or ActionKind.Recommend && Values(rdf, Xmp + "Rating").Contains("-1");
        var rejectRed = rejected && Values(rdf, Xmp + "Label").Contains("Red");
        XName[] replaced = kind switch
        {
            ActionKind.Reject => [Xmp + "Rating", Xmp + "Label"],
            ActionKind.Mark => [.. (mark!.Rating > 0 || rejected ? [Xmp + "Rating"] : Array.Empty<XName>()),
                .. (mark.Label != ColorLabel.None || rejectRed ? [Xmp + "Label"] : Array.Empty<XName>())],
            _ => [Xmp + "Label", .. (rejected ? [Xmp + "Rating"] : Array.Empty<XName>())],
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
        ApplyKeywords(rdf, description, kind, reasons ?? [], clearsReject: rejected, recommended);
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

    /// <summary>
    /// Anahtar kelimeler (Aşama 33). Eleme / önerme uygulamanın önceki kelimelerini yenisiyle değiştirir; yıldız / renk yalnız
    /// önceki "elendi" işaretini kaldırıyorsa eleme kelimelerini siler. Birden çok <c>dc:subject</c> tek listede toplanır;
    /// boşalan liste kaldırılır. Kullanıcının kelimeleri sırasıyla kalır.
    /// </summary>
    private static void ApplyKeywords(XElement rdf, XElement description, ActionKind kind, IReadOnlyList<CullReason> reasons, bool clearsReject, bool recommended)
    {
        if (kind == ActionKind.Mark && !clearsReject && !recommended)
        {
            return;
        }

        bool Stale(string keyword) =>
            CullKeywords.IsOwn(keyword) && !(kind == ActionKind.Mark && !recommended && CullKeywords.IsRecommended(keyword));

        var descriptions = rdf.Elements(Rdf + "Description").ToList();

        // Öznitelik biçimi (tek değer; XMP'de geçersiz ama rastlanır): öğe biçimine çevrilir ki aynı alan iki kez olmasın.
        var loose = new List<string>();
        foreach (var node in descriptions)
        {
            if (node.Attribute(Dc + "subject") is { } attribute)
            {
                if (attribute.Value.Trim() is { Length: > 0 } value)
                {
                    loose.Add(value);
                }

                attribute.Remove();
            }
        }

        var subjects = descriptions.SelectMany(d => d.Elements(Dc + "subject")).ToList();
        var subject = subjects.FirstOrDefault();
        XElement? list = subject?.Elements().FirstOrDefault();
        if (subject is not null && list is null)
        {
            // Düz metin biçimi (<dc:subject>gelin</dc:subject>): metin liste öğesi olur, karışık içerik kalmaz.
            var text = subject.Value.Trim();
            subject.Nodes().Remove();
            if (text.Length > 0)
            {
                loose.Insert(0, text);
            }

            list = new XElement(Rdf + "Bag");
            subject.Add(list);
        }

        foreach (var other in subjects.Skip(1))
        {
            if (!other.HasElements && other.Value.Trim() is { Length: > 0 } text)
            {
                loose.Add(text); // düz metin biçimi: kullanıcının kelimesi kaybolmasın
            }

            var items = other.Descendants(Rdf + "li").ToList();
            items.Remove();
            list!.Add(items);
            other.Remove();
        }

        list?.Elements(Rdf + "li").Where(li => Stale(li.Value.Trim())).Remove();

        // Lightroom geri yazınca kelimeler lr:hierarchicalSubject'e de girer; bayat olanlar oradan da silinir (oraya yazılmaz).
        foreach (var hierarchy in descriptions.SelectMany(d => d.Elements(Lr + "hierarchicalSubject")).ToList())
        {
            hierarchy.Descendants(Rdf + "li").Where(li => Stale(li.Value.Trim())).Remove();
            if (!hierarchy.Descendants(Rdf + "li").Any())
            {
                hierarchy.Remove();
            }
        }
        var own = CullKeywords.For(kind == ActionKind.Mark && recommended ? ActionKind.Recommend : kind, reasons);
        var added = loose.Where(k => !Stale(k)).Concat(own).ToList();
        if (added.Count > 0 && list is null)
        {
            if (description.GetPrefixOfNamespace(Dc) is null)
            {
                description.Add(new XAttribute(XNamespace.Xmlns + "dc", Dc.NamespaceName));
            }

            list = new XElement(Rdf + "Bag");
            subject = new XElement(Dc + "subject", list);
            description.Add(subject);
        }

        list?.Add(added.Select(k => new XElement(Rdf + "li", k)));
        if (list is not null && !list.Elements(Rdf + "li").Any())
        {
            subject!.Remove();
        }
    }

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
