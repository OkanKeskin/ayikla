using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using Ayikla.Core.Actions;

namespace Ayikla.Infrastructure.Actions;

/// <summary>
/// Windows geri dönüşüm kutusu (Bölüm 8.2.3). Gönderme: <c>SHFileOperationW</c> + <c>FOF_ALLOWUNDO</c> — spec'teki
/// <c>Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(..., RecycleOption.SendToRecycleBin)</c> çağrısının içte
/// kullandığı Windows işlevi (VB derlemesi Windows Forms çerçevesi gerektirdiği için doğrudan çağrılır). Kalıcı silme
/// yoktur: <c>FOF_WANTNUKEWARNING</c>, dosya çöpe gidemeyecekse (çöpü olmayan sürücü) sessizce silinmek yerine
/// kullanıcıya sorulmasını sağlar; ayrıca yalnız sabit yerel sürücüdeki dosyalar gönderilir.
/// Geri yükleme: çöp kutusunun <c>$I</c> kayıtlarından özgün yol ve silinme zamanı eşleşen öğe bulunur, kabuk
/// (<c>Shell.Application</c>) "undelete" fiiliyle geri yüklenir (Gezgin'deki "Geri yükle" ile aynı).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsTrashService(IRecycleBinPolicy? policy = null) : ITrashService
{
    private readonly IRecycleBinPolicy _policy = policy ?? new WindowsRecycleBinPolicy();

    private const uint FoDelete = 0x0003;
    private const ushort FofSilent = 0x0004;
    private const ushort FofNoConfirmation = 0x0010;
    private const ushort FofAllowUndo = 0x0040;
    private const ushort FofNoErrorUi = 0x0400;
    private const ushort FofWantNukeWarning = 0x4000;

    /// <summary>Çöp kutusu kaydındaki silinme zamanı ile alındı arasındaki tolerans (saat farkı, dosya sistemi çözünürlüğü).</summary>
    private static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(2);

    public TrashReceipt MoveToTrash(string path)
    {
        var full = Path.GetFullPath(path);
        if (!IsFixedLocal(full))
        {
            throw new InvalidOperationException("Bu sürücüde çöp kutusu yok; dosya gönderilmedi.");
        }

        // Çöp kapalıysa ya da dosya kapasiteden büyükse Windows kalıcı silmeyi önerir: önceden reddet (kural 3).
        // Klasör (Aşama 21, önbellek temizliği) tek öğe olarak gider: kapasite içindeki dosyaların toplamıyla ölçülür.
        var length = Directory.Exists(full) ? FolderLength(full) : new FileInfo(full).Length;
        if (!_policy.CanRecycle(full, length, out var reason))
        {
            throw new InvalidOperationException(reason);
        }

        var at = DateTime.UtcNow;
        var operation = new ShFileOpStruct
        {
            wFunc = FoDelete,
            pFrom = full + "\0\0",
            fFlags = (ushort)(FofAllowUndo | FofNoConfirmation | FofSilent | FofNoErrorUi | FofWantNukeWarning),
        };

        var code = SHFileOperationW(ref operation);
        if (code != 0 || operation.fAnyOperationsAborted || File.Exists(full) || Directory.Exists(full))
        {
            throw new IOException($"Çöpe gönderilemedi (kod 0x{code:X}).");
        }

        return new TrashReceipt(full, at, null);
    }

    public void Restore(TrashReceipt receipt)
    {
        var recycled = FindRecycled(receipt)
            ?? throw new TrashRestoreException("Dosya çöp kutusunda bulunamadı (boşaltılmış olabilir).");

        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                Undelete(recycled);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA); // kabuk COM nesneleri STA ister
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            throw new TrashRestoreException($"Çöp kutusundan geri yüklenemedi: {failure.Message}", failure);
        }

        if (!File.Exists(receipt.OriginalPath) && !Directory.Exists(receipt.OriginalPath))
        {
            throw new TrashRestoreException("Çöp kutusundan geri yükleme tamamlanmadı.");
        }
    }

    /// <summary>Klasördeki tüm dosyaların toplam boyutu (alt klasörler dahil).</summary>
    public static long FolderLength(string folder) =>
        new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);

    /// <summary>Sabit yerel sürücü mü? Ağ (UNC) kökünde <see cref="DriveInfo"/> istisna fırlatır: çöp yok sayılır.</summary>
    private static bool IsFixedLocal(string full)
    {
        try
        {
            var root = Path.GetPathRoot(full);
            return !string.IsNullOrEmpty(root) && new DriveInfo(root).DriveType == DriveType.Fixed;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Özgün yolu eşleşen, alındıdan sonra silinmiş en yeni öğenin <c>$R</c> yolu.</summary>
    private static string? FindRecycled(TrashReceipt receipt)
    {
        var root = Path.GetPathRoot(receipt.OriginalPath);
        var sid = WindowsIdentity.GetCurrent().User?.Value;
        if (string.IsNullOrEmpty(root) || sid is null)
        {
            return null;
        }

        var bin = Path.Combine(root, "$Recycle.Bin", sid);
        if (!Directory.Exists(bin))
        {
            return null;
        }

        (string Recycled, DateTime Deleted)? best = null;
        foreach (var info in Directory.EnumerateFiles(bin, "$I*"))
        {
            if (TryReadInfo(info) is not { } entry
                || !string.Equals(entry.OriginalPath, receipt.OriginalPath, StringComparison.OrdinalIgnoreCase)
                || entry.DeletedUtc < receipt.TrashedAtUtc - Tolerance)
            {
                continue;
            }

            var recycled = Path.Combine(bin, "$R" + Path.GetFileName(info)[2..]);
            if ((File.Exists(recycled) || Directory.Exists(recycled)) && (best is null || entry.DeletedUtc > best.Value.Deleted))
            {
                best = (recycled, entry.DeletedUtc);
            }
        }

        return best?.Recycled;
    }

    /// <summary><c>$I</c> biçimi (Windows 10+, sürüm 2): sürüm (8), boyut (8), silinme FILETIME (8), yol uzunluğu (4), yol (UTF-16).</summary>
    private static (string OriginalPath, DateTime DeletedUtc)? TryReadInfo(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length < 28)
            {
                return null;
            }

            var version = BitConverter.ToInt64(bytes, 0);
            var deleted = DateTime.FromFileTimeUtc(BitConverter.ToInt64(bytes, 16));
            var original = version == 2
                ? Encoding.Unicode.GetString(bytes, 28, Math.Min(BitConverter.ToInt32(bytes, 24) * 2, bytes.Length - 28))
                : Encoding.Unicode.GetString(bytes, 24, Math.Min(520, bytes.Length - 24));
            return (original.TrimEnd('\0'), deleted);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static void Undelete(string recycledPath)
    {
        var type = Type.GetTypeFromProgID("Shell.Application") ?? throw new InvalidOperationException("Shell.Application yok.");
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            dynamic bin = shell.NameSpace(10); // ssfBITBUCKET
            foreach (dynamic item in bin.Items())
            {
                if (string.Equals((string)item.Path, recycledPath, StringComparison.OrdinalIgnoreCase))
                {
                    item.InvokeVerb("undelete");
                    return;
                }
            }

            throw new InvalidOperationException("Öğe çöp kutusu görünümünde bulunamadı.");
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref ShFileOpStruct lpFileOp);
}
