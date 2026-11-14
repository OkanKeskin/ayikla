namespace Ayikla.Infrastructure.Caching;

/// <summary>Uygulama veri klasörü düzeni (Bölüm 7.3): %LocalAppData%/Ayikla.</summary>
public sealed class AppDataPaths(string root)
{
    public static AppDataPaths Default { get; } = new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ayikla"));

    /// <summary>Verilirse veri klasörü budur (testler, uzun çalışma denemesi); kullanıcının önbelleğine yazılmaz.</summary>
    public const string OverrideVariable = "AYIKLA_DATA_DIR";

    public string Root { get; } = root;

    /// <summary><see cref="OverrideVariable"/> doluysa o klasör, değilse <see cref="Default"/>.</summary>
    public static AppDataPaths Resolve(Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var overridden = environment(OverrideVariable);
        return string.IsNullOrWhiteSpace(overridden) ? Default : new AppDataPaths(overridden);
    }

    public string CacheDatabase => Path.Combine(Root, "cache.db");

    public string ThumbnailDirectory => Path.Combine(Root, "thumbs");

    public string LogDirectory => Path.Combine(Root, "logs");

    /// <summary>İşlem günlükleri (Bölüm 8.3): geri alma için JSON.</summary>
    public string JournalDirectory => Path.Combine(Root, "journal");

    /// <summary>Kalıcı kullanıcı ayarları (JSON).</summary>
    public string SettingsFile => Path.Combine(Root, "settings.json");
}
