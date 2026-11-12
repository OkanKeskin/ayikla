using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Infrastructure.Previews;

namespace Ayikla.Infrastructure.Tests.Previews;

public class PreviewLoaderTests
{
    private sealed class Extractor(PreviewImage preview) : IPreviewExtractor
    {
        public Task<PreviewImage> ExtractAsync(string path, CancellationToken ct) => Task.FromResult(preview);
    }

    private sealed class Metadata(ExifOrientation orientation) : IMetadataReader
    {
        public PhotoMetadata? Read(string path) => PhotoMetadata.Empty with { Orientation = orientation };
    }

    private sealed class Renderer : IThumbnailRenderer
    {
        public List<(ExifOrientation Orientation, int LongEdge)> Calls { get; } = [];

        public byte[] Render(PreviewImage preview, ExifOrientation orientation, int longEdge)
        {
            Calls.Add((orientation, longEdge));
            return [9, 9];
        }
    }

    private static readonly PhotoItem Item = new(@"C:\cekim\IMG_0001.CR3", null);

    [Fact]
    public async Task Upright_preview_is_returned_without_reencoding()
    {
        byte[] jpeg = [1, 2, 3];
        var renderer = new Renderer();
        var loader = new PreviewLoader(new Extractor(new PreviewImage(jpeg, 6000, 4000, PreviewSource.EmbeddedJpeg)), new Metadata(ExifOrientation.Normal), renderer);

        Assert.Same(jpeg, await loader.LoadAsync(Item, CancellationToken.None));
        Assert.Empty(renderer.Calls);
    }

    [Fact]
    public async Task Rotated_preview_is_rendered_upright()
    {
        var renderer = new Renderer();
        var loader = new PreviewLoader(new Extractor(new PreviewImage([1], 6000, 4000, PreviewSource.EmbeddedJpeg)), new Metadata(ExifOrientation.Rotate90), renderer);

        Assert.Equal([9, 9], await loader.LoadAsync(Item, CancellationToken.None));
        Assert.Equal([(ExifOrientation.Rotate90, PreviewLoader.MaxLongEdge)], renderer.Calls);
    }

    [Fact]
    public async Task Oversized_preview_is_scaled_down()
    {
        var renderer = new Renderer();
        var loader = new PreviewLoader(new Extractor(new PreviewImage([1], 8192, 5464, PreviewSource.JpegFile)), new Metadata(ExifOrientation.Normal), renderer);

        await loader.LoadAsync(Item, CancellationToken.None);

        Assert.Equal([(ExifOrientation.Normal, PreviewLoader.MaxLongEdge)], renderer.Calls);
    }

    [Fact]
    public async Task Already_oriented_heif_is_not_rotated_again()
    {
        byte[] jpeg = [4];
        var renderer = new Renderer();
        var loader = new PreviewLoader(new Extractor(new PreviewImage(jpeg, 4000, 3000, PreviewSource.HeifDecoded, IsOriented: true)), new Metadata(ExifOrientation.Rotate90), renderer);

        Assert.Same(jpeg, await loader.LoadAsync(Item, CancellationToken.None));
    }
}
