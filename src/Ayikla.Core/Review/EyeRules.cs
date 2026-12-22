using Ayikla.Core.Localization;
using Ayikla.Core.Analysis;
using System.Globalization;

namespace Ayikla.Core.Review;

/// <summary>
/// Göz kapalı (olası) kuralları (Bölüm 5.5.3–5.5.4). Asıl güvenilir yöntem göreceli karşılaştırmadır: aynı seri grubunda
/// konumla eşleşen yüzün açıklığı, gruptaki en açık halinin belirli oranının altındaysa işaretlenir (Orta güven).
/// Grupsuz ya da eşleşmeyen yüzde yalnızca çok düşük mutlak açıklık işaretlenir (Düşük güven). Grupta ve çiftte açıklama
/// kişiyi soldan sırasıyla belirtir.
/// </summary>
internal static class EyeRules
{
    /// <summary>Eşleşme: merkezler arası uzaklık &lt; bu oran × yüz genişliği.</summary>
    public const double MatchDistance = 0.5;

    public const double MinWidthRatio = 0.7;
    public const double MaxWidthRatio = 1.4;

    private static CultureInfo Turkish => L.Culture;

    /// <summary>Göreceli oran: Düşük 0,40 · Orta 0,50 (spec) · Yüksek 0,60.</summary>
    public static double Ratio(Sensitivity sensitivity) => sensitivity switch
    {
        Sensitivity.Low => 0.40,
        Sensitivity.High => 0.60,
        _ => 0.50,
    };

    /// <summary>
    /// Tekil (grupsuz) mutlak eşik: Düşük 0,15 · Orta 0,20 · Yüksek 0,25. Spec tek değer (0,15) diyor; Aşama 14'te kullanıcı
    /// kararıyla yükseltildi: düğün setinde kapalı göz 0,17 Orta'da kaçıyordu, tüm setlerde en düşük açık göz 0,27 (22 ölçüm).
    /// </summary>
    public static double Absolute(Sensitivity sensitivity) => sensitivity switch
    {
        Sensitivity.Low => 0.15,
        Sensitivity.High => 0.25,
        _ => 0.20,
    };

    /// <summary>
    /// Kişi tabanına göre oran (Aşama 28): seri oranından 0,1 sıkı (Düşük 0,30 · Orta 0,40 · Yüksek 0,50). Başka sahneyle ve
    /// görünümle eşleşme seriden zayıf kanıt; düğün setinde açık göz 0,38 / taban 0,67 seri oranıyla (0,6) işaretleniyordu.
    /// </summary>
    public static double PersonRatio(Sensitivity sensitivity) => Ratio(sensitivity) - 0.1;

    /// <summary>Gözü kapalı (olası) karelerin girdi dizini → bulgu. Karede birden çok yüz varsa en kötüsü.</summary>
    /// <param name="baselines">Kişiye özel açıklık tabanları (<see cref="PersonBaselines.For"/>); yoksa kişi kuralı yok.</param>
    public static Dictionary<int, Finding> Find(
        IReadOnlyList<PhotoMetrics> batch,
        IReadOnlyList<BurstGroup> bursts,
        Sensitivity sensitivity,
        IReadOnlyDictionary<FaceAppearance, double>? baselines = null)
    {
        var ratio = Ratio(sensitivity);
        var absolute = Absolute(sensitivity);
        var single = new SingleRule(absolute, PersonRatio(sensitivity), baselines);
        var result = new Dictionary<int, Finding>();
        var grouped = new HashSet<int>();

        foreach (var burst in bursts)
        {
            grouped.UnionWith(burst.Members);
            foreach (var track in Tracks(batch, burst))
            {
                var entries = Comparable(track);
                if (entries.Count < 2)
                {
                    foreach (var entry in track)
                    {
                        Single(result, entry.Member, entry.Face, single, Person(batch[entry.Member], entry.Face));
                    }

                    continue;
                }

                var max = entries.Max(e => e.Openness);
                var modelScale = entries.All(e => e.Face.ByModel);
                if (modelScale && max < ModelOpenMin)
                {
                    continue; // izde gerçekten açık kare yok: gülümseyen / dar gözlü kişide model ölçüsü açık gözde de ~0
                }

                foreach (var entry in entries.Where(e => e.Openness < ratio * max && (!modelScale || max - e.Openness >= ModelMinGap)))
                {
                    Keep(result, entry.Member, new Finding(
                        CullReason.ClosedEyes,
                        entry.Openness,
                        0,
                        max > 0 ? Math.Clamp(1 - (entry.Openness / max), 0, 1) : 0,
                        Confidence.Medium,
                        false,
                        null,
                        L.T($"Göz açıklığı {Format(entry.Openness)}; serideki en açık kare {Format(max)} (olası){Person(batch[entry.Member], entry.Face)}", $"Eye openness {Format(entry.Openness)}; most open frame in the burst {Format(max)} (possible){Person(batch[entry.Member], entry.Face)}")));
                }
            }
        }

        for (var i = 0; i < batch.Count; i++)
        {
            if (grouped.Contains(i))
            {
                continue;
            }

            foreach (var face in batch[i].Faces ?? [])
            {
                Single(result, i, face, single, Person(batch[i], face));
            }
        }

        return result;
    }

