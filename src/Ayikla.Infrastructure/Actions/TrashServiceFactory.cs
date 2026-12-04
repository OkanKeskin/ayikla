using Ayikla.Core.Localization;
using Ayikla.Core.Actions;

namespace Ayikla.Infrastructure.Actions;

/// <summary>İşletim sistemine göre çöp kutusu uygulaması.</summary>
public static class TrashServiceFactory
{
    public static ITrashService Create()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsTrashService();
        }

        if (OperatingSystem.IsMacOS())
        {
            return new MacTrashService();
        }

        return new UnsupportedTrashService();
    }

    /// <summary>
    /// Önbellek temizliği için çöp kutusunda yer kontrolü (Aşama 21): yer yoksa sebep döner. Windows dışında kontrol yok
    /// (macOS çöpü boyutla öğe atmaz).
    /// </summary>
    public static Func<string, long, string?>? CreateRoomCheck()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsRecycleBinPolicy().RefuseForRoom;
        }

        return null;
    }

    private sealed class UnsupportedTrashService : ITrashService
    {
        public TrashReceipt MoveToTrash(string path) => throw new InvalidOperationException(L.T("Bu işletim sisteminde çöp kutusu desteklenmiyor.", "The Recycle Bin is not supported on this operating system."));

        public void Restore(TrashReceipt receipt) => throw new TrashRestoreException(L.T("Bu işletim sisteminde çöp kutusu desteklenmiyor.", "The Recycle Bin is not supported on this operating system."));
    }
}
