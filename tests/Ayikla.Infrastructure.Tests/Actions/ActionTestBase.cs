using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Files;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Actions;
using Ayikla.Infrastructure.Files;

namespace Ayikla.Infrastructure.Tests.Actions;

/// <summary>Geçici klasörde çekim dosyaları, sahte çöp kutusu ve sahte sürücü bilgisi.</summary>
public abstract class ActionTestBase : IDisposable
{
    protected ActionTestBase()
    {
        Root = Directory.CreateTempSubdirectory("ayikla-actions").FullName;
        Shoot = Directory.CreateDirectory(Path.Combine(Root, "Çekim")).FullName;
        JournalDirectory = Path.Combine(Root, "journal");
        Trash = new FakeTrash(Directory.CreateDirectory(Path.Combine(Root, "çöp")).FullName);
    }

    protected string Root { get; }

    protected string Shoot { get; }

    protected string JournalDirectory { get; }

    protected FakeTrash Trash { get; }

    protected FakeDrives Drives { get; } = new();

    public void Dispose()
    {
        Directory.Delete(Root, recursive: true); // yalnızca testin geçici klasörü
        GC.SuppressFinalize(this);
    }

    protected FileActionService Service() =>
        new(new OperationJournalStore(JournalDirectory), Trash, Drives, NullAppLog.Instance, journalInterval: TimeSpan.Zero);

    /// <summary>Rastgele içerikli dosya yazar, içeriği döner.</summary>
    protected byte[] Write(string name, int size = 4096, int seed = 0)
    {
        var bytes = new byte[size];
        new Random(seed == 0 ? name.GetHashCode(StringComparison.Ordinal) : seed).NextBytes(bytes);
        File.WriteAllBytes(Path.Combine(Shoot, name), bytes);
        return bytes;
    }

    protected string In(params string[] parts) => Path.Combine([Shoot, .. parts]);

    protected static ActionRequest Reject(PhotoItem item, params CullReason[] reasons) => new(item, ActionKind.Reject, reasons);

    protected static ActionRequest Recommend(PhotoItem item) => new(item, ActionKind.Recommend, []);

    public sealed class FakeDrives : IDriveInfoProvider
    {
        public Func<string, bool> Removable { get; set; } = _ => false;

        public bool IsRemovable(string path) => Removable(path);
    }

    /// <summary>Çöp kutusu benzetimi: dosyayı ayrı bir klasöre taşır, geri yüklemede geri getirir.</summary>
    public sealed class FakeTrash(string folder) : ITrashService
    {
        public List<string> Trashed { get; } = [];

        /// <summary>Bu yollar çöpe gönderilemez (örn. kilitli): <see cref="IOException"/>.</summary>
        public Func<string, bool> FailOn { get; set; } = _ => false;

        /// <summary>Verilirse çöpe göndermede bu istisna fırlatılır (ör. ağ yolunda DriveInfo'nun ArgumentException'ı).</summary>
        public Func<Exception>? Throws { get; set; }

        /// <summary>Her gönderimden önce çağrılır (işlem sürerken günlüğü incelemek için).</summary>
        public Action<string>? BeforeTrash { get; set; }

        public TrashReceipt MoveToTrash(string path)
        {
            BeforeTrash?.Invoke(path);
            if (Throws is not null)
            {
                throw Throws();
            }

            if (FailOn(path))
            {
                throw new IOException("Dosya kullanımda.");
            }

            var target = Path.Combine(folder, $"{Guid.NewGuid():N}{Path.GetExtension(path)}");
            if (Directory.Exists(path))
            {
                Directory.Move(path, target); // klasör de tek öğe olarak gider (önbellek temizliği)
            }
            else
            {
                File.Move(path, target);
            }

            Trashed.Add(path);
            return new TrashReceipt(path, DateTime.UtcNow, target);
        }

        /// <summary>Toplu geri yükleme çağrıları (her biri kaç makbuzla).</summary>
        public List<int> RestoreAllBatches { get; } = [];

        public IReadOnlyList<string?> RestoreAll(IReadOnlyList<TrashReceipt> receipts)
        {
            RestoreAllBatches.Add(receipts.Count);
            return receipts.Select(receipt =>
            {
                try
                {
                    Restore(receipt);
                    return (string?)null;
                }
                catch (TrashRestoreException ex)
                {
                    return ex.Message;
                }
            }).ToList();
        }

        public void Restore(TrashReceipt receipt)
        {
            if (receipt.TrashLocation is null || !File.Exists(receipt.TrashLocation))
            {
                throw new TrashRestoreException("Çöpte yok.");
            }

            File.Move(receipt.TrashLocation, receipt.OriginalPath);
        }
    }
}
