using System.Runtime.Versioning;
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

public sealed class RecycleBinIntegrationTests : IDisposable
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
}
