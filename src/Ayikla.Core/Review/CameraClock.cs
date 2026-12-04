using System.Runtime.CompilerServices;

namespace Ayikla.Core.Review;

/// <summary>Bir kameranın saatine eklenecek düzeltme önerisi (Aşama 30).</summary>
/// <param name="Camera">Düzeltilecek kamera kimliği.</param>
/// <param name="Reference">Karşılaştırılan (en çok kareli) kamera.</param>
/// <param name="Offset">Bu kameranın çekim zamanlarına eklenecek süre.</param>
/// <param name="Matches">Düzeltmeyle referans kameranın bir karesiyle aynı ana (±2 sn) düşen kare sayısı.</param>
public sealed record ClockSuggestion(string Camera, string Reference, TimeSpan Offset, int Matches);

/// <summary>
/// İki kameranın saat farkı (Aşama 30, kural tabanlı). Fotoğrafçılar önemli anları birlikte çeker: doğru farkta iki kameranın
/// kareleri saniyeler içinde örtüşür. Kareler arası zaman farkları 2 sn'lik kutulara sayılır, tepe aday farktır; aday,
/// dakikalarca kaydırılmış farklardaki rastlantısal örtüşmeyle karşılaştırılır (tepe belirgin değilse öneri yok).
/// Dosyalara dokunulmaz; düzeltme yalnız uygulama içinde, kullanıcı onaylarsa uygulanır.
/// </summary>
public static class CameraClock
{
    /// <summary>Karşılaştırılacak kameranın ve referansın en az kare sayısı.</summary>
    public const int MinFrames = 20;

    /// <summary>Önerinin en az eşleşen kare sayısı.</summary>
    public const int MinMatches = 20;

    /// <summary>Eşleşme, rastlantısal (kaydırılmış) eşleşme ortalamasının en az bu katı olmalı.</summary>
    public const double PeakRatio = 4;

    /// <summary>Eşleşen kareler düzeltilecek kameranın karelerinin en az bu payı olmalı.</summary>
    public const double MinShare = 0.15;

    /// <summary>En iyi fark, en az 1 dk uzaktaki en iyi ikinci farktan bu kat fazla eşleşmeli (tek ve belirgin tepe).</summary>
    public const double UniqueRatio = 2;

    /// <summary>Aranan en büyük fark (saat dilimi / yaz saati hatası dahil).</summary>
    public static readonly TimeSpan MaxOffset = TimeSpan.FromHours(4);

    /// <summary>
    /// Bundan küçük fark önerilmez (Aşama 30 incelemesi): tek fotoğrafçı ikinci gövdeyi birkaç saniye sonra eline alınca da
    /// tek yönlü keskin bir tepe oluşur; saat farkı değildir. Bu kadar küçük fark seri ve sahne gruplamayı da pek değiştirmez.
    /// </summary>
    public static readonly TimeSpan MinOffset = TimeSpan.FromSeconds(20);

    private const double Bin = 2;
    private const double MatchWindow = 2;

    private static readonly ConditionalWeakTable<IReadOnlyList<PhotoMetrics>, Memoized> Memo = new();

    private sealed record Memoized(int Count, IReadOnlyList<ClockSuggestion> Suggestions);

    /// <summary>Referans dışındaki her kamera için belirgin bir fark varsa öneri; metrik listesi başına bir kez hesaplanır.</summary>
    public static IReadOnlyList<ClockSuggestion> Suggest(IReadOnlyList<PhotoMetrics> batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (Memo.TryGetValue(batch, out var memo) && memo.Count == batch.Count)
        {
            return memo.Suggestions;
        }

        var suggestions = Compute(batch);
        Memo.AddOrUpdate(batch, new Memoized(batch.Count, suggestions));
        return suggestions;
    }

