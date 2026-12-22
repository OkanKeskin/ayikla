using System.Collections.Concurrent;
using System.Text;
using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Files;
using Ayikla.Core.Review;

namespace Ayikla.Infrastructure.Actions;

/// <summary>
/// Klasördeki sidecar'lardan yıldız ve renk okur (Aşama 36). Her klasör bir kez listelenir (binlerce karede kare başına
/// arama yapılmaz). Okunamayan sidecar atlanır, sayısı günlüğe yazılır; hiçbir dosyaya yazılmaz.
/// </summary>
public sealed class XmpMarkReader(IAppLog log) : IMarkReader
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    public IReadOnlyDictionary<string, PhotoMark> Read(IReadOnlyList<PhotoItem> items, CancellationToken ct)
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
                if (!sameName.Contains(path, Names) || !XmpSidecar.Owns(item, sameName))
                {
                    return;
                }

                try
                {
                    var mark = XmpSidecar.ReadMark(XmpSidecar.ReadFile(path).Text);
                    if (!mark.IsEmpty)
                    {
                        marks[item.PrimaryPath] = mark;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmpFormatException or DecoderFallbackException)
                {
                    Interlocked.Increment(ref failed);
                }
            });
        }

        if (failed > 0)
        {
            log.Warn($"{failed} sidecar okunamadı; bu karelerin dosyadaki yıldız ve rengi gösterilmiyor.");
        }

        return marks;
    }
}
