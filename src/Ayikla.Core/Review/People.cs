using System.Runtime.CompilerServices;
using Ayikla.Core.Analysis;

namespace Ayikla.Core.Review;

/// <summary>Kullanıcının seçtiği önemli kişi (Aşama 15): ad ve seçildiği yüzün görünüm imzası.</summary>
public sealed record ImportantPerson(string Name, FaceAppearance Reference);

/// <summary>
/// Önemli kişi eşleme (Aşama 15). Bu eşleşme yüz tanıma değildir: kıyafet, saç ve ten renginin
/// histogram uzaklığıdır. Düğünde gelinlik / takım kişiyi çoğunlukla ayırır; benzer giyinmiş kişiler karışabilir, eşleşme
/// "olası"dır.
/// </summary>
public static class People
{
    /// <summary>Olası kişi eşleşmesi için uzaklık sınırı (0 = aynı görünüm, 1 = tümüyle farklı).</summary>
    public const double MatchDistance = 0.35;

    /// <summary>İki seçili kişi neredeyse aynı uzaklıktaysa tahmin yerine eşleşme yok denir.</summary>
    public const double AmbiguityMargin = 0.05;

    public const double ClothingWeight = 0.5;

    public const double HairWeight = 0.3;

    public const double SkinWeight = 0.2;

    /// <summary>Ten (Cr, Cb / 255) farkı bu ölçekle 0–1'e taşınır: 0,1 fark tümüyle farklı ten.</summary>
    public const double SkinScale = 10;

    /// <summary>
    /// Ağırlıklı uzaklık: histogramlarda Bhattacharyya, tende ölçekli Öklid. İki imzada da bulunmayan bölge (kadraj dışı
    /// kıyafet) ağırlıktan düşer; ortak bölge yoksa 1.
    /// </summary>
    public static double Distance(FaceAppearance a, FaceAppearance b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        var total = 0.0;
        var weight = 0.0;
        if (Comparable(a.Clothing, b.Clothing))
        {
            total += ClothingWeight * Bhattacharyya(a.Clothing, b.Clothing);
            weight += ClothingWeight;
        }

        if (Comparable(a.Hair, b.Hair))
        {
            total += HairWeight * Bhattacharyya(a.Hair, b.Hair);
            weight += HairWeight;
        }

        if (a.Skin.Length == 2 && b.Skin.Length == 2)
        {
            var skin = Math.Sqrt(Math.Pow(a.Skin[0] - b.Skin[0], 2) + Math.Pow(a.Skin[1] - b.Skin[1], 2));
            total += SkinWeight * Math.Min(1, skin * SkinScale);
            weight += SkinWeight;
        }

        return weight <= 0 ? 1 : total / weight;
    }

    /// <summary>En yakın önemli kişi; hiçbiri <see cref="MatchDistance"/> altında değilse ya da imza yoksa null.</summary>
    public static ImportantPerson? Match(FaceAppearance? face, IReadOnlyList<ImportantPerson> people)
    {
        ArgumentNullException.ThrowIfNull(people);
        if (face is null)
        {
            return null;
        }

        // Kişi seçimi değişince 5000 karede her yüz eşik motorunda, sayaçta ve filtrede eşlenir (Bölüm 6.7, < 100 ms):
        // aynı kişi listesi (aynı örnek) için son sonuç yüz başına saklanır. Liste yerinde değiştirilmemelidir.
        if (LastMatch.TryGetValue(face, out var memo) && ReferenceEquals(memo.People, people))
        {
            return memo.Person;
        }

        ImportantPerson? best = null;
        var bestDistance = MatchDistance;
        var runnerUp = double.PositiveInfinity;
        foreach (var person in people)
        {
            var distance = Distance(face, person.Reference);
            if (distance < bestDistance)
            {
                runnerUp = bestDistance < MatchDistance ? bestDistance : runnerUp;
                (best, bestDistance) = (person, distance);
            }
            else if (distance < MatchDistance && distance < runnerUp)
            {
                runnerUp = distance;
            }
        }

        if (runnerUp - bestDistance < AmbiguityMargin) best = null;

        LastMatch.AddOrUpdate(face, new MatchMemo(people, best));
        return best;
    }

    /// <summary>
    /// Açgözlü kümeleme (kişi seçimi ekranı): her imza, ilk üyesine <see cref="MatchDistance"/>'tan yakın olduğu ilk kümeye
    /// girer, yoksa yeni küme açar. Kümeler büyükten küçüğe, üyeler girdi sırasıyla.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<int>> Cluster(IReadOnlyList<FaceAppearance> faces)
    {
        ArgumentNullException.ThrowIfNull(faces);
        var clusters = new List<List<int>>();
        for (var i = 0; i < faces.Count; i++)
        {
            var home = clusters.FirstOrDefault(c => Distance(faces[c[0]], faces[i]) < MatchDistance);
            if (home is null)
            {
                clusters.Add([i]);
            }
            else
            {
                home.Add(i);
            }
        }

        return clusters.OrderByDescending(c => c.Count).ThenBy(c => c[0]).Select(c => (IReadOnlyList<int>)c).ToList();
    }

    /// <summary>
    /// Odaklı kopya: her karede yalnız önemli kişilerle eşleşen yüzler kalır, adlarıyla. Odak yoksa girdi aynen döner.
    /// </summary>
    public static IReadOnlyList<PhotoMetrics> Focused(IReadOnlyList<PhotoMetrics> batch, IReadOnlyList<ImportantPerson> people)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(people);
        if (people.Count == 0)
        {
            return batch;
        }

        return batch.Select(m => m with
        {
            Faces = (m.Faces ?? [])
                .Select(f => (Face: f, Person: Match(f.Appearance, people)))
                .Where(p => p.Person is not null)
                .Select(p => p.Face with { PersonName = p.Person!.Name })
                .ToList(),
        }).ToList();
    }

    private static bool Comparable(float[] a, float[] b) => a.Length > 0 && a.Length == b.Length;

    private sealed record MatchMemo(IReadOnlyList<ImportantPerson> People, ImportantPerson? Person);

    private static readonly ConditionalWeakTable<FaceAppearance, MatchMemo> LastMatch = new();

    /// <summary>Histogram kutularının karekökleri; histogram başına bir kez hesaplanır (dizi değişmez kabul edilir).</summary>
    private static readonly ConditionalWeakTable<float[], double[]> Roots = new();

    private static double[] RootsOf(float[] histogram) =>
        Roots.GetValue(histogram, h => h.Select(v => Math.Sqrt(Math.Max(0, v))).ToArray());

    /// <summary>Normalize histogramlar arasında Bhattacharyya uzaklığı: √(1 − Σ √aᵢ·√bᵢ).</summary>
    private static double Bhattacharyya(float[] a, float[] b)
    {
        var (ra, rb) = (RootsOf(a), RootsOf(b));
        var coefficient = 0.0;
        for (var i = 0; i < ra.Length; i++)
        {
            coefficient += ra[i] * rb[i];
        }

        return Math.Sqrt(Math.Max(0, 1 - coefficient));
    }
}