    /// <summary>Kabul edilen düzeltmeleri uygular: kameranın çekim zamanlarına fark eklenir, diğerleri aynen kalır.</summary>
    public static List<PhotoMetrics> Apply(IReadOnlyList<PhotoMetrics> batch, IReadOnlyDictionary<string, TimeSpan> offsets)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(offsets);
        return batch.Select(m => m.Camera is { } camera && m.CaptureTime is { } time && offsets.TryGetValue(camera, out var offset)
                ? m with { CaptureTime = time + offset }
                : m)
            .ToList();
    }

    private static List<ClockSuggestion> Compute(IReadOnlyList<PhotoMetrics> batch)
    {
        var cameras = batch
            .Where(m => m.Camera is not null && m.CaptureTime is not null)
            .GroupBy(m => m.Camera!, StringComparer.Ordinal)
            .Select(g => (Camera: g.Key, Seconds: g.Select(m => Seconds(m.CaptureTime!.Value)).Order().ToArray()))
            .Where(c => c.Seconds.Length >= MinFrames)
            .OrderByDescending(c => c.Seconds.Length)
            .ThenBy(c => c.Camera, StringComparer.Ordinal)
            .ToList();

        var suggestions = new List<ClockSuggestion>();
        for (var i = 1; i < cameras.Count; i++)
        {
            if (Estimate(cameras[0].Seconds, cameras[i].Seconds) is { } found)
            {
                suggestions.Add(new ClockSuggestion(cameras[i].Camera, cameras[0].Camera, TimeSpan.FromSeconds(Math.Round(found.Offset)), found.Matches));
            }
        }

        return suggestions;
    }

    private static double Seconds(DateTime time) => time.Ticks / (double)TimeSpan.TicksPerSecond;

    /// <returns>Referansa göre <paramref name="other"/>'a eklenecek fark (sn) ve eşleşme; belirgin değilse null.</returns>
    private static (double Offset, int Matches)? Estimate(double[] reference, double[] other)
    {
        var max = MaxOffset.TotalSeconds;
        var bins = new int[(int)(2 * max / Bin) + 1];
        var start = 0;
        foreach (var b in other)
        {
            while (start < reference.Length && reference[start] < b - max)
            {
                start++;
            }

            for (var k = start; k < reference.Length && reference[k] <= b + max; k++)
            {
                bins[(int)((reference[k] - b + max) / Bin)]++;
            }
        }

        // Saat oynaması ve elle basma gecikmesi: üç komşu kutunun toplamı. En iyi ve ondan en az 1 dk uzaktaki ikinci tepe.
        var best = Peak(bins, exclude: null);
        var second = Peak(bins, exclude: best);
        var offset = Refine(reference, other, Center(best, max));
        var matches = Matched(reference, other, offset);
        var rival = Matched(reference, other, Refine(reference, other, Center(second, max)));

        // Rastlantı düzeyi: aynı kameraların ±1–10 dakika kaydırılmış farkta eşleşmesi.
        var chance = 0.0;
        for (var minute = 1; minute <= 10; minute++)
        {
            chance += Matched(reference, other, offset + (60 * minute)) + Matched(reference, other, offset - (60 * minute));
        }

        chance /= 20;

        // Aynı ana düşen kareler kameranın karelerinin belirgin bir payı olmalı ve tek bir farkta toplanmalı: birbirinden
        // bağımsız çeken iki kamerada da birkaç kalabalık an rastlantıyla örtüşebilir.
        var clear = matches >= Math.Max(MinMatches, MinShare * other.Length)
            && matches >= PeakRatio * (chance + 1)
            && matches >= UniqueRatio * rival;
        return clear && Math.Abs(offset) >= MinOffset.TotalSeconds ? (offset, matches) : null;
    }

    private static double Center(int bin, double max) => ((bin + 0.5) * Bin) - max;

    /// <param name="exclude">Bu kutunun ±1 dakikası atlanır (ikinci tepe).</param>
    private static int Peak(int[] bins, int? exclude)
    {
        var best = 1;
        var bestSum = -1;
        for (var i = 1; i < bins.Length - 1; i++)
        {
            if (exclude is { } e && Math.Abs(i - e) * Bin <= 60)
            {
                continue;
            }

            var sum = bins[i - 1] + bins[i] + bins[i + 1];
            if (sum > bestSum)
            {
                bestSum = sum;
                best = i;
            }
        }

        return best;
    }

    /// <summary>Aday çevresindeki (±3 sn) en yakın farkların medyanı.</summary>
    private static double Refine(double[] reference, double[] other, double candidate)
    {
        var diffs = new List<double>();
        foreach (var b in other)
        {
            var nearest = Nearest(reference, b + candidate);
            if (nearest is { } a && Math.Abs(a - (b + candidate)) <= 3)
            {
                diffs.Add(a - b);
            }
        }

        if (diffs.Count == 0)
        {
            return candidate;
        }

        diffs.Sort();
        return diffs[diffs.Count / 2];
    }

    private static int Matched(double[] reference, double[] other, double offset) =>
        other.Count(b => Nearest(reference, b + offset) is { } a && Math.Abs(a - (b + offset)) <= MatchWindow);

    private static double? Nearest(double[] sorted, double value)
    {
        var index = Array.BinarySearch(sorted, value);
        if (index >= 0)
        {
            return sorted[index];
        }

        index = ~index;
        double? best = null;
        if (index < sorted.Length)
        {
            best = sorted[index];
        }

        if (index > 0 && (best is null || value - sorted[index - 1] < best.Value - value))
        {
            best = sorted[index - 1];
        }

        return best;
    }
}
