using Ayikla.Core.Localization;
using System.Globalization;

namespace Ayikla.Core.Files;

/// <summary>Tarama sonucunu durum çubuğunda gösterilecek tek satırlık Türkçe özete çevirir.</summary>
public static class DiscoverySummary
{
    private static CultureInfo Turkish => L.Culture;

    public static string Format(DiscoveryResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var parts = new List<string>
        {
            result.Items.Count > 0 ? L.T($"{N(result.Items.Count)} fotoğraf", $"{N(result.Items.Count)} {(result.Items.Count == 1 ? "photo" : "photos")}") : L.T("Desteklenen fotoğraf bulunamadı", "No supported photos found"),
        };

        if (result.PairCount > 0)
        {
            parts.Add(L.T($"{N(result.PairCount)} RAW+JPEG çifti", $"{N(result.PairCount)} RAW+JPEG {(result.PairCount == 1 ? "pair" : "pairs")}"));
        }

        if (result.SkippedFileCount > 0)
        {
            parts.Add(L.T($"{N(result.SkippedFileCount)} desteklenmeyen dosya atlandı", $"{N(result.SkippedFileCount)} unsupported {(result.SkippedFileCount == 1 ? "file" : "files")} skipped"));
        }

        if (result.MissingPaths.Count > 0)
        {
            parts.Add(L.T($"{N(result.MissingPaths.Count)} yol bulunamadı", $"{N(result.MissingPaths.Count)} {(result.MissingPaths.Count == 1 ? "path" : "paths")} not found"));
        }

        return string.Join(" · ", parts);
    }

    private static string N(int value) => value.ToString("N0", Turkish);
}
