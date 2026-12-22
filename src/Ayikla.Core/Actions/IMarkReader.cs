using Ayikla.Core.Files;
using Ayikla.Core.Review;

namespace Ayikla.Core.Actions;

/// <summary>Fotoğrafların yanındaki dosyalarda (Aşama 36) ve JPEG'lerin içinde (Aşama 37) yazılı yıldız ve renkleri okur; hiçbir şey yazmaz.</summary>
public interface IMarkReader
{
    /// <param name="embedded">JPEG'lerin içi de okunur: her fotoğraf açılır, yavaş diskte uzun sürebilir.</param>
    /// <returns>Birincil yol → işaret; işareti olmayan ya da okunamayan fotoğraf yer almaz.</returns>
    IReadOnlyDictionary<string, PhotoMark> Read(IReadOnlyList<PhotoItem> items, bool embedded, CancellationToken ct);
}
