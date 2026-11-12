namespace Ayikla.Infrastructure.Caching;

/// <summary>Uygulama veri klasörü düzeni (Bölüm 7.3): %LocalAppData%/Ayikla.</summary>
public sealed class AppDataPaths(string root)
{
    public static AppDataPaths Default { get; } = new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ayikla"));

    public string Root { get; } = root;

    public string CacheDatabase => Path.Combine(Root, "cache.db");

    public string ThumbnailDirectory => Path.Combine(Root, "thumbs");

    public string LogDirectory => Path.Combine(Root, "logs");

    /// <summary>İşlem günlükleri (Bölüm 8.3): geri alma için JSON.</summary>
    public string JournalDirectory => Path.Combine(Root, "journal");

    /// <summary>Kalıcı kullanıcı ayarları (JSON).</summary>
    public string SettingsFile => Path.Combine(Root, "settings.json");
}
