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
    public async Task Corrupt_database_is_set_aside_and_recreated()
    {
        // Aşama 18: bozuk cache.db uygulamayı açtırmıyordu. Dosya silinmez, yanına ayrılır; önbellek boş başlar.
        await File.WriteAllBytesAsync(DatabasePath, Enumerable.Range(0, 8192).Select(i => (byte)(i * 7)).ToArray());

        using var cache = new SqlitePhotoCache(DatabasePath);
        await cache.UpsertAnalysisAsync(Analysis(Stamp()), CancellationToken.None);

        AssertSame(Analysis(Stamp()), await cache.TryGetAnalysisAsync(Stamp(), CancellationToken.None));
        Assert.NotNull(cache.SetAsidePath);
        Assert.StartsWith(DatabasePath + ".bozuk-", cache.SetAsidePath, StringComparison.Ordinal);
        Assert.Equal(8192, new FileInfo(cache.SetAsidePath).Length);
    }

    [Fact]
    public async Task Database_with_a_corrupt_data_page_is_set_aside()
    {
        // Son inceleme: başlığı sağlam, veri sayfası bozuk dosya açılışta geçiyor, her okuma SQLITE_CORRUPT veriyordu.
        using (var cache = new SqlitePhotoCache(DatabasePath))
        {
            for (var i = 0; i < 400; i++)
            {
                await cache.UpsertAnalysisAsync(Analysis(new FileStamp($@"C:\Fotoğraflar\Düğün\IMG_{i:D4}.CR2", 1000, 638000000000000000)), CancellationToken.None);
            }
        }

        SqliteConnection.ClearAllPools();
        var bytes = await File.ReadAllBytesAsync(DatabasePath);
        Assert.True(bytes.Length > 64 * 1024, $"{bytes.Length} bayt");
        for (var i = 32 * 1024; i < bytes.Length - 4096; i += 4096)
        {
            Array.Fill(bytes, (byte)0xA5, i + 8, 2000); // sayfaların içi bozulur, başlık (ilk sayfa) sağlam
        }

        await File.WriteAllBytesAsync(DatabasePath, bytes);

        using var reopened = new SqlitePhotoCache(DatabasePath);
        await reopened.UpsertAnalysisAsync(Analysis(Stamp()), CancellationToken.None);

        Assert.NotNull(reopened.SetAsidePath);
        AssertSame(Analysis(Stamp()), await reopened.TryGetAnalysisAsync(Stamp(), CancellationToken.None));
    }

    [Fact]
    public async Task Corrupt_database_that_cannot_be_moved_falls_back_to_a_temporary_cache()
    {
        // Son inceleme: bozuk dosya başka bir program tarafından açık tutulursa kenara taşınamıyor, uygulama yine açılmıyordu.
        await File.WriteAllBytesAsync(DatabasePath, Enumerable.Range(0, 8192).Select(i => (byte)(i * 7)).ToArray());
        using var holder = new FileStream(DatabasePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); // silme / taşıma payı yok

        using var cache = new SqlitePhotoCache(DatabasePath);
        await cache.UpsertAnalysisAsync(Analysis(Stamp()), CancellationToken.None);

        Assert.Null(cache.SetAsidePath);
        Assert.NotNull(cache.TemporaryPath);
        AssertSame(Analysis(Stamp()), await cache.TryGetAnalysisAsync(Stamp(), CancellationToken.None));
        Assert.Equal(8192, holder.Length); // bozuk dosyaya dokunulmadı
    }

    [Fact]
    public void Healthy_database_is_not_set_aside()
    {
        using (new SqlitePhotoCache(DatabasePath))
        {
        }

        using var reopened = new SqlitePhotoCache(DatabasePath);
        Assert.Null(reopened.SetAsidePath);
        Assert.Empty(Directory.GetFiles(Root, "*.bozuk-*"));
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
        Assert.True(photo.MetadataStale); // Aşama 30: seri numarası için EXIF yeniden okunacak
        await cache.UpsertAnalysisAsync(Analysis(Stamp()), CancellationToken.None);
        Assert.NotNull(await cache.TryGetAnalysisAsync(Stamp(), CancellationToken.None));

        using var check = new SqliteConnection($"Data Source={DatabasePath}");
        check.Open();
        using var version = check.CreateCommand();
        version.CommandText = "PRAGMA user_version";
        Assert.Equal(8L, version.ExecuteScalar());
    }

    [Fact]
    public async Task Migrates_v3_database_forgetting_cached_preview_failures()
    {
        // Aşama 19: RAW'ın önizlemesi alınamazsa eşlik eden JPEG kullanılır. Eski sürümün "önizleme alınamadı" satırları
        // dosya değişene kadar hiç yeniden denenmezdi; yükseltmede bir kez unutulur, sağlam satırlar korunur.
        var broken = new FileStamp(@"C:\Fotoğraflar\Düğün\IMG_0002.CR2", 2000, 638000000000000000);
        using (var cache = new SqlitePhotoCache(DatabasePath))
        {
            await cache.UpsertAsync(new CachedPhoto(Stamp(), PhotoMetadata.Empty, 6000, 4000, PreviewSource.EmbeddedJpeg, null), CancellationToken.None);
            await cache.UpsertAsync(new CachedPhoto(broken, PhotoMetadata.Empty, 0, 0, null, "Önizleme alınamadı"), CancellationToken.None);
        }

        SqliteConnection.ClearAllPools();
        using (var connection = new SqliteConnection($"Data Source={DatabasePath}"))
        {
            connection.Open();
            using var downgrade = connection.CreateCommand();
            downgrade.CommandText = "PRAGMA user_version = 3;";
            downgrade.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        using var reopened = new SqlitePhotoCache(DatabasePath);

        Assert.NotNull(await reopened.TryGetAsync(Stamp(), CancellationToken.None));
        Assert.Null(await reopened.TryGetAsync(broken, CancellationToken.None));
    }

    [Fact]
    public async Task Changing_skin_thresholds_invalidates_cached_analysis()
    {
        // Ten maskesi değişince yüz / göz sonuçları geçersiz: yeniden analiz edilmeli. Değişmeyince tam isabet.
        using (var cache = new SqlitePhotoCache(DatabasePath))
        {
            await cache.UpsertAnalysisAsync(Analysis(Stamp()), CancellationToken.None);
        }

        using (var same = new SqlitePhotoCache(DatabasePath, new FaceDetectionOptions()))
        {
            Assert.NotNull(await same.TryGetAnalysisAsync(Stamp(), CancellationToken.None));
        }

        using var changed = new SqlitePhotoCache(DatabasePath, new FaceDetectionOptions(CrMin: 140));
        Assert.Null(await changed.TryGetAnalysisAsync(Stamp(), CancellationToken.None));
    }

    [Fact]
    public async Task Cache_ignores_version_2_rows()
    {
        // Aşama 7.1: yüz bulma değişti (AnalysisVersion 3); aynı yüz eşikleriyle yazılmış sürüm 2 satırı okunmaz.
        using (var cache = new SqlitePhotoCache(DatabasePath))
        {
            await cache.UpsertAnalysisAsync(Analysis(Stamp()), CancellationToken.None);
        }

        var fingerprint = AnalysisVersion.Key(new FaceDetectionOptions()) % 100000;
        using (var connection = new SqliteConnection($"Data Source={DatabasePath}"))
        {
            connection.Open();
            using var update = connection.CreateCommand();
            update.CommandText = "UPDATE analysis SET version = $version;";
            update.Parameters.AddWithValue("$version", (2 * 100000) + fingerprint);
            Assert.Equal(1, update.ExecuteNonQuery());
        }

        SqliteConnection.ClearAllPools();
        using var reopened = new SqlitePhotoCache(DatabasePath);
        Assert.Null(await reopened.TryGetAnalysisAsync(Stamp(), CancellationToken.None));
    }

    [Fact]
    public async Task Roundtrips_camera_focus_point()
    {
        // Aşama 23: büyük önizleme odak çerçevesini ve eleme kuralı odak skorunu önbellekten okur.
        using var cache = new SqlitePhotoCache(DatabasePath);
        var analysis = Analysis(Stamp());
        var focus = new FocusAnalysis(0.31, 0.72, 0.125, true, 14.5);
        analysis = analysis with { Frame = analysis.Frame with { Focus = focus } };
        var unmeasured = Analysis(new FileStamp(@"C:\Fotoğraflar\Düğün\IMG_0003.CR2", 10, 638000000000000000));
        unmeasured = unmeasured with { Frame = unmeasured.Frame with { Focus = focus with { Score = null } } };

        await cache.UpsertAnalysisAsync(analysis, CancellationToken.None);
        await cache.UpsertAnalysisAsync(unmeasured, CancellationToken.None);

        Assert.Equal(focus, (await cache.TryGetAnalysisAsync(Stamp(), CancellationToken.None))!.Frame.Focus);
        Assert.Equal(focus with { Score = null }, (await cache.TryGetAnalysisAsync(unmeasured.Stamp, CancellationToken.None))!.Frame.Focus);
    }

    [Fact]
    public async Task Roundtrips_horizon_angle()
    {
        // Aşama 32: eğik ufuk açısı; ölçülemeyen kare null kalır.
        using var cache = new SqlitePhotoCache(DatabasePath);
        var tilted = Analysis(Stamp());
        tilted = tilted with { Frame = tilted.Frame with { Horizon = -2.75 } };
        var level = Analysis(new FileStamp(@"C:\Fotoğraflar\Düğün\IMG_0002.CR2", 1000, 638000000000000000));

        await cache.UpsertAnalysisAsync(tilted, CancellationToken.None);
        await cache.UpsertAnalysisAsync(level, CancellationToken.None);

        Assert.Equal(-2.75, (await cache.TryGetAnalysisAsync(Stamp(), CancellationToken.None))!.Frame.Horizon);
        Assert.Null((await cache.TryGetAnalysisAsync(level.Stamp, CancellationToken.None))!.Frame.Horizon);
    }

    [Fact]
    public async Task Roundtrips_frame_without_focus_point()
    {
        using var cache = new SqlitePhotoCache(DatabasePath);

        await cache.UpsertAnalysisAsync(Analysis(Stamp()), CancellationToken.None);

        Assert.Null((await cache.TryGetAnalysisAsync(Stamp(), CancellationToken.None))!.Frame.Focus);
    }

    [Fact]
    public async Task Corrupt_face_or_focus_json_is_a_cache_miss_not_a_failure()
    {
        // Aşama 23 incelemesi: bozuk JSON TryGetAnalysisAsync içinde fırlıyor, hat korumasıyla tüm analiz duruyordu. Aşama 27
        // incelemesi: "yüzsüz" saymak göz / kişi sonuçlarını sessizce kaybettiriyordu; satır yok sayılır, kare yeniden analiz edilir.
        using (var cache = new SqlitePhotoCache(DatabasePath))
        {
            await cache.UpsertAnalysisAsync(Analysis(Stamp()), CancellationToken.None);
        }

        SqliteConnection.ClearAllPools();
        using (var connection = new SqliteConnection($"Data Source={DatabasePath}"))
        {
            connection.Open();
            using var corrupt = connection.CreateCommand();
            corrupt.CommandText = "UPDATE analysis SET faces = '[{bozuk', focus = '{\"X\":';";
            corrupt.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        using var reopened = new SqlitePhotoCache(DatabasePath);
        Assert.Null(await reopened.TryGetAnalysisAsync(Stamp(), CancellationToken.None));
    }

    [Fact]
    public async Task Roundtrips_model_faces_and_rule_corroboration()
    {
        // Aşama 26: model yüzü ve kural tabanlı ikinci ölçü göz kurallarında kullanılır; önbellekten aynen dönmeli.
        using var cache = new SqlitePhotoCache(DatabasePath);
        FaceAnalysis[] faces =
        [
            new(new OpenCvSharp.Rect(412, 100, 200, 260), new EyeResult(0.05, []), null, ByModel: true, RuleOpenness: 0.17),
            new(new OpenCvSharp.Rect(10, 20, 40, 52), new EyeResult(0.6, []), null, ByModel: true),
            new(new OpenCvSharp.Rect(700, 20, 60, 80), null),
        ];
        var analysis = Analysis(Stamp());
        analysis = analysis with { Frame = analysis.Frame with { Faces = faces } };

        await cache.UpsertAnalysisAsync(analysis, CancellationToken.None);
        var read = (await cache.TryGetAnalysisAsync(Stamp(), CancellationToken.None))!.Frame.Faces;

        Assert.Equal((true, 0.17), (read[0].ByModel, read[0].RuleOpenness));
        Assert.Equal((true, (double?)null), (read[1].ByModel, read[1].RuleOpenness));
        Assert.Equal((false, (double?)null), (read[2].ByModel, read[2].RuleOpenness));
    }

    [Fact]
    public async Task Roundtrips_faces_with_eye_measures()
    {
        using var cache = new SqlitePhotoCache(DatabasePath);
        var eyes = new EyeResult(0.61, [new EyeMeasure(0.12, 0.45, true, 0.38, 0.9), new EyeMeasure(0.02, 0.18, false, 0.05, 0.32)]);
        FaceAnalysis[] faces = [new(new OpenCvSharp.Rect(412, 100, 200, 260), eyes), new(new OpenCvSharp.Rect(10, 20, 40, 52), null)];
        var analysis = Analysis(Stamp());
        analysis = analysis with { Frame = analysis.Frame with { Faces = faces } };

        await cache.UpsertAnalysisAsync(analysis, CancellationToken.None);
        var read = (await cache.TryGetAnalysisAsync(Stamp(), CancellationToken.None))!.Frame.Faces;

        Assert.Equal(2, read.Count);
        Assert.Equal(faces[0].Bounds, read[0].Bounds);
        Assert.Equal(eyes.Openness, read[0].Eyes!.Openness);
        Assert.Equal(eyes.Eyes, read[0].Eyes!.Eyes);
        Assert.Equal(faces[1].Bounds, read[1].Bounds);
        Assert.Null(read[1].Eyes);
    }

    [Fact]
    public async Task Roundtrips_face_appearance()
    {
        // Aşama 15: kişi eşleme için yüz görünüm imzası önbellekte saklanır; imzası olmayan yüz null döner.
        using var cache = new SqlitePhotoCache(DatabasePath);
        var appearance = new FaceAppearance([0.5f, 0.25f, 0.25f], [1f], [0.6f, 0.4f]);
        FaceAnalysis[] faces = [new(new OpenCvSharp.Rect(412, 100, 200, 260), null, appearance), new(new OpenCvSharp.Rect(10, 20, 40, 52), null)];
        var analysis = Analysis(Stamp());
        analysis = analysis with { Frame = analysis.Frame with { Faces = faces } };

        await cache.UpsertAnalysisAsync(analysis, CancellationToken.None);
        var read = (await cache.TryGetAnalysisAsync(Stamp(), CancellationToken.None))!.Frame.Faces;

        Assert.Equal(appearance.Clothing, read[0].Appearance!.Clothing);
        Assert.Equal(appearance.Hair, read[0].Appearance!.Hair);
        Assert.Equal(appearance.Skin, read[0].Appearance!.Skin);
        Assert.Null(read[1].Appearance);
    }

    [Fact]
    public async Task Migrates_v2_database_and_recomputes_old_analysis()
    {
        // Aşama 4'ün bıraktığı v2 veritabanı: analiz sürümü 1 satırları yüz bilgisi taşımaz.
        using (var connection = new SqliteConnection($"Data Source={DatabasePath}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE photos (path TEXT PRIMARY KEY, size INTEGER NOT NULL, mtime_ticks INTEGER NOT NULL, capture_ticks INTEGER NULL,
                    orientation INTEGER NOT NULL, camera TEXT NULL, iso INTEGER NULL, exposure REAL NULL, fnumber REAL NULL, focal REAL NULL,
                    preview_width INTEGER NOT NULL, preview_height INTEGER NOT NULL, preview_source INTEGER NULL, error TEXT NULL);
                CREATE TABLE analysis (path TEXT PRIMARY KEY, size INTEGER NOT NULL, mtime_ticks INTEGER NOT NULL, version INTEGER NOT NULL,
                    width INTEGER NOT NULL, height INTEGER NOT NULL, sharpness REAL NOT NULL, cells BLOB NOT NULL, face_score REAL NULL,
                    directionality REAL NOT NULL, motion_angle REAL NOT NULL, blur_kind INTEGER NOT NULL, mean_luma REAL NOT NULL,
                    clipped REAL NOT NULL, dark REAL NOT NULL, clip_r REAL NOT NULL, clip_g REAL NOT NULL, clip_b REAL NOT NULL,
                    histogram BLOB NOT NULL, flag INTEGER NOT NULL, dhash INTEGER NOT NULL);
                PRAGMA user_version = 2;
                """;
            command.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        using (var connection = new SqliteConnection($"Data Source={DatabasePath}"))
        {
            connection.Open();
            using var insert = connection.CreateCommand();
            var s = Stamp();
            insert.CommandText = $"INSERT INTO analysis VALUES ($p, {s.Size}, {s.LastWriteUtcTicks}, 1, 1024, 683, 1, x'00', NULL, 0, 0, 0, 1, 0, 0, 0, 0, 0, x'00', 0, 0)";
            insert.Parameters.AddWithValue("$p", s.Path);
            insert.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        using var cache = new SqlitePhotoCache(DatabasePath);

        Assert.Null(await cache.TryGetAnalysisAsync(Stamp(), CancellationToken.None)); // eski sürüm yeniden hesaplanır
        await cache.UpsertAnalysisAsync(Analysis(Stamp()), CancellationToken.None);
        Assert.Empty((await cache.TryGetAnalysisAsync(Stamp(), CancellationToken.None))!.Frame.Faces);

        using var check = new SqliteConnection($"Data Source={DatabasePath}");
        check.Open();
        using var version = check.CreateCommand();
        version.CommandText = "PRAGMA user_version";
        Assert.Equal(8L, version.ExecuteScalar());
    }
}
