using Ayikla.Core;
using Ayikla.Core.Files;

namespace Ayikla.Infrastructure.Files;

/// <summary>
/// Bırakılan dosya ve klasörleri tarar. Yalnızca okur: kaynakta hiçbir dosya veya klasör oluşturmaz,
/// değiştirmez (SD kart kuralı, Bölüm 2).
/// </summary>
public sealed class FileDiscoveryService : IFileDiscoveryService
{
    /// <summary>Aşırı derin klasör ağaçlarına karşı güvenlik sınırı (bağlantılar zaten izlenmez).</summary>
    private const int MaxDepth = 32;

    private const string AppleDoublePrefix = "._";

    private static readonly EnumerationOptions ShallowOptions = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
    };

    public Task<DiscoveryResult> DiscoverAsync(IReadOnlyList<string> paths, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return Task.Run(() => Discover(paths, ct), ct);
    }

    private static DiscoveryResult Discover(IReadOnlyList<string> paths, CancellationToken ct)
    {
        var scan = new Scan(ct);

        foreach (var path in paths)
        {
            ct.ThrowIfCancellationRequested();

            if (File.Exists(path))
            {
                scan.AddFile(path);
            }
            else if (Directory.Exists(path))
            {
                scan.WalkDirectory(path);
            }
            else
            {
                scan.Missing.Add(path);
            }
        }

        return new DiscoveryResult(PhotoGrouper.Group(scan.Photos), scan.SkippedFileCount, scan.Missing);
    }

    private sealed class Scan(CancellationToken ct)
    {
        private readonly HashSet<string> _seenFiles = new(StringComparer.OrdinalIgnoreCase);

        public List<string> Photos { get; } = [];

        public List<string> Missing { get; } = [];

        public int SkippedFileCount { get; private set; }

        public void AddFile(string path)
        {
            if (Path.GetFileName(path).StartsWith(AppleDoublePrefix, StringComparison.Ordinal))
            {
                return; // macOS'un FAT/exFAT kartlarda bıraktığı meta veri dosyası, fotoğraf değil.
            }

            var fullPath = Path.GetFullPath(path);
            if (!_seenFiles.Add(fullPath))
            {
                return; // Çakışan bırakmalarda aynı dosya iki kez sayılmaz.
            }

            if (SupportedFormats.IsSupported(fullPath))
            {
                Photos.Add(fullPath);
            }
            else if (!string.Equals(Path.GetExtension(fullPath), ".xmp", StringComparison.OrdinalIgnoreCase)) // yıldız / renk dosyası, okunuyor
            {
                SkippedFileCount++;
            }
        }

        public void WalkDirectory(string root)
        {
            // Bırakılan klasörün kendisi her zaman taranır (kullanıcı _Elenenler'i doğrudan bırakmış olabilir);
            // budama kuralları yalnızca alt klasörlere uygulanır.
            var pending = new Stack<(string Path, int Depth)>();
            pending.Push((Path.GetFullPath(root), 0));

            while (pending.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var (directory, depth) = pending.Pop();

                try
                {
                    foreach (var file in Directory.EnumerateFiles(directory, "*", ShallowOptions))
                    {
                        ct.ThrowIfCancellationRequested();
                        AddFile(file);
                    }

                    if (depth >= MaxDepth)
                    {
                        continue;
                    }

                    foreach (var subdirectory in new DirectoryInfo(directory).EnumerateDirectories("*", ShallowOptions))
                    {
                        if (!IsPruned(subdirectory.Name) && !IsLink(subdirectory))
                        {
                            pending.Push((subdirectory.FullName, depth + 1));
                        }
                    }
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    // Erişilemeyen veya tarama sırasında kaybolan klasör (ör. kart çıkarıldı): atla, devam et.
                }
            }
        }

        /// <summary>
        /// Junction ve sembolik bağlantılar izlenmez: kendi üst klasörüne dönen bir bağlantı aynı fotoğrafı
        /// defalarca listeler veya taramayı hiç bitirmez. OneDrive "isteğe bağlı" klasörleri de yeniden ayrıştırma
        /// noktasıdır ama bağlantı hedefi yoktur (LinkTarget null), bu yüzden taranmaya devam eder.
        /// </summary>
        private static bool IsLink(DirectoryInfo directory) =>
            directory.Attributes.HasFlag(FileAttributes.ReparsePoint) && directory.LinkTarget is not null;

        private static bool IsPruned(string name) =>
            name.StartsWith('.') || string.Equals(name, AppConstants.RejectFolderName, StringComparison.OrdinalIgnoreCase);
    }
}
