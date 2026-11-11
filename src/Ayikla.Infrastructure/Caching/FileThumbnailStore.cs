using System.IO.Hashing;
using System.Text;
using Ayikla.Core.Caching;

namespace Ayikla.Infrastructure.Caching;

/// <summary>
/// Küçük resimleri uygulama veri klasöründe tutar. Dosya adı fotoğraf yolunun XxHash64'üdür; fotoğraf
/// değişince aynı ada yeniden yazılır, böylece hiçbir dosyanın silinmesi gerekmez (Bölüm 2).
/// </summary>
public sealed class FileThumbnailStore(string directory) : IThumbnailStore
{
    private const int MoveAttempts = 3;

    public string GetPath(string photoPath)
    {
        // Windows ve macOS dosya sistemleri büyük/küçük harf duyarsız: aynı dosya tek ada eşlenmeli.
        var key = Encoding.UTF8.GetBytes(Path.GetFullPath(photoPath).ToUpperInvariant());
        return Path.Combine(directory, $"{XxHash64.HashToUInt64(key):x16}.jpg");
    }

    public async Task WriteAsync(string photoPath, byte[] jpeg, CancellationToken ct)
    {
        Directory.CreateDirectory(directory);
        var target = GetPath(photoPath);
        var temporary = $"{target}.{Guid.NewGuid():N}.tmp";

        // Önce geçici dosyaya yaz, sonra yerine taşı: okuyan taraf hiçbir zaman yarım dosya görmez.
        await File.WriteAllBytesAsync(temporary, jpeg, ct).ConfigureAwait(false);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temporary, target, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < MoveAttempts)
            {
                // Hedef o an arayüz tarafından okunuyor olabilir; kısa bir bekleme yeterli.
                await Task.Delay(50 * attempt, ct).ConfigureAwait(false);
            }
        }
    }
}
