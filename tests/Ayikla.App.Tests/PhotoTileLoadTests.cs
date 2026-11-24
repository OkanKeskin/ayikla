using Ayikla.App.ViewModels;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;

namespace Ayikla.App.Tests;

public class PhotoTileLoadTests
{
    /// <summary>İlk istekte var olmayan bir küçük resim yolu verir (temizlik sırasında yeni ada alınmış), sonra yolsuz sonuç.</summary>
    private sealed class VanishingThumbnail : IThumbnailService
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct) =>
            Task.FromResult(Interlocked.Increment(ref _calls) == 1
                ? new ThumbnailResult(Path.Combine(Path.GetTempPath(), $"ayikla-yok-{Guid.NewGuid():N}.jpg"), PhotoMetadata.Empty, null)
                : new ThumbnailResult(null, PhotoMetadata.Empty, null));
    }

    [Fact]
    public async Task Vanished_thumbnail_file_is_requested_again_instead_of_showing_an_error()
    {
        // Son inceleme (Aşama 21): önbellek temizliği küçük resim klasörünü yeni ada alırken yüklenen karo
        // "Önizleme alınamadı" gösteriyor, kaydırıp geri gelene kadar öyle kalıyordu.
        var thumbnails = new VanishingThumbnail();
        var tile = new PhotoTileViewModel(new PhotoItem(@"C:\cekim\a.NEF", null), thumbnails);

        tile.Realize();
        for (var i = 0; i < 100 && (tile.IsLoading || thumbnails.Calls < 2) && tile.Error is null; i++)
        {
            await Task.Delay(20);
        }

        Assert.Equal(2, thumbnails.Calls);
        Assert.Null(tile.Error);
    }
}
