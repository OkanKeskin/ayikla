using Ayikla.Core.Files;
using Ayikla.Core.Review;

namespace Ayikla.Core.Actions;

/// <summary>Eleme işlem modu (Bölüm 8.2). Varsayılan: <see cref="MoveToRejectFolder"/>.</summary>
public enum ActionMode
{
    /// <summary>Dosyalara dokunulmaz, yanına .xmp sidecar yazılır (birleştirilerek).</summary>
    TagXmp,

    /// <summary>Aynı klasördeki "_Elenenler" alt klasörüne taşınır (RAW + JPEG + XMP birlikte).</summary>
    MoveToRejectFolder,

    /// <summary>İşletim sisteminin çöp kutusuna gönderilir.</summary>
    MoveToTrash,
}

public enum ActionKind
{
    Reject,

    /// <summary>Seri grubunun önerilen karesi: yalnız XMP modunda yeşil etiket.</summary>
    Recommend,

    /// <summary>Yıldız / renk (Aşama 29): her modda XMP ile yazılır; dosya taşınmaz.</summary>
    Mark,
}

/// <summary>Kullanıcının onayladığı bir fotoğraf; RAW + eşlik eden görüntü birlikte işlenir.</summary>
/// <param name="Reasons">Eleme sebepleri (eşik motorundan); elle elenmişte boş.</param>
/// <param name="Mark"><see cref="ActionKind.Mark"/> isteğinde yazılacak yıldız ve renk.</param>
/// <param name="Recommended"><see cref="ActionKind.Mark"/> isteğinde kare XMP modunda önerilen karedir (Aşama 35); renk verilmediyse otomatik yeşil alır.</param>
/// <param name="OnFile">
/// <see cref="ActionKind.Mark"/> isteğinde dosyadan okunmuş işaret (Aşama 36): onda olup <paramref name="Mark"/>'ta olmayan
/// yıldız / renk sidecar'dan silinir.
/// </param>
public sealed record ActionRequest(PhotoItem Item, ActionKind Kind, IReadOnlyList<CullReason> Reasons, PhotoMark? Mark = null, bool Recommended = false, PhotoMark? OnFile = null);

public enum JournalStepKind
{
    Moved,
    Trashed,
    XmpCreated,
    XmpUpdated,
}

/// <summary>Dosyaya dokunmadan önce yazılan niyet ve tamamlanan dosya adımı.</summary>
/// <param name="Source">Moved / Trashed: özgün yol. Xmp*: sidecar yolu.</param>
/// <param name="Destination">Moved: yeni yol. Trashed: çöp konumu (biliniyorsa).</param>
/// <param name="PreviousContent">XmpUpdated: önceki içerik (geri almada yazılır).</param>
/// <param name="WrittenContent">Xmp*: bizim yazdığımız içerik (geri almada değişmiş mi kontrolü).</param>
public sealed record JournalStep(
    JournalStepKind Kind,
    string Source,
    string? Destination,
    string? PreviousContent,
    string? WrittenContent,
    DateTime AtUtc,
    bool Pending = false,
    string? SourceSha256 = null);

/// <summary>Bir uygulama işleminin günlüğü (Bölüm 8.3); JSON olarak uygulama veri klasöründe saklanır.</summary>
public sealed record ActionJournal(Guid Id, DateTime StartedUtc, ActionMode Mode, IReadOnlyList<JournalStep> Steps, bool Undone, bool InProgress = false, bool UndoInProgress = false)
{
    /// <summary>İşlemin yapıldığı klasör (ilk adımın özgün konumu); adımsız günlükte null.</summary>
    public string? Folder => Steps.Count == 0 ? null : Path.GetDirectoryName(Steps[0].Source);

    /// <summary>
    /// İşlem verilen klasörlerden birinde (ya da alt klasöründe) mi yapıldı (Aşama 18: geri alma açık klasörle sınırlı).
    /// Klasör verilmezse her işlem uyar.
    /// </summary>
    public bool IsWithin(IReadOnlyList<string> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        if (folders.Count == 0)
        {
            return true;
        }

        // Tam yol ve tek ayraç: "D:\" kökü (TrimEndingDirectorySeparator kökü değiştirmez) ve göreli yol (".") da eşleşir.
        var roots = folders.Select(folder => Path.GetFullPath(folder))
            .Select(full => Path.EndsInDirectorySeparator(full) ? full : full + Path.DirectorySeparatorChar)
            .ToList();
        return Steps.Any(step => roots.Any(root => step.Source.StartsWith(root, StringComparison.OrdinalIgnoreCase)));
    }
}

public sealed record ActionFailure(string Path, string Message);

/// <param name="Processed">Taşınan / çöpe giden / XMP ile elendi ya da önerilen etiketlenen fotoğraf sayısı.</param>
/// <param name="Marked">Yıldız / rengi yazılan fotoğraf sayısı (Aşama 29; dosyaları yerinde kalır).</param>
public sealed record ActionResult(ActionJournal Journal, int Processed, IReadOnlyList<ActionFailure> Failures, int Marked = 0);

public sealed record UndoResult(int Restored, IReadOnlyList<ActionFailure> Failures);

/// <summary>Onaylanan kararları dosyalara uygular ve geri alır (Bölüm 8.2–8.3). Hiçbir dosya kalıcı silinmez.</summary>
public interface IFileActionService
{
    Task<ActionResult> ApplyAsync(IReadOnlyList<ActionRequest> approved, ActionMode mode, CancellationToken ct);

    Task<UndoResult> UndoAsync(ActionJournal journal, CancellationToken ct);

    /// <summary>Geri alınmamış en son işlem (uygulama yeniden açıldıktan sonra da); yoksa null.</summary>
    /// <summary>Verilen klasörlerdeki en son geri alınabilir işlem; liste boşsa tüm klasörlerdeki.</summary>
    ActionJournal? LastUndoable(IReadOnlyList<string> folders);

    /// <summary>Önceki oturumda tamamlanamayan, kullanıcı onayıyla kurtarılabilecek işlemler.</summary>
    IReadOnlyList<ActionJournal> Interrupted() => [];
}

/// <summary>Çöpe gönderme alındısı; geri yüklemede kullanılır.</summary>
/// <param name="TrashLocation">Çöpteki konum (biliniyorsa; macOS'ta taşınan yol).</param>
public sealed record TrashReceipt(string OriginalPath, DateTime TrashedAtUtc, string? TrashLocation);

/// <summary>İşletim sisteminin çöp kutusu (Bölüm 8.2.3); Windows ve macOS için ayrı uygulama.</summary>
public interface ITrashService
{
    TrashReceipt MoveToTrash(string path);

    /// <exception cref="TrashRestoreException">Öğe çöpte bulunamadı ya da geri yüklenemedi.</exception>
    void Restore(TrashReceipt receipt);

    /// <summary>
    /// Birden çok öğeyi geri yükler (Aşama 22: geri alma). Varsayılan: tek tek <see cref="Restore"/>; Windows çöpü bir kez gezer.
    /// </summary>
    /// <returns>Her makbuz için hata metni; geri yüklendiyse null. Sıra makbuzlarla aynıdır.</returns>
    IReadOnlyList<string?> RestoreAll(IReadOnlyList<TrashReceipt> receipts) =>
        receipts.Select(receipt =>
        {
            try
            {
                Restore(receipt);
                return (string?)null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ex.Message;
            }
        }).ToList();
}

public sealed class TrashRestoreException(string message, Exception? inner = null) : Exception(message, inner);
