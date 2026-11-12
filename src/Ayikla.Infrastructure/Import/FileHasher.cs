using System.IO.Hashing;

namespace Ayikla.Infrastructure.Import;

/// <summary>Kopya doğrulaması için XxHash64 (Bölüm 8.1). Dosya yalnız okunur.</summary>
public static class FileHasher
{
    public static async Task<ulong> XxHash64Async(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, useAsync: true);
        var hash = new XxHash64();
        await hash.AppendAsync(stream, ct).ConfigureAwait(false);
        return hash.GetCurrentHashAsUInt64();
    }
}
