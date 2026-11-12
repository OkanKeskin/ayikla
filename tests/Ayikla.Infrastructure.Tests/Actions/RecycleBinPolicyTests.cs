using Ayikla.Infrastructure.Actions;

namespace Ayikla.Infrastructure.Tests.Actions;

/// <summary>
/// Çöp kutusu kapalı ya da dosya kapasiteden büyükse Windows "kalıcı silinsin mi?" sorar; kullanıcı "Evet" derse dosya
/// kaybolur. Gönderme öncesinde reddedilmeli (kural 3). Bu testler çöp kutusuna hiçbir şey göndermez.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class RecycleBinPolicyTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ayikla-policy").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true); // yalnızca testin geçici klasörü

    private sealed class NoBin : IRecycleBinPolicy
    {
        public bool CanRecycle(string fullPath, long length, out string reason)
        {
            reason = "Bu sürücüde çöp kutusu kapalı.";
            return false;
        }
    }

    [Fact]
    public void Drive_without_a_working_recycle_bin_is_refused_and_the_file_stays()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var path = Path.Combine(_dir, "IMG_0001.CR2");
        File.WriteAllBytes(path, [1, 2, 3]);

        var ex = Assert.Throws<InvalidOperationException>(() => new WindowsTrashService(new NoBin()).MoveToTrash(path));

        Assert.Contains("çöp kutusu kapalı", ex.Message);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Default_policy_answers_for_a_local_folder_without_throwing()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var policy = new WindowsRecycleBinPolicy();

        policy.CanRecycle(Path.Combine(_dir, "a.CR2"), 1024, out _);
        Assert.False(policy.CanRecycle(Path.Combine(_dir, "dev.CR2"), long.MaxValue, out var reason));
        Assert.NotEmpty(reason);
    }
}
