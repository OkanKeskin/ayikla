using System.Globalization;
using Ayikla.Core.Review;

namespace Ayikla.Core.Actions;

/// <summary>
/// İşlem öncesi özet onay metni (Bölüm 8.3): "143 fotoğraf _Elenenler klasörüne taşınacak (87 bulanık, 31 karanlık,
/// 25 göz kapalı). Devam edilsin mi?" Birden çok sebebi olan kare yalnız ilk sebebinde sayılır (toplam = fotoğraf sayısı).
/// </summary>
public static class ConfirmationText
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private static readonly (CullReason Reason, string Label)[] Order =
    [
        (CullReason.Blurry, "bulanık"),
        (CullReason.Dark, "karanlık"),
        (CullReason.Bright, "patlak"),
        (CullReason.ClosedEyes, "göz kapalı"),
        (CullReason.Similar, "benzer"),
    ];

    public static string Format(IReadOnlyList<ActionRequest> requests, ActionMode mode)
    {
        ArgumentNullException.ThrowIfNull(requests);

        var rejects = requests.Where(r => r.Kind == ActionKind.Reject).ToList();
        var recommended = requests.Count(r => r.Kind == ActionKind.Recommend);
        var parts = Breakdown(rejects);
        var count = N(rejects.Count);

        return mode switch
        {
            ActionMode.MoveToRejectFolder => $"{count} fotoğraf {AppConstants.RejectFolderName} klasörüne taşınacak ({parts}). Devam edilsin mi?",
            ActionMode.MoveToTrash => $"{count} fotoğraf çöp kutusuna gönderilecek ({parts}). Devam edilsin mi?",
            _ => XmpText(rejects.Count, parts, recommended),
        };
    }

    private static string XmpText(int rejects, string parts, int recommended)
    {
        var sentences = new List<string>();
        if (rejects > 0)
        {
            sentences.Add($"{N(rejects)} fotoğraf XMP ile \"elendi\" olarak etiketlenecek ({parts})");
        }

        if (recommended > 0)
        {
            sentences.Add($"{N(recommended)} önerilen kare yeşil etiket alacak");
        }

        var head = string.Join("; ", sentences);
        return $"{char.ToUpper(head[0], Turkish)}{head[1..]}. Dosyalara dokunulmaz. Devam edilsin mi?";
    }

    private static string Breakdown(IReadOnlyList<ActionRequest> rejects)
    {
        var counts = new int[Order.Length + 1]; // son: elle
        foreach (var request in rejects)
        {
            var index = Array.FindIndex(Order, o => request.Reasons.Contains(o.Reason));
            counts[index >= 0 ? index : Order.Length]++;
        }

        var parts = Order.Select((o, i) => (Count: counts[i], o.Label))
            .Append((Count: counts[Order.Length], Label: "elle"))
            .Where(p => p.Count > 0)
            .Select(p => $"{N(p.Count)} {p.Label}");
        return string.Join(", ", parts);
    }

    private static string N(int value) => value.ToString("N0", Turkish);
}
