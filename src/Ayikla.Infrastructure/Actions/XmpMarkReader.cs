using System.Collections.Concurrent;
using System.Text;
using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Files;
using Ayikla.Core.Review;

namespace Ayikla.Infrastructure.Actions;

/// <summary>
/// Klasördeki sidecar'lardan (Aşama 36) ve istenirse JPEG'lerin içinden (Aşama 37) yıldız ve renk okur. Her klasör bir kez listelenir (binlerce karede kare başına
/// arama yapılmaz). Okunamayan sidecar atlanır, sayısı günlüğe yazılır; hiçbir dosyaya yazılmaz.
/// </summary>
public sealed class XmpMarkReader(IAppLog log) : IMarkReader
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    public IReadOnlyDictionary<string, PhotoMark> Read(IReadOnlyList<PhotoItem> items, bool embedded, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(items);
        var marks = new ConcurrentDictionary<string, PhotoMark>(Names);
        var failed = 0;
        foreach (var folder in items.GroupBy(i => i.DirectoryPath, Names))
        {
            ct.ThrowIfCancellationRequested();
            ILookup<string, string> files;
            try
            {
                files = Directory.EnumerateFiles(folder.Key).ToLookup(f => Path.GetFileNameWithoutExtension(f), Names);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                log.Warn("Yıldızlar okunamadı: klasör listelenemedi.", ex);
                continue;
            }

            Parallel.ForEach(folder, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, item =>
            {
                var sameName = files[item.BaseName];
                var path = XmpSidecar.SidecarPath(item);
                (int? Rating, ColorLabel? Label) sidecar = default;
                if (sameName.Contains(path, Names) && XmpSidecar.Owns(item, sameName))
                {
                    try
                    {
                        sidecar = XmpSidecar.ReadFields(XmpSidecar.ReadFile(path).Text);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmpFormatException or DecoderFallbackException)
                    {
                        Interlocked.Increment(ref failed);
                    }
                }

                // Alan alan: sidecar'da yazılı olan (0 / boş etiket dahil) kazanır.
                var photo = embedded && (sidecar.Rating is null || sidecar.Label is null) ? Embedded(item) : PhotoMark.None;
                var mark = new PhotoMark(sidecar.Rating ?? photo.Rating, sidecar.Label ?? photo.Label);
                if (!mark.IsEmpty)
                {
                    marks[item.PrimaryPath] = mark;
                }
            });
        }

        if (failed > 0)
        {
            log.Warn($"{failed} sidecar okunamadı; bu karelerin dosyadaki yıldız ve rengi gösterilmiyor.");
        }

        return marks;
    }

    /// <summary>Öğenin JPEG'inin içindeki işaret; JPEG yoksa, okunamıyorsa ya da işaret yoksa <see cref="PhotoMark.None"/>.</summary>
    internal static PhotoMark Embedded(PhotoItem item)
    {
        if (item.JpegPath is not { } path || !SupportedFormats.IsJpeg(path))
        {
            return PhotoMark.None;
        }

        try
        {
            return EmbeddedXmp.Read(path) is { } xmp ? XmpSidecar.ReadMark(xmp) : PhotoMark.None;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmpFormatException)
        {
            return PhotoMark.None; // bozuk paket: analiz dosyayı ayrıca raporlar
        }
    }
}
