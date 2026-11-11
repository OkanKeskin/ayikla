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
}
