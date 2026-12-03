using Ayikla.Core.Caching;
using Ayikla.Core.Imaging;
using Ayikla.Infrastructure.Caching;

namespace Ayikla.Infrastructure.Tests.Caching;

public sealed class SqlitePhotoCacheTests : CacheTestBase
{
    private string DatabasePath => Path.Combine(Root, "alt", "cache.db");

    private static FileStamp Stamp(string name = "IMG_0001.CR2", long size = 1000, long ticks = 638000000000000000) =>
        new($@"C:\Fotoğraflar\Düğün\{name}", size, ticks);

    private static CachedPhoto Full(FileStamp stamp) => new(
        stamp,
        new PhotoMetadata(new DateTime(2026, 11, 11, 14, 3, 22).AddMilliseconds(830), ExifOrientation.Rotate270, "Canon EOS R6", 400, 1.0 / 250, 2.8, 50),
        6000,
        4000,
        PreviewSource.EmbeddedJpeg,
        null);

    [Fact]
    public async Task Roundtrips_all_fields()
    {
        using var cache = new SqlitePhotoCache(DatabasePath);
        var photo = Full(Stamp());

        await cache.UpsertAsync(photo, CancellationToken.None);

        Assert.Equal(photo, await cache.TryGetAsync(Stamp(), CancellationToken.None));
    }

    [Fact]
    public async Task Roundtrips_camera_serial()
    {
        // Aşama 30: aynı model iki gövde seri numarasıyla ayrılır; önbellekten gelen meta veri de onu taşımalı.
        using var cache = new SqlitePhotoCache(DatabasePath);
        var photo = Full(Stamp()) with { Metadata = Full(Stamp()).Metadata with { CameraSerial = "4712345" } };

        await cache.UpsertAsync(photo, CancellationToken.None);

        Assert.Equal("4712345", (await cache.TryGetAsync(Stamp(), CancellationToken.None))!.Metadata.CameraSerial);
    }

    [Fact]
    public async Task Rows_cached_before_serials_are_kept_but_marked_stale()
    {
        // Aşama 30 incelemesi: satırı silmek analiz önbelleğini de boşa çıkarıyordu (tüm klasör yeniden analiz edilirdi).
        // Satır kalır; yalnız meta verisi eski diye işaretlenir, hat EXIF'i yeniden okur.
        using (var old = new SqlitePhotoCache(DatabasePath))
        {
            await old.UpsertAsync(Full(Stamp()), CancellationToken.None);
        }

        // Şema 5'e geri: seri sütunları olmayan eski önbellek.
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={DatabasePath};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE photos DROP COLUMN camera_serial; ALTER TABLE photos DROP COLUMN meta_version; PRAGMA user_version = 5;";
            command.ExecuteNonQuery();
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        using var upgraded = new SqlitePhotoCache(DatabasePath);

        var stale = await upgraded.TryGetAsync(Stamp(), CancellationToken.None);
        Assert.NotNull(stale);
        Assert.True(stale.MetadataStale);
        Assert.Equal("Canon EOS R6", stale.Metadata.CameraModel);

        await upgraded.UpsertAsync(stale with { MetadataStale = false }, CancellationToken.None);
        Assert.False((await upgraded.TryGetAsync(Stamp(), CancellationToken.None))!.MetadataStale);
    }

    [Fact]
    public async Task Roundtrips_empty_metadata()
    {
        using var cache = new SqlitePhotoCache(DatabasePath);
        var photo = new CachedPhoto(Stamp(), PhotoMetadata.Empty, 0, 0, null, null);

        await cache.UpsertAsync(photo, CancellationToken.None);

        Assert.Equal(photo, await cache.TryGetAsync(Stamp(), CancellationToken.None));
    }

    [Fact]
    public async Task Returns_null_when_size_or_time_changed()
    {
        using var cache = new SqlitePhotoCache(DatabasePath);
        await cache.UpsertAsync(Full(Stamp()), CancellationToken.None);

        Assert.Null(await cache.TryGetAsync(Stamp(size: 1001), CancellationToken.None));
        Assert.Null(await cache.TryGetAsync(Stamp(ticks: 638000000000000001), CancellationToken.None));
        Assert.Null(await cache.TryGetAsync(Stamp(name: "IMG_0002.CR2"), CancellationToken.None));
    }

    [Fact]
    public async Task Upsert_replaces_stale_row()
    {
        using var cache = new SqlitePhotoCache(DatabasePath);
        await cache.UpsertAsync(Full(Stamp()), CancellationToken.None);
        var newer = Full(Stamp(size: 2000)) with { PreviewWidth = 1620 };

        await cache.UpsertAsync(newer, CancellationToken.None);

        Assert.Null(await cache.TryGetAsync(Stamp(), CancellationToken.None));
        Assert.Equal(newer, await cache.TryGetAsync(Stamp(size: 2000), CancellationToken.None));
    }

    [Fact]
    public async Task Persists_across_instances()
    {
        using (var first = new SqlitePhotoCache(DatabasePath))
        {
            await first.UpsertAsync(Full(Stamp()), CancellationToken.None);
        }

        using var second = new SqlitePhotoCache(DatabasePath);
        Assert.NotNull(await second.TryGetAsync(Stamp(), CancellationToken.None));
    }

    [Fact]
    public async Task Stores_errors()
    {
        using var cache = new SqlitePhotoCache(DatabasePath);
        var failed = new CachedPhoto(Stamp(), PhotoMetadata.Empty, 0, 0, null, "Önizleme alınamadı");

        await cache.UpsertAsync(failed, CancellationToken.None);

        Assert.Equal("Önizleme alınamadı", (await cache.TryGetAsync(Stamp(), CancellationToken.None))!.Error);
    }

    [Fact]
    public async Task Concurrent_upserts_do_not_fail()
    {
        using var cache = new SqlitePhotoCache(DatabasePath);

        await Task.WhenAll(Enumerable.Range(0, 4).Select(worker => Task.Run(async () =>
        {
            for (var i = 0; i < 100; i++)
            {
                await cache.UpsertAsync(Full(Stamp($"W{worker}_{i}.CR2")), CancellationToken.None);
            }
        })));

        for (var worker = 0; worker < 4; worker++)
        {
            for (var i = 0; i < 100; i++)
            {
                Assert.NotNull(await cache.TryGetAsync(Stamp($"W{worker}_{i}.CR2"), CancellationToken.None));
            }
        }
    }
}
