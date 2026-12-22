using Ayikla.Core.Localization;
using System.Text;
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
    /// <param name="onFile"><see cref="ActionKind.Mark"/> için dosyadan okunmuş işaret: kaldırılan yıldız / renk silinir (Aşama 36).</param>
    /// <param name="embedded">JPEG'in içindeki işaret: kaldırılan alan onda yazılıysa silinmez, açıkça 0 / boş yazılır (Aşama 37).</param>
    /// <param name="embedded">JPEG'in içindeki işaret (Aşama 37): yalnız ondan farklı alan yazılır, kaldırılan açıkça 0 / boş olur.</param>
    public static string Create(ActionKind kind, PhotoMark? mark = null, IReadOnlyList<CullReason>? reasons = null, bool recommended = false, PhotoMark? onFile = null, PhotoMark? embedded = null)
    {
        if (!recommended)
        {
            Check(kind, mark, onFile ?? embedded);
        }

        var (rating, label) = NewFields(mark, onFile, embedded);
        var description = new XElement(
            Rdf + "Description",
            new XAttribute(Rdf + "about", string.Empty),
            new XAttribute(XNamespace.Xmlns + "xmp", Xmp.NamespaceName));
        Apply(description, kind, rating, label, TakesAutomaticGreen(kind, mark, recommended, embedded));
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
    public static string Merge(string existing, ActionKind kind, PhotoMark? mark = null, IReadOnlyList<CullReason>? reasons = null, bool recommended = false, PhotoMark? onFile = null, PhotoMark? embedded = null)
    {
        Check(kind, mark, onFile);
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
        // Aşama 36: yalnız dosyadan okunduğundan beri değiştirilen alan yazılır; arada Lightroom'da değişen diğer alan ezilmez.
        var known = onFile ?? PhotoMark.None;
        var ratingChanged = kind == ActionKind.Mark && (rejected || mark!.Rating != known.Rating);
        var labelChanged = kind == ActionKind.Mark && (rejectRed || mark!.Label != known.Label);
        // Otomatik yeşil yalnız boş etikete yazılır: başka renk ya da tanınmayan ad (özel etiket kümesi) korunur.
        var labels = Values(rdf, Xmp + "Label").Where(l => l.Length > 0).ToList();
        var free = rejectRed || labels.All(l => l == "Green") || (labelChanged && mark!.Label == ColorLabel.None);
        var green = free && TakesAutomaticGreen(kind, mark, recommended, embedded);
        XName[] replaced = kind switch
        {
            ActionKind.Reject => [Xmp + "Rating", Xmp + "Label"],
            ActionKind.Mark => [.. (ratingChanged ? [Xmp + "Rating"] : Array.Empty<XName>()),
                .. (labelChanged || green ? [Xmp + "Label"] : Array.Empty<XName>())],
            _ => [.. (green ? [Xmp + "Label"] : Array.Empty<XName>()), .. (rejected ? [Xmp + "Rating"] : Array.Empty<XName>())],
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

        Apply(
            description,
            kind,
            ratingChanged && (mark!.Rating > 0 || (embedded?.Rating > 0 && !rejected)) ? mark.Rating : null,
            labelChanged && (mark!.Label != ColorLabel.None || (embedded is { Label: not ColorLabel.None } && !rejectRed)) ? mark.Label : null,
            green);
        ApplyKeywords(rdf, description, kind, reasons ?? [], clearsReject: rejected, recommended);
        var body = document.ToString(SaveOptions.DisableFormatting);
        return document.Declaration is { } declaration ? $"{declaration}{body}" : body;
    }

    /// <summary>
    /// Sidecar'daki yıldız ve renk (Aşama 36). −1 puan "elendi" işaretidir: yıldız sayılmaz, uygulamanın onunla yazdığı
    /// kırmızı etiket de gösterilmez. Tanınmayan renk adı (özel etiket kümesi) yok sayılır.
    /// </summary>
    /// <exception cref="XmpFormatException">İçerik geçerli bir XMP değil.</exception>
    public static PhotoMark ReadMark(string xmp)
    {
        var (rating, label) = ReadFields(xmp);
        return new PhotoMark(rating ?? 0, label ?? ColorLabel.None);
    }

    /// <summary><see cref="ReadMark"/> gibi, ama yazılı olmayan alan null: o alan fotoğrafın içinden okunabilir (Aşama 37).</summary>
    internal static (int? Rating, ColorLabel? Label) ReadFields(string xmp)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(xmp);
        }
        catch (XmlException ex)
        {
            throw new XmpFormatException(L.T($"XMP okunamadı: {ex.Message}", $"Could not read XMP: {ex.Message}"), ex);
        }

        if (document.Descendants(Rdf + "RDF").FirstOrDefault() is not { } rdf)
        {
            return default;
        }

        var ratings = Values(rdf, Xmp + "Rating");
        int? rating = ratings.Count == 0 ? null : double.TryParse(ratings.FirstOrDefault(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value)
            && value is >= 1 and <= 5 ? (int)value : 0;
        if (Values(rdf, Xmp + "Label").FirstOrDefault() is not { } name)
        {
            return (rating, null);
        }

        var label = Enum.GetValues<ColorLabel>().FirstOrDefault(l => string.Equals(l.ToString(), name, StringComparison.OrdinalIgnoreCase));
        return (rating, label == ColorLabel.Red && ratings.Contains("-1") ? ColorLabel.None : label);
    }

    /// <summary>
    /// <c>ad.xmp</c> kimin? Lightroom onu aynı adlı RAW'a bağlar. Öğede (DNG dışı) RAW varsa sidecar onundur; RAW
    /// yoksa yalnız klasörde aynı adlı başka fotoğraf dosyası yoksa (örn. <c>IMG_2.NEF</c> yanında ayrı öğe
    /// <c>IMG_2.HEIC</c>) bu öğenindir. Böylece başka bir fotoğrafın düzenlemeleri taşınmaz ya da "elendi" etiketlenmez.
    /// Aynı adlı ikinci bir RAW da varsa (iki gövde: <c>DSC_1.NEF</c> + <c>DSC_1.ARW</c>) kimin olduğu bilinemez: hiçbirinin
    /// sayılmaz, yerinde kalır (Aşama 35). Diğeri taşınınca son kalanın olur.
    /// </summary>
    /// <param name="sameName">Klasördeki aynı adlı (uzantı hariç) dosyalar; öğeninkiler de olabilir.</param>
    internal static bool Owns(PhotoItem item, IEnumerable<string> sameName)
    {
        static bool IsCameraRaw(string file) => SupportedFormats.IsRaw(file) && !file.EndsWith(".dng", StringComparison.OrdinalIgnoreCase);

        var own = new HashSet<string>(item.Files, StringComparer.OrdinalIgnoreCase);
        var others = sameName.Where(f => SupportedFormats.IsSupported(f) && !own.Contains(f));
        return item.Files.Any(IsCameraRaw) ? !others.Any(IsCameraRaw) : !others.Any();
    }

    /// <summary>BOM'suz sidecar UTF-8 değilse okuma hata verir: U+FFFD ile yazılsa geri alma özgün baytları getiremezdi.</summary>
    private static readonly UTF8Encoding StrictUtf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Sidecar'ı kodlamasıyla okur (Aşama 18): yazarken aynı kodlama ve BOM kullanılır; UTF-16 sidecar UTF-8'e dönmez.
    /// BOM yoksa UTF-8 (BOM'suz) kabul edilir.
    /// </summary>
    /// <exception cref="DecoderFallbackException">BOM'suz ve UTF-8 değil (ör. Latin-1).</exception>
    internal static (string Text, Encoding Encoding) ReadFile(string path)
    {
        var bytes = File.ReadAllBytes(path);
        Encoding encoding = bytes switch
        {
            [0xEF, 0xBB, 0xBF, ..] => new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
            [0xFF, 0xFE, ..] => new UnicodeEncoding(bigEndian: false, byteOrderMark: true),
            [0xFE, 0xFF, ..] => new UnicodeEncoding(bigEndian: true, byteOrderMark: true),
            _ => StrictUtf8NoBom, // geçersiz bayt (Latin-1 sidecar) → DecoderFallbackException: dosyaya dokunulmaz
        };
        var preamble = encoding.GetPreamble().Length;
        return (encoding.GetString(bytes, preamble, bytes.Length - preamble), encoding);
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

    private static void Check(ActionKind kind, PhotoMark? mark, PhotoMark? onFile = null)
    {
        if (kind == ActionKind.Mark && (mark is null || (mark.IsEmpty && onFile is not { IsEmpty: false })))
        {
            throw new ArgumentException("Yıldız / renk isteğinde yazılacak değer yok.", nameof(mark));
        }
    }

    /// <summary>Önerilen kare yeşil etiket alır; yıldız isteğinde kullanıcı renk vermediyse.</summary>
    private static bool TakesAutomaticGreen(ActionKind kind, PhotoMark? mark, bool recommended, PhotoMark? embedded) =>
        (kind == ActionKind.Recommend || (kind == ActionKind.Mark && recommended && mark!.Label == ColorLabel.None))
        && (embedded is null || embedded.Label is ColorLabel.None or ColorLabel.Green); // fotoğrafın içindeki renk gizlenmez (Aşama 37)

    /// <summary>
    /// Yeni sidecar'a yazılacak alanlar: kullanıcının değiştirdikleri (<paramref name="onFile"/>'dan farklı) ve fotoğrafın içinde
    /// zaten yazılı olmayanlar (Aşama 37). Yazılmayacak alan null.
    /// </summary>
    internal static (int? Rating, ColorLabel? Label) NewFields(PhotoMark? mark, PhotoMark? onFile, PhotoMark? embedded)
    {
        var known = onFile ?? PhotoMark.None;
        var photo = embedded ?? PhotoMark.None;
        return mark is null ? default : (
            mark.Rating != known.Rating && mark.Rating != photo.Rating ? mark.Rating : null,
            mark.Label != known.Label && mark.Label != photo.Label ? mark.Label : null);
    }

    /// <param name="rating">Yazılacak puan (0: açıkça puansız); null ise yazılmaz.</param>
    /// <param name="label">Yazılacak renk (<see cref="ColorLabel.None"/>: açıkça boş); null ise yazılmaz.</param>
    private static void Apply(XElement description, ActionKind kind, int? rating, ColorLabel? label, bool green)
    {
        switch (kind)
        {
            case ActionKind.Reject:
                description.SetAttributeValue(Xmp + "Rating", "-1");
                description.SetAttributeValue(Xmp + "Label", "Red");
                break;
            case ActionKind.Mark:
                if (rating is { } stars)
                {
                    description.SetAttributeValue(Xmp + "Rating", stars.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }

                if (label is { } color)
                {
                    description.SetAttributeValue(Xmp + "Label", color == ColorLabel.None ? string.Empty : color.ToString()); // Lightroom varsayılan adları
                }

                break;
        }

        if (green)
        {
            description.SetAttributeValue(Xmp + "Label", "Green");
        }
    }
}

public sealed class XmpFormatException(string message, Exception? inner = null) : Exception(message, inner);
