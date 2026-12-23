using Ayikla.Core.Analysis;

namespace Ayikla.Core.Review;

/// <param name="Members">Girdi dizinleri, çekim zamanı sırasıyla.</param>
/// <param name="Recommended">Önerilen karenin girdi dizini (⭐ Önerilen).</param>
public sealed record BurstGroup(IReadOnlyList<int> Members, int Recommended);

/// <summary>
/// Seri çekim / benzer kare gruplama (Bölüm 5.6): iki kare dHash Hamming mesafesi ≤ 10 ve çekim zamanı farkı ≤ 3 sn
/// ise aynı gruba girer; gruplar tek bağlantıyla (zincir) kurulur. Çekim zamanı olmayan kareler gruplanmaz.
/// Önerilen kare: önce göz durumu, sonra keskinlik (önce "bulanık" sayılmayanlar), sonra pozlama.
/// </summary>
public static class BurstGrouper
{
    public const int MaxHamming = 10;

    public static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(3);

    /// <summary>En keskin karenin bu oranı içindeki kareler "eşit keskin" sayılır, aralarından pozlaması iyi olan seçilir.</summary>
    public const double SharpnessTieRatio = 0.90;

    /// <summary>Ortanca parlaklığı bunun altındaki seri karanlıktır: ışık izleri en keskin hücreleri şişirebilir (Aşama 41).</summary>
    public const double NightLuma = 64;

    /// <summary>
    /// Karanlık seride geneli bu kadar kat daha net başka kare varsa kare önerilmez. RealBlur-J'nin 980 gerçek net / sarsıntılı
    /// çiftinde net karenin genel netliği ortanca 2,6 kat yüksek.
    /// </summary>
    public const double ClearlySharperRatio = 1.3;

    /// <param name="closedEyes">Gözü kapalı (olası) karelerin girdi dizinleri; önerilen seçilirken atlanır.</param>
    /// <param name="blurry">Bulanık sayılan karelerin girdi dizinleri; bulanık olmayan varsa önerilmez (Aşama 39).</param>
    public static IReadOnlyList<BurstGroup> Group(
        IReadOnlyList<PhotoMetrics> photos, IReadOnlySet<int> closedEyes, IReadOnlySet<int>? blurry = null)
    {
        ArgumentNullException.ThrowIfNull(photos);
        ArgumentNullException.ThrowIfNull(closedEyes);

        var timed = Enumerable.Range(0, photos.Count)
            .Where(i => photos[i].CaptureTime is not null)
            .OrderBy(i => photos[i].CaptureTime!.Value)
            .ThenBy(i => i)
            .ToArray();

        var parent = Enumerable.Range(0, timed.Length).ToArray();
        for (var a = 0; a < timed.Length; a++)
        {
            var time = photos[timed[a]].CaptureTime!.Value;
            for (var b = a + 1; b < timed.Length && photos[timed[b]].CaptureTime!.Value - time <= MaxGap; b++)
            {
                if (DHash.Distance(photos[timed[a]].DHash, photos[timed[b]].DHash) <= MaxHamming)
                {
                    Union(parent, a, b);
                }
            }
        }

        return Enumerable.Range(0, timed.Length)
            .GroupBy(k => Find(parent, k))
            .Where(g => g.Count() > 1)
            .Select(g => g.Order().ToList()) // zaman sırasındaki konumlar
            .OrderBy(positions => positions[0])
            .Select(positions => positions.Select(k => timed[k]).ToList())
            .Select(members => new BurstGroup(members, Recommend(photos, members, closedEyes, blurry)))
            .ToList();
    }

