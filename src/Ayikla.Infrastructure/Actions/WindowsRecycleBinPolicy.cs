using Ayikla.Core.Localization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;

namespace Ayikla.Infrastructure.Actions;

/// <summary>Bir dosya bu sürücüde gerçekten çöpe gidebilir mi (yoksa Windows kalıcı silmeyi önerir)?</summary>
public interface IRecycleBinPolicy
{
    /// <param name="reason">false ise kullanıcıya gösterilecek sebep.</param>
    bool CanRecycle(string fullPath, long length, out string reason);
}

/// <summary>
/// Windows çöp kutusu ayarları (Gezgin'deki "Geri Dönüşüm Kutusu Özellikleri"): sürücü başına
/// <c>HKCU\…\Explorer\BitBucket\Volume\{GUID}</c> altında <c>NukeOnDelete</c> (1 = dosyalar hemen silinir) ve
/// <c>MaxCapacity</c> (MB). Ayrıca grup ilkesi <c>NoRecycleFiles</c>. Bunlardan biri dosyanın çöpe gidemeyeceğini
/// söylüyorsa gönderme reddedilir; Windows'un "kalıcı silinsin mi?" sorusu hiç sorulmaz.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsRecycleBinPolicy : IRecycleBinPolicy
{
    private const string BitBucket = @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket";
    private const string Policies = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";

    public bool CanRecycle(string fullPath, long length, out string reason)
    {
        reason = string.Empty;
        if (ReadDword(Registry.CurrentUser, Policies, "NoRecycleFiles") == 1 || ReadDword(Registry.LocalMachine, Policies, "NoRecycleFiles") == 1)
        {
            reason = L.T("Çöp kutusu bu bilgisayarda ilkeyle kapatılmış; dosya gönderilmedi.", "The Recycle Bin is disabled by policy on this computer; file not sent.");
            return false;
        }

        var volume = VolumeGuid(fullPath);
        var key = volume is null ? null : $@"{BitBucket}\Volume\{volume}";

        var nuke = (key is null ? null : ReadDword(Registry.CurrentUser, key, "NukeOnDelete")) ?? ReadDword(Registry.CurrentUser, BitBucket, "NukeOnDelete");
        if (nuke == 1)
        {
            reason = L.T("Bu sürücüde çöp kutusu kapalı (dosyalar hemen silinir); dosya gönderilmedi.", "The Recycle Bin is turned off on this drive (files are deleted immediately); file not sent.");
            return false;
        }

        // MaxCapacity MB cinsindendir; anahtar yoksa Windows varsayılanı (sürücünün ~%5'i) geçerlidir: o da sınırdır.
        var capacityMb = key is null ? null : ReadDword(Registry.CurrentUser, key, "MaxCapacity");
        var capacity = capacityMb is > 0 ? capacityMb.Value * 1048576L : DefaultCapacity(fullPath);
        if (length > capacity)
        {
            reason = L.T("Dosya çöp kutusu kapasitesinden büyük; Windows onu kalıcı silerdi, gönderilmedi.", "The file is larger than the Recycle Bin capacity; Windows would delete it permanently, so it was not sent.");
            return false;
        }

        return true;
    }

    /// <summary>
    /// Çöp kutusunda <paramref name="length"/> bayt için yer var mı (Aşama 21)? Çöp dolarsa Windows en eski öğeleri sormadan
    /// kalıcı siler: kullanıcının (ve "çöpe gönder" modunun) geri alınabilir dosyaları gitmesin. Yer yoksa sebep, varsa null.
    /// Yalnız önbellek temizliği kullanır; kullanıcının onayladığı eleme işlemleri bu kontrolden geçmez.
    /// </summary>
    public string? RefuseForRoom(string fullPath, long length)
    {
        var volume = VolumeGuid(fullPath);
        var key = volume is null ? null : $@"{BitBucket}\Volume\{volume}";
        var capacityMb = key is null ? null : ReadDword(Registry.CurrentUser, key, "MaxCapacity");
        var capacity = capacityMb is > 0 ? capacityMb.Value * 1048576L : DefaultCapacity(fullPath);

        return RoomDecision(capacity, UsedBytes(fullPath), length);
    }

    /// <summary>
    /// Yer kararı (son inceleme): kapasite ya da doluluk okunamazsa reddedilir; gönderimden sonra çöpte kapasitenin dörtte biri
    /// (en az 1 GB) boş kalmalı, yoksa kullanıcının bir sonraki silmesi en eski öğeleri (gerçek dosyalarını) kalıcı siler.
    /// </summary>
    public static string? RoomDecision(long capacity, long? used, long length)
    {
        if (capacity <= 0 || used is not { } taken)
        {
            return L.T("Çöp kutusunda ne kadar yer olduğu okunamadı; küçük resimler gönderilmedi.", "Could not read how much space the Recycle Bin has; thumbnails were not sent.");
        }

        var headroom = Math.Max(capacity / 4, 1L << 30);
        return length > capacity - taken - headroom
            ? L.T("Çöp kutusunda yeterli yer yok: gönderilirse çöpteki eski dosyalar kalıcı silinebilirdi. Önce çöp kutusunu gözden geçirin.", "Not enough room in the Recycle Bin: sending would let older files in it be deleted permanently. Review the Recycle Bin first.")
            : null;
    }

    /// <summary>Sürücünün çöp kutusundaki öğelerin toplam boyutu; okunamazsa null.</summary>
    public static long? UsedBytes(string fullPath)
    {
        var root = Path.GetPathRoot(fullPath);
        if (string.IsNullOrEmpty(root))
        {
            return null;
        }

        var info = new ShQueryRbInfo { cbSize = Marshal.SizeOf<ShQueryRbInfo>() };
        return SHQueryRecycleBinW(root, ref info) == 0 ? info.i64Size : null;
    }

    // shellapi.h bu yapıyı yalnız 32 bitte 1 bayta paketler; 64 bitte doğal hizalama (24 bayt). Yanlış boyut E_INVALIDARG.
    [StructLayout(LayoutKind.Sequential)]
    private struct ShQueryRbInfo
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBinW(string pszRootPath, ref ShQueryRbInfo pSHQueryRBInfo);

    private static long DefaultCapacity(string fullPath)
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(fullPath)!).TotalSize / 20;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static int? ReadDword(RegistryKey hive, string path, string name)
    {
        try
        {
            using var key = hive.OpenSubKey(path);
            return key?.GetValue(name) is int value ? value : null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    /// <summary>"C:\" → "{GUID}" (<c>\\?\Volume{GUID}\</c> biçiminden).</summary>
    private static string? VolumeGuid(string fullPath)
    {
        var root = Path.GetPathRoot(fullPath);
        if (string.IsNullOrEmpty(root))
        {
            return null;
        }

        var buffer = new StringBuilder(64);
        if (!GetVolumeNameForVolumeMountPointW(root, buffer, buffer.Capacity))
        {
            return null;
        }

        var name = buffer.ToString();
        var start = name.IndexOf('{', StringComparison.Ordinal);
        var end = name.IndexOf('}', StringComparison.Ordinal);
        return start >= 0 && end > start ? name[start..(end + 1)] : null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPointW(string volumeMountPoint, StringBuilder volumeName, int bufferLength);
}
