using Ayikla.Core;
using Ayikla.Core.Analysis;
using Ayikla.Core.Caching;
using Ayikla.Core.Imaging;
using Ayikla.Infrastructure.Caching;
using Ayikla.Infrastructure.Tests.Actions;

namespace Ayikla.Infrastructure.Tests.Caching;

/// <summary>Aşama 21: elle önbellek temizliği. Kullanıcı kararı: küçük resimler çöp kutusuna, kalıcı silme yok.</summary>
public sealed class CacheMaintenanceTests : CacheTestBase
{
    private readonly string _thumbs;
    private readonly string _photos;
    private readonly FileThumbnailStore _store;
    private readonly SqlitePhotoCache _cache;
    private readonly ActionTestBase.FakeTrash _trash;
    private readonly string _bin;

    public CacheMaintenanceTests()
    {
        _thumbs = Path.Combine(Root, "data", "thumbs");
        _photos = Directory.CreateDirectory(Path.Combine(Root, "çekim")).FullName;
        _bin = Directory.CreateDirectory(Path.Combine(Root, "çöp")).FullName;
        _store = new FileThumbnailStore(_thumbs);
        _cache = new SqlitePhotoCache(Path.Combine(Root, "data", "cache.db"));
        _trash = new ActionTestBase.FakeTrash(_bin);
    }

    public override void Dispose()
    {
        _cache.Dispose();
        base.Dispose();
    }

    private CacheMaintenance Maintenance(Func<string, long, string?>? refuse = null, Func<string, bool>? rootAvailable = null) =>
        new(_thumbs, _store, _cache, _trash, NullAppLog.Instance, refuse, rootAvailable);

    private string Photo(string name)
    {
        var path = Path.Combine(_photos, name);
        File.WriteAllBytes(path, [1, 2, 3]);
        return path;
    }

    private async Task Thumbnail(string photo, int size) => await _store.WriteAsync(photo, new byte[size], CancellationToken.None);

    private static FileStamp StampOf(string path) => new(path, 3, 638000000000000000);

    private async Task Cached(string path)
    {
        var stamp = StampOf(path);
        await _cache.UpsertAsync(new CachedPhoto(stamp, PhotoMetadata.Empty, 6000, 4000, PreviewSource.EmbeddedJpeg, null), CancellationToken.None);
        await _cache.UpsertAnalysisAsync(
            new PhotoAnalysis(stamp, new FrameAnalysis(
                new SharpnessResult(400, new double[36], 6, null, 0.2, 0, BlurKind.Defocus),
                new ExposureResult(118, 0, 0, 0, 0, 0, new int[256], ExposureFlag.None),
                0x1234,
                1024,
                683,
                [])),
            CancellationToken.None);
    }

    [Fact]
    public async Task Measure_reports_thumbnail_and_database_sizes()
    {
        await Thumbnail(Photo("a.CR2"), 1000);
        await Thumbnail(Photo("b.CR2"), 500);
        await Cached(Path.Combine(_photos, "a.CR2"));

        var usage = await Maintenance().MeasureAsync(CancellationToken.None);

        Assert.Equal(1500, usage.ThumbnailBytes);
        Assert.Equal(2, usage.ThumbnailCount);
        Assert.True(usage.DatabaseBytes > 0);
        Assert.Equal(usage.ThumbnailBytes + usage.DatabaseBytes, usage.TotalBytes);
    }

    [Fact]
    public async Task Clean_sends_old_thumbnails_to_the_trash_and_keeps_the_open_folder()
    {
        var open = Photo("a.CR2");
        var other = Photo("b.CR2");
        await Thumbnail(open, 1000);
        await Thumbnail(other, 500);

        var result = await Maintenance().CleanAsync([open], CancellationToken.None);

        Assert.Null(result.Warning);
        Assert.Equal(500, result.ThumbnailBytesTrashed);
        Assert.True(File.Exists(_store.GetPath(open)));
        Assert.False(File.Exists(_store.GetPath(other)));
        var trashed = Assert.Single(_trash.Trashed);
        Assert.StartsWith(_thumbs + "-temizlik-", trashed, StringComparison.Ordinal);
        Assert.Equal([_thumbs], Directory.GetDirectories(Path.GetDirectoryName(_thumbs)!));
        Assert.Single(Directory.GetFiles(_bin, "*", SearchOption.AllDirectories)); // b'nin küçük resmi çöpte, silinmedi
    }

