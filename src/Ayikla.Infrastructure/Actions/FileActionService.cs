using Ayikla.Core.Localization;
using System.Text;
using System.Security.Cryptography;
using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Files;
using Ayikla.Infrastructure.Files;

namespace Ayikla.Infrastructure.Actions;

/// <summary>
/// Onaylanan kararları dosyalara uygular (Bölüm 8.2) ve geri alır (Bölüm 8.3). Hiçbir dosya kalıcı silinmez: taşınır,
/// çöpe gönderilir ya da yanına sidecar yazılır. Her başarılı adım günlüğe eklenir; günlük işlem sürerken de diske yazılır
/// (pencere işlem ortasında kapanırsa yapılanlar geri alınabilsin). Çıkarılabilir sürücüdeki dosyaya dokunulmaz. Tek bir
/// fotoğraftaki beklenmeyen hata (ağ yolu, izin) yalnız o fotoğrafı başarısız sayar; işlem ve uygulama sürer.
/// </summary>
/// <param name="journalInterval">İşlem sürerken günlüğün yeniden yazılma aralığı; varsayılan 500 ms.</param>
public sealed class FileActionService(
    OperationJournalStore journal,
    ITrashService trash,
    IDriveInfoProvider drives,
    IAppLog log,
    TimeSpan? journalInterval = null)
    : IFileActionService
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>BOM'suz sidecar UTF-8 değilse okuma hata verir: U+FFFD ile yazılsa geri alma özgün baytları getiremezdi.</summary>
    private static readonly UTF8Encoding StrictUtf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private readonly TimeSpan _journalInterval = journalInterval ?? TimeSpan.FromMilliseconds(500);

    public Task<ActionResult> ApplyAsync(IReadOnlyList<ActionRequest> approved, ActionMode mode, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(approved);
        return Task.Run(() => Apply(approved, mode, ct), CancellationToken.None);
    }

    public Task<UndoResult> UndoAsync(ActionJournal toUndo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(toUndo);
        return Task.Run(() => Undo(toUndo), CancellationToken.None);
    }

    public ActionJournal? LastUndoable(IReadOnlyList<string> folders) =>
        journal.LoadAll()
            .Where(j => !j.Undone && j.Steps.Count > 0 && j.IsWithin(folders))
            .OrderByDescending(j => j.StartedUtc)
            .FirstOrDefault();

    public IReadOnlyList<ActionJournal> Interrupted() =>
        journal.LoadAll().Where(j => j.InProgress && !j.Undone).OrderByDescending(j => j.StartedUtc).ToList();

    private static string Fingerprint(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private ActionResult Apply(IReadOnlyList<ActionRequest> approved, ActionMode mode, CancellationToken ct)
    {
        var record = new ActionJournal(Guid.NewGuid(), DateTime.UtcNow, mode, [], false, InProgress: true);
        var steps = new List<JournalStep>();
        var failures = new List<ActionFailure>();
        var processed = 0;
        var marked = 0;
        var lastSave = DateTime.MinValue;
        var savedSteps = 0;
        var persisted = false;
        void Persist()
        {
            journal.Save(record with { Steps = steps.ToArray() });
            persisted = true;
        }

        try
        {
            // Elenenler önce (Aşama 35): aynı adlı iki RAW'dan biri taşınınca ortak sidecar kalanın olur, yıldızı yazılabilir.
            foreach (var request in approved.OrderBy(r => r.Kind == ActionKind.Reject ? 0 : 1))
            {
                if (ct.IsCancellationRequested)
                {
                    break; // yapılanlar günlüğe yazılır, geri alınabilir
                }

                if (request.Kind == ActionKind.Recommend && mode != ActionMode.TagXmp)
                {
                    continue; // önerilen kare yalnız XMP'de yeşil etiket alır
                }

                if (request.Item.Files.Any(drives.IsRemovable))
                {
                    failures.Add(new ActionFailure(request.Item.PrimaryPath, L.T("Çıkarılabilir sürücüdeki dosyaya işlem yapılmaz.", "Files on a removable drive are never modified.")));
                    continue;
                }

                string? error;
                try
                {
                    // Yıldız / renk her modda XMP ile yazılır (Aşama 29): tutulan kare taşınmaz.
                    error = request.Kind == ActionKind.Mark ? Tag(request, steps, Persist) : mode switch
                    {
                        ActionMode.MoveToRejectFolder => Move(request, steps, Persist),
                        ActionMode.MoveToTrash => SendToTrash(request, steps, Persist),
                        _ => Tag(request, steps, Persist),
                    };
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    error = L.T($"Beklenmeyen hata: {ex.Message}", $"Unexpected error: {ex.Message}");
                }

                if (error is null && request.Kind == ActionKind.Mark)
                {
                    marked++;
                }
                else if (error is null)
                {
                    processed++;
                }
                else
                {
                    failures.Add(new ActionFailure(request.Item.PrimaryPath, error));
                    log.Warn($"{Path.GetFileName(request.Item.PrimaryPath)}: {error}");
                }

                if (steps.Count > savedSteps && DateTime.UtcNow - lastSave >= _journalInterval)
                {
                    journal.Save(record with { Steps = steps.ToList() });
                    savedSteps = steps.Count;
                    lastSave = DateTime.UtcNow;
                }
            }
        }
        finally
        {
            for (var i = steps.Count - 1; i >= 0; i--)
            {
                if (!steps[i].Pending) continue;
                var resolved = ResolvePending(steps[i]);
                if (resolved.Error is not null) continue;
                if (resolved.Step is null) steps.RemoveAt(i);
                else steps[i] = resolved.Step;
            }
            record = record with { Steps = steps, InProgress = steps.Any(s => s.Pending) };
            if (persisted || steps.Count > 0)
            {
                journal.Save(record);
            }
        }

        log.Info($"İşlem {record.Id:N} ({mode}): {processed} fotoğraf, {marked} yıldız / renk, {steps.Count} adım, {failures.Count} hata");
        return new ActionResult(record, processed, failures, marked);
    }

    /// <summary>Dosyaları (RAW + JPEG + XMP) "_Elenenler"e taşır. Çift bölünmez: bir dosya taşınamazsa taşınanlar geri döner.</summary>
    private static string? Move(ActionRequest request, List<JournalStep> steps, Action persist)
    {
        var files = FilesWithSidecar(request);
        var folder = Path.Combine(request.Item.DirectoryPath, AppConstants.RejectFolderName);
        var targets = FreeTargets(folder, files);
        var done = new List<(string From, string To)>();
        var intents = files.Zip(targets, (from, to) =>
            new JournalStep(JournalStepKind.Moved, from, to, null, null, DateTime.UtcNow, Pending: true, SourceSha256: Fingerprint(from))).ToList();
        steps.AddRange(intents);
        persist(); // Dosyaya dokunmadan önce kurtarma niyetini kalıcılaştır.

        try
        {
            Directory.CreateDirectory(folder);
            foreach (var (from, to) in files.Zip(targets))
            {
                File.Move(from, to);
                done.Add((from, to));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            steps.RemoveAll(s => intents.Contains(s));
            var rollbackFailed = false;
            foreach (var (from, to) in Enumerable.Reverse(done))
            {
                try
                {
                    File.Move(to, from); // çift bölünmesin
                }
                catch (Exception rollbackError) when (rollbackError is IOException or UnauthorizedAccessException)
                {
                    rollbackFailed = true;
                    // Yerine yeni dosya gelmiş / kilitlenmiş olabilir: daha sonra Geri al ile kurtarılabilsin.
                    steps.Add(intents.Single(s => s.Source == from) with { Pending = false });
                }
            }

            return L.T($"Taşınamadı: {ex.Message}", $"Could not move: {ex.Message}") + (rollbackFailed
                ? L.T(" Bazı dosyalar geri taşınamadı; Geri al ile yeniden deneyebilirsiniz.", " Some files could not be moved back; you can retry with Undo.")
                : string.Empty);
        }

        steps.RemoveAll(s => intents.Contains(s));
        steps.AddRange(intents.Select(s => s with { Pending = false }));
        return null;
    }

    /// <summary>Dosyaları (RAW + JPEG + XMP) çöpe gönderir. Çift bölünmez: biri gönderilemezse gönderilenler geri yüklenir.</summary>
    private string? SendToTrash(ActionRequest request, List<JournalStep> steps, Action persist)
    {
        var receipts = new List<TrashReceipt>();
        var intents = FilesWithSidecar(request).Select(file =>
            new JournalStep(JournalStepKind.Trashed, file, null, null, null, DateTime.UtcNow, Pending: true, SourceSha256: Fingerprint(file))).ToList();
        steps.AddRange(intents);
        persist();
        try
        {
            foreach (var file in FilesWithSidecar(request))
            {
                receipts.Add(trash.MoveToTrash(file));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            steps.RemoveAll(s => intents.Contains(s));
            // Kabuk dosyayı taşıdıktan sonra hata döndürebilir. Makbuzu olmayan niyetleri de
            // koru; finally kaynak içeriğiyle gerçekten dokunulmayanları ayırır.
            steps.AddRange(intents.Where(s => !receipts.Any(r => r.OriginalPath == s.Source)));
            var reversed = Enumerable.Reverse(receipts).ToList();
            IReadOnlyList<string?> restoreErrors;
            try
            {
                restoreErrors = reversed.Count == 0 ? [] : trash.RestoreAll(reversed);
            }
            catch (Exception restoreError) when (restoreError is not OperationCanceledException)
            {
                restoreErrors = reversed.Select(_ => (string?)restoreError.Message).ToList();
            }

            for (var k = 0; k < reversed.Count; k++)
            {
                if (restoreErrors[k] is { } restoreError)
                {
                    var receipt = reversed[k];
                    steps.Add(intents.Single(s => s.Source == receipt.OriginalPath) with
                    { Pending = false, Destination = receipt.TrashLocation, AtUtc = receipt.TrashedAtUtc });
                    log.Warn($"{reversed[k].OriginalPath}: çöpten geri yüklenemedi ({restoreError}); çöp kutusundan elle geri alınabilir.");
                }
            }

            return L.T($"Çöpe gönderilemedi: {ex.Message}", $"Could not send to the Recycle Bin: {ex.Message}") + (restoreErrors.Any(e => e is not null)
                ? L.T(" Bazı dosyalar geri yüklenemedi; Geri al ile yeniden deneyebilirsiniz.", " Some files could not be restored; you can retry with Undo.")
                : string.Empty);
        }

        steps.RemoveAll(s => intents.Contains(s));
        steps.AddRange(receipts.Select(r => intents.Single(s => s.Source == r.OriginalPath) with
        { Pending = false, Destination = r.TrashLocation, AtUtc = r.TrashedAtUtc }));
        return null;
    }

    private string? Tag(ActionRequest request, List<JournalStep> steps, Action persist)
    {
        var path = XmpSidecar.SidecarPath(request.Item);
        if (!OwnsSidecar(request.Item))
        {
            return L.T($"{Path.GetFileName(path)} aynı adlı başka bir fotoğrafa (RAW) da ait olabilir; o fotoğrafın etiketi değişmesin diye etiketlenmedi.", $"{Path.GetFileName(path)} may belong to another photo with the same name (RAW); not tagged so that photo's label stays unchanged.");
        }

        try
        {
            if (File.Exists(path))
            {
                var (previous, encoding) = ReadSidecar(path);
                var merged = XmpSidecar.Merge(previous, request.Kind, request.Mark, request.Reasons, request.Recommended);
                var intent = new JournalStep(JournalStepKind.XmpUpdated, path, null, previous, merged, DateTime.UtcNow, Pending: true);
                steps.Add(intent);
                persist();
                WriteAtomic(path, merged, encoding);
                steps.Remove(intent);
                steps.Add(new JournalStep(JournalStepKind.XmpUpdated, path, null, previous, merged, DateTime.UtcNow));
            }
            else
            {
                var created = XmpSidecar.Create(request.Kind, request.Mark, request.Reasons, request.Recommended);
                var intent = new JournalStep(JournalStepKind.XmpCreated, path, null, null, created, DateTime.UtcNow, Pending: true);
                steps.Add(intent);
                persist();
                WriteAtomic(path, created);
                steps.Remove(intent);
                steps.Add(new JournalStep(JournalStepKind.XmpCreated, path, null, null, created, DateTime.UtcNow));
            }

            return null;
        }
        catch (XmpFormatException ex)
        {
            return L.T($"XMP birleştirilemedi, dosyaya dokunulmadı: {ex.Message}", $"Could not merge XMP, file left untouched: {ex.Message}");
        }
        catch (DecoderFallbackException)
        {
            return L.T("XMP UTF-8 değil (bilinmeyen kodlama), dosyaya dokunulmadı.", "XMP is not UTF-8 (unknown encoding), file left untouched.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return L.T($"XMP yazılamadı: {ex.Message}", $"Could not write XMP: {ex.Message}");
        }
    }

    private UndoResult Undo(ActionJournal toUndo)
    {
        if (toUndo.Undone)
        {
            return new UndoResult(0, [new ActionFailure(string.Empty, L.T("Bu işlem zaten geri alındı.", "This action has already been undone."))]);
        }

        var restored = 0;
        var failures = new List<ActionFailure>();
        var remaining = new List<JournalStep>();
        var steps = new List<JournalStep>();
        foreach (var original in Enumerable.Reverse(toUndo.Steps))
        {
            if (toUndo.UndoInProgress && original.Kind == JournalStepKind.Trashed && IsRestored(original))
                continue;
            var resolved = ResolvePending(original);
            if (resolved.Error is { } error)
            {
                failures.Add(new ActionFailure(original.Source, error));
                remaining.Add(original);
            }
            else if (resolved.Step is { } step)
            {
                steps.Add(step);
            }
        }
        // Geri alma da kesilebilir: yeniden açılışta tamamlanan adımlar içerikle tanınır.
        journal.Save(toUndo with { InProgress = true, UndoInProgress = true });
        var trashed = RestoreTrashed(steps);
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            var error = step.Kind == JournalStepKind.Trashed ? trashed[i]
                : toUndo.UndoInProgress && IsRestored(step) ? null : UndoStep(step);
            if (error is null)
            {
                restored++;
            }
            else
            {
                remaining.Add(step);
                failures.Add(new ActionFailure(step.Source, error));
                log.Warn($"Geri alma: {Path.GetFileName(step.Source)}: {error}");
            }
        }

        // Başarılı adımlar tekrar yürütülmez; geçici hatalı adımlar yeniden başlatma sonrasında da denenebilir.
        remaining.Reverse();
        journal.Save(remaining.Count == 0
            ? toUndo with { Undone = true, InProgress = false, UndoInProgress = false }
            : toUndo with { Steps = remaining, Undone = false, UndoInProgress = false });
        log.Info($"İşlem {toUndo.Id:N} geri alındı: {restored} adım, {failures.Count} hata");
        return new UndoResult(restored, failures);
    }

    private static bool IsRestored(JournalStep step)
    {
        try
        {
            return step.Kind switch
            {
                JournalStepKind.Moved => !File.Exists(step.Destination) && File.Exists(step.Source)
                    && step.SourceSha256 is not null && Fingerprint(step.Source) == step.SourceSha256,
                JournalStepKind.Trashed => File.Exists(step.Source) && step.SourceSha256 is not null
                    && Fingerprint(step.Source) == step.SourceSha256,
                JournalStepKind.XmpUpdated => File.Exists(step.Source) && ReadSidecar(step.Source).Text == step.PreviousContent,
                JournalStepKind.XmpCreated => !File.Exists(step.Source),
                _ => false,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return false;
        }
    }

    // Niyet yazıldıktan sonra süreç herhangi bir noktada kesilebilir. Belirsiz dosyalara dokunulmaz.
    private static (JournalStep? Step, string? Error) ResolvePending(JournalStep step)
    {
        if (!step.Pending) return (step, null);
        try
        {
            switch (step.Kind)
            {
                case JournalStepKind.Moved:
                    if (step.SourceSha256 is not null && step.Destination is not null
                        && File.Exists(step.Destination) && Fingerprint(step.Destination) == step.SourceSha256)
                        return (step with { Pending = false }, null);
                    if (File.Exists(step.Source) && step.SourceSha256 is not null && Fingerprint(step.Source) == step.SourceSha256)
                        return (null, null);
                    break;
                case JournalStepKind.Trashed:
                    if (File.Exists(step.Source) && step.SourceSha256 is not null && Fingerprint(step.Source) == step.SourceSha256)
                        return (null, null);
                    return (step with { Pending = false }, null);
                case JournalStepKind.XmpCreated:
                    if (!File.Exists(step.Source)) return (null, null);
                    if (ReadSidecar(step.Source).Text == step.WrittenContent) return (step with { Pending = false }, null);
                    break;
                case JournalStepKind.XmpUpdated:
                    if (!File.Exists(step.Source)) break;
                    var text = ReadSidecar(step.Source).Text;
                    if (text == step.PreviousContent) return (null, null);
                    if (text == step.WrittenContent) return (step with { Pending = false }, null);
                    break;
            }
            return (step, L.T("Yarım işlemin dosyası beklenen içerikle eşleşmiyor; dosyaya dokunulmadı.",
                "The interrupted operation's file does not match the expected content; left untouched."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return (step, ex.Message);
        }
    }

    /// <summary>
    /// Çöpe gönderilen adımlar tek seferde geri yüklenir (Aşama 22): Windows'ta her dosya için çöpün tamamı gezilirse
    /// yüzlerce karelik geri alma dakikalar sürer. Özgün konumda yeni bir dosya varsa o adım geri yüklenmez.
    /// </summary>
    /// <returns>Adım sırasıyla hata metni (çöp adımı değilse ya da geri yüklendiyse null).</returns>
    private string?[] RestoreTrashed(IReadOnlyList<JournalStep> steps)
    {
        var errors = new string?[steps.Count];
        var batch = new List<int>();
        for (var i = 0; i < steps.Count; i++)
        {
            if (steps[i].Kind != JournalStepKind.Trashed)
            {
                continue;
            }

            if (File.Exists(steps[i].Source))
            {
                errors[i] = L.T("Özgün konumda artık başka bir dosya var; geri yüklenmedi.", "Another file now exists at the original location; not restored.");
            }
            else
            {
                batch.Add(i);
            }
        }

        if (batch.Count == 0)
        {
            return errors;
        }

        try
        {
            var results = trash.RestoreAll(batch.Select(i => new TrashReceipt(steps[i].Source, steps[i].AtUtc, steps[i].Destination)).ToList());
            for (var k = 0; k < batch.Count; k++)
            {
                errors[batch[k]] = results[k];
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            foreach (var i in batch)
            {
                errors[i] = ex.Message;
            }
        }

        return errors;
    }

    private string? UndoStep(JournalStep step)
    {
        try
        {
            switch (step.Kind)
            {
                case JournalStepKind.Moved:
                    if (File.Exists(step.Source))
                    {
                        return L.T("Özgün konumda artık başka bir dosya var; üzerine yazılmadı.", "Another file now exists at the original location; not overwritten.");
                    }

                    if (step.Destination is null || !File.Exists(step.Destination))
                    {
                        return L.T("Taşınan dosya bulunamadı.", "The moved file was not found.");
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(step.Source)!);
                    File.Move(step.Destination, step.Source);
                    return null;

                case JournalStepKind.XmpUpdated:
                    if (!File.Exists(step.Source))
                    {
                        return L.T("XMP işlemden sonra değişmiş; üzerine yazılmadı.", "The XMP changed after the action; not overwritten.");
                    }

                    var current = ReadSidecar(step.Source);
                    if (current.Text != step.WrittenContent)
                    {
                        return L.T("XMP işlemden sonra değişmiş; üzerine yazılmadı.", "The XMP changed after the action; not overwritten.");
                    }

                    WriteAtomic(step.Source, step.PreviousContent ?? string.Empty, current.Encoding);
                    return null;

                case JournalStepKind.XmpCreated:
                    if (!File.Exists(step.Source))
                    {
                        return null; // zaten yok
                    }

                    if (File.ReadAllText(step.Source) != step.WrittenContent)
                    {
                        return L.T("XMP işlemden sonra değişmiş; kaldırılmadı.", "The XMP changed after the action; not removed.");
                    }

                    RemoveOwnSidecar(step.Source);
                    return null;

                default:
                    return L.T("Bilinmeyen adım.", "Unknown step.");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// Bizim oluşturduğumuz sidecar bile silinmez: çöpe gider. Çöp yoksa (ağ sürücüsü) yanına
    /// <c>.ayikla-geri-alindi</c> adıyla kenara alınır; geri alma yine tamamlanır.
    /// </summary>
    private void RemoveOwnSidecar(string path)
    {
        try
        {
            trash.MoveToTrash(path);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var aside = path + ".ayikla-geri-alindi";
            for (var n = 1; File.Exists(aside); n++)
            {
                aside = $"{path}.ayikla-geri-alindi-{n}";
            }

            File.Move(path, aside);
            log.Info($"{Path.GetFileName(path)}: çöpe gönderilemedi ({ex.Message}); {Path.GetFileName(aside)} olarak kenara alındı.");
        }
    }

    private static List<string> FilesWithSidecar(ActionRequest request)
    {
        var files = request.Item.Files.ToList();
        var sidecar = XmpSidecar.SidecarPath(request.Item);
        if (File.Exists(sidecar) && !files.Contains(sidecar, StringComparer.OrdinalIgnoreCase) && OwnsSidecar(request.Item))
        {
            files.Add(sidecar);
        }

        return files;
    }

    /// <summary>
    /// <c>ad.xmp</c> kimin? Lightroom onu aynı adlı RAW'a bağlar. Öğede (DNG dışı) RAW varsa sidecar onundur; RAW
    /// yoksa yalnız klasörde aynı adlı başka fotoğraf dosyası yoksa (örn. <c>IMG_2.NEF</c> yanında ayrı öğe
    /// <c>IMG_2.HEIC</c>) bu öğenindir. Böylece başka bir fotoğrafın düzenlemeleri taşınmaz ya da "elendi" etiketlenmez.
    /// Aynı adlı ikinci bir RAW da varsa (iki gövde: <c>DSC_1.NEF</c> + <c>DSC_1.ARW</c>) kimin olduğu bilinemez: hiçbirinin
    /// sayılmaz, yerinde kalır (Aşama 35). Diğeri taşınınca son kalanın olur.
    /// </summary>
    private static bool OwnsSidecar(PhotoItem item)
    {
        static bool IsCameraRaw(string file) => SupportedFormats.IsRaw(file) && !file.EndsWith(".dng", StringComparison.OrdinalIgnoreCase);

        var own = new HashSet<string>(item.Files, StringComparer.OrdinalIgnoreCase);
        var others = Directory.EnumerateFiles(item.DirectoryPath, Path.GetFileNameWithoutExtension(item.PrimaryPath) + ".*")
            .Where(f => SupportedFormats.IsSupported(f) && !own.Contains(f)
                && string.Equals(Path.GetFileNameWithoutExtension(f), Path.GetFileNameWithoutExtension(item.PrimaryPath), StringComparison.OrdinalIgnoreCase));
        return item.Files.Any(IsCameraRaw) ? !others.Any(IsCameraRaw) : !others.Any();
    }

    /// <summary>Hedef adlar; çakışmada tüm dosyalar aynı soneki alır (<c>ad_1.ext</c>), çift adları birlikte kalır.</summary>
    private static List<string> FreeTargets(string folder, IReadOnlyList<string> files)
    {
        for (var n = 0; ; n++)
        {
            var targets = files
                .Select(f => Path.Combine(folder, n == 0
                    ? Path.GetFileName(f)
                    : $"{Path.GetFileNameWithoutExtension(f)}_{n}{Path.GetExtension(f)}"))
                .ToList();
            if (!targets.Any(File.Exists))
            {
                return targets;
            }
        }
    }

    /// <summary>
    /// Sidecar'ı kodlamasıyla okur (Aşama 18): yazarken aynı kodlama ve BOM kullanılır; UTF-16 sidecar UTF-8'e dönmez.
    /// BOM yoksa UTF-8 (BOM'suz) kabul edilir.
    /// </summary>
    private static (string Text, Encoding Encoding) ReadSidecar(string path)
    {
        var bytes = File.ReadAllBytes(path);
        Encoding encoding = bytes switch
        {
            [0xEF, 0xBB, 0xBF, ..] => new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
            [0xFF, 0xFE, ..] => new UnicodeEncoding(bigEndian: false, byteOrderMark: true),
            [0xFE, 0xFF, ..] => new UnicodeEncoding(bigEndian: true, byteOrderMark: true),
            _ => StrictUtf8NoBom, // geçersiz bayt (Latin-1 sidecar) → DecoderFallbackException: dosyaya dokunulmaz
        };
        var preamble = encoding.GetPreamble().Length;
        return (encoding.GetString(bytes, preamble, bytes.Length - preamble), encoding);
    }

    /// <summary>
    /// Geçici dosyaya yazıp yerine taşır. Salt okunur hedefe hiç yazılmaz; taşıma başarısız olursa (ör. Lightroom
    /// dosyayı açık tutuyor) geçici dosya çekim klasöründe artık kalmasın diye çöpe gönderilir.
    /// </summary>
    private void WriteAtomic(string path, string content, Encoding? encoding = null)
    {
        if (File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
        {
            throw new UnauthorizedAccessException($"{Path.GetFileName(path)} salt okunur.");
        }

        var temp = path + ".ayikla-tmp";
        File.WriteAllText(temp, content, encoding ?? Utf8NoBom);
        try
        {
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RemoveOwnSidecar(temp);
            throw;
        }
    }
}
