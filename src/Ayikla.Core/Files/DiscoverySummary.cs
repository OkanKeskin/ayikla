using System.Globalization;

namespace Ayikla.Core.Files;

/// <summary>Tarama sonucunu durum çubuğunda gösterilecek tek satırlık Türkçe özete çevirir.</summary>
public static class DiscoverySummary
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public static string Format(DiscoveryResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var parts = new List<string>
        {
            result.Items.Count > 0 ? $"{N(result.Items.Count)} fotoğraf" : "Desteklenen fotoğraf bulunamadı",
        };

        if (result.PairCount > 0)
        {
            parts.Add($"{N(result.PairCount)} RAW+JPEG çifti");
        }

        if (result.SkippedFileCount > 0)
        {
            parts.Add($"{N(result.SkippedFileCount)} desteklenmeyen dosya atlandı");
        }

        if (result.MissingPaths.Count > 0)
        {
            parts.Add($"{N(result.MissingPaths.Count)} yol bulunamadı");
        }

        return string.Join(" · ", parts);
    }

    private static string N(int value) => value.ToString("N0", Turkish);
}
