using System.Globalization;

namespace Ayikla.Core.Analysis;

/// <param name="Completed">Biten kare sayısı (başarısızlar dahil).</param>
/// <param name="FramesPerSecond">Son birkaç saniyelik hız.</param>
/// <param name="Remaining">Tahmini kalan süre; hız bilinmiyorsa null.</param>
public sealed record AnalysisProgress(int Completed, int Total, int Failed, double FramesPerSecond, TimeSpan? Remaining)
{
    public bool IsComplete => Completed >= Total;
}

/// <summary>Durum çubuğu metni (Bölüm 9.2): "642/1.200 analiz edildi · 38 kare/sn · Kalan ~15 sn".</summary>
public static class AnalysisProgressFormatter
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public static string Format(AnalysisProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);

        var parts = new List<string>();
        if (progress.IsComplete)
        {
            parts.Add($"{N(progress.Total)} kare analiz edildi");
        }
        else
        {
            parts.Add($"{N(progress.Completed)}/{N(progress.Total)} analiz edildi");
            parts.Add($"{N((int)Math.Round(progress.FramesPerSecond))} kare/sn");
            if (progress.Remaining is { } remaining)
            {
                parts.Add(remaining.TotalSeconds >= 60
                    ? $"Kalan ~{N((int)Math.Round(remaining.TotalMinutes))} dk"
                    : $"Kalan ~{N((int)Math.Ceiling(remaining.TotalSeconds))} sn");
            }
        }

        if (progress.Failed > 0)
        {
            parts.Add($"{N(progress.Failed)} hata");
        }

        return string.Join(" · ", parts);
    }

    private static string N(int value) => value.ToString("N0", Turkish);
}