    [Fact]
    public async Task Thumbnails_in_use_are_left_alone_and_the_database_is_still_cleaned()
    {
        var other = Photo("b.CR2");
        await Thumbnail(other, 500);
        await Cached(Path.Combine(_photos, "silindi.CR2"));

        CacheCleanResult result;
        using (new FileStream(_store.GetPath(other), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = await Maintenance().CleanAsync([], CancellationToken.None);
        }

        Assert.Contains("kullanımda", result.Warning, StringComparison.Ordinal);
        Assert.Empty(_trash.Trashed);
        Assert.True(File.Exists(_store.GetPath(other)));
        Assert.Equal(1, result.RecordsRemoved);
    }

    [Fact]
    public async Task Refused_trash_leaves_the_folder_and_the_next_clean_sends_it()
    {
        var other = Photo("b.CR2");
        await Thumbnail(other, 500);
        _trash.FailOn = _ => true;

        var refused = await Maintenance().CleanAsync([], CancellationToken.None);

        var leftover = Assert.Single(Directory.GetDirectories(Path.GetDirectoryName(_thumbs)!, "thumbs-temizlik-*"));
        Assert.Contains(leftover, refused.Warning, StringComparison.Ordinal);
        Assert.Equal(0, refused.ThumbnailBytesTrashed);

        _trash.FailOn = _ => false;
        var again = await Maintenance().CleanAsync([], CancellationToken.None);

        Assert.Null(again.Warning);
        Assert.Equal(500, again.ThumbnailBytesTrashed);
        Assert.Contains(leftover, _trash.Trashed);
        Assert.Empty(Directory.GetDirectories(Path.GetDirectoryName(_thumbs)!, "thumbs-temizlik-*"));
    }

    [Fact]
    public async Task No_room_in_the_recycle_bin_touches_no_thumbnail()
    {
        // Çöp dolarsa Windows en eski öğeleri kalıcı siler: önceden reddedilir, küçük resimler yerinde kalır.
        var other = Photo("b.CR2");
        await Thumbnail(other, 500);
        long? asked = null;

        var result = await Maintenance(refuse: (_, length) =>
            {
                asked = length;
                return "Çöp kutusunda yeterli yer yok.";
            })
            .CleanAsync([], CancellationToken.None);

        Assert.Equal(500, asked);
        Assert.Equal("Çöp kutusunda yeterli yer yok.", result.Warning);
        Assert.Empty(_trash.Trashed);
        Assert.True(File.Exists(_store.GetPath(other)));
    }

    [Fact]
    public async Task Records_of_missing_photos_are_removed_and_unplugged_drives_are_kept()
    {
        var present = Photo("var.CR2");
        var gone = Path.Combine(_photos, "silindi.CR2");
        const string unplugged = @"Q:\Arşiv\2025\IMG_0001.CR2";
        await Cached(present);
        await Cached(gone);
        await Cached(unplugged);

        var result = await Maintenance(rootAvailable: root => !root.StartsWith("Q:", StringComparison.OrdinalIgnoreCase))
            .CleanAsync([], CancellationToken.None);

        Assert.Equal(1, result.RecordsRemoved);
        Assert.NotNull(await _cache.TryGetAsync(StampOf(present), CancellationToken.None));
        Assert.NotNull(await _cache.TryGetAnalysisAsync(StampOf(present), CancellationToken.None));
        Assert.Null(await _cache.TryGetAsync(StampOf(gone), CancellationToken.None));
        Assert.Null(await _cache.TryGetAnalysisAsync(StampOf(gone), CancellationToken.None));
        Assert.NotNull(await _cache.TryGetAnalysisAsync(StampOf(unplugged), CancellationToken.None));
    }

    [Fact]
    public async Task Database_file_shrinks_after_removing_records()
    {
        for (var i = 0; i < 400; i++)
        {
            await Cached(Path.Combine(_photos, $"silindi_{i:D4}.CR2"));
        }

        var before = (await Maintenance().MeasureAsync(CancellationToken.None)).DatabaseBytes;

        var result = await Maintenance().CleanAsync([], CancellationToken.None);

        Assert.Equal(400, result.RecordsRemoved);
        Assert.True((await Maintenance().MeasureAsync(CancellationToken.None)).DatabaseBytes < before / 2);
    }

    [Fact]
    public async Task Clean_without_any_thumbnail_folder_still_cleans_the_database()
    {
        await Cached(Path.Combine(_photos, "silindi.CR2"));

        var result = await Maintenance().CleanAsync([], CancellationToken.None);

        Assert.Null(result.Warning);
        Assert.Equal(1, result.RecordsRemoved);
        Assert.Empty(_trash.Trashed);
    }

    [Fact]
    public async Task Records_of_a_deleted_shoot_folder_are_removed()
    {
        await Cached(Path.Combine(_photos, "silinen-cekim", "IMG_0001.CR2"));

        var result = await Maintenance().CleanAsync([], CancellationToken.None);

        Assert.Equal(1, result.RecordsRemoved);
    }

    [Fact]
    public async Task Records_whose_only_existing_ancestor_is_the_drive_root_are_kept()
    {
        // Son inceleme: aynı harfe başka disk / kart takılınca kök var, arşiv klasörleri yok; arşivin kayıtları gitmemeli.
        var elsewhere = Path.Combine(Path.GetPathRoot(Root)!, $"ayikla-yok-{Guid.NewGuid():N}", "2025", "IMG_0001.CR2");
        await Cached(elsewhere);

        var result = await Maintenance().CleanAsync([], CancellationToken.None);

        Assert.Equal(0, result.RecordsRemoved);
        Assert.NotNull(await _cache.TryGetAnalysisAsync(StampOf(elsewhere), CancellationToken.None));
    }

    [Fact]
    public async Task Records_are_kept_when_the_drive_goes_away_during_the_scan()
    {
        // Son inceleme: kök taramanın başında bir kez yoklanıyordu; tarama sırasında ağ paylaşımı düşerse kayıtlar gidiyordu.
        var gone = Path.Combine(_photos, "silindi.CR2");
        await Cached(gone);
        var probes = 0;

        var result = await Maintenance(rootAvailable: _ => ++probes == 1).CleanAsync([], CancellationToken.None);

        Assert.Equal(0, result.RecordsRemoved);
        Assert.NotNull(await _cache.TryGetAnalysisAsync(StampOf(gone), CancellationToken.None));
    }

    [Fact]
    public async Task Size_includes_folders_left_by_an_earlier_clean()
    {
        // Aşama 22: önceki temizlikten kalan klasör de çöpe gidecek; ölçüm onu saymıyordu.
        await Thumbnail(Photo("a.CR2"), 1000);
        var leftover = Directory.CreateDirectory(_thumbs + "-temizlik-20261124-101010").FullName;
        File.WriteAllBytes(Path.Combine(leftover, "eski.jpg"), new byte[300]);

        var usage = await Maintenance().MeasureAsync(CancellationToken.None);

        Assert.Equal(1300, usage.ThumbnailBytes);
        Assert.Equal(2, usage.ThumbnailCount);
    }

    [Fact]
    public async Task Bad_open_photo_path_does_not_stop_the_clean()
    {
        // Aşama 22: korunacak yollardan biri geçersizse (GetFullPath hatası) temizliğin kalanı ve kayıt temizliği atlanıyordu.
        await Thumbnail(Photo("b.CR2"), 500);
        await Cached(Path.Combine(_photos, "silindi.CR2"));

        var result = await Maintenance().CleanAsync(["geçersiz\0yol"], CancellationToken.None);

        Assert.Equal(500, result.ThumbnailBytesTrashed);
        Assert.Equal(1, result.RecordsRemoved);
    }

    [Fact]
    public async Task Record_cleaning_failure_after_trashing_is_a_warning_not_a_failure()
    {
        // Aşama 22: küçük resimler çöpe gittikten sonra kayıt temizliği hata verirse arayüz "temizlenemedi" diyordu.
        await Thumbnail(Photo("b.CR2"), 500);
        await Cached(Path.Combine(_photos, "silindi.CR2"));
        _cache.Dispose();

        var result = await Maintenance().CleanAsync([], CancellationToken.None);

        Assert.Equal(500, result.ThumbnailBytesTrashed);
        Assert.StartsWith("Analiz kayıtları temizlenemedi: ", result.Warning, StringComparison.Ordinal);
    }
}
