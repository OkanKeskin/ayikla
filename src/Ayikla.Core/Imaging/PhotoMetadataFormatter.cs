using Ayikla.Core.Localization;
using System.Globalization;

namespace Ayikla.Core.Imaging;

/// <summary>Çekim bilgilerini tek satırlık Türkçe özete çevirir: "1/250 sn · f/2,8 · ISO 400 · 50 mm".</summary>
public static class PhotoMetadataFormatter
{
    private static CultureInfo Turkish => L.Culture;

    public static string Format(PhotoMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        var parts = new List<string>();

        if (metadata.ExposureSeconds is > 0 and var seconds)
        {
            parts.Add(seconds >= 1
                ? $"{Number(seconds)} {L.T("sn", "s")}"
                : $"1/{Math.Round(1 / seconds).ToString(Turkish)} {L.T("sn", "s")}");
        }

        if (metadata.FNumber is > 0 and var fNumber)
        {
            parts.Add($"f/{Number(fNumber)}");
        }

        if (metadata.Iso is > 0 and var iso)
        {
            parts.Add($"ISO {iso.ToString(Turkish)}");
        }

        if (metadata.FocalLengthMm is > 0 and var focal)
        {
            parts.Add($"{Number(focal)} mm");
        }

        return string.Join(" · ", parts);
    }

    private static string Number(double value) => Math.Round(value, 1).ToString("0.#", Turkish);
}
