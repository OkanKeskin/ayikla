using Ayikla.Infrastructure.Caching;

namespace Ayikla.Infrastructure.Tests.Caching;

public sealed class FileThumbnailStoreTests : CacheTestBase
{
    private string StoreDirectory => Path.Combine(Root, "thumbs");

    [Fact]
    public void Path_is_stable_and_case_insensitive()
    {
        var store = new FileThumbnailStore(StoreDirectory);

        var path = store.GetPath(@"C:\Fotoğraflar\IMG_0001.CR2");

        Assert.Equal(path, store.GetPath(@"C:\Fotoğraflar\IMG_0001.CR2"));
        Assert.Equal(path, store.GetPath(@"c:\fotoğraflar\img_0001.cr2"));
        Assert.NotEqual(path, store.GetPath(@"C:\Fotoğraflar\IMG_0002.CR2"));
        Assert.Equal(StoreDirectory, Path.GetDirectoryName(path));
        Assert.EndsWith(".jpg", path, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Waits_while_the_grid_is_reading_the_thumbnail()
    {
        // Izgara dosyayı FileShare.Read ile açık tutarken File.Move UnauthorizedAccessException fırlatıyordu;
        // yeniden deneme yalnızca IOException'da olduğu için yazma başarısız oluyor, .tmp dosyası kalıyordu.
        var store = new FileThumbnailStore(StoreDirectory);
        const string photo = @"C:\Fotoğraflar\IMG_0001.CR2";
        await store.WriteAsync(photo, [1, 2, 3], CancellationToken.None);

        var reader = new FileStream(store.GetPath(photo), FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = Task.Run(async () =>
        {
            await Task.Delay(40);
            await reader.DisposeAsync();
        });

        await store.WriteAsync(photo, [4, 5], CancellationToken.None);
        await release;

        Assert.Equal([4, 5], await File.ReadAllBytesAsync(store.GetPath(photo)));
        Assert.Single(Directory.GetFiles(StoreDirectory)); // .tmp kalmadı
    }

    [Fact]
    public async Task Creates_directory_and_overwrites_same_file()
    {
        var store = new FileThumbnailStore(StoreDirectory);
        const string photo = @"C:\Fotoğraflar\IMG_0001.CR2";

        await store.WriteAsync(photo, [1, 2, 3], CancellationToken.None);
        await store.WriteAsync(photo, [4, 5], CancellationToken.None);

        var file = Assert.Single(Directory.GetFiles(StoreDirectory));
        Assert.Equal(store.GetPath(photo), file);
        Assert.Equal([4, 5], await File.ReadAllBytesAsync(file));
    }

    [Fact]
    public async Task Write_survives_the_folder_being_set_aside_before_the_move()
    {
        // Son inceleme (Aşama 21): önbellek temizliği klasörü yazma ile taşıma arasında yeni ada alırsa geçici dosya da
        // gidiyordu; taşıma beş denemede de bulamıyor, karo "Önizleme alınamadı" gösteriyordu.
        var store = new FileThumbnailStore(StoreDirectory);
        var setAside = false;
        store.BeforeMove = () =>
        {
            if (!setAside)
            {
                setAside = true;
                Directory.Move(StoreDirectory, StoreDirectory + "-temizlik-x");
            }
        };
        const string photo = @"C:\Fotoğraflar\IMG_0001.CR2";

        await store.WriteAsync(photo, [4, 5, 6], CancellationToken.None);

        Assert.Equal([4, 5, 6], File.ReadAllBytes(store.GetPath(photo)));
    }
}
