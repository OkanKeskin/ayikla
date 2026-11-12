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
        for (var n = 1; File.Exists(target); n++)
        {
            target = Path.Combine(trash, $"{Path.GetFileNameWithoutExtension(full)} {n}{Path.GetExtension(full)}");
        }

        var at = DateTime.UtcNow;
        File.Move(full, target);
        return new TrashReceipt(full, at, target);
    }

    public void Restore(TrashReceipt receipt)
    {
        if (receipt.TrashLocation is null || !File.Exists(receipt.TrashLocation))
        {
            throw new TrashRestoreException("Dosya çöpte bulunamadı (boşaltılmış olabilir).");
        }

        File.Move(receipt.TrashLocation, receipt.OriginalPath);
    }
}
