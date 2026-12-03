using Ayikla.Core.Localization;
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
    IAppLog log,
    Func<string, CancellationToken, Task<ulong>>? hasher = null) : ICardImportService
{
    public const string TempSuffix = ".ayikla-kopya";

    private readonly Func<string, CancellationToken, Task<ulong>> _hash = hasher ?? FileHasher.XxHash64Async;

    private Task<ulong> Hash(string path, CancellationToken ct) => _hash(path, ct);

    /// <summary>Kaynaktaki fotoğraf / dosya sayısı ve toplam boyut; hiçbir şey kopyalanmaz.</summary>
    public async Task<ImportPlan> PlanAsync(IReadOnlyList<string> sources, CancellationToken ct)
    {
        var found = await discovery.DiscoverAsync(sources, ct).ConfigureAwait(false);
        var files = found.Items.SelectMany(i => i.Files).ToList();
        return new ImportPlan(found.Items.Count, files.Count, files.Sum(LengthOf));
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
            throw new InvalidOperationException(L.T("Hedef, kaynak klasörün içinde olamaz; karta yazılmaz.", "The destination cannot be inside the source folder; nothing is written to the card."));
        }

        var found = await discovery.DiscoverAsync(sources, ct).ConfigureAwait(false);
        var watch = Stopwatch.StartNew();
        var all = found.Items.SelectMany(i => i.Files).ToList();
        var state = new State(all.Count, all.Sum(LengthOf), watch, progress);

        try
        {
            foreach (var item in found.Items)
            {
                ct.ThrowIfCancellationRequested();

                // Aşama 20: kart çıkarıldıysa tarih 1601-01-01 okunur ve arşivde boş klasör açılırdı.
                var dated = File.Exists(item.PrimaryPath) ? item.PrimaryPath : item.Files.FirstOrDefault(File.Exists);
                if ((dated is null ? null : CaptureDay(dated)) is not { } day)
                {
                    foreach (var file in item.Files)
                    {
                        log.Warn($"{file}: kartta bulunamadı.");
                        state.Failures.Add(new ImportFailure(file, L.T("Kartta bulunamadı; kart çıkarılmış olabilir.", "Not found on the card; the card may have been removed.")));
                        state.FileDone(LengthOf(file));
                    }

                    progress?.Report(state.Snapshot());
                    continue;
                }

                // Klasör ilk dosya oraya kopyalanırken açılır (ImportFileCoreAsync): hiçbir dosyası okunamayan gün için
                // arşivde boş klasör açılıp analize gönderilmesin.
                var folder = Path.Combine(targetRoot, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

                foreach (var file in item.Files)
                {
                    ct.ThrowIfCancellationRequested();
                    await ImportFileAsync(file, folder, state, ct).ConfigureAwait(false);
                    progress?.Report(state.Snapshot());
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            state.Cancelled = true;
        }

        log.Info($"İçe aktarma: {state.Copied} kopyalandı, {state.Skipped} atlandı, {state.Failures.Count} hata, {state.Bytes / 1048576.0:F1} MB, {watch.Elapsed.TotalSeconds:F1} sn");
        return new ImportResult(state.Folders.ToList(), state.Copied, state.Skipped, state.Failures, state.Cancelled);
    }

    private static long LengthOf(string path)
    {
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>Çekim günü; dosya artık yoksa (okuma sırasında kart çıkarıldı) null.</summary>
    private DateTime? CaptureDay(string path)
    {
        if (metadata.Read(path)?.CaptureTime is { } taken)
        {
            return taken.Date;
        }

        // Var olmayan dosya için GetLastWriteTime hata vermez, 1601-01-01 (yerel saatle) döner.
        var modified = File.GetLastWriteTime(path);
        return modified == DateTime.FromFileTime(0) ? null : modified.Date;
    }

    private async Task ImportFileAsync(string source, string folder, State state, CancellationToken ct)
    {
        var length = LengthOf(source);
        try
        {
            await ImportFileCoreAsync(source, length, folder, state, ct).ConfigureAwait(false);
        }
        finally
        {
            state.FileDone(length); // kopyalanan, atlanan ya da hatalı: boyutu kadar ilerler
        }
    }

    private async Task ImportFileCoreAsync(string source, long length, string folder, State state, CancellationToken ct)
    {
        // Aşama 20: karttaki tek okunamayan dosya (bozuk sektör, başka programın kilidi) tüm içe aktarmayı durdurmasın.
        ulong sourceHash;
        try
        {
            sourceHash = await Hash(source, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Eşi (JPEG) dururken RAW kayboldu: "okunamadı" değil, kart çıkarılmış ya da dosya taşınmış (Aşama 22).
            log.Warn($"{source}: kartta bulunamadı.", ex);
            state.Failures.Add(new ImportFailure(source, L.T("Kartta bulunamadı; kart çıkarılmış olabilir.", "Not found on the card; the card may have been removed.")));
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warn($"{source}: kartta okunamadı.", ex);
            state.Failures.Add(new ImportFailure(source, L.T($"Kartta okunamadı: {ex.Message}", $"Could not read from the card: {ex.Message}")));
            return;
        }

        // Son inceleme (Aşama 20): hedef tarafı hatası (aynı adlı dosya, NAS koptu, izin) yalnız bu dosyayı düşürür;
        // tüm içe aktarma durup kopyalananlar ve hata listesi kaybolmaz.
        FolderIndex index;
        try
        {
            Directory.CreateDirectory(folder);
            index = state.IndexOf(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warn($"{folder}: hedef klasör açılamadı.", ex);
            state.Failures.Add(new ImportFailure(source, L.T($"Hedef klasör açılamadı: {ex.Message}", $"Could not open the destination folder: {ex.Message}")));
            return;
        }

        if (await AlreadyThereAsync(index, length, sourceHash, ct).ConfigureAwait(false))
        {
            state.Skipped++;
            state.Folders.Add(folder);
            return;
        }

        var destination = FreeName(folder, Path.GetFileName(source));
        var temp = destination + TempSuffix;
        try
        {
            for (var attempt = 1; attempt <= 2; attempt++)
            {
                await copier.CopyAsync(source, temp, ct, state.InFlight).ConfigureAwait(false);
                state.AttemptDone();
                if (await Hash(temp, ct).ConfigureAwait(false) == sourceHash)
                {
                    File.Move(temp, destination);
                    index.Add(length, destination, sourceHash); // hash'i biliniyor: bir daha okunmaz
                    state.Copied++;
                    state.Folders.Add(folder);
                    return;
                }

                log.Warn($"{Path.GetFileName(source)}: kopya doğrulanamadı (deneme {attempt}).");
            }

            Discard(temp);
            state.Failures.Add(new ImportFailure(source, L.T("Kopya iki denemede de kaynakla aynı değil (XxHash64).", "The copy did not match the source after two attempts (XxHash64).")));
        }
        catch (OperationCanceledException)
        {
            Discard(temp);
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Discard(temp);
            state.Failures.Add(new ImportFailure(source, L.T($"Kopyalanamadı: {ex.Message}", $"Could not copy: {ex.Message}")));
        }
    }

    /// <summary>
    /// Hedef gün klasöründe aynı boyutlu dosyalardan biri aynı hash'e sahip mi? Klasör bir kez listelenir; var olan
    /// dosyaların hash'i gerektiğinde bir kez hesaplanıp saklanır, bu içe aktarmada kopyalananlarınki zaten bilinir.
    /// Sıkıştırılmamış RAW'larda (hepsi aynı boyut) karesel okumayı önler. Okunamayan hedef dosya (Aşama 20) aynı
    /// sayılmaz: kart dosyası yeni adla kopyalanır (en kötü ihtimalle çift kopya, veri kaybı yok) ve bir daha denenmez.
    /// </summary>
    private async Task<bool> AlreadyThereAsync(FolderIndex index, long length, ulong hash, CancellationToken ct)
    {
        foreach (var entry in index.WithLength(length))
        {
            if (entry.Hash is null && !entry.Unreadable)
            {
                try
                {
                    entry.Hash = await Hash(entry.Path, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    entry.Unreadable = true;
                    log.Warn($"{entry.Path}: hedefteki dosya okunamadı; aynı boyutlu kart dosyası yeni adla kopyalanır.", ex);
                }
            }

            if (entry.Hash == hash)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Bir hedef klasörün boyut → dosyalar dizini.</summary>
    private sealed class FolderIndex
    {
        private readonly Dictionary<long, List<Entry>> _bySize = [];

        public FolderIndex(string folder)
        {
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
            {
                if (!file.Name.EndsWith(TempSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    Add(file.Length, file.FullName, null);
                }
            }
        }

        public IReadOnlyList<Entry> WithLength(long length) => _bySize.TryGetValue(length, out var list) ? list : [];

        public void Add(long length, string path, ulong? hash)
        {
            if (!_bySize.TryGetValue(length, out var list))
            {
                _bySize[length] = list = [];
            }

            list.Add(new Entry(path) { Hash = hash });
        }

        public sealed class Entry(string path)
        {
            public string Path { get; } = path;

            public ulong? Hash { get; set; }

            /// <summary>Hash'i okunamadı; karşılaştırmada aynı sayılmaz, yeniden denenmez.</summary>
            public bool Unreadable { get; set; }
        }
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

    /// <param name="totalBytes">Kaynaktaki tüm dosyaların boyutu (ilerleme çubuğu baytla ilerler, Aşama 19).</param>
    private sealed class State(int total, long totalBytes, Stopwatch watch, IProgress<ImportProgress>? progress)
    {
        /// <summary>Dosya içi ilerleme bildirimleri en çok bu sıklıkta (arayüz iş parçacığı boğulmasın).</summary>
        private static readonly TimeSpan InFlightInterval = TimeSpan.FromMilliseconds(100);

        private long _done;
        private long _inFlight;
        private TimeSpan _lastInFlightReport;

        public int Copied { get; set; }

        public int Skipped { get; set; }

        /// <summary>Hedefe gerçekten yazılan bayt (hız bundan hesaplanır; atlananlar sayılmaz).</summary>
        public long Bytes { get; private set; }

        private long _written;

        public bool Cancelled { get; set; }

        public List<ImportFailure> Failures { get; } = [];

        /// <summary>En az bir dosyanın kopyalandığı ya da zaten bulunduğu gün klasörleri (analize gönderilir).</summary>
        public SortedSet<string> Folders { get; } = new(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, FolderIndex> _indexes = new(StringComparer.OrdinalIgnoreCase);

        public FolderIndex IndexOf(string folder)
        {
            if (!_indexes.TryGetValue(folder, out var index))
            {
                _indexes[folder] = index = new FolderIndex(folder);
            }

            return index;
        }

        /// <summary>Kopya sürüyor: bu denemede yazılan bayt (hız için yeniden denemede sıfırdan; çubuk için dosyada en yükseği).</summary>
        public void InFlight(long copied)
        {
            Bytes = _written + copied;
            _inFlight = Math.Max(_inFlight, copied); // yeniden denemede çubuk geri gitmesin (Aşama 27); hız Bytes'tan
            var now = watch.Elapsed;
            if (progress is not null && now - _lastInFlightReport >= InFlightInterval)
            {
                _lastInFlightReport = now;
                progress.Report(Snapshot());
            }
        }

        /// <summary>Bir kopya denemesi bitti: yazdığı bayt hıza dahil kalır (doğrulanamayan deneme de kartı okudu).</summary>
        public void AttemptDone() => _written = Bytes;

        public void FileDone(long length)
        {
            _done += length;
            _inFlight = 0;
            _written = Bytes;
        }

        public ImportProgress Snapshot()
        {
            var elapsed = watch.Elapsed;
            return new(
                Copied,
                Skipped,
                Failures.Count,
                total,
                Bytes,
                elapsed.TotalSeconds > 0 ? Bytes / 1048576.0 / elapsed.TotalSeconds : 0,
                null,
                Math.Min(_done + _inFlight, Math.Max(totalBytes, _done)),
                totalBytes);
        }
    }
}
