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
    private const int MoveAttempts = 5;

    /// <summary>Yalnız testler: taşımadan hemen önce çağrılır (önbellek temizliğinin klasörü yeni ada alması).</summary>
    internal Action? BeforeMove { get; set; }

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
        // Sabit geçici ad: taşıma son denemede de başarısız olursa geride en çok bir .tmp kalır ve bir sonraki
        // yazmada üzerine yazılır (dosya silinmediği için rastgele adlar birikirdi).
        var temporary = $"{target}.tmp";

        // Önce geçici dosyaya yaz, sonra yerine taşı: okuyan taraf hiçbir zaman yarım dosya görmez.
        await File.WriteAllBytesAsync(temporary, jpeg, ct).ConfigureAwait(false);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                BeforeMove?.Invoke();
                File.Move(temporary, target, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < MoveAttempts)
            {
                // Hedef o an ızgara tarafından okunuyor olabilir (FileShare.Read ile açık dosyanın üzerine taşıma
                // UnauthorizedAccessException verir); kısa bir bekleme yeterli.
                await Task.Delay(50 * attempt, ct).ConfigureAwait(false);

                // Önbellek temizliği klasörü yeni ada aldıysa geçici dosya da gitti (Aşama 21): yeni klasöre yeniden yaz.
                if (!File.Exists(temporary))
                {
                    Directory.CreateDirectory(directory);
                    await File.WriteAllBytesAsync(temporary, jpeg, ct).ConfigureAwait(false);
                }
            }
        }
    }
}
