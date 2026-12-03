using Ayikla.Core.Localization;
using System.Runtime.InteropServices;
using Ayikla.Core.Analysis;
using Ayikla.Core.Caching;
using Ayikla.Core.Imaging;
using Microsoft.Data.Sqlite;

namespace Ayikla.Infrastructure.Caching;

/// <summary>
/// Fotoğraf başına meta veri ve önizleme sonucunu tutan SQLite önbelleği (Bölüm 7.3).
/// Anahtar yoldur; boyut veya değiştirilme zamanı farklıysa kayıt bayat sayılır.
/// Şema sürümü <c>PRAGMA user_version</c> ile izlenir; sonraki aşamalar buradan ileri taşır.
/// </summary>
public sealed class SqlitePhotoCache : IPhotoCache, IAnalysisCache, IDisposable
{
    private const int SchemaVersion = 8;

    /// <summary>Meta veri okuma sürümü (Aşama 30: 1 = gövde seri numarası okunur); daha küçükse satır "eski" sayılır.</summary>
    private const int MetadataVersion = 1;

    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly int _analysisKey;
    private readonly string _databasePath;
    private readonly Lock _recoverGate = new();
    private volatile string _connectionString;

    /// <param name="face">Yüz bulma eşikleri: analiz satırlarının anahtarına girer (değişince yeniden analiz).</param>
    public SqlitePhotoCache(string databasePath, FaceDetectionOptions? face = null)
    {
        _analysisKey = AnalysisVersion.Key(face ?? new FaceDetectionOptions());
        _databasePath = Path.GetFullPath(databasePath);
        Directory.CreateDirectory(Path.GetDirectoryName(_databasePath)!);
        _connectionString = ConnectionString(_databasePath);

        try
        {
            Migrate();
        }
        catch (SqliteException ex) when (IsCorrupt(ex))
        {
            Recover(_connectionString);
        }
    }

    private const int SqliteCorrupt = 11;

    private const int SqliteNotADatabase = 26;

    /// <summary>Bozuk bulunup kenara ayrılan veritabanı dosyası (açılışta ya da çalışırken); sağlamsa null.</summary>
    public string? SetAsidePath { get; private set; }

    /// <summary>Bozuk dosya kenara ayrılamadıysa (başka program açık tutuyor) bu oturumun geçici önbelleği; yoksa null.</summary>
    public string? TemporaryPath { get; private set; }

    /// <summary>Bozuk önbellek kenara ayrıldı ya da geçici önbelleğe geçildi (günlüğe yazmak için).</summary>
    public event Action<string>? Recovered;

    private static string ConnectionString(string path) => new SqliteConnectionStringBuilder
    {
        DataSource = path,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Cache = SqliteCacheMode.Private,
        Pooling = true,
    }.ToString();

    private static bool IsCorrupt(SqliteException ex) => ex.SqliteErrorCode is SqliteCorrupt or SqliteNotADatabase;

