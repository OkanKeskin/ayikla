using Ayikla.Core;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Infrastructure.Files;
using Ayikla.Infrastructure.Import;
using Ayikla.Infrastructure.Tests.Actions;

namespace Ayikla.Infrastructure.Tests.Import;

public class CardImportServiceTests : ActionTestBase
{
    private static readonly DateTime Day1 = new(2026, 6, 13, 10, 0, 0, DateTimeKind.Local);
    private static readonly DateTime Day2 = new(2026, 6, 14, 9, 30, 0, DateTimeKind.Local);

    private readonly string _card;
    private readonly string _archive;

    public CardImportServiceTests()
    {
        _card = Directory.CreateDirectory(Path.Combine(Root, "kart", "DCIM", "100CANON")).FullName;
        _archive = Path.Combine(Root, "arşiv");
    }

    private sealed class NoExif : IMetadataReader
    {
        public PhotoMetadata? Read(string path) => PhotoMetadata.Empty;
    }

    /// <summary>İlk <c>badCopies</c> kopyada son baytı bozan kopyalayıcı.</summary>
    private sealed class FlakyCopier(int badCopies) : IFileCopier
    {
        public int Calls { get; private set; }

        public async Task CopyAsync(string source, string destination, CancellationToken ct, Action<long>? copied = null)
        {
            await new FileCopier().CopyAsync(source, destination, ct, copied);
            if (++Calls <= badCopies)
            {
                var bytes = await File.ReadAllBytesAsync(destination, ct);
                bytes[^1] ^= 0xFF;
                await File.WriteAllBytesAsync(destination, bytes, ct);
            }
        }
    }

    /// <summary>Yavaş kart: önce yarısını bildirir, bekler, sonra kopyalar (dosya içi ilerleme testi).</summary>
    private sealed class SlowCopier : IFileCopier
    {
        public async Task CopyAsync(string source, string destination, CancellationToken ct, Action<long>? copied = null)
        {
            await Task.Delay(150, ct);
            copied?.Invoke(new FileInfo(source).Length / 2);
            await Task.Delay(150, ct);
            await new FileCopier().CopyAsync(source, destination, ct, copied);
        }
    }

    /// <summary>Yavaş kart, ilk kopya bozuk: her denemede önce %90'ı (ikincide %10'u) bildirir, sonra kopyalar.</summary>
    private sealed class SlowRetryCopier : IFileCopier
    {
        private int _calls;

        public async Task CopyAsync(string source, string destination, CancellationToken ct, Action<long>? copied = null)
        {
            var length = new FileInfo(source).Length;
            await Task.Delay(150, ct);
            copied?.Invoke(++_calls == 1 ? length * 9 / 10 : length / 10);
            await Task.Delay(150, ct);
            await new FileCopier().CopyAsync(source, destination, ct, copied);
            if (_calls == 1)
            {
                var bytes = await File.ReadAllBytesAsync(destination, ct);
                bytes[^1] ^= 0xFF;
                await File.WriteAllBytesAsync(destination, bytes, ct);
            }
        }
    }

    /// <summary>Keşiften hemen sonra bir dosyayı karttan kaldırır (kart aktarma sırasında çıkarıldı).</summary>
    private sealed class VanishingDiscovery(string file, string elsewhere) : IFileDiscoveryService
    {
        public async Task<DiscoveryResult> DiscoverAsync(IReadOnlyList<string> paths, CancellationToken ct)
        {
            var found = await new FileDiscoveryService().DiscoverAsync(paths, ct);
            File.Move(file, elsewhere);
            return found;
        }
    }

    /// <summary>Meta veri okunurken kart çıkarılır: dosya kaybolur, okuma null döner (MetadataReader G/Ç hatasında).</summary>
    private sealed class PulledWhileReading(string file, string elsewhere) : IMetadataReader
    {
        public PhotoMetadata? Read(string path)
        {
            if (string.Equals(path, file, StringComparison.OrdinalIgnoreCase) && File.Exists(file))
            {
                File.Move(file, elsewhere);
                return null;
            }

            return PhotoMetadata.Empty;
        }
    }

