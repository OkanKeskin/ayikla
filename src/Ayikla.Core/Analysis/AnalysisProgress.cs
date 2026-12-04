using Ayikla.Core.Localization;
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
    private static CultureInfo Turkish => L.Culture;

    public static string Format(AnalysisProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);

        var parts = new List<string>();
        if (progress.IsComplete)
        {
            parts.Add(L.T($"{N(progress.Total)} kare analiz edildi", $"{N(progress.Total)} {(progress.Total == 1 ? "photo" : "photos")} analyzed"));
        }
        else
        {
            parts.Add(L.T($"{N(progress.Completed)}/{N(progress.Total)} analiz edildi", $"{N(progress.Completed)}/{N(progress.Total)} analyzed"));
            parts.Add(L.T($"{N((int)Math.Round(progress.FramesPerSecond))} kare/sn", $"{N((int)Math.Round(progress.FramesPerSecond))} photos/s"));
            if (progress.Remaining is { } remaining)
            {
                parts.Add(remaining.TotalSeconds >= 60
                    ? L.T($"Kalan ~{N((int)Math.Round(remaining.TotalMinutes))} dk", $"~{N((int)Math.Round(remaining.TotalMinutes))} min left")
                    : L.T($"Kalan ~{N((int)Math.Ceiling(remaining.TotalSeconds))} sn", $"~{N((int)Math.Ceiling(remaining.TotalSeconds))} s left"));
            }
        }

        if (progress.Failed > 0)
        {
            parts.Add(L.T($"{N(progress.Failed)} hata", $"{N(progress.Failed)} {(progress.Failed == 1 ? "error" : "errors")}"));
        }

        return string.Join(" · ", parts);
    }

    private static string N(int value) => value.ToString("N0", Turkish);
}