    /// <summary>
    /// Bozuk önbellek uygulamayı açtırmamalı ve analizi durdurmamalı (Aşama 18). Önbellek yeniden üretilebilir veridir ama
    /// dosya yine de silinmez (Bölüm 2.3): yanına ".bozuk-zaman" adıyla ayrılır, aynı yerde boş önbellek açılır. Taşınamazsa
    /// (başka program açık tutuyor) bu oturum geçici bir önbellekle sürer; sonraki açılışta yeniden denenir.
    /// </summary>
    /// <param name="failed">Hatayı veren bağlantı dizesi: başka iş parçacığı zaten kurtardıysa yeniden yapılmaz.</param>
    private void Recover(string failed)
    {
        lock (_recoverGate)
        {
            if (!ReferenceEquals(failed, _connectionString))
            {
                return;
            }

            SqliteConnection.ClearPool(new SqliteConnection(failed));
            string message;
            try
            {
                SetAsidePath = SetAside(_databasePath);
                _connectionString = ConnectionString(_databasePath);
                Migrate();
                message = L.T($"Önbellek bozuktu, kenara ayrıldı ve yeniden oluşturuldu: {SetAsidePath}", $"The cache was corrupt; it was set aside and rebuilt: {SetAsidePath}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
            {
                TemporaryPath = Path.Combine(Path.GetTempPath(), $"ayikla-cache-{Guid.NewGuid():N}.db");
                _connectionString = ConnectionString(TemporaryPath);
                Migrate();
                message = L.T($"Önbellek bozuk ve kenara ayrılamadı ({ex.Message}); bu oturumda geçici önbellek kullanılıyor: {TemporaryPath}", $"The cache is corrupt and could not be set aside ({ex.Message}); using a temporary cache for this session: {TemporaryPath}");
            }

            Recovered?.Invoke(message);
        }
    }

    /// <summary>Bozuk sayfa çalışırken de çıkabilir (elektrik kesintisi): kurtarılır, işlem bir kez yeniden denenir.</summary>
    private async Task<T> GuardedAsync<T>(Func<Task<T>> operation)
    {
        var used = _connectionString;
        try
        {
            return await operation().ConfigureAwait(false);
        }
        catch (SqliteException ex) when (IsCorrupt(ex))
        {
            Recover(used);
            return await operation().ConfigureAwait(false);
        }
    }

    private static string SetAside(string databasePath)
    {
        var target = $"{databasePath}.bozuk-{DateTime.Now:yyyyMMdd-HHmmss}";
        for (var i = 2; File.Exists(target); i++)
        {
            target = $"{databasePath}.bozuk-{DateTime.Now:yyyyMMdd-HHmmss}-{i}";
        }

        // Önce WAL / SHM: ana dosya taşınıp WAL kalırsa, aynı yerde açılan yeni veritabanı eski WAL'ı okuyup bozulurdu.
        foreach (var suffix in new[] { "-wal", "-shm" })
        {
            if (File.Exists(databasePath + suffix))
            {
                File.Move(databasePath + suffix, target + suffix);
            }
        }

        File.Move(databasePath, target);

        return target;
    }

    public Task<CachedPhoto?> TryGetAsync(FileStamp stamp, CancellationToken ct) => GuardedAsync(() => TryGetCoreAsync(stamp, ct));

    private async Task<CachedPhoto?> TryGetCoreAsync(FileStamp stamp, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT capture_ticks, orientation, camera, iso, exposure, fnumber, focal,
                   preview_width, preview_height, preview_source, error, camera_serial, meta_version
            FROM photos WHERE path = $path AND size = $size AND mtime_ticks = $mtime
            """;
        command.Parameters.AddWithValue("$path", stamp.Path);
        command.Parameters.AddWithValue("$size", stamp.Size);
        command.Parameters.AddWithValue("$mtime", stamp.LastWriteUtcTicks);

        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return null;
        }

        var metadata = new PhotoMetadata(
            CaptureTime: reader.IsDBNull(0) ? null : new DateTime(reader.GetInt64(0)),
            Orientation: (ExifOrientation)reader.GetInt32(1),
            CameraModel: reader.IsDBNull(2) ? null : reader.GetString(2),
            Iso: reader.IsDBNull(3) ? null : reader.GetInt32(3),
            ExposureSeconds: reader.IsDBNull(4) ? null : reader.GetDouble(4),
            FNumber: reader.IsDBNull(5) ? null : reader.GetDouble(5),
            FocalLengthMm: reader.IsDBNull(6) ? null : reader.GetDouble(6),
            CameraSerial: reader.IsDBNull(11) ? null : reader.GetString(11));

        return new CachedPhoto(
            stamp,
            metadata,
            reader.GetInt32(7),
            reader.GetInt32(8),
            reader.IsDBNull(9) ? null : (PreviewSource)reader.GetInt32(9),
            reader.IsDBNull(10) ? null : reader.GetString(10),
            reader.GetInt32(12) < MetadataVersion);
    }

    public Task UpsertAsync(CachedPhoto photo, CancellationToken ct) =>
        GuardedAsync(async () =>
        {
            await UpsertCoreAsync(photo, ct).ConfigureAwait(false);
            return true;
        });

    private async Task UpsertCoreAsync(CachedPhoto photo, CancellationToken ct)
    {
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(ct).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO photos (path, size, mtime_ticks, capture_ticks, orientation, camera, iso, exposure, fnumber, focal,
                                    preview_width, preview_height, preview_source, error, camera_serial, meta_version)
                VALUES ($path, $size, $mtime, $capture, $orientation, $camera, $iso, $exposure, $fnumber, $focal,
                        $pw, $ph, $source, $error, $serial, $metaVersion)
                ON CONFLICT(path) DO UPDATE SET
                    size = excluded.size, mtime_ticks = excluded.mtime_ticks, capture_ticks = excluded.capture_ticks,
                    orientation = excluded.orientation, camera = excluded.camera, iso = excluded.iso,
                    exposure = excluded.exposure, fnumber = excluded.fnumber, focal = excluded.focal,
                    preview_width = excluded.preview_width, preview_height = excluded.preview_height,
                    preview_source = excluded.preview_source, error = excluded.error, camera_serial = excluded.camera_serial,
                    meta_version = excluded.meta_version
                """;
            var m = photo.Metadata;
            command.Parameters.AddWithValue("$path", photo.Stamp.Path);
            command.Parameters.AddWithValue("$size", photo.Stamp.Size);
            command.Parameters.AddWithValue("$mtime", photo.Stamp.LastWriteUtcTicks);
            command.Parameters.AddWithValue("$capture", (object?)m.CaptureTime?.Ticks ?? DBNull.Value);
            command.Parameters.AddWithValue("$orientation", (int)m.Orientation);
            command.Parameters.AddWithValue("$camera", (object?)m.CameraModel ?? DBNull.Value);
            command.Parameters.AddWithValue("$iso", (object?)m.Iso ?? DBNull.Value);
            command.Parameters.AddWithValue("$exposure", (object?)m.ExposureSeconds ?? DBNull.Value);
            command.Parameters.AddWithValue("$fnumber", (object?)m.FNumber ?? DBNull.Value);
            command.Parameters.AddWithValue("$focal", (object?)m.FocalLengthMm ?? DBNull.Value);
            command.Parameters.AddWithValue("$pw", photo.PreviewWidth);
            command.Parameters.AddWithValue("$ph", photo.PreviewHeight);
            command.Parameters.AddWithValue("$source", photo.PreviewSource is { } s ? (int)s : DBNull.Value);
            command.Parameters.AddWithValue("$error", (object?)photo.Error ?? DBNull.Value);
            command.Parameters.AddWithValue("$serial", (object?)m.CameraSerial ?? DBNull.Value);
            command.Parameters.AddWithValue("$metaVersion", photo.MetadataStale ? 0 : MetadataVersion);
            await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public Task<PhotoAnalysis?> TryGetAnalysisAsync(FileStamp stamp, CancellationToken ct) => GuardedAsync(() => TryGetAnalysisCoreAsync(stamp, ct));

    private async Task<PhotoAnalysis?> TryGetAnalysisCoreAsync(FileStamp stamp, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT width, height, sharpness, cells, face_score, directionality, motion_angle, blur_kind,
                   mean_luma, clipped, dark, clip_r, clip_g, clip_b, histogram, flag, dhash, faces, focus, horizon
            FROM analysis WHERE path = $path AND size = $size AND mtime_ticks = $mtime AND version = $version
            """;
        command.Parameters.AddWithValue("$path", stamp.Path);
        command.Parameters.AddWithValue("$size", stamp.Size);
        command.Parameters.AddWithValue("$mtime", stamp.LastWriteUtcTicks);
        command.Parameters.AddWithValue("$version", _analysisKey);

        await using var r = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await r.ReadAsync(ct).ConfigureAwait(false))
        {
            return null;
        }

        var sharpness = new SharpnessResult(
            Score: r.GetDouble(2),
            CellScores: MemoryMarshal.Cast<byte, double>((byte[])r.GetValue(3)).ToArray(),
            GridSize: (int)Math.Round(Math.Sqrt(((byte[])r.GetValue(3)).Length / sizeof(double))),
            FaceScore: r.IsDBNull(4) ? null : r.GetDouble(4),
            Directionality: r.GetDouble(5),
            MotionAngleDegrees: r.GetDouble(6),
            Kind: (BlurKind)r.GetInt32(7));
        var exposure = new ExposureResult(
            MeanLuma: r.GetDouble(8),
            ClippedRatio: r.GetDouble(9),
            DarkRatio: r.GetDouble(10),
            ClippedRed: r.GetDouble(11),
            ClippedGreen: r.GetDouble(12),
            ClippedBlue: r.GetDouble(13),
            Histogram: MemoryMarshal.Cast<byte, int>((byte[])r.GetValue(14)).ToArray(),
            Flag: (ExposureFlag)r.GetInt32(15));

        IReadOnlyList<FaceAnalysis> faces;
        FocusAnalysis? focus;
        try
        {
            faces = FaceJson.Read(r.IsDBNull(17) ? null : r.GetString(17));
            focus = FaceJson.ReadFocus(r.IsDBNull(18) ? null : r.GetString(18));
        }
        catch (System.Text.Json.JsonException)
        {
            // Bozuk yüz / odak JSON'u (Aşama 27): satır yok sayılır, kare yeniden analiz edilip üzerine yazılır. "Yüzsüz" saymak
            // göz ve kişi sonuçlarını sessizce kaybettirirdi; fırlatmak tüm analizi durduruyordu.
            return null;
        }

        return new PhotoAnalysis(stamp, new FrameAnalysis(
            sharpness,
            exposure,
            unchecked((ulong)r.GetInt64(16)),
            r.GetInt32(0),
            r.GetInt32(1),
            faces,
            focus,
            r.IsDBNull(19) ? null : r.GetDouble(19)));
    }

    public Task UpsertAnalysisAsync(PhotoAnalysis analysis, CancellationToken ct) =>
        GuardedAsync(async () =>
        {
            await UpsertAnalysisCoreAsync(analysis, ct).ConfigureAwait(false);
            return true;
        });

    private async Task UpsertAnalysisCoreAsync(PhotoAnalysis analysis, CancellationToken ct)
    {
        var (frame, s, e) = (analysis.Frame, analysis.Frame.Sharpness, analysis.Frame.Exposure);

        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(ct).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT OR REPLACE INTO analysis (path, size, mtime_ticks, version, width, height, sharpness, cells, face_score,
                    directionality, motion_angle, blur_kind, mean_luma, clipped, dark, clip_r, clip_g, clip_b, histogram, flag, dhash, faces, focus, horizon)
                VALUES ($path, $size, $mtime, $version, $width, $height, $sharpness, $cells, $face, $dir, $angle, $kind,
                    $mean, $clipped, $dark, $r, $g, $b, $histogram, $flag, $dhash, $faces, $focus, $horizon)
                """;
            var p = command.Parameters;
            p.AddWithValue("$path", analysis.Stamp.Path);
            p.AddWithValue("$size", analysis.Stamp.Size);
            p.AddWithValue("$mtime", analysis.Stamp.LastWriteUtcTicks);
            p.AddWithValue("$version", _analysisKey);
            p.AddWithValue("$width", frame.Width);
            p.AddWithValue("$height", frame.Height);
            p.AddWithValue("$sharpness", s.Score);
            p.AddWithValue("$cells", MemoryMarshal.AsBytes(s.CellScores.ToArray().AsSpan()).ToArray());
            p.AddWithValue("$face", (object?)s.FaceScore ?? DBNull.Value);
            p.AddWithValue("$dir", s.Directionality);
            p.AddWithValue("$angle", s.MotionAngleDegrees);
            p.AddWithValue("$kind", (int)s.Kind);
            p.AddWithValue("$mean", e.MeanLuma);
            p.AddWithValue("$clipped", e.ClippedRatio);
            p.AddWithValue("$dark", e.DarkRatio);
            p.AddWithValue("$r", e.ClippedRed);
            p.AddWithValue("$g", e.ClippedGreen);
            p.AddWithValue("$b", e.ClippedBlue);
            p.AddWithValue("$histogram", MemoryMarshal.AsBytes(e.Histogram.ToArray().AsSpan()).ToArray());
            p.AddWithValue("$flag", (int)e.Flag);
            p.AddWithValue("$dhash", unchecked((long)frame.DHash)); // SQLite INTEGER işaretli 64 bit
            p.AddWithValue("$faces", (object?)FaceJson.Write(frame.Faces) ?? DBNull.Value);
            p.AddWithValue("$focus", (object?)FaceJson.WriteFocus(frame.Focus) ?? DBNull.Value);
            p.AddWithValue("$horizon", (object?)frame.Horizon ?? DBNull.Value);
            await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>Şu an kullanılan veritabanı dosyası (bozulup geçici önbelleğe geçildiyse o).</summary>
    public string DatabasePath => TemporaryPath ?? _databasePath;

    /// <summary>
    /// Diskte artık bulunmayan fotoğrafların kayıtlarını (photos + analysis) çıkarır, sonra dosyayı küçültür (VACUUM; Aşama 21).
    /// Yalnız satır silinir, hiçbir dosyaya dokunulmaz. Kökü (sürücü / ağ paylaşımı) şu an erişilemeyen yollar korunur:
    /// çıkarılmış harici diskteki arşiv, takılınca yeniden analiz edilmesin.
    /// </summary>
    /// <returns>Çıkarılan fotoğraf sayısı.</returns>
    public Task<int> PruneMissingAsync(Func<string, bool> rootAvailable, CancellationToken ct) =>
        GuardedAsync(() => PruneMissingCoreAsync(rootAvailable, ct));

    private async Task<int> PruneMissingCoreAsync(Func<string, bool> rootAvailable, CancellationToken ct)
    {
        var paths = new List<string>();
        await using (var connection = await OpenAsync(ct).ConfigureAwait(false))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT path FROM photos UNION SELECT path FROM analysis;";
            await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                paths.Add(reader.GetString(0));
            }
        }

        var roots = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var folders = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var missing = paths.Where(path =>
        {
            ct.ThrowIfCancellationRequested();
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root))
            {
                return false;
            }

            if (!roots.TryGetValue(root, out var available))
            {
                roots[root] = available = rootAvailable(root);
            }

            return available && IsGone(path, root, folders);
        }).ToList();

        // Tarama uzun sürebilir: bu arada düşen sürücü / paylaşımın kayıtları silinmesin (son inceleme).
        roots.Clear();
        missing = missing.Where(path =>
        {
            var root = Path.GetPathRoot(path)!;
            if (!roots.TryGetValue(root, out var available))
            {
                roots[root] = available = rootAvailable(root);
            }

            return available;
        }).ToList();

        if (missing.Count == 0)
        {
            return 0;
        }

        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(ct).ConfigureAwait(false);
            await using (var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false))
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "DELETE FROM photos WHERE path = $path; DELETE FROM analysis WHERE path = $path;";
                var parameter = command.Parameters.Add("$path", SqliteType.Text);
                foreach (var path in missing)
                {
                    parameter.Value = path;
                    await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await transaction.CommitAsync(ct).ConfigureAwait(false);
            }

