using Ayikla.Core.Localization;
using System.Globalization;
using Ayikla.Core.Review;

namespace Ayikla.Core.Actions;

/// <summary>
/// İşlem öncesi özet onay metni (Bölüm 8.3): "143 fotoğraf _Elenenler klasörüne taşınacak (87 bulanık, 31 karanlık,
/// 25 göz kapalı). Devam edilsin mi?" Birden çok sebebi olan kare yalnız ilk sebebinde sayılır (toplam = fotoğraf sayısı).
/// </summary>
public static class ConfirmationText
{
    private static CultureInfo Turkish => L.Culture;

    private static (CullReason Reason, string Label)[] Order =>
    [
        (CullReason.Blurry, L.T("bulanık", "blurry")),
        (CullReason.Dark, L.T("karanlık", "dark")),
        (CullReason.Bright, L.T("patlak", "overexposed")),
        (CullReason.ClosedEyes, L.T("göz kapalı", "eyes closed")),
        (CullReason.Similar, L.T("benzer", "similar")),
    ];

    private static string Photos(int n) => n == 1 ? "photo" : "photos";

    public static string Format(IReadOnlyList<ActionRequest> requests, ActionMode mode)
    {
        ArgumentNullException.ThrowIfNull(requests);

        var rejects = requests.Where(r => r.Kind == ActionKind.Reject).ToList();
        var recommended = requests.Count(r => r.Kind == ActionKind.Recommend);
        var marked = requests.Count(r => r.Kind == ActionKind.Mark && r.Mark is { IsEmpty: false });
        var cleared = requests.Count(r => r.Kind == ActionKind.Mark && r.Mark is not { IsEmpty: false });
        var parts = Breakdown(rejects);
        var count = N(rejects.Count);

        if (mode == ActionMode.TagXmp)
        {
            return XmpText(rejects.Count, parts, recommended, marked, cleared);
        }

        // Taşıma / çöp modunda yıldız ve renk yine XMP ile yazılır (Aşama 29); yalnız puan varsa dosyalar yerinde kalır.
        var written = marked > 0 ? L.T($"{N(marked)} fotoğrafa yıldız / renk etiketi XMP ile yazılacak", $"{N(marked)} {Photos(marked)} will get a star / color label via XMP") : null;
        var marks = (written, cleared) switch
        {
            (_, 0) => written,
            (null, _) => ClearedText(cleared),
            _ => $"{written}; {ClearedText(cleared)}",
        };
        if (rejects.Count == 0)
        {
            return L.T($"{Capitalize(marks ?? string.Empty)}. Dosyalara dokunulmaz. Devam edilsin mi?", $"{Capitalize(marks ?? string.Empty)}. Files are not touched. Continue?");
        }

        var head = mode == ActionMode.MoveToTrash
            ? L.T($"{count} fotoğraf çöp kutusuna gönderilecek ({parts})", $"{count} {Photos(rejects.Count)} will be sent to the Recycle Bin ({parts})")
            : L.T($"{count} fotoğraf {AppConstants.RejectFolderName} klasörüne taşınacak ({parts})", $"{count} {Photos(rejects.Count)} will be moved to the {AppConstants.RejectFolderName} folder ({parts})");
        return L.T($"{head}{(marks is null ? string.Empty : $"; {marks}")}. Devam edilsin mi?", $"{head}{(marks is null ? string.Empty : $"; {marks}")}. Continue?");
    }

    private static string XmpText(int rejects, string parts, int recommended, int marked, int cleared)
    {
        var sentences = new List<string>();
        if (rejects > 0)
        {
            sentences.Add(L.T($"{N(rejects)} fotoğraf XMP ile \"elendi\" olarak etiketlenecek ({parts})", $"{N(rejects)} {Photos(rejects)} will be tagged as \"rejected\" via XMP ({parts})"));
        }

        if (recommended > 0)
        {
            sentences.Add(L.T($"{N(recommended)} önerilen kare yeşil etiket alacak", $"{N(recommended)} recommended {Photos(recommended)} will get a green label"));
        }

        if (marked > 0)
        {
            sentences.Add(L.T($"{N(marked)} fotoğrafa yıldız / renk etiketi yazılacak", $"{N(marked)} {Photos(marked)} will get a star / color label"));
        }

        if (cleared > 0)
        {
            sentences.Add(ClearedText(cleared));
        }

        var joined = Capitalize(string.Join("; ", sentences));
        return L.T($"{joined}. Dosyalara dokunulmaz. Devam edilsin mi?", $"{joined}. Files are not touched. Continue?");
    }

    /// <summary>Dosyada yazılı yıldız ve rengi tümüyle kaldırılan kareler (Aşama 36).</summary>
    private static string ClearedText(int count) =>
        L.T($"{N(count)} fotoğrafın yıldız / renk etiketi kaldırılacak", $"the star / color label of {N(count)} {Photos(count)} will be removed");

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : $"{char.ToUpper(text[0], Turkish)}{text[1..]}";

    private static string Breakdown(IReadOnlyList<ActionRequest> rejects)
    {
        var counts = new int[Order.Length + 1]; // son: elle
        foreach (var request in rejects)
        {
            var index = Array.FindIndex(Order, o => request.Reasons.Contains(o.Reason));
            counts[index >= 0 ? index : Order.Length]++;
        }

        var parts = Order.Select((o, i) => (Count: counts[i], o.Label))
            .Append((Count: counts[Order.Length], Label: L.T("elle", "manual")))
            .Where(p => p.Count > 0)
            .Select(p => $"{N(p.Count)} {p.Label}");
        return string.Join(", ", parts);
    }

    private static string N(int value) => value.ToString("N0", Turkish);
}
