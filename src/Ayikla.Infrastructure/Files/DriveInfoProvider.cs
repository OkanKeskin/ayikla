namespace Ayikla.Infrastructure.Files;

/// <summary>Bir yolun çıkarılabilir sürücüde (SD kart) olup olmadığı (Bölüm 2.2, 8.1).</summary>
public interface IDriveInfoProvider
{
    bool IsRemovable(string path);
}

public sealed class DriveInfoProvider : IDriveInfoProvider
{
    private readonly Func<string, DriveType> _driveType;
    private readonly Func<string, bool> _directoryExists;

    public DriveInfoProvider()
        : this(root => new DriveInfo(root).DriveType, Directory.Exists)
    {
    }

    internal DriveInfoProvider(Func<string, DriveType> driveType, Func<string, bool> directoryExists)
    {
        _driveType = driveType;
        _directoryExists = directoryExists;
    }

    public bool IsRemovable(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root))
            {
                return false;
            }

            // CFexpress / NVMe ve bazı USB kart okuyucular "Fixed" bildirir: kökte kameranın DCIM klasörü varsa kart sayılır.
            return _driveType(root) == DriveType.Removable || _directoryExists(Path.Combine(root, "DCIM"));
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false; // ağ yolu vb.: sürücü türü bilinemiyor
        }
    }
}
