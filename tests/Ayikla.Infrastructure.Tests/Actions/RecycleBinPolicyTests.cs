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

    private sealed class RecordingRefusal : IRecycleBinPolicy
    {
        public long? Length { get; private set; }

        public bool CanRecycle(string fullPath, long length, out string reason)
        {
            Length = length;
            reason = "Kapasiteden büyük.";
            return false;
        }
    }

    [Fact]
    public void Folder_is_checked_against_the_policy_with_its_total_size()
    {
        // Aşama 21: önbellek temizliği küçük resim klasörünü tek parça gönderir; kapasite kontrolü klasörün toplam
        // boyutuyla yapılmalı (FileInfo klasörde hata veriyordu).
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var folder = Directory.CreateDirectory(Path.Combine(_dir, "thumbs")).FullName;
        File.WriteAllBytes(Path.Combine(folder, "a.jpg"), new byte[3]);
        Directory.CreateDirectory(Path.Combine(folder, "alt"));
        File.WriteAllBytes(Path.Combine(folder, "alt", "b.jpg"), new byte[5]);
        var policy = new RecordingRefusal();

        Assert.Throws<InvalidOperationException>(() => new WindowsTrashService(policy).MoveToTrash(folder));

        Assert.Equal(8, policy.Length);
        Assert.True(File.Exists(Path.Combine(folder, "alt", "b.jpg")));
    }

    [Fact]
    public void Room_check_refuses_more_than_the_recycle_bin_can_hold()
    {
        // Çöp kutusu dolarsa Windows en eski öğeleri kalıcı siler: önbellek temizliği önceden reddedilmeli.
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var reason = new WindowsRecycleBinPolicy().RefuseForRoom(Path.Combine(_dir, "thumbs"), long.MaxValue);

        Assert.NotNull(reason);
        Assert.Contains("çöp kutusunda", reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Recycle_bin_usage_can_be_read_for_a_local_drive()
    {
        // Okunamazsa (yapı boyutu yanlış: E_INVALIDARG) çöp boş sayılır ve yer kontrolü hiçbir şeyi korumaz.
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.NotNull(WindowsRecycleBinPolicy.UsedBytes(_dir));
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

    private const long Gb = 1L << 30;

    [Theory]
    [InlineData(20 * Gb, 0L, 1 * Gb, true)]
    [InlineData(20 * Gb, 14 * Gb, 1 * Gb, true)]                // sonra 5 GB boş: kapasitenin %25'i
    [InlineData(20 * Gb, 15 * Gb, 1 * Gb, false)]               // sonra 4 GB boş: pay kalmaz
    [InlineData(2 * Gb, 0L, 1536L * 1024 * 1024, false)]        // sonra 0,5 GB boş: en az 1 GB kalmalı
    [InlineData(0L, 0L, 1L, false)]                             // kapasite bilinmiyor
    public void Room_decision_leaves_headroom_for_the_users_own_deletions(long capacity, long used, long length, bool allowed)
    {
        // Son inceleme (Aşama 21): "sığıyor mu" yetmez; çöp neredeyse dolu kalırsa kullanıcının bir sonraki silmesi
        // en eski öğeleri (kullanıcının gerçek dosyaları) kalıcı siler.
        Assert.Equal(allowed, WindowsRecycleBinPolicy.RoomDecision(capacity, used, length) is null);
    }

    [Fact]
    public void Unreadable_recycle_bin_usage_is_refused()
    {
        // Son inceleme: okunamayan doluluk boş sayılıyordu; bilinmeyen kapasite gibi reddedilmeli.
        Assert.NotNull(WindowsRecycleBinPolicy.RoomDecision(20 * Gb, null, 1));
    }
}
