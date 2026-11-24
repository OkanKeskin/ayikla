using System.Diagnostics;
using System.Runtime.Versioning;
using Xunit.Abstractions;
using Ayikla.Infrastructure.Actions;

namespace Ayikla.Infrastructure.Tests.Actions;

/// <summary>
/// Gerçek Windows geri dönüşüm kutusu. Kullanıcının çöp kutusuna dokunduğu için varsayılan kapalıdır:
/// yalnız Windows'ta ve <c>AYIKLA_RECYCLE_TESTS=1</c> ortam değişkeniyle çalışır; yalnız kendi geçici dosyasını
/// gönderir ve geri yükler.
/// </summary>
public sealed class RecycleBinFactAttribute : FactAttribute
{
    public RecycleBinFactAttribute()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("AYIKLA_RECYCLE_TESTS") != "1")
        {
            Skip = "Gerçek çöp kutusu testi kapalı (AYIKLA_RECYCLE_TESTS=1 ile açılır).";
        }
    }
}

public sealed class RecycleBinIntegrationTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ayikla-recycle").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true); // yalnızca testin geçici klasörü

    [RecycleBinFact]
    [SupportedOSPlatform("windows")]
    public void Trashed_file_is_restored_byte_for_byte()
    {
        var path = Path.Combine(_dir, $"ayikla-cop-testi-{Guid.NewGuid():N}.CR2");
        var bytes = new byte[64 * 1024];
        Random.Shared.NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
        var trash = new WindowsTrashService();

        var receipt = trash.MoveToTrash(path);

        Assert.False(File.Exists(path));

        trash.Restore(receipt);

        Assert.True(File.Exists(path));
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [RecycleBinFact]
    [SupportedOSPlatform("windows")]
    public void Trashed_folder_is_restored_with_its_files()
    {
        // Aşama 21: önbellek temizliği klasörü tek parça gönderir; çöp kutusundan geri yüklenebilmeli.
        var folder = Directory.CreateDirectory(Path.Combine(_dir, $"ayikla-klasor-testi-{Guid.NewGuid():N}")).FullName;
        var bytes = new byte[4 * 1024];
        Random.Shared.NextBytes(bytes);
        File.WriteAllBytes(Path.Combine(folder, "a.jpg"), bytes);
        var trash = new WindowsTrashService();

        var receipt = trash.MoveToTrash(folder);

        Assert.False(Directory.Exists(folder));

        trash.Restore(receipt);

        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(folder, "a.jpg")));
    }

    [RecycleBinFact]
    [SupportedOSPlatform("windows")]
    public void Many_trashed_files_are_restored_together()
    {
        // Aşama 22: geri alma her dosya için çöpün tamamını geziyordu (N × çöpteki öğe). Süre çıktıya yazılır.
        Ayikla.Core.Actions.ITrashService trash = new WindowsTrashService();
        var files = Enumerable.Range(0, 40).Select(i =>
        {
            var path = Path.Combine(_dir, $"ayikla-toplu-{Guid.NewGuid():N}-{i:D2}.CR2");
            File.WriteAllBytes(path, [(byte)i, 1, 2, 3]);
            return path;
        }).ToList();
        var receipts = files.Select(trash.MoveToTrash).ToList();

        var watch = Stopwatch.StartNew();
        var errors = trash.RestoreAll(receipts);
        output.WriteLine($"{files.Count} dosya {watch.ElapsedMilliseconds} ms'de geri yüklendi");

        Assert.All(errors, Assert.Null);
        Assert.All(files, f => Assert.True(File.Exists(f), f));
    }

    [RecycleBinFact]
    [SupportedOSPlatform("windows")]
    public void Restore_never_overwrites_a_file_recreated_at_the_original_path()
    {
        // Aşama 22 son inceleme: pencere göstermeyen toplu geri yükleme denemede yeni dosyanın üzerine yazdı.
        var path = Path.Combine(_dir, $"ayikla-cakisma-{Guid.NewGuid():N}.CR2");
        File.WriteAllText(path, "eski");
        Ayikla.Core.Actions.ITrashService trash = new WindowsTrashService();
        var receipt = trash.MoveToTrash(path);
        File.WriteAllText(path, "yeni");

        var errors = trash.RestoreAll([receipt]);

        Assert.Equal("Özgün konumda artık başka bir dosya var; geri yüklenmedi.", Assert.Single(errors));
        Assert.Equal("yeni", File.ReadAllText(path));

        // Çöpte kalan öğe geri yüklenir: test çöpte iz bırakmaz.
        File.Move(path, path + ".yeni");
        Assert.Null(trash.RestoreAll([receipt])[0]);
        Assert.Equal("eski", File.ReadAllText(path));
    }
}