    /// <summary>Grubun önerilen karesi: önce göz açık, sonra keskinlik, sonra pozlama (sahneler de kullanır, Aşama 31).</summary>
    internal static int Recommend(
        IReadOnlyList<PhotoMetrics> photos, IReadOnlyList<int> members, IReadOnlySet<int> closedEyes, IReadOnlySet<int>? blurry)
    {
        var open = members.Where(m => !closedEyes.Contains(m)).ToList();
        var pool = open.Count > 0 ? open : members.ToList();

        // Bulanık elemesinden önce: ışık izi, izli kareyi "bulanık" sayılmaktan da kurtarır.
        var medianLuma = members.Select(m => photos[m].MeanLuma).Order().ElementAt(members.Count / 2);
        if (medianLuma < NightLuma && !pool.All(m => photos[m].FaceSharpness is not null))
        {
            pool = WithoutLightTrails(photos, pool);
        }

        // Yüzler karşılaştırılamıyorsa kare skoru kullanılır; o da karanlıkta düşer: aydınlık ama bulanık kare, karanlık ama
        // net olanı geçebilir (Aşama 39). Eşik motorunun kararı kullanılır; skoru burada telafi etmek pozlama serisinde
        // karanlık kareyi öne çıkarabilirdi. Her adayda yüz varsa gerekmez: yüzü net, fonu yumuşak kare elenirdi.
        if (blurry is not null && !pool.All(m => photos[m].FaceSharpness is not null) && pool.Any(m => !blurry.Contains(m)))
        {
            pool.RemoveAll(blurry.Contains);
        }

        // Yüz her adayda bulunduysa odak kontrolü yüzden yapılır (Bölüm 5.2.4); aksi halde yüz skoru
        // karşılaştırılamaz (yüz bulunmayan kare avantajlı olurdu), kare keskinliği kullanılır.
        var byFace = pool.All(m => photos[m].FaceSharpness is not null);
        double Sharpness(int m) => byFace ? photos[m].FaceSharpness!.Value : photos[m].Sharpness;

        var sharpest = pool.Max(Sharpness);

        return pool
            .Where(m => Sharpness(m) >= SharpnessTieRatio * sharpest)
            .OrderBy(m => ExposurePenalty(photos[m], medianLuma))
            .ThenByDescending(Sharpness)
            .ThenBy(m => photos[m].CaptureTime)
            .First();
    }

    /// <summary>
    /// Geneli belirgin daha net bir başka kare varken elenenler çıkarılır (Aşama 41): sarsıntıda uzayan ışık izleri en keskin
    /// 3 hücreyi şişirir, karenin geri kalanı bulanıktır. Gündüz uygulanmaz: konusu net, fonu bilerek yumuşak kare elenirdi.
    /// </summary>
    private static List<int> WithoutLightTrails(IReadOnlyList<PhotoMetrics> photos, List<int> pool)
    {
        if (pool.Any(m => photos[m].OverallSharpness is null))
        {
            return pool;
        }

        // Genel netliğe göre azalan: yalnız yeterince net olanlara bakılır, benzer karelerden oluşan uzun seride hemen biter.
        // Daha parlak kare yalnız kontrastı yüzünden net görünmesin diye parlaklığı telafi edilmiş oran da aranır.
        var ranked = pool
            .Select(m => (Photo: photos[m], Overall: photos[m].OverallSharpness!.Value))
            .Select(x => (x.Photo, x.Overall, Compensated: x.Overall / Math.Pow(Math.Max(x.Photo.MeanLuma, 1), ThresholdEngine.DarkSharpnessExponent)))
            .OrderByDescending(x => x.Overall)
            .ToArray();

        bool HasClearlySharper(PhotoMetrics photo)
        {
            var needed = ClearlySharperRatio * photo.OverallSharpness!.Value;
            var neededCompensated = needed / Math.Pow(Math.Max(photo.MeanLuma, 1), ThresholdEngine.DarkSharpnessExponent);
            foreach (var other in ranked)
            {
                if (other.Overall < needed)
                {
                    return false;
                }

                // Kadraj aynı olmalı (seri zinciri ve sahne kayabilir); yüzü ölçülen kare, yüzü olmayan için elenmez.
                if (other.Compensated >= neededCompensated
                    && (photo.FaceSharpness is null || other.Photo.FaceSharpness is not null)
                    && DHash.Distance(other.Photo.DHash, photo.DHash) <= MaxHamming)
                {
                    return true;
                }
            }

            return false;
        }

        // En yüksek genel netlikteki kare hiç elenmez: havuz boşalamaz.
        return pool.Where(m => !HasClearlySharper(photos[m])).ToList();
    }

    /// <summary>Kırpılmış + karanlık piksel oranı ve grubun ortanca parlaklığından uzaklık.</summary>
    private static double ExposurePenalty(PhotoMetrics photo, double medianLuma) =>
        photo.ClippedRatio + photo.DarkRatio + (Math.Abs(photo.MeanLuma - medianLuma) / 255);

    private static int Find(int[] parent, int i)
    {
        while (parent[i] != i)
        {
            parent[i] = parent[parent[i]];
            i = parent[i];
        }

        return i;
    }

    private static void Union(int[] parent, int a, int b)
    {
        var ra = Find(parent, a);
        var rb = Find(parent, b);
        if (ra != rb)
        {
            parent[Math.Max(ra, rb)] = Math.Min(ra, rb);
        }
    }
}
