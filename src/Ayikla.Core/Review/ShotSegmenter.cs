namespace Ayikla.Core.Review;

/// <summary>
/// Çekim setini zaman boşluklarından segmentlere böler (Bölüm 6.1): düğünde nikah, dış çekim, salon gibi. Her
/// segmentin metrikleri kendi içinde değerlendirilir; gece çekimi gündüz çekimine göre "karanlık" sayılmaz.
/// </summary>
public static class ShotSegmenter
{
    /// <summary>Bundan küçük segment, zamanca daha yakın komşusuyla birleşir.</summary>
    public const int MinSegmentSize = 30;

    /// <summary>
    /// Girdi dizinlerinden oluşan segmentler; her segment çekim zamanına göre (eşitlikte girdi sırası) sıralıdır.
    /// Ardışık iki kare arasında <paramref name="gap"/>'ten uzun boşluk yeni segment başlatır (tam eşitlik
    /// başlatmaz). Çekim zamanı olmayan kareler girdi sırasıyla en sonda ayrı bir segmenttir.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<int>> Segment(IReadOnlyList<DateTime?> captureTimes, TimeSpan gap)
    {
        ArgumentNullException.ThrowIfNull(captureTimes);

        var timed = Enumerable.Range(0, captureTimes.Count)
            .Where(i => captureTimes[i] is not null)
            .OrderBy(i => captureTimes[i]!.Value)
            .ThenBy(i => i)
            .ToList();

        var segments = new List<Run>();
        foreach (var index in timed)
        {
            var time = captureTimes[index]!.Value;
            if (segments.Count == 0 || time - segments[^1].End!.Value > gap)
            {
                segments.Add(new Run(time));
            }

            segments[^1].Add(index, time);
        }

        var untimed = Enumerable.Range(0, captureTimes.Count).Where(i => captureTimes[i] is null).ToList();
        if (untimed.Count > 0)
        {
            var run = new Run(null);
            run.Indices.AddRange(untimed);
            segments.Add(run);
        }

        MergeSmall(segments);
        return segments.Select(s => (IReadOnlyList<int>)s.Indices).ToList();
    }

    private static void MergeSmall(List<Run> segments)
    {
        while (segments.Count > 1)
        {
            var smallest = 0;
            for (var i = 1; i < segments.Count; i++)
            {
                if (segments[i].Indices.Count < segments[smallest].Indices.Count)
                {
                    smallest = i;
                }
            }

            if (segments[smallest].Indices.Count >= MinSegmentSize)
            {
                return;
            }

            var toPrevious = smallest == segments.Count - 1
                || (smallest > 0 && Distance(segments[smallest - 1], segments[smallest]) <= Distance(segments[smallest], segments[smallest + 1]));

            var first = toPrevious ? smallest - 1 : smallest;
            segments[first] = Run.Concat(segments[first], segments[first + 1]);
            segments.RemoveAt(first + 1);
        }
    }

    /// <summary>İki ardışık segment arasındaki zaman boşluğu; zamansız segmente uzaklık sonsuzdur.</summary>
    private static TimeSpan Distance(Run earlier, Run later) =>
        earlier.End is { } end && later.Start is { } start ? start - end : TimeSpan.MaxValue;

    private sealed class Run(DateTime? start)
    {
        public DateTime? Start { get; private init; } = start;

        public DateTime? End { get; private set; } = start;

        public List<int> Indices { get; } = [];

        public void Add(int index, DateTime time)
        {
            Indices.Add(index);
            End = time;
        }

        public static Run Concat(Run earlier, Run later)
        {
            var merged = new Run(earlier.Start ?? later.Start) { End = later.End ?? earlier.End };
            merged.Indices.AddRange(earlier.Indices);
            merged.Indices.AddRange(later.Indices);
            return merged;
        }
    }
}
