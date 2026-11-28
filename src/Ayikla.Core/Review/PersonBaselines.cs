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

    private static readonly ConditionalWeakTable<IReadOnlyList<PhotoMetrics>, IReadOnlyDictionary<FaceAppearance, double>> Memo = new();

    /// <summary>
    /// Model yüzünün görünüm imzası → kişinin tabanı; tabanı olmayan (az kare, düşük taban, model dışı) yüz sözlükte yoktur.
    /// Metrik listesi başına bir kez hesaplanır (kaydırıcı değişikliği &lt; 100 ms, Bölüm 6.7): liste yerinde değiştirilmemelidir.
    /// </summary>
    public static IReadOnlyDictionary<FaceAppearance, double> For(IReadOnlyList<PhotoMetrics> batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        return Memo.GetValue(batch, Compute);
    }

    private static IReadOnlyDictionary<FaceAppearance, double> Compute(IReadOnlyList<PhotoMetrics> batch)
    {
        var people = new List<List<(int Frame, FaceMetrics Face)>>();
        for (var frame = 0; frame < batch.Count; frame++)
        {
            foreach (var face in batch[frame].Faces ?? [])
            {
                if (!face.ByModel || face.Openness is null || face.Appearance is not { } look)
                {
                    continue;
                }

                // Karede kişi başına bir yüz: üniformalı / benzer giyinmiş kalabalık tek kişi sayılmasın.
                var home = people.FirstOrDefault(p => p[^1].Frame != frame && People.Distance(p[0].Face.Appearance!, look) < People.MatchDistance);
                if (home is null)
                {
                    people.Add([(frame, face)]);
                }
                else
                {
                    home.Add((frame, face));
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
