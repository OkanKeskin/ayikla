using Ayikla.Core.Analysis;
using Ayikla.Core.Caching;
using Ayikla.Core.Imaging;
using Ayikla.Infrastructure.Caching;
using Microsoft.Data.Sqlite;

namespace Ayikla.Infrastructure.Tests.Caching;

public sealed class AnalysisCacheTests : CacheTestBase
{
    private string DatabasePath => Path.Combine(Root, "cache.db");

    private static FileStamp Stamp(long size = 1000) => new(@"C:\Fotoğraflar\Düğün\IMG_0001.CR2", size, 638000000000000000);

    private static PhotoAnalysis Analysis(FileStamp stamp, ulong dhash = 0xF0F0_1234_ABCD_0001) => new(
        stamp,
        new FrameAnalysis(
            new SharpnessResult(412.5, Enumerable.Range(0, 36).Select(i => i * 1.5).ToArray(), 6, 88.25, 0.31, 120, BlurKind.Motion),
            new ExposureResult(118.4, 0.012, 0.003, 0.02, 0.01, 0.005, Enumerable.Range(0, 256).Select(i => i * 3).ToArray(), ExposureFlag.None),
            dhash,
            1024,
            683,
            []));

    private static void AssertSame(PhotoAnalysis expected, PhotoAnalysis? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected.Stamp, actual.Stamp);
        var (e, a) = (expected.Frame, actual.Frame);
        Assert.Equal((e.DHash, e.Width, e.Height), (a.DHash, a.Width, a.Height));
        Assert.Equal(e.Sharpness with { CellScores = [] }, a.Sharpness with { CellScores = [] });
        Assert.Equal(e.Sharpness.CellScores, a.Sharpness.CellScores);
        Assert.Equal(e.Exposure with { Histogram = [] }, a.Exposure with { Histogram = [] });
        Assert.Equal(e.Exposure.Histogram, a.Exposure.Histogram);
    }

    [Fact]
    public async Task Roundtrips_analysis()
    {
        using var cache = new SqlitePhotoCache(DatabasePath);
        var analysis = Analysis(Stamp());

        await cache.UpsertAnalysisAsync(analysis, CancellationToken.None);

        AssertSame(analysis, await cache.TryGetAnalysisAsync(Stamp(), CancellationToken.None));
    }

    [Fact]
    public async Task Roundtrips_null_face_score()
    {
        using var cache = new SqlitePhotoCache(DatabasePath);
        var analysis = Analysis(Stamp());
        analysis = analysis with { Frame = analysis.Frame with { Sharpness = analysis.Frame.Sharpness with { FaceScore = null } } };

        await cache.UpsertAnalysisAsync(analysis, CancellationToken.None);

        Assert.Null((await cache.TryGetAnalysisAsync(Stamp(), CancellationToken.None))!.Frame.Sharpness.FaceScore);
    }

    [Fact]
    public async Task Returns_null_for_changed_file()
    {
        using var cache = new SqlitePhotoCache(DatabasePath);
        await cache.UpsertAnalysisAsync(Analysis(Stamp()), CancellationToken.None);

        Assert.Null(await cache.TryGetAnalysisAsync(Stamp(size: 1001), CancellationToken.None));
    }

    [Fact]
    public async Task Returns_null_for_older_analysis_version()
    {
        using (var cache = new SqlitePhotoCache(DatabasePath))
        {
            await cache.UpsertAnalysisAsync(Analysis(Stamp()), CancellationToken.None);
        }

        using (var connection = new SqliteConnection($"Data Source={DatabasePath}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE analysis SET version = 0";
            command.ExecuteNonQuery();
        }

        using var reopened = new SqlitePhotoCache(DatabasePath);
        Assert.Null(await reopened.TryGetAnalysisAsync(Stamp(), CancellationToken.None));
    }

    [Fact]
    public async Task Stores_full_64_bit_dhash()
    {
        using var cache = new SqlitePhotoCache(DatabasePath);
        await cache.UpsertAnalysisAsync(Analysis(Stamp(), ulong.MaxValue), CancellationToken.None);

        Assert.Equal(ulong.MaxValue, (await cache.TryGetAnalysisAsync(Stamp(), CancellationToken.None))!.Frame.DHash);
    }

    [Fact]
    public async Task Migrates_v1_database_keeping_photo_rows()
    {
        // Aşama 2'nin bıraktığı v1 veritabanı.
        using (var connection = new SqliteConnection($"Data Source={DatabasePath}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE photos (path TEXT PRIMARY KEY, size INTEGER NOT NULL, mtime_ticks INTEGER NOT NULL, capture_ticks INTEGER NULL,
                    orientation INTEGER NOT NULL, camera TEXT NULL, iso INTEGER NULL, exposure REAL NULL, fnumber REAL NULL, focal REAL NULL,
                    preview_width INTEGER NOT NULL, preview_height INTEGER NOT NULL, preview_source INTEGER NULL, error TEXT NULL);
                INSERT INTO photos VALUES ('C:\Fotoğraflar\Düğün\IMG_0001.CR2', 1000, 638000000000000000, NULL, 1, 'Canon EOS R6', NULL, NULL, NULL, NULL, 6000, 4000, 0, NULL);
                PRAGMA user_version = 1;
                """;
            command.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        using var cache = new SqlitePhotoCache(DatabasePath);

        var photo = await cache.TryGetAsync(Stamp(), CancellationToken.None);
        Assert.Equal("Canon EOS R6", photo!.Metadata.CameraModel);
        await cache.UpsertAnalysisAsync(Analysis(Stamp()), CancellationToken.None);
        Assert.NotNull(await cache.TryGetAnalysisAsync(Stamp(), CancellationToken.None));

        using var check = new SqliteConnection($"Data Source={DatabasePath}");
        check.Open();
        using var version = check.CreateCommand();
        version.CommandText = "PRAGMA user_version";
        Assert.Equal(2L, version.ExecuteScalar());
    }
}
