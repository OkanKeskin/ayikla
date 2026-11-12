namespace Ayikla.Infrastructure.Files;

/// <summary>Bir yolun çıkarılabilir sürücüde (SD kart) olup olmadığı (Bölüm 2.2, 8.1).</summary>
public interface IDriveInfoProvider
{
    bool IsRemovable(string path);
}

public sealed class DriveInfoProvider : IDriveInfoProvider
{
    public bool IsRemovable(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            return !string.IsNullOrEmpty(root) && new DriveInfo(root).DriveType == DriveType.Removable;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false; // ağ yolu vb.: sürücü türü bilinemiyor
        }
    }
}
