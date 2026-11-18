using System.Text.Json;
using System.Text.Json.Serialization;
using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Analysis;
using Ayikla.Core.Review;

namespace Ayikla.Infrastructure.Settings;

/// <summary>Kalıcı kullanıcı ayarları (Bölüm 9.3); <c>%LocalAppData%/Ayikla/settings.json</c>.</summary>
/// <param name="Face">Ten maskesi / yüz eşikleri (Bölüm 5.4); değişince uygulama yeniden açıldığında yeniden analiz edilir.</param>
/// <param name="Workflow">Son seçilen iş akışının kimliği (Aşama 15); yoksa ya da bilinmiyorsa varsayılan akış.</param>
public sealed record AppSettings(
    int Version,
    CullSettings Cull,
    ActionMode Mode,
    double TileSize,
    string? ImportTarget,
    FaceDetectionOptions Face,
    string? Workflow = null)
{
    public const int CurrentVersion = 1;

    public static AppSettings Default { get; } = new(
        CurrentVersion,
        CullSettings.Default,
        ActionMode.MoveToRejectFolder,
        180,
        null,
        new FaceDetectionOptions());

    /// <summary>
    /// Ayrıştırılabilen ama eksik dosya (elle düzenleme, başka sürüm): olmayan / boş alanlar varsayılanla doldurulur,
    /// var olanlar korunur. JSON'daki açık <c>null</c> da eksik sayılır. Yüz seçeneklerinden yalnızca kullanıcının
    /// değiştirebildiği ten maskesi alınır; iç eşikler (alan, doluluk...) her sürümün kendi varsayılanıdır.
    /// </summary>
    public AppSettings WithDefaultsForMissing()
    {
        var defaults = Default.Cull;
        var cull = Cull ?? defaults;
        var face = Face is { } stored
            ? Default.Face with { CrMin = stored.CrMin, CrMax = stored.CrMax, CbMin = stored.CbMin, CbMax = stored.CbMax, YMin = stored.YMin }
            : Default.Face;
        return this with
        {
            Cull = cull with
            {
                Blurry = cull.Blurry ?? defaults.Blurry,
                Dark = cull.Dark ?? defaults.Dark,
                Bright = cull.Bright ?? defaults.Bright,
                ClosedEyes = cull.ClosedEyes ?? defaults.ClosedEyes,
                SegmentGap = cull.SegmentGap > TimeSpan.Zero ? cull.SegmentGap : defaults.SegmentGap,
            },
            Face = face,
        };
    }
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
            if (settings is null || settings.Version != AppSettings.CurrentVersion)
            {
                log.Warn($"Ayar dosyası tanınmadı ({path}); varsayılan ayarlar kullanılıyor.");
                return AppSettings.Default;
            }

            return settings.WithDefaultsForMissing();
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