            // WAL kipinde VACUUM yeni sayfaları önce WAL'a yazar: geri yazılıp WAL kesilmezse dosyalar toplamı büyür.
            await using var vacuum = connection.CreateCommand();
            vacuum.CommandText = "VACUUM; PRAGMA wal_checkpoint(TRUNCATE);";
            await vacuum.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }

        return missing.Count;
    }

    /// <summary>
    /// Dosya yok ve kökten başka bir üst klasörü var (silinen çekim klasörü de sayılır). Yalnız kök varsa (aynı harfe başka
    /// disk / kart takılmış) ya da hiçbir üst klasör yoksa (sürücü / paylaşım düştü) kayıt korunur.
    /// </summary>
    private static bool IsGone(string path, string root, Dictionary<string, bool> folders)
    {
        if (File.Exists(path))
        {
            return false;
        }

        var top = Path.TrimEndingDirectorySeparator(root);
        for (var folder = Path.GetDirectoryName(path); !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
        {
            if (string.Equals(Path.TrimEndingDirectorySeparator(folder), top, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!folders.TryGetValue(folder, out var exists))
            {
                folders[folder] = exists = Directory.Exists(folder);
            }

            if (exists)
            {
                return true;
            }
        }

        return false;
    }

    public void Dispose()
    {
        _writeLock.Dispose();
        SqliteConnection.ClearPool(new SqliteConnection(_connectionString));
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken ct)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);
        return connection;
    }

    private void Migrate()
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using (var wal = connection.CreateCommand())
        {
            wal.CommandText = "PRAGMA journal_mode = WAL;";
            wal.ExecuteNonQuery();
        }

        using var version = connection.CreateCommand();
        version.CommandText = "PRAGMA user_version;";
        var current = Convert.ToInt32(version.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
        if (current >= SchemaVersion)
        {
            return;
        }

        using var transaction = connection.BeginTransaction();
        foreach (var (target, sql) in Migrations.Where(m => m.Version > current))
        {
            using var step = connection.CreateCommand();
            step.Transaction = transaction;
            // Sütun ekleme adımı sütun zaten varsa (yarım kalmış / geri alınmış sürüm) yalnız sürümü ilerletir.
            var skip = AddedColumn(sql) is var (table, column) && HasColumn(connection, transaction, table, column);
            step.CommandText = skip ? $"PRAGMA user_version = {target};" : $"{sql}\nPRAGMA user_version = {target};";
            step.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static (string Table, string Column)? AddedColumn(string sql)
    {
        var match = System.Text.RegularExpressions.Regex.Match(sql, @"^ALTER TABLE (\w+) ADD COLUMN (\w+) ");
        return match.Success ? (match.Groups[1].Value, match.Groups[2].Value) : null;
    }

    private static bool HasColumn(SqliteConnection connection, SqliteTransaction transaction, string table, string column)
    {
        using var info = connection.CreateCommand();
        info.Transaction = transaction;
        info.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = $column;";
        info.Parameters.AddWithValue("$column", column);
        return Convert.ToInt64(info.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) > 0;
    }

    /// <summary>Sıralı şema adımları; var olan veritabanı yalnızca eksik adımları uygular (veri korunur).</summary>
    private static readonly (int Version, string Sql)[] Migrations =
    [
        (1, """
            CREATE TABLE IF NOT EXISTS photos (
                    path TEXT PRIMARY KEY,
                    size INTEGER NOT NULL,
                    mtime_ticks INTEGER NOT NULL,
                    capture_ticks INTEGER NULL,
                    orientation INTEGER NOT NULL,
                    camera TEXT NULL,
                    iso INTEGER NULL,
                    exposure REAL NULL,
                    fnumber REAL NULL,
                    focal REAL NULL,
                    preview_width INTEGER NOT NULL,
                    preview_height INTEGER NOT NULL,
                    preview_source INTEGER NULL,
                    error TEXT NULL
                );
            """),
        (2, """
            CREATE TABLE IF NOT EXISTS analysis (
                path TEXT PRIMARY KEY,
                size INTEGER NOT NULL,
                mtime_ticks INTEGER NOT NULL,
                version INTEGER NOT NULL,
                width INTEGER NOT NULL,
                height INTEGER NOT NULL,
                sharpness REAL NOT NULL,
                cells BLOB NOT NULL,
                face_score REAL NULL,
                directionality REAL NOT NULL,
                motion_angle REAL NOT NULL,
                blur_kind INTEGER NOT NULL,
                mean_luma REAL NOT NULL,
                clipped REAL NOT NULL,
                dark REAL NOT NULL,
                clip_r REAL NOT NULL,
                clip_g REAL NOT NULL,
                clip_b REAL NOT NULL,
                histogram BLOB NOT NULL,
                flag INTEGER NOT NULL,
                dhash INTEGER NOT NULL
            );
            """),

        // Aşama 5: yüzler ve göz ölçüleri (JSON). Eski satırlar AnalysisVersion farkıyla zaten yeniden hesaplanır.
        (3, "ALTER TABLE analysis ADD COLUMN faces TEXT NULL;"),

        // Aşama 19: RAW'ın önizlemesi alınamazsa eşlik eden JPEG kullanılır. Eski kalıcı önizleme hataları bir kez
        // unutulur ki RAW + JPEG çiftleri yeniden denensin (satır silinir, dosyaya dokunulmaz).
        (4, "DELETE FROM photos WHERE error IS NOT NULL;"),

        // Aşama 23: kameranın odak noktası ve oradaki keskinlik (JSON). Eski satırlar AnalysisVersion farkıyla yeniden hesaplanır.
        (5, "ALTER TABLE analysis ADD COLUMN focus TEXT NULL;"),

        // Aşama 30: gövde seri numarası (iki kameranın saat farkı). Eski satırlar kalır (analiz önbelleği boşa çıkmasın);
        // meta_version 0 → "eski": hat yalnız EXIF'i yeniden okur.
        (6, "ALTER TABLE photos ADD COLUMN camera_serial TEXT NULL;"),
        (7, "ALTER TABLE photos ADD COLUMN meta_version INTEGER NOT NULL DEFAULT 0;"),

        // Aşama 32: eğik ufuk açısı. AnalysisVersion artırılmaz (yalnız not için tüm önbellek yeniden analiz edilmez);
        // eski satırlar NULL kalır.
        (8, "ALTER TABLE analysis ADD COLUMN horizon REAL NULL;"),
    ];
}