    /// <summary>
    /// Yalnız model ölçülü izde (Aşama 26 son inceleme) en açık karenin alt sınırı ve en açık kareyle en küçük fark: açıklık
    /// EAR 0,15'te 0'a kırpıldığı için {0,05; 0; 0} gibi izlerde her 0 "yarısının altında" sayılıyordu.
    /// </summary>
    public const double ModelOpenMin = 0.30;

    public const double ModelMinGap = 0.15;

    /// <summary>
    /// İzin karşılaştırılabilir ölçüleri: hepsi aynı yöntemdense kendi açıklığı; model ve kural yüzleri karışıksa kural
    /// ölçeğinde (model yüzünün <see cref="FaceMetrics.RuleOpenness"/>'ı; olmayan dışarıda). YuNet seride kapalı gözlü kareyi
    /// kaçırınca o kare kural yüzü kalıyordu ve seri karşılaştırması kayboluyordu (son inceleme).
    /// </summary>
    private static List<(int Member, FaceMetrics Face, double Openness)> Comparable(List<(int Member, FaceMetrics Face, double Openness)> track)
    {
        if (track.All(e => e.Face.ByModel) || track.All(e => !e.Face.ByModel))
        {
            return track;
        }

        return track
            .Where(e => !e.Face.ByModel || e.Face.RuleOpenness is not null)
            .Select(e => (e.Member, e.Face, e.Face.ByModel ? e.Face.RuleOpenness!.Value : e.Openness))
            .ToList();
    }

    /// <summary>Seride aynı yüzün izleri: her kare bir ize en çok bir yüz verir; eşleşmeyen yüz kendi izini açar.</summary>
    private static List<List<(int Member, FaceMetrics Face, double Openness)>> Tracks(IReadOnlyList<PhotoMetrics> batch, BurstGroup burst)
    {
        var tracks = new List<List<(int Member, FaceMetrics Face, double Openness)>>();
        foreach (var member in burst.Members)
        {
            foreach (var face in batch[member].Faces ?? [])
            {
                if (face.Openness is not { } openness)
                {
                    continue;
                }

                // Son konuma en yakın iz; liste sırası yan yana duran kişilerin gözlerini karıştırmamalı.
                // İki konum eşit derecede uygunsa seri karşılaştırması yerine tekil kanıta dön.
                var matches = tracks.Where(t => t[^1].Member != member && Matches(t[^1].Face, face))
                    .Select(t => (Track: t, Distance: RelativeDistance(t[^1].Face, face)))
                    .OrderBy(m => m.Distance).Take(2).ToArray();
                var track = matches.Length == 0 || matches.Length > 1 && matches[1].Distance - matches[0].Distance < 0.05
                    ? null : matches[0].Track;
                if (track is null)
                {
                    tracks.Add([(member, face, openness)]);
                }
                else
                {
                    track.Add((member, face, openness));
                }
            }
        }

        return tracks;
    }

