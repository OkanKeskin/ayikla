using Ayikla.Core.Localization;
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
            throw new InvalidOperationException(L.T("Bu sürücüde çöp kutusu yok; dosya gönderilmedi.", "This drive has no Recycle Bin; file not sent."));
        }

        // Çöp kapalıysa ya da dosya kapasiteden büyükse Windows kalıcı silmeyi önerir: önceden reddet (kural 3).
        // Klasör (Aşama 21, önbellek temizliği) tek öğe olarak gider: kapasite içindeki dosyaların toplamıyla ölçülür.
        var length = Directory.Exists(full) ? Files.FolderSize.Of(full) : new FileInfo(full).Length;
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
            throw new IOException(L.T($"Çöpe gönderilemedi (kod 0x{code:X}).", $"Could not send to the Recycle Bin (code 0x{code:X})."));
        }

        return new TrashReceipt(full, at, null);
    }

    public void Restore(TrashReceipt receipt)
    {
        if (RestoreAll([receipt])[0] is { } error)
        {
            throw new TrashRestoreException(error);
        }
    }

    /// <summary>
    /// Toplu geri yükleme (Aşama 22). Her sürücünün <c>$I</c> kayıtları bir kez okunur; tek STA iş parçacığında tek
    /// Shell.Application ile çöp öğeleri bir kez gezilir ve eşleşenler "undelete" edilir. Eskiden her dosya için ikisi de
    /// baştan yapılıyordu (N dosya × çöpteki öğe sayısı).
    /// </summary>
    public IReadOnlyList<string?> RestoreAll(IReadOnlyList<TrashReceipt> receipts)
    {
        var errors = new string?[receipts.Count];
        var recycled = new string?[receipts.Count];
        var bins = new Dictionary<string, List<BinEntry>>(StringComparer.OrdinalIgnoreCase);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var k = 0; k < receipts.Count; k++)
        {
            // Son inceleme (kural 3): kabuk, dolu özgün yolda yeni dosyanın üzerine yazabiliyor (denendi). Dolu yol ve aynı
            // yola ikinci öğe kabuğa hiç gitmez.
            var original = receipts[k].OriginalPath;
            if (File.Exists(original) || Directory.Exists(original))
            {
                errors[k] = L.T("Özgün konumda artık başka bir dosya var; geri yüklenmedi.", "Another file now exists at the original location; not restored.");
                continue;
            }

            if (!targets.Add(original))
            {
                errors[k] = L.T("Aynı konuma ikinci bir öğe geri yüklenmez; öğe çöpte kaldı.", "A second item is not restored to the same location; it stays in the Recycle Bin.");
                continue;
            }

            recycled[k] = FindRecycled(receipts[k], bins, taken);
            if (recycled[k] is null)
            {
                errors[k] = L.T("Dosya çöp kutusunda bulunamadı (boşaltılmış olabilir).", "The file was not found in the Recycle Bin (it may have been emptied).");
            }
            else
            {
                taken.Add(recycled[k]!);
            }
        }

        var wanted = recycled.Where(r => r is not null).Select(r => r!).ToList();
        if (wanted.Count > 0)
        {
            Dictionary<string, string>? failures = null;
            Exception? crash = null;
            var thread = new Thread(() =>
            {
                try
                {
                    failures = Undelete(wanted);
                }
                catch (Exception ex)
                {
                    crash = ex;
                }
            });
            thread.SetApartmentState(ApartmentState.STA); // kabuk COM nesneleri STA ister
            thread.Start();
            thread.Join();

            for (var k = 0; k < receipts.Count; k++)
            {
                if (recycled[k] is not { } item)
                {
                    continue;
                }

                if (crash is not null)
                {
                    errors[k] = L.T($"Çöp kutusundan geri yüklenemedi: {crash.Message}", $"Could not restore from the Recycle Bin: {crash.Message}");
                }
                else if (failures!.TryGetValue(item, out var failure))
                {
                    errors[k] = L.T($"Çöp kutusundan geri yüklenemedi: {failure}", $"Could not restore from the Recycle Bin: {failure}");
                }
                else if ((!File.Exists(receipts[k].OriginalPath) && !Directory.Exists(receipts[k].OriginalPath))
                    || File.Exists(item) || Directory.Exists(item))
                {
                    // Geri yüklendi sayılmak için özgün yerde olmalı ve çöpten çıkmış olmalı.
                    errors[k] = L.T("Çöp kutusundan geri yükleme tamamlanmadı.", "Restoring from the Recycle Bin did not complete.");
                }
            }
        }

        return errors;
    }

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

    private sealed record BinEntry(string OriginalPath, DateTime DeletedUtc, string Recycled);

    /// <summary>
    /// Özgün yolu eşleşen, alındıdan sonra silinmiş en yeni öğenin <c>$R</c> yolu. Sürücünün <c>$I</c> kayıtları ilk istekte
    /// okunup <paramref name="bins"/> içinde saklanır; başka makbuza verilmiş öğe (<paramref name="taken"/>) yeniden verilmez.
    /// </summary>
    private static string? FindRecycled(TrashReceipt receipt, Dictionary<string, List<BinEntry>> bins, HashSet<string> taken)
    {
        var root = Path.GetPathRoot(receipt.OriginalPath);
        if (string.IsNullOrEmpty(root))
        {
            return null;
        }

        if (!bins.TryGetValue(root, out var entries))
        {
            bins[root] = entries = ReadBin(root);
        }

        BinEntry? best = null;
        foreach (var entry in entries)
        {
            if (string.Equals(entry.OriginalPath, receipt.OriginalPath, StringComparison.OrdinalIgnoreCase)
                && entry.DeletedUtc >= receipt.TrashedAtUtc - Tolerance
                && !taken.Contains(entry.Recycled)
                && (best is null || entry.DeletedUtc > best.DeletedUtc))
            {
                best = entry;
            }
        }

        return best?.Recycled;
    }

    /// <summary>Sürücünün bu kullanıcıya ait çöp kayıtları (<c>$I</c> → özgün yol, silinme zamanı, <c>$R</c> öğesi).</summary>
    private static List<BinEntry> ReadBin(string root)
    {
        var entries = new List<BinEntry>();
        var sid = WindowsIdentity.GetCurrent().User?.Value;
        var bin = sid is null ? null : Path.Combine(root, "$Recycle.Bin", sid);
        if (bin is null || !Directory.Exists(bin))
        {
            return entries;
        }

        foreach (var info in Directory.EnumerateFiles(bin, "$I*"))
        {
            var recycled = Path.Combine(bin, "$R" + Path.GetFileName(info)[2..]);
            if (TryReadInfo(info) is { } entry && (File.Exists(recycled) || Directory.Exists(recycled)))
            {
                entries.Add(new BinEntry(entry.OriginalPath, entry.DeletedUtc, recycled));
            }
        }

        return entries;
    }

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

    /// <summary>
    /// İstenen öğeler önce tek "Seçili öğeleri geri yükle" komutuyla (<see cref="RecycleBinShell"/>), çöpte kalan olursa çöp
    /// görünümü bir kez gezilip tek tek geri yüklenir. Dönen: öğe → hata (başarılılar yok).
    /// </summary>
    private static Dictionary<string, string> Undelete(IReadOnlyCollection<string> recycledPaths)
    {
        var failures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            RecycleBinShell.RestoreTogether(recycledPaths);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException)
        {
            // Toplu komut çalışmadıysa aşağıda tek tek denenir.
        }

        var pending = new HashSet<string>(recycledPaths.Where(p => File.Exists(p) || Directory.Exists(p)), StringComparer.OrdinalIgnoreCase);
        if (pending.Count == 0)
        {
            return failures;
        }

        var type = Type.GetTypeFromProgID("Shell.Application") ?? throw new InvalidOperationException("Shell.Application yok.");
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            dynamic bin = shell.NameSpace(10); // ssfBITBUCKET
            var found = new List<(string Path, dynamic Item)>();
            foreach (dynamic item in bin.Items())
            {
                var path = (string)item.Path;
                if (pending.Remove(path))
                {
                    found.Add((path, item));
                    if (pending.Count == 0)
                    {
                        break;
                    }
                }
            }

            // Önce hepsi bulunur, sonra geri yüklenir: gezinirken öğe eksiltmek koleksiyonu kaydırabilir.
            foreach (var (path, item) in found)
            {
                try
                {
                    item.InvokeVerb("undelete");
                }
                catch (Exception ex)
                {
                    failures[path] = ex.Message;
                }
            }

            foreach (var path in pending)
            {
                failures[path] = L.T("Öğe çöp kutusu görünümünde bulunamadı.", "The item was not found in the Recycle Bin view.");
            }

            return failures;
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
