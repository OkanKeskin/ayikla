using Ayikla.Core.Files;
using Ayikla.Infrastructure.Files;

namespace Ayikla.Infrastructure.Tests.Files;

public sealed class FileDiscoveryServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ayikla-tests", Guid.NewGuid().ToString("N"));
    private readonly FileDiscoveryService _service = new();

    public FileDiscoveryServiceTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        // Yalnızca testin kendi geçici klasörü temizlenir. Önce bağlantılar (junction) kaldırılır ki hedefleri
        // izlenmesin; sonra gizli/sistem öznitelikleri silmeyi engellemesin diye temizlenir.
        var pending = new Stack<DirectoryInfo>([new DirectoryInfo(_root)]);
        var links = new List<DirectoryInfo>();
        while (pending.Count > 0)
        {
            foreach (var directory in pending.Pop().EnumerateDirectories("*", new EnumerationOptions { AttributesToSkip = 0 }))
            {
                if (directory.LinkTarget is not null)
                {
                    links.Add(directory);
                }
                else
                {
                    pending.Push(directory);
                }
            }
        }

        links.ForEach(link => link.Delete()); // Özyinelemesiz: yalnızca bağlantının kendisi kaldırılır, hedefi değil.

        foreach (var entry in Directory.EnumerateFileSystemEntries(_root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            File.SetAttributes(entry, File.GetAttributes(entry) & ~(FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReadOnly));
        }

        Directory.Delete(_root, recursive: true);
    }

    private string Touch(params string[] parts)
    {
        var path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, []);
        return path;
    }

    private string Dir(params string[] parts) => Path.Combine([_root, .. parts]);

    private Task<DiscoveryResult> Discover(params string[] paths) => _service.DiscoverAsync(paths, CancellationToken.None);

    [Fact]
    public async Task Finds_photos_recursively_and_pairs_them()
    {
        Touch("DCIM", "100CANON", "IMG_0001.CR2");
        Touch("DCIM", "100CANON", "IMG_0001.JPG");
        Touch("DCIM", "100CANON", "IMG_0002.NEF");
        Touch("DCIM", "101CANON", "IMG_0003.jpg");

        var result = await Discover(_root);

        Assert.Equal(3, result.Items.Count);
        Assert.Equal(1, result.PairCount);
        Assert.Equal(0, result.SkippedFileCount);
        Assert.Empty(result.MissingPaths);
    }

    [Fact]
    public async Task Counts_unsupported_files_as_skipped()
    {
        Touch("clip.MP4");
        Touch("notes.txt");
        Touch("IMG_1.CR2");

        var result = await Discover(_root);

        Assert.Single(result.Items);
        Assert.Equal(2, result.SkippedFileCount);
    }

    [Fact]
    public async Task Xmp_sidecars_are_not_counted_as_unsupported()
    {
        Touch("IMG_1.CR2");
        Touch("IMG_1.xmp");
        Touch("IMG_2.XMP"); // fotoğrafı başka yerde
        Touch("notes.txt");

        var result = await Discover(_root);

        Assert.Single(result.Items);
        Assert.Equal(1, result.SkippedFileCount);
    }

    [Fact]
    public async Task Skips_apple_double_files()
    {
        Touch("._IMG_0001.JPG");
        var real = Touch("IMG_0001.JPG");

        var result = await Discover(_root);

        Assert.Equal(real, Assert.Single(result.Items).PrimaryPath);
        Assert.Equal(0, result.SkippedFileCount);
    }

    [Fact]
    public async Task Skips_hidden_subdirectories()
    {
        Touch(".Trashes", "IMG_1.CR2");
        Touch("System Volume Information", "IMG_2.CR2");
        File.SetAttributes(Dir("System Volume Information"), FileAttributes.Directory | FileAttributes.Hidden | FileAttributes.System);

        var result = await Discover(_root);

        Assert.Empty(result.Items);
    }

    [Fact]
    public async Task Skips_reject_subfolder_but_scans_it_when_dropped_directly()
    {
        Touch("shoot", "IMG_1.CR2");
        var rejected = Touch("shoot", "_Elenenler", "IMG_2.CR2");

        var whole = await Discover(Dir("shoot"));
        var direct = await Discover(Dir("shoot", "_Elenenler"));

        Assert.Equal("IMG_1", Assert.Single(whole.Items).BaseName);
        Assert.Equal(rejected, Assert.Single(direct.Items).PrimaryPath);
    }

    [Fact]
    public async Task Overlapping_drops_list_each_photo_once()
    {
        var first = Touch("shoot", "IMG_1.CR2");
        Touch("shoot", "sub", "IMG_2.CR2");

        var result = await Discover(Dir("shoot"), first, Dir("shoot", "sub"));

        Assert.Equal(2, result.Items.Count);
    }

    [Fact]
    public async Task Does_not_follow_folder_links_that_loop_back()
    {
        Touch("shoot", "IMG_1.CR2");
        CreateJunction(Dir("shoot", "a"), Dir("shoot"));
        CreateJunction(Dir("shoot", "b"), Dir("shoot"));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var result = await _service.DiscoverAsync([Dir("shoot")], cts.Token);

        Assert.Equal("IMG_1", Assert.Single(result.Items).BaseName);
    }

    private static void CreateJunction(string link, string target)
    {
        if (OperatingSystem.IsWindows())
        {
            // Junction oluşturmak yönetici yetkisi istemez (sembolik bağlantının aksine).
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
            })!;
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }
        else
        {
            Directory.CreateSymbolicLink(link, target);
        }
    }

    [Fact]
    public async Task Reports_missing_paths()
    {
        Touch("IMG_1.CR2");
        var missing = Dir("yok");

        var result = await Discover(missing, _root);

        Assert.Equal([missing], result.MissingPaths);
        Assert.Single(result.Items);
    }

    [Fact]
    public async Task Honors_cancellation()
    {
        Touch("IMG_1.CR2");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _service.DiscoverAsync([_root], cts.Token));
    }

    [Fact]
    public async Task Does_not_modify_source_folder()
    {
        Touch("DCIM", "100CANON", "IMG_0001.CR2");
        Touch("DCIM", "100CANON", "IMG_0001.JPG");
        Touch("DCIM", "100CANON", "clip.MP4");
        var before = Snapshot();

        await Discover(_root);

        Assert.Equal(before, Snapshot());
    }

    private List<string> Snapshot() =>
        Directory.EnumerateFileSystemEntries(_root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Order(StringComparer.Ordinal)
            .Select(p => $"{p}|{File.GetLastWriteTimeUtc(p):O}|{(File.Exists(p) ? new FileInfo(p).Length : -1)}")
            .ToList();
}
