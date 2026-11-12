using System.Text.Json;
using System.Text.Json.Serialization;
using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Analysis;
using Ayikla.Core.Review;

namespace Ayikla.Infrastructure.Settings;

/// <summary>Kalıcı kullanıcı ayarları (Bölüm 9.3); <c>%LocalAppData%/Ayikla/settings.json</c>.</summary>
/// <param name="Face">Ten maskesi / yüz eşikleri (Bölüm 5.4); değişince uygulama yeniden açıldığında yeniden analiz edilir.</param>
public sealed record AppSettings(
    int Version,
    CullSettings Cull,
    ActionMode Mode,
    double TileSize,
    string? ImportTarget,
    FaceDetectionOptions Face)
{
    public const int CurrentVersion = 1;

    public static AppSettings Default { get; } = new(
        CurrentVersion,
        CullSettings.Default,
        ActionMode.MoveToRejectFolder,
        180,
        null,
        new FaceDetectionOptions());
}

public interface ISettingsStore
{
    /// <summary>Yoksa, bozuksa ya da sürümü bilinmiyorsa varsayılanlar (dosyaya dokunulmaz).</summary>
    AppSettings Load();

    void Save(AppSettings settings);
}

public sealed class SettingsStore(string path, IAppLog log) : ISettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public AppSettings Load()
    {
        if (!File.Exists(path))
        {
            return AppSettings.Default;
        }

        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options);
            if (settings is null || settings.Version != AppSettings.CurrentVersion || settings.Cull is null || settings.Face is null)
            {
                log.Warn($"Ayar dosyası tanınmadı ({path}); varsayılan ayarlar kullanılıyor.");
                return AppSettings.Default;
            }

            return settings;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            log.Warn($"Ayar dosyası okunamadı ({path}); varsayılan ayarlar kullanılıyor.", ex);
            return AppSettings.Default;
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, Options));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warn($"Ayarlar kaydedilemedi ({path}).", ex);
        }
    }
}
