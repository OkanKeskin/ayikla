using Microsoft.Data.Sqlite;

namespace Ayikla.Infrastructure.Tests.Caching;

/// <summary>Her test kendi geçici klasöründe çalışır; temizlik yalnızca o klasördür.</summary>
public abstract class CacheTestBase : IDisposable
{
    protected CacheTestBase()
    {
        Root = Path.Combine(Path.GetTempPath(), "ayikla-cache-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    protected string Root { get; }

    public virtual void Dispose()
    {
        SqliteConnection.ClearAllPools(); // havuzdaki bağlantılar veritabanı dosyasını kilitli tutmasın
        Directory.Delete(Root, recursive: true);
        GC.SuppressFinalize(this);
    }
}
