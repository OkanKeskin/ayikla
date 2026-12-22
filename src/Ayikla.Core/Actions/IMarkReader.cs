using Ayikla.Core.Files;
using Ayikla.Core.Review;

namespace Ayikla.Core.Actions;

/// <summary>Fotoğrafların yanındaki dosyalarda yazılı yıldız ve renkleri okur (Aşama 36); hiçbir şey yazmaz.</summary>
public interface IMarkReader
{
    /// <returns>Birincil yol → işaret; işareti olmayan ya da okunamayan fotoğraf yer almaz.</returns>
    IReadOnlyDictionary<string, PhotoMark> Read(IReadOnlyList<PhotoItem> items, CancellationToken ct);
}
