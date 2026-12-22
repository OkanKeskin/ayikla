using System.Text.Json;
using System.Text.Json.Serialization;
using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Analysis;
using Ayikla.Core.Localization;
using Ayikla.Core.Review;

namespace Ayikla.Infrastructure.Settings;

/// <summary>Kalıcı kullanıcı ayarları (Bölüm 9.3); <c>%LocalAppData%/Ayikla/settings.json</c>.</summary>
/// <param name="Face">Ten maskesi / yüz eşikleri (Bölüm 5.4); değişince uygulama yeniden açıldığında yeniden analiz edilir.</param>
/// <param name="Workflow">Son seçilen iş akışının kimliği (Aşama 15); yoksa ya da bilinmiyorsa varsayılan akış.</param>
/// <param name="Language">Arayüz dili (Aşama 34); yeniden açılışta geçerli. Eski dosyada yoksa Türkçe.</param>
public sealed record AppSettings(
    int Version,
    CullSettings Cull,
    ActionMode Mode,
    double TileSize,
    string? ImportTarget,
    FaceDetectionOptions Face,
    string? Workflow = null,
    [property: JsonConverter(typeof(LenientLanguageConverter))] UiLanguage Language = UiLanguage.Turkish)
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
        // Aşama 19: ters aralık (alt > üst) ten maskesini boşaltırdı; o eksen varsayılana döner.
        var face = Face is { } stored
            ? Default.Face with
            {
                CrMin = stored.CrMin <= stored.CrMax ? stored.CrMin : Default.Face.CrMin,
                CrMax = stored.CrMin <= stored.CrMax ? stored.CrMax : Default.Face.CrMax,
                CbMin = stored.CbMin <= stored.CbMax ? stored.CbMin : Default.Face.CbMin,
                CbMax = stored.CbMin <= stored.CbMax ? stored.CbMax : Default.Face.CbMax,
                YMin = stored.YMin,
            }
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

/// <summary>
/// Tanınmayan dil (başka sürümün yazdığı "German", sayı 2, null) Türkçe sayılır; yoksa tek alan yüzünden bütün ayarlar
/// varsayılana dönerdi (Aşama 35).
/// </summary>
public sealed class LenientLanguageConverter : JsonConverter<UiLanguage>
{
    public override bool HandleNull => true;

    public override UiLanguage Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        UiLanguage language = default;
        var known = reader.TokenType switch
        {
            JsonTokenType.String => Enum.TryParse(reader.GetString(), ignoreCase: true, out language),
            JsonTokenType.Number => reader.TryGetInt32(out var number) && Enum.TryParse(number.ToString(System.Globalization.CultureInfo.InvariantCulture), out language),
            _ => false,
        };
        reader.Skip(); // nesne / dizi de olsa sonraki alana geç
        return known && Enum.IsDefined(language) ? language : UiLanguage.Turkish;
    }

    public override void Write(Utf8JsonWriter writer, UiLanguage value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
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

    /// <summary>Kilitli dosya (virüs tarayıcı, OneDrive) için açılışta deneme sayısı ve aralığı.</summary>
    private const int ReadAttempts = 10;

    private static readonly TimeSpan ReadRetryDelay = TimeSpan.FromMilliseconds(100);

    private readonly Lock _gate = new();

    /// <summary>Dosya var ama okunamadı / tanınmadı: ilk kayıttan önce içeriği yedeklenir (Aşama 18).</summary>
    private bool _backupBeforeSave;

    public AppSettings Load()
    {
        lock (_gate)
        {
            _backupBeforeSave = false;
            if (!File.Exists(path))
            {
                return AppSettings.Default;
            }

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options);
                    if (settings is null || settings.Version != AppSettings.CurrentVersion)
                    {
                        log.Warn($"Ayar dosyası tanınmadı ({path}); varsayılan ayarlar kullanılıyor.");
                        _backupBeforeSave = true;
                        return AppSettings.Default;
                    }

                    return settings.WithDefaultsForMissing();
                }
                catch (IOException) when (attempt < ReadAttempts)
                {
                    Thread.Sleep(ReadRetryDelay); // geçici kilit: kısa bekleyip yeniden dene
                }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    log.Warn($"Ayar dosyası okunamadı ({path}); varsayılan ayarlar kullanılıyor.", ex);
                    _backupBeforeSave = true;
                    return AppSettings.Default;
                }
            }
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_gate) // gecikmeli kayıt ile kapanış kaydı aynı geçici dosyaya yazmasın
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                if (_backupBeforeSave && File.Exists(path))
                {
                    var backup = $"{path}.yedek-{DateTime.Now:yyyyMMdd-HHmmss}";
                    File.Copy(path, backup, overwrite: false);
                    log.Warn($"Okunamayan ayar dosyası yedeklendi: {backup}");
                }

                _backupBeforeSave = false;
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
}
