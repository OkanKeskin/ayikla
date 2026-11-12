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

    private sealed class UnsupportedTrashService : ITrashService
    {
        public TrashReceipt MoveToTrash(string path) => throw new InvalidOperationException("Bu işletim sisteminde çöp kutusu desteklenmiyor.");

        public void Restore(TrashReceipt receipt) => throw new TrashRestoreException("Bu işletim sisteminde çöp kutusu desteklenmiyor.");
    }
}
