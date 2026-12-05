using System.Runtime.CompilerServices;
using Ayikla.Core.Analysis;

namespace Ayikla.Core.Review;

/// <summary>
/// Kişiye özel göz açıklığı tabanı (Aşama 28). Yerel modelin göz kapağı ölçüsü kişiden kişiye genellenmez (gülen, dar gözlü,
/// gözlüklü kişide açık gözde de düşük) ama aynı kişide karşılaştırılabilir: seri çekimi olmayan karede yüz, aynı kişinin
/// çekimdeki olağan açıklığıyla karşılaştırılır. Kişi, görünüm imzasıyla (kıyafet / saç / ten, Aşama 15) açgözlü kümedir;
/// eğitilmiş yüz tanıma yoktur, eşleşme "olası"dır.
/// </summary>
public static class PersonBaselines
{
    /// <summary>Tabanın güvenilmesi için kişinin göründüğü en az kare sayısı.</summary>
    public const int MinFrames = 4;

    /// <summary>Taban açıklığın üst çeyreği: kişinin kırptığı / güldüğü kareler tabanı düşürmez.</summary>
    public const double Quantile = 0.75;

    /// <summary>Bu tabanın altında kişi kuralı uygulanmaz (dar gözlü / hep gülümseyen kişi: model ölçüsü açık gözde de düşük).</summary>
    public const double MinBaseline = 0.5;

    /// <summary>İki kişiye uzaklıkları bu kadar yakın yüz hangisine ait olduğu belli olmadığından kimseye verilmez.</summary>
    public const double AmbiguityMargin = 0.05;

    private sealed record Memoized(int Count, IReadOnlyDictionary<FaceAppearance, double> Baselines);

    private static readonly ConditionalWeakTable<IReadOnlyList<PhotoMetrics>, Memoized> Memo = new();

    /// <summary>
    /// Model yüzünün görünüm imzası → kişinin tabanı; tabanı olmayan (az kare, düşük taban, model dışı) yüz sözlükte yoktur.
    /// Metrik listesi başına bir kez hesaplanır (kaydırıcı değişikliği &lt; 100 ms, Bölüm 6.7): liste yerinde değiştirilmemelidir.
    /// </summary>
    public static IReadOnlyDictionary<FaceAppearance, double> For(IReadOnlyList<PhotoMetrics> batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (Memo.TryGetValue(batch, out var memo) && memo.Count == batch.Count)
        {
            return memo.Baselines;
        }

        var baselines = Compute(batch);
        Memo.AddOrUpdate(batch, new Memoized(batch.Count, baselines)); // liste uzadıysa (yerinde değişti) yeniden hesaplanır
        return baselines;
    }

    private static IReadOnlyDictionary<FaceAppearance, double> Compute(IReadOnlyList<PhotoMetrics> batch)
    {
        var people = new List<List<(int Frame, FaceMetrics Face)>>();
        for (var frame = 0; frame < batch.Count; frame++)
        {
            foreach (var face in batch[frame].Faces ?? [])
            {
                // Kıyafeti görünmeyen (yakın plan) yüz yalnız saç / tenle eşleşir ve farklı kişileri birleştirir (inceleme): dışarıda.
                if (!face.ByModel || face.Openness is null || face.Appearance is not { Clothing.Length: > 0 } look)
                {
                    continue;
                }

                // En yakın kişi (ilk eşleşen değil); karede kişi başına bir yüz: üniformalı / benzer giyinmiş kalabalık tek
                // kişi sayılmasın. İki kişiye neredeyse eşit yakın yüz kimseye verilmez.
                // Sıralama / LINQ listeleri yerine tek geçiş: 5.000 karede binlerce geçici liste oluşmasın.
                List<(int Frame, FaceMetrics Face)>? best = null;
                var nearest = People.MatchDistance;
                var runnerUp = double.PositiveInfinity;
                foreach (var person in people)
                {
                    if (person[^1].Frame == frame) continue;
                    var distance = People.Distance(person[0].Face.Appearance!, look);
                    if (distance < nearest)
                    {
                        runnerUp = nearest < People.MatchDistance ? nearest : runnerUp;
                        nearest = distance;
                        best = person;
                    }
                    else if (distance < People.MatchDistance && distance < runnerUp)
                    {
                        runnerUp = distance;
                    }
                }
                if (best is null)
                {
                    people.Add([(frame, face)]);
                }
                else if (runnerUp - nearest >= AmbiguityMargin)
                {
                    best.Add((frame, face));
                }
            }
        }

        var result = new Dictionary<FaceAppearance, double>(ReferenceEqualityComparer.Instance);
        foreach (var person in people.Where(p => p.Count >= MinFrames))
        {
            var openness = person.Select(e => e.Face.Openness!.Value).Order().ToList();
            var baseline = openness[(int)Math.Floor((openness.Count - 1) * Quantile)];
            if (baseline < MinBaseline)
            {
                continue;
            }

            foreach (var (_, face) in person)
            {
                result[face.Appearance!] = baseline;
            }
        }

        return result;
    }
}