    private static bool Matches(FaceMetrics a, FaceMetrics b)
    {
        var widthRatio = a.Width / Math.Max(b.Width, 1e-9);
        if (widthRatio is < MinWidthRatio or > MaxWidthRatio || RelativeDistance(a, b) >= MatchDistance)
            return false;
        // Her iki kıyafet de görünüyorsa belirgin görünüm farkı konumsal eşleşmeyi veto eder.
        return a.Appearance is not { Clothing.Length: > 0 } left
            || b.Appearance is not { Clothing.Length: > 0 } right
            || People.Distance(left, right) < People.MatchDistance;
    }

    private static double RelativeDistance(FaceMetrics a, FaceMetrics b) =>
        Math.Sqrt(Math.Pow(a.CenterX - b.CenterX, 2) + Math.Pow(a.CenterY - b.CenterY, 2)) / Math.Max(1e-9, Math.Max(a.Width, b.Width));

    /// <summary>
    /// Grupta ya da çiftte kim (Aşama 9): karede birden çok yüz varsa yüz merkezlerinin soldan sırası, " · soldan 2. kişi";
    /// tek yüzde boş. Gözü ölçülemeyen yüzler de sayılır: fotoğrafçı karede onları da kişi olarak görür.
    /// </summary>
    private static string Person(PhotoMetrics photo, FaceMetrics face)
    {
        if (!string.IsNullOrWhiteSpace(face.PersonName))
        {
            return $" · {face.PersonName}"; // önemli kişi (Aşama 15)
        }

        var faces = photo.Faces ?? [];
        if (faces.Count < 2)
        {
            return string.Empty;
        }

        var rank = faces.Count(f => f.CenterX < face.CenterX) + 1;
        return L.T($" · soldan {rank}. kişi", $" · person {rank} from the left");
    }

    private sealed record SingleRule(double Absolute, double PersonRatio, IReadOnlyDictionary<FaceAppearance, double>? Baselines);

    /// <summary>
    /// Tekil (grupsuz) kurallar. Mutlak eşik; model yüzünde (Aşama 26) yalnız kural tabanlı ölçü de düşükse: göz kapağı oranı
    /// gülümseyen, gözü doğal olarak dar ya da gözlüklü kişide açık gözde de çok düşük çıkıyor, mutlak eşik kişiden kişiye
    /// genellenmiyor. Model yüzünde ayrıca kişinin kendi olağan açıklığıyla karşılaştırma (Aşama 28).
    /// </summary>
    private static void Single(Dictionary<int, Finding> result, int index, FaceMetrics face, SingleRule rule, string person)
    {
        if (face.Openness is not { } openness)
        {
            return;
        }

        if (face.ByModel && face.Appearance is { } look && rule.Baselines?.TryGetValue(look, out var baseline) == true
            && openness < rule.PersonRatio * baseline && baseline - openness >= ModelMinGap)
        {
            Keep(result, index, new Finding(
                CullReason.ClosedEyes,
                openness,
                0,
                Math.Clamp(1 - (openness / baseline), 0, 1),
                Confidence.Low,
                false,
                null,
                L.T($"Göz açıklığı {Format(openness)}; bu kişinin çekimdeki olağan açıklığı {Format(baseline)} (olası){person}", $"Eye openness {Format(openness)}; this person's usual openness in the shoot {Format(baseline)} (possible){person}")));
            return;
        }

        var absolute = rule.Absolute;
        if (face.ByModel && !(face.RuleOpenness < absolute))
        {
            return;
        }

        if (openness < absolute)
        {
            Keep(result, index, new Finding(
                CullReason.ClosedEyes,
                openness,
                0,
                Math.Clamp(1 - (openness / absolute), 0, 1),
                Confidence.Low,
                false,
                null,
                L.T($"Göz açıklığı çok düşük: {Format(openness)} (olası){person}", $"Eye openness very low: {Format(openness)} (possible){person}")));
        }
    }

    /// <summary>Göreceli bulgu tekil bulgudan önceliklidir; aynı türde açıklığı düşük olan kalır.</summary>
    private static void Keep(Dictionary<int, Finding> result, int index, Finding finding)
    {
        if (!result.TryGetValue(index, out var existing)
            || finding.Confidence > existing.Confidence
            || (finding.Confidence == existing.Confidence && finding.RawScore < existing.RawScore))
        {
            result[index] = finding;
        }
    }

    private static string Format(double value) => value.ToString("0.00", Turkish);
}