    private sealed class ListProgress : IProgress<ImportProgress>
    {
        public List<ImportProgress> Reports { get; } = [];

        public Action<ImportProgress>? OnReport { get; set; }

        public void Report(ImportProgress value)
        {
            Reports.Add(value);
            OnReport?.Invoke(value);
        }
    }

    private CardImportService Importer(IFileCopier? copier = null) =>
        new(new FileDiscoveryService(), new NoExif(), copier ?? new FileCopier(), Trash, NullAppLog.Instance);

    private byte[] OnCard(string name, DateTime modified, int size = 32 * 1024)
    {
        var bytes = new byte[size];
        new Random(name.GetHashCode(StringComparison.Ordinal)).NextBytes(bytes);
        var path = Path.Combine(_card, name);
        File.WriteAllBytes(path, bytes);
        File.SetLastWriteTime(path, modified);
        return bytes;
    }

    private string Archive(params string[] parts) => Path.Combine([_archive, .. parts]);

    [Fact]
    public async Task Copies_into_date_folders_and_verifies_contents()
    {
        var raw = OnCard("IMG_0001.CR3", Day1);
        var jpg = OnCard("IMG_0001.JPG", Day1);
        var second = OnCard("IMG_0002.CR3", Day2);

        var result = await Importer().ImportAsync([_card], _archive, new ListProgress(), CancellationToken.None);

        Assert.Equal(3, result.Copied);
        Assert.Empty(result.Failures);
        Assert.Equal(raw, File.ReadAllBytes(Archive("2026-06-13", "IMG_0001.CR3")));
        Assert.Equal(jpg, File.ReadAllBytes(Archive("2026-06-13", "IMG_0001.JPG")));
        Assert.Equal(second, File.ReadAllBytes(Archive("2026-06-14", "IMG_0002.CR3")));
        Assert.Equal([Archive("2026-06-13"), Archive("2026-06-14")], result.DestinationFolders.Order());
        Assert.Empty(Directory.GetFiles(_archive, "*.ayikla-kopya", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Plan_counts_photos_files_and_bytes_without_copying()
    {
        OnCard("IMG_0001.CR3", Day1, size: 1000);
        OnCard("IMG_0001.JPG", Day1, size: 500);
        OnCard("IMG_0002.CR3", Day2, size: 2000);

        var plan = await Importer().PlanAsync([_card], CancellationToken.None);

        Assert.Equal(new ImportPlan(Photos: 2, Files: 3, Bytes: 3500), plan);
        Assert.False(Directory.Exists(_archive));
    }

    [Fact]
    public async Task Target_inside_the_source_is_refused_before_any_write()
    {
        OnCard("IMG_0001.CR3", Day1);
        var inside = Path.Combine(_card, "kopya");

        await Assert.ThrowsAsync<InvalidOperationException>(() => Importer().ImportAsync([_card], inside, null, CancellationToken.None));

        Assert.False(Directory.Exists(inside));
        Assert.Single(Directory.GetFiles(_card));
    }

    [Fact]
    public async Task Same_size_raw_files_are_hashed_once_each_not_quadratically()
    {
        // Sıkıştırılmamış ARW / NEF / RAF aynı boyuttadır: her dosya için hedefteki tüm aynı boyutlu dosyalar yeniden
        // hash'lenirse 1.000 kare ~500.000 hash demektir.
        for (var i = 0; i < 30; i++)
        {
            OnCard($"DSC_{i:D4}.ARW", Day1, size: 8 * 1024);
        }

        var calls = 0;
        var importer = new CardImportService(
            new FileDiscoveryService(), new NoExif(), new FileCopier(), Trash, NullAppLog.Instance,
            hasher: (path, ct) => { Interlocked.Increment(ref calls); return FileHasher.XxHash64Async(path, ct); });

        var result = await importer.ImportAsync([_card], _archive, null, CancellationToken.None);

        Assert.Equal(30, result.Copied);
        Assert.Equal(60, calls); // dosya başına: kaynak + kopya doğrulaması
    }

    [Fact]
    public async Task Second_import_skips_identical_files()
    {
        OnCard("IMG_0001.CR3", Day1);
        OnCard("IMG_0002.CR3", Day1);
        await Importer().ImportAsync([_card], _archive, null, CancellationToken.None);

        var again = await Importer().ImportAsync([_card], _archive, null, CancellationToken.None);

        Assert.Equal(0, again.Copied);
        Assert.Equal(2, again.Skipped);
        Assert.Equal(2, Directory.GetFiles(Archive("2026-06-13")).Length);
    }

    [Fact]
    public async Task Same_name_with_different_content_gets_a_suffix()
    {
        Directory.CreateDirectory(Archive("2026-06-13"));
        File.WriteAllText(Archive("2026-06-13", "IMG_0001.CR3"), "başka kartın aynı adlı dosyası");
        var raw = OnCard("IMG_0001.CR3", Day1);

        await Importer().ImportAsync([_card], _archive, null, CancellationToken.None);

        Assert.Equal("başka kartın aynı adlı dosyası", File.ReadAllText(Archive("2026-06-13", "IMG_0001.CR3")));
        Assert.Equal(raw, File.ReadAllBytes(Archive("2026-06-13", "IMG_0001_1.CR3")));
    }

    [Fact]
    public async Task Corrupt_copy_is_retried_once()
    {
        var raw = OnCard("IMG_0001.CR3", Day1);
        var copier = new FlakyCopier(badCopies: 1);

        var result = await Importer(copier).ImportAsync([_card], _archive, null, CancellationToken.None);

        Assert.Equal(1, result.Copied);
        Assert.Equal(2, copier.Calls);
        Assert.Equal(raw, File.ReadAllBytes(Archive("2026-06-13", "IMG_0001.CR3")));
    }

    [Fact]
    public async Task Persistently_corrupt_copy_is_reported_and_never_left_as_a_valid_file()
    {
        OnCard("IMG_0001.CR3", Day1);

        var result = await Importer(new FlakyCopier(badCopies: int.MaxValue)).ImportAsync([_card], _archive, null, CancellationToken.None);

        Assert.Equal(0, result.Copied);
        Assert.Equal(Path.Combine(_card, "IMG_0001.CR3"), Assert.Single(result.Failures).Source);
        Assert.False(File.Exists(Archive("2026-06-13", "IMG_0001.CR3")));
        Assert.Empty(Directory.GetFiles(_archive, "*", SearchOption.AllDirectories)); // bozuk kopya silinmedi, çöpe gitti
        Assert.Single(Trash.Trashed);
    }

    [Fact]
    public async Task Card_files_are_never_modified()
    {
        var raw = OnCard("IMG_0001.CR3", Day1);
        var path = Path.Combine(_card, "IMG_0001.CR3");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            var result = await Importer().ImportAsync([_card], _archive, null, CancellationToken.None);

            Assert.Equal(1, result.Copied);
            Assert.Equal(raw, File.ReadAllBytes(path));
            Assert.Equal(Day1, File.GetLastWriteTime(path));
            Assert.Equal(FileAttributes.ReadOnly, File.GetAttributes(path) & FileAttributes.ReadOnly);
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal); // testin geçici klasörü temizlenebilsin
        }
    }

    [Fact]
    public async Task Reports_progress_and_speed()
    {
        OnCard("IMG_0001.CR3", Day1, size: 512 * 1024);
        OnCard("IMG_0002.CR3", Day1, size: 512 * 1024);
        var progress = new ListProgress();

        await Importer().ImportAsync([_card], _archive, progress, CancellationToken.None);

        var last = progress.Reports[^1];
        Assert.Equal(2, last.Total);
        Assert.Equal(last.Total, last.Copied + last.Skipped + last.Failed);
        Assert.True(last.MegabytesPerSecond > 0);
        Assert.Equal(1024 * 1024, last.BytesCopied);
    }

    [Fact]
    public async Task Cancellation_leaves_no_partial_files()
    {
        OnCard("IMG_0001.CR3", Day1);
        OnCard("IMG_0002.CR3", Day1);
        OnCard("IMG_0003.CR3", Day1);
        using var cts = new CancellationTokenSource();
        var progress = new ListProgress { OnReport = p => { if (p.Copied == 1) { cts.Cancel(); } } };

        var result = await Importer().ImportAsync([_card], _archive, progress, cts.Token);

        Assert.True(result.Cancelled);
        Assert.Equal(1, result.Copied);
        Assert.Single(Directory.GetFiles(Archive("2026-06-13")));
        Assert.Empty(Directory.GetFiles(_archive, "*.ayikla-kopya", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Progress_moves_inside_a_large_file()
    {
        // Aşama 19: çubuk yalnız dosya bitince ilerliyordu; büyük RAW'da (yavaş kart) saniyelerce donuk görünür.
        OnCard("IMG_0001.CR3", Day1, size: 2 * 1024 * 1024);
        var progress = new ListProgress();

        await Importer(new SlowCopier()).ImportAsync([_card], _archive, progress, CancellationToken.None);

        Assert.Contains(progress.Reports, r => r.Copied == 0 && r.Fraction is > 0 and < 1);
        Assert.Contains(progress.Reports, r => r.Copied == 0 && r.MegabytesPerSecond > 0);
        Assert.Equal(1, progress.Reports[^1].Fraction);
    }

    [Fact]
    public async Task Progress_never_steps_back_when_a_copy_is_retried()
    {
        // Aşama 19 küçük bulgusu: doğrulanamayan kopya yeniden denenince dosya içi ilerleme sıfırdan başlıyor, çubuk geri
        // gidiyordu. İlerleme tekrar denemede de geri gitmez.
        OnCard("IMG_0001.CR3", Day1, size: 2 * 1024 * 1024);
        var progress = new ListProgress();

        var result = await Importer(new SlowRetryCopier()).ImportAsync([_card], _archive, progress, CancellationToken.None);

        Assert.Equal(1, result.Copied);
        var fractions = progress.Reports.Select(r => r.Fraction).ToList();
        Assert.All(fractions.Zip(fractions.Skip(1)), p => Assert.True(p.Second >= p.First, $"{p.First:F2} → {p.Second:F2}"));
    }

    [Fact]
    public async Task Skipped_files_count_towards_progress_without_speed()
    {
        // Hepsi zaten arşivdeyse çubuk dolmalı; kopyalanan bayt yok, hız 0 (arayüz "0 MB/sn" göstermez).
        OnCard("IMG_0001.CR3", Day1, size: 512 * 1024);
        OnCard("IMG_0002.CR3", Day1, size: 256 * 1024);
        await Importer().ImportAsync([_card], _archive, new ListProgress(), CancellationToken.None);
        var progress = new ListProgress();

        await Importer().ImportAsync([_card], _archive, progress, CancellationToken.None);

        var last = progress.Reports[^1];
        Assert.Equal(2, last.Skipped);
        Assert.Equal(768 * 1024, last.TotalBytes);
        Assert.Equal(last.TotalBytes, last.BytesDone);
        Assert.Equal(1, last.Fraction);
        Assert.Equal(0, last.BytesCopied);
    }

    [Fact]
    public async Task File_copier_reports_copied_bytes()
    {
        var source = Path.Combine(_card, "BIG.CR3");
        File.WriteAllBytes(source, new byte[(3 * 1024 * 1024) + 5]);
        var seen = new List<long>();

        await new FileCopier().CopyAsync(source, Path.Combine(Root, "kopya.CR3"), CancellationToken.None, seen.Add);

        Assert.True(seen.Count >= 2);
        Assert.Equal(seen.Order(), seen);
        Assert.Equal((3 * 1024 * 1024) + 5, seen[^1]);
    }

    [Fact]
    public async Task Unreadable_card_file_is_reported_and_the_rest_are_imported()
    {
        // Aşama 20: kaynağın hash'i hata yakalamanın dışındaydı; karttaki tek okunamayan dosya (bozuk sektör, kilit) tüm
        // içe aktarmayı durduruyor, o ana kadar kopyalananlar da açılmıyordu.
        var first = OnCard("IMG_0001.CR3", Day1);
        OnCard("IMG_0002.CR3", Day1);
        var third = OnCard("IMG_0003.CR3", Day1);
        var bad = Path.Combine(_card, "IMG_0002.CR3");

        ImportResult result;
        using (new FileStream(bad, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = await Importer().ImportAsync([_card], _archive, null, CancellationToken.None);
        }

        Assert.Equal(2, result.Copied);
        var failure = Assert.Single(result.Failures);
        Assert.Equal(bad, failure.Source);
        Assert.StartsWith("Kartta okunamadı: ", failure.Message, StringComparison.Ordinal);
        Assert.Equal(first, File.ReadAllBytes(Archive("2026-06-13", "IMG_0001.CR3")));
        Assert.Equal(third, File.ReadAllBytes(Archive("2026-06-13", "IMG_0003.CR3")));
        Assert.Equal(2, Directory.GetFiles(Archive("2026-06-13")).Length);
    }

    [Fact]
    public async Task Unreadable_file_in_the_archive_does_not_stop_the_import()
    {
        // Hedefteki aynı boyutlu dosya okunamıyorsa (başka program kilitli) aynı içerikte mi bilinmez: kart dosyası yeni
        // adla kopyalanır (veri kaybı yok), içe aktarma sürer; okunamayan dosya her kart dosyası için yeniden denenmez.
        var raw = OnCard("IMG_0001.CR3", Day1);
        var second = OnCard("IMG_0002.CR3", Day1);
        Directory.CreateDirectory(Archive("2026-06-13"));
        var locked = Archive("2026-06-13", "IMG_0001.CR3");
        File.WriteAllBytes(locked, raw);
        var lockedReads = 0;
        var importer = new CardImportService(
            new FileDiscoveryService(), new NoExif(), new FileCopier(), Trash, NullAppLog.Instance,
            hasher: (path, ct) =>
            {
                if (string.Equals(path, locked, StringComparison.OrdinalIgnoreCase))
                {
                    lockedReads++;
                }

                return FileHasher.XxHash64Async(path, ct);
            });

        ImportResult result;
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = await importer.ImportAsync([_card], _archive, null, CancellationToken.None);
        }

        Assert.Equal(2, result.Copied);
        Assert.Empty(result.Failures);
        Assert.Equal(raw, File.ReadAllBytes(Archive("2026-06-13", "IMG_0001_1.CR3")));
        Assert.Equal(second, File.ReadAllBytes(Archive("2026-06-13", "IMG_0002.CR3")));
        Assert.Equal(1, lockedReads);
    }

    [Fact]
    public async Task File_gone_from_the_card_is_reported_without_an_empty_date_folder()
    {
        // Aşama 20: kart aktarma sırasında çıkarılırsa dosyanın tarihi 1601-01-01 okunuyor, arşivde boş "1601-01-01"
        // klasörü açılıp analize gönderiliyordu.
        var first = OnCard("IMG_0001.CR3", Day1);
        OnCard("IMG_0002.CR3", Day2);
        var gone = Path.Combine(_card, "IMG_0002.CR3");
        var importer = new CardImportService(
            new VanishingDiscovery(gone, Path.Combine(Root, "çıkarıldı.CR3")), new NoExif(), new FileCopier(), Trash, NullAppLog.Instance);

        var result = await importer.ImportAsync([_card], _archive, null, CancellationToken.None);

        Assert.Equal(1, result.Copied);
        var failure = Assert.Single(result.Failures);
        Assert.Equal(gone, failure.Source);
        Assert.Equal("Kartta bulunamadı; kart çıkarılmış olabilir.", failure.Message);
        Assert.Equal([Archive("2026-06-13")], result.DestinationFolders);
        Assert.Equal(["2026-06-13"], Directory.GetDirectories(_archive).Select(Path.GetFileName));
        Assert.Equal(first, File.ReadAllBytes(Archive("2026-06-13", "IMG_0001.CR3")));
    }

    [Fact]
    public async Task Card_pulled_while_reading_the_date_creates_no_1601_folder()
    {
        // Son inceleme: File.Exists ile meta veri okuması arasında kart çıkarılırsa tarih yine 1601-01-01 oluyordu.
        var first = OnCard("IMG_0001.CR3", Day1);
        OnCard("IMG_0002.CR3", Day2);
        var gone = Path.Combine(_card, "IMG_0002.CR3");
        var importer = new CardImportService(
            new FileDiscoveryService(), new PulledWhileReading(gone, Path.Combine(Root, "çıkarıldı.CR3")), new FileCopier(), Trash, NullAppLog.Instance);

        var result = await importer.ImportAsync([_card], _archive, null, CancellationToken.None);

        Assert.Equal(1, result.Copied);
        Assert.Equal("Kartta bulunamadı; kart çıkarılmış olabilir.", Assert.Single(result.Failures).Message);
        Assert.Equal([Archive("2026-06-13")], result.DestinationFolders);
        Assert.Equal(["2026-06-13"], Directory.GetDirectories(_archive).Select(Path.GetFileName));
        Assert.Equal(first, File.ReadAllBytes(Archive("2026-06-13", "IMG_0001.CR3")));
    }

    [Fact]
    public async Task Day_with_only_unreadable_files_gets_no_folder()
    {
        // Son inceleme: hiçbir dosyası kopyalanamayan gün için de boş klasör açılıp analize gönderiliyordu.
        OnCard("IMG_0001.CR3", Day1);
        OnCard("IMG_0002.CR3", Day2);
        var bad = Path.Combine(_card, "IMG_0002.CR3");

        ImportResult result;
        using (new FileStream(bad, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = await Importer().ImportAsync([_card], _archive, null, CancellationToken.None);
        }

        Assert.Equal(bad, Assert.Single(result.Failures).Source);
        Assert.Equal([Archive("2026-06-13")], result.DestinationFolders);
        Assert.Equal(["2026-06-13"], Directory.GetDirectories(_archive).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Target_folder_error_fails_that_file_and_keeps_the_rest()
    {
        // Son inceleme: hedefte gün klasörü açılamazsa (aynı adlı dosya, NAS koptu, izin) tüm içe aktarma duruyor,
        // kopyalananlar açılmıyor ve hata listesi kayboluyordu.
        var first = OnCard("IMG_0001.CR3", Day1);
        OnCard("IMG_0002.CR3", Day2);
        Directory.CreateDirectory(_archive);
        File.WriteAllText(Archive("2026-06-14"), "klasör değil");

        var result = await Importer().ImportAsync([_card], _archive, null, CancellationToken.None);

        Assert.Equal(1, result.Copied);
        var failure = Assert.Single(result.Failures);
        Assert.Equal(Path.Combine(_card, "IMG_0002.CR3"), failure.Source);
        Assert.StartsWith("Hedef klasör açılamadı: ", failure.Message, StringComparison.Ordinal);
        Assert.Equal([Archive("2026-06-13")], result.DestinationFolders);
        Assert.Equal(first, File.ReadAllBytes(Archive("2026-06-13", "IMG_0001.CR3")));
    }

    [Fact]
    public async Task Raw_gone_while_its_jpeg_remains_is_reported_as_not_found()
    {
        // Aşama 22: RAW kaybolup JPEG kalınca RAW "Kartta okunamadı: Could not find file" diyordu.
        OnCard("IMG_0001.CR3", Day1);
        var jpg = OnCard("IMG_0001.JPG", Day1);
        var raw = Path.Combine(_card, "IMG_0001.CR3");
        var importer = new CardImportService(
            new VanishingDiscovery(raw, Path.Combine(Root, "çıkarıldı.CR3")), new NoExif(), new FileCopier(), Trash, NullAppLog.Instance);

        var result = await importer.ImportAsync([_card], _archive, null, CancellationToken.None);

        Assert.Equal(1, result.Copied);
        var failure = Assert.Single(result.Failures);
        Assert.Equal(raw, failure.Source);
        Assert.Equal("Kartta bulunamadı; kart çıkarılmış olabilir.", failure.Message);
        Assert.Equal(jpg, File.ReadAllBytes(Archive("2026-06-13", "IMG_0001.JPG")));
    }
}
