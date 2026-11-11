using Ayikla.Core.Caching;
using Ayikla.Core.Imaging;
using Microsoft.Data.Sqlite;

namespace Ayikla.Infrastructure.Caching;

/// <summary>
/// Fotoğraf başına meta veri ve önizleme sonucunu tutan SQLite önbelleği (Bölüm 7.3).
/// Anahtar yoldur; boyut veya değiştirilme zamanı farklıysa kayıt bayat sayılır.
/// Şema sürümü <c>PRAGMA user_version</c> ile izlenir; sonraki aşamalar buradan ileri taşır.
/// </summary>
public sealed class SqlitePhotoCache : IPhotoCache, IDisposable
{
    private const int SchemaVersion = 1;

    private readonly string _connectionString;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public SqlitePhotoCache(string databasePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = true,
        }.ToString();

        Migrate();
    }

    public async Task<CachedPhoto?> TryGetAsync(FileStamp stamp, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT capture_ticks, orientation, camera, iso, exposure, fnumber, focal,
                   preview_width, preview_height, preview_source, error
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
            FocalLengthMm: reader.IsDBNull(6) ? null : reader.GetDouble(6));

        return new CachedPhoto(
            stamp,
            metadata,
            reader.GetInt32(7),
            reader.GetInt32(8),
            reader.IsDBNull(9) ? null : (PreviewSource)reader.GetInt32(9),
            reader.IsDBNull(10) ? null : reader.GetString(10));
    }

    public async Task UpsertAsync(CachedPhoto photo, CancellationToken ct)
    {
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(ct).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO photos (path, size, mtime_ticks, capture_ticks, orientation, camera, iso, exposure, fnumber, focal,
                                    preview_width, preview_height, preview_source, error)
                VALUES ($path, $size, $mtime, $capture, $orientation, $camera, $iso, $exposure, $fnumber, $focal,
                        $pw, $ph, $source, $error)
                ON CONFLICT(path) DO UPDATE SET
                    size = excluded.size, mtime_ticks = excluded.mtime_ticks, capture_ticks = excluded.capture_ticks,
                    orientation = excluded.orientation, camera = excluded.camera, iso = excluded.iso,
                    exposure = excluded.exposure, fnumber = excluded.fnumber, focal = excluded.focal,
                    preview_width = excluded.preview_width, preview_height = excluded.preview_height,
                    preview_source = excluded.preview_source, error = excluded.error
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
            await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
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
        using (var create = connection.CreateCommand())
        {
            create.Transaction = transaction;
            create.CommandText = $"""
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
                PRAGMA user_version = {SchemaVersion};
                """;
            create.ExecuteNonQuery();
        }

        transaction.Commit();
    }
}
