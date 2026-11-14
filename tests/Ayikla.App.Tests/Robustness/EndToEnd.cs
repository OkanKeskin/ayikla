using System.Collections.Concurrent;
using System.Security.Cryptography;
using Ayikla.Core;
using Ayikla.Core.Imaging;
using Ayikla.Imaging.Analysis;
using Ayikla.Imaging.Metadata;
using Ayikla.Imaging.Preview;
using Ayikla.Infrastructure.Analysis;
using Ayikla.Infrastructure.Caching;
using Ayikla.Infrastructure.Files;

namespace Ayikla.App.Tests.Robustness;

/// <summary>Uygulamadaki gibi kurulmuş gerçek bileşenlerle keşif + analiz + önbellek (Aşama 7.2, Task 1).</summary>
internal static class EndToEnd
{
    public static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Ayikla.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Ayikla.sln bulunamadı.");
    }

    public static string SamplesDirectory => Path.Combine(RepositoryRoot(), "tests", "samples");

    /// <summary>App.CreatePreviewExtractor ile aynı: JPEG doğrudan, PNG / HEIF görüntü çıkarıcısı, RAW LibRaw + ExifTool yedeği.</summary>
    public static IPreviewExtractor Extractor()
    {
        var exifTool = Path.Combine(RepositoryRoot(), "tools", "exiftool", "exiftool.exe");
        var fallback = File.Exists(exifTool) ? new ExifToolPreviewExtractor(exifTool) : null;
        return new CompositePreviewExtractor(new JpegFilePreviewExtractor(), new LibRawPreviewExtractor(NullAppLog.Instance), fallback, NullAppLog.Instance);
    }

    public static async Task<IReadOnlyList<PhotoAnalysisResult>> AnalyzeFolderAsync(string folder, string cacheRoot)
    {
        var discovery = await new FileDiscoveryService().DiscoverAsync([folder], CancellationToken.None);
        Directory.CreateDirectory(cacheRoot);
        using var cache = new SqlitePhotoCache(Path.Combine(cacheRoot, "cache.db"));
        var pipeline = new AnalysisPipeline(Extractor(), new MetadataReader(), FrameAnalyzer.CreateDefault(), cache, cache,
            new FileThumbnailStore(Path.Combine(cacheRoot, "thumbs")), NullAppLog.Instance);
        var results = new ConcurrentQueue<PhotoAnalysisResult>();
        await pipeline.RunAsync(discovery.Items, batch =>
        {
            foreach (var result in batch.Results)
            {
                results.Enqueue(result);
            }
        }, CancellationToken.None);
        return [.. results];
    }

    public readonly record struct FileFingerprint(string Sha256, long Length, DateTime MtimeUtc, FileAttributes Attributes);

    /// <summary>Klasördeki (alt klasörler dahil) her dosyanın içerik özeti, boyutu, değiştirilme zamanı ve öznitelikleri.</summary>
    public static IReadOnlyDictionary<string, FileFingerprint> Fingerprint(string folder)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 };
        return Directory.EnumerateFiles(folder, "*", options).ToDictionary(
            p => p,
            p =>
            {
                var info = new FileInfo(p);
                using var stream = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                // Arşiv biti dosya taşınınca Windows tarafından konur; içerik ya da kullanıcı özniteliği değildir.
                return new FileFingerprint(Convert.ToHexString(SHA256.HashData(stream)), info.Length, info.LastWriteTimeUtc, info.Attributes & ~FileAttributes.Archive);
            },
            StringComparer.OrdinalIgnoreCase);
    }
}
