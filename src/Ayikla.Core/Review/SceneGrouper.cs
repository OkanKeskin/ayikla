using Ayikla.Core.Analysis;

namespace Ayikla.Core.Review;

/// <summary>
/// Sahne (an) gruplama (Aşama 31): fotoğrafçı bir anı 20–60 sn boyunca, kadrajı biraz değiştirerek çok kez çeker. Seriler
/// (Bölüm 5.6) ve tekil kareler zaman sırasıyla birleştirilir: bir birim, açık sahnelerden ona benzeyen en sonuncusuna
/// katılır — sahnenin son karesiyle arası ≤ <see cref="MaxGap"/>, sahnenin başlangıcından ≤ <see cref="MaxSpan"/> sonra
/// başlıyor ve sahnenin son karelerinden birine dHash Hamming mesafesi ≤ <see cref="MaxHamming"/>. İç içe çekilen iki kadraj
/// (iki kamera) ayrı sahnelerde kalır. Seri tek birimdir, bölünmez. Zamansız kare kendi sahnesidir. En iyi kare serinin
/// önerileni ve tekil kareler arasından seçilir.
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
    public static IReadOnlyList<BurstGroup> Group(
        IReadOnlyList<PhotoMetrics> photos, IReadOnlySet<int> closedEyes, IReadOnlyList<BurstGroup> bursts, IReadOnlySet<int>? blurry = null)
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

        // Açık sahneler (Aşama 31 incelemesi): iki kamera ya da geniş / dar kadraj iç içe çekince her biri kendi sahnesinde
        // kalsın. Birim, ona benzeyen en son açık sahneye katılır; süresi dolan sahne kapanır.
        var scenes = new List<OpenScene>();
        var open = new List<OpenScene>();
        foreach (var unit in units)
        {
            var first = Time(unit[0]);
            var end = Time(unit[^1]);
            open.RemoveAll(scene => first - scene.Last > MaxGap || first - scene.Start > MaxSpan);

            OpenScene? target = null;
            foreach (var scene in open)
            {
                if ((target is null || scene.Last > target.Last) && IsNear(photos, unit, scene.Members))
                {
                    target = scene;
                }
            }

            if (target is null)
            {
                target = new OpenScene(first);
                scenes.Add(target);
                open.Add(target);
            }

            target.Members.AddRange(unit);
            target.Last = end > target.Last ? end : target.Last;
        }

        // En iyi kare yalnız serinin önerileni ve tekil kareler arasından (Aşama 31 incelemesi): sahne, serinin "benzer"
        // dediği bir kareyi en iyi göstermesin.
        var candidate = Enumerable.Repeat(true, photos.Count).ToArray();
        foreach (var burst in bursts)
        {
            foreach (var member in burst.Members.Where(m => m != burst.Recommended))
            {
                candidate[member] = false;
            }
        }

        return scenes
            .Select(scene => scene.Members.Count == 1 ? scene.Members : [.. scene.Members.OrderBy(Time).ThenBy(i => i)])
            .Concat(untimed.Select(i => new List<int> { i }))
            .Select(members => new BurstGroup(
                members,
                members.Count == 1 ? members[0] : BurstGrouper.Recommend(photos, members.Where(m => candidate[m]).ToList(), closedEyes, blurry)))
            .ToList();
    }

    private sealed class OpenScene(DateTime start)
    {
        public List<int> Members { get; } = [];

        public DateTime Start { get; } = start;

        public DateTime Last { get; set; } = start;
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
