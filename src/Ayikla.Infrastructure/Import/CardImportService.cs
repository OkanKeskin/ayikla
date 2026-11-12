using System.Diagnostics;
using System.Globalization;
using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;

namespace Ayikla.Infrastructure.Import;

/// <summary>
/// SD karttan doğrulamalı içe aktarma (Bölüm 8.1). Kart yalnız okunur. Her dosya önce geçici adla kopyalanır, kaynak ve
/// kopyanın XxHash64'ü karşılaştırılır; eşitse asıl ada alınır, değilse bir kez yeniden denenir, yine olmazsa geçici kopya
/// çöpe gönderilir (kalıcı silme yok) ve hata raporlanır. Hedef: <c>Hedef/YYYY-MM-DD/</c> (çekim tarihi; yoksa dosya
/// değiştirilme tarihi). Hedefte aynı içerikli dosya varsa atlanır.
/// </summary>
public sealed class CardImportService(
    IFileDiscoveryService discovery,
    IMetadataReader metadata,
    IFileCopier copier,
    ITrashService trash,
    IAppLog log) : ICardImportService
{
    public const string TempSuffix = ".ayikla-kopya";

    /// <summary>Kaynaktaki fotoğraf / dosya sayısı ve toplam boyut; hiçbir şey kopyalanmaz.</summary>
    public async Task<ImportPlan> PlanAsync(IReadOnlyList<string> sources, CancellationToken ct)
    {
        var found = await discovery.DiscoverAsync(sources, ct).ConfigureAwait(false);
        var files = found.Items.SelectMany(i => i.Files).ToList();
        var bytes = files.Sum(f => File.Exists(f) ? new FileInfo(f).Length : 0);
        return new ImportPlan(found.Items.Count, files.Count, bytes);
    }

    public async Task<ImportResult> ImportAsync(
        IReadOnlyList<string> sources,
        string targetRoot,
        IProgress<ImportProgress>? progress,
        CancellationToken ct)
    {
        // Karta asla yazılmaz (Bölüm 2.2): hedef kaynağın içindeyse hiçbir klasör oluşturulmadan reddedilir.
        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetRoot)) + Path.DirectorySeparatorChar;
        if (sources.Any(s => target.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(s)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Hedef, kaynak klasörün içinde olamaz; karta yazılmaz.");
        }

        var found = await discovery.DiscoverAsync(sources, ct).ConfigureAwait(false);
        var state = new State(found.Items.Sum(i => i.Files.Count));
        var folders = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var watch = Stopwatch.StartNew();

        try
        {
            foreach (var item in found.Items)
            {
                ct.ThrowIfCancellationRequested();
                var folder = Path.Combine(targetRoot, CaptureDay(item).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                Directory.CreateDirectory(folder);
                folders.Add(folder);

                foreach (var file in item.Files)
                {
                    ct.ThrowIfCancellationRequested();
                    await ImportFileAsync(file, folder, state, ct).ConfigureAwait(false);
                    progress?.Report(state.Snapshot(watch.Elapsed, null));
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            state.Cancelled = true;
        }

        log.Info($"İçe aktarma: {state.Copied} kopyalandı, {state.Skipped} atlandı, {state.Failures.Count} hata, {state.Bytes / 1048576.0:F1} MB, {watch.Elapsed.TotalSeconds:F1} sn");
        return new ImportResult(folders.ToList(), state.Copied, state.Skipped, state.Failures, state.Cancelled);
    }

    private DateTime CaptureDay(PhotoItem item) =>
        (metadata.Read(item.PrimaryPath)?.CaptureTime ?? File.GetLastWriteTime(item.PrimaryPath)).Date;

    private async Task ImportFileAsync(string source, string folder, State state, CancellationToken ct)
    {
        var sourceHash = await FileHasher.XxHash64Async(source, ct).ConfigureAwait(false);
        var length = new FileInfo(source).Length;

        if (await AlreadyThereAsync(folder, length, sourceHash, ct).ConfigureAwait(false))
        {
            state.Skipped++;
            return;
        }

        var destination = FreeName(folder, Path.GetFileName(source));
        var temp = destination + TempSuffix;
        try
        {
            for (var attempt = 1; attempt <= 2; attempt++)
            {
                await copier.CopyAsync(source, temp, ct).ConfigureAwait(false);
                if (await FileHasher.XxHash64Async(temp, ct).ConfigureAwait(false) == sourceHash)
                {
                    File.Move(temp, destination);
                    state.Copied++;
                    state.Bytes += length;
                    return;
                }

                log.Warn($"{Path.GetFileName(source)}: kopya doğrulanamadı (deneme {attempt}).");
            }

            Discard(temp);
            state.Failures.Add(new ImportFailure(source, "Kopya iki denemede de kaynakla aynı değil (XxHash64)."));
        }
        catch (OperationCanceledException)
        {
            Discard(temp);
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Discard(temp);
            state.Failures.Add(new ImportFailure(source, $"Kopyalanamadı: {ex.Message}"));
        }
    }

    /// <summary>Hedef gün klasöründe aynı boyutlu dosyalardan biri aynı hash'e sahip mi?</summary>
    private static async Task<bool> AlreadyThereAsync(string folder, long length, ulong hash, CancellationToken ct)
    {
        foreach (var candidate in new DirectoryInfo(folder).EnumerateFiles())
        {
            if (candidate.Length == length
                && !candidate.Name.EndsWith(TempSuffix, StringComparison.OrdinalIgnoreCase)
                && await FileHasher.XxHash64Async(candidate.FullName, ct).ConfigureAwait(false) == hash)
            {
                return true;
            }
        }

        return false;
    }

    private static string FreeName(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        for (var n = 1; File.Exists(path) || File.Exists(path + TempSuffix); n++)
        {
            path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)}_{n}{Path.GetExtension(name)}");
        }

        return path;
    }

    /// <summary>Bozuk ya da yarım kopya silinmez: çöpe gönderilir.</summary>
    private void Discard(string temp)
    {
        if (!File.Exists(temp))
        {
            return;
        }

        try
        {
            trash.MoveToTrash(temp);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            log.Warn($"{temp}: geçici kopya çöpe gönderilemedi; elle kaldırılabilir.", ex);
        }
    }

    private sealed class State(int total)
    {
        public int Copied { get; set; }

        public int Skipped { get; set; }

        public long Bytes { get; set; }

        public bool Cancelled { get; set; }

        public List<ImportFailure> Failures { get; } = [];

        public ImportProgress Snapshot(TimeSpan elapsed, string? current) => new(
            Copied,
            Skipped,
            Failures.Count,
            total,
            Bytes,
            elapsed.TotalSeconds > 0 ? Bytes / 1048576.0 / elapsed.TotalSeconds : 0,
            current);
    }
}
