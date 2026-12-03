using Ayikla.Core.Analysis;

namespace Ayikla.Core.Review;

/// <summary>
/// Sahne (an) gruplama (Aşama 31): fotoğrafçı bir anı 20–60 sn boyunca, kadrajı biraz değiştirerek çok kez çeker. Seriler
/// (Bölüm 5.6) ve tekil kareler zaman sırasıyla birleştirilir: bir birim sahneye katılır, eğer sahnenin son karesiyle arası
/// ≤ <see cref="MaxGap"/>, sahnenin başlangıcından ≤ <see cref="MaxSpan"/> sonra başlıyor ve sahnenin son karelerinden
/// birine dHash Hamming mesafesi ≤ <see cref="MaxHamming"/>. Seri tek birimdir, bölünmez. Zamansız kare kendi sahnesidir.
/// Sahne bir eleme sebebi değildir; yalnız "her andan en iyisi" filtresi ve karşılaştırma için kullanılır.
/// </summary>
public static class SceneGrouper
{
    /// <summary>Seri eşiğinin (10) iki katı: kadraj biraz değişebilir.</summary>
    public const int MaxHamming = 20;

    public static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(20);

    public static readonly TimeSpan MaxSpan = TimeSpan.FromSeconds(60);

    /// <summary>Benzerlik sahnenin bu kadar son karesine bakılarak ölçülür (kadraj yavaşça kayabilir).</summary>
    private const int Recent = 5;

    /// <returns>Tüm sahneler (tek kareliler dahil); her kare tam bir sahnededir. Üyeler zaman sırasıyla.</returns>
    public static IReadOnlyList<BurstGroup> Group(IReadOnlyList<PhotoMetrics> photos, IReadOnlySet<int> closedEyes, IReadOnlyList<BurstGroup> bursts)
    {
        ArgumentNullException.ThrowIfNull(photos);
        ArgumentNullException.ThrowIfNull(closedEyes);
        ArgumentNullException.ThrowIfNull(bursts);

        DateTime Time(int i) => photos[i].CaptureTime!.Value;

        var inBurst = new bool[photos.Count];
        var units = new List<int[]>();
        foreach (var burst in bursts)
        {
            units.Add([.. burst.Members]);
            foreach (var member in burst.Members)
            {
                inBurst[member] = true;
            }
        }

        var untimed = new List<int>();
        for (var i = 0; i < photos.Count; i++)
        {
            if (photos[i].CaptureTime is null)
            {
                untimed.Add(i);
            }
            else if (!inBurst[i])
            {
                units.Add([i]);
            }
        }

        units.Sort((a, b) => Time(a[0]) != Time(b[0]) ? Time(a[0]).CompareTo(Time(b[0])) : a[0].CompareTo(b[0]));

        var scenes = new List<List<int>>();
        List<int>? current = null;
        DateTime start = default, last = default;
        foreach (var unit in units)
        {
            var first = Time(unit[0]);
            var end = Time(unit[^1]);
            if (current is not null && first - last <= MaxGap && first - start <= MaxSpan && IsNear(photos, unit, current))
            {
                current.AddRange(unit);
                last = end > last ? end : last;
            }
            else
            {
                current = [.. unit];
                scenes.Add(current);
                start = first;
                last = end;
            }
        }

        scenes.AddRange(untimed.Select(i => new List<int> { i }));
        return scenes
            .Select(scene => scene.Count == 1 ? scene : [.. scene.OrderBy(Time).ThenBy(i => i)])
            .Select(members => new BurstGroup(members, BurstGrouper.Recommend(photos, members, closedEyes)))
            .ToList();
    }

    private static bool IsNear(IReadOnlyList<PhotoMetrics> photos, int[] unit, List<int> scene)
    {
        for (var c = Math.Max(0, scene.Count - Recent); c < scene.Count; c++)
        {
            foreach (var u in unit)
            {
                if (DHash.Distance(photos[u].DHash, photos[scene[c]].DHash) <= MaxHamming)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
