using Ayikla.Core.Localization;
using System.Runtime.Versioning;
using Ayikla.Core.Actions;

namespace Ayikla.Infrastructure.Actions;

/// <summary>
/// macOS çöp kutusu (Bölüm 8.2.3, ayrı <see cref="ITrashService"/> uygulaması): dosya kullanıcının <c>~/.Trash</c>
/// klasörüne taşınır (çakışmada sonek), geri yükleme ters taşımadır. Bu makinede derlenir ama sınanamaz; ileride
/// <c>NSFileManager.trashItemAtURL</c> ile değiştirilebilir (Finder'ın "Geri koy" bilgisi için).
/// </summary>
[SupportedOSPlatform("macos")]
public sealed class MacTrashService : ITrashService
{
    public TrashReceipt MoveToTrash(string path)
    {
        var full = Path.GetFullPath(path);
        var trash = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".Trash");
        Directory.CreateDirectory(trash);

        var target = Path.Combine(trash, Path.GetFileName(full));
        for (var n = 1; File.Exists(target) || Directory.Exists(target); n++)
        {
            target = Path.Combine(trash, $"{Path.GetFileNameWithoutExtension(full)} {n}{Path.GetExtension(full)}");
        }

        var at = DateTime.UtcNow;
        if (Directory.Exists(full))
        {
            Directory.Move(full, target); // önbellek temizliği klasörü tek öğe olarak gönderir (Aşama 21)
        }
        else
        {
            File.Move(full, target);
        }

        return new TrashReceipt(full, at, target);
    }

    public void Restore(TrashReceipt receipt)
    {
        if (receipt.TrashLocation is not { } location || (!File.Exists(location) && !Directory.Exists(location)))
        {
            throw new TrashRestoreException(L.T("Dosya çöpte bulunamadı (boşaltılmış olabilir).", "The file was not found in the Trash (it may have been emptied)."));
        }

        if (Directory.Exists(location))
        {
            Directory.Move(location, receipt.OriginalPath);
        }
        else
        {
            File.Move(location, receipt.OriginalPath);
        }
    }
}
