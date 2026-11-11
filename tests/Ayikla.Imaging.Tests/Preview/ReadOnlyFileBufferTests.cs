using Ayikla.Core.Imaging;
using Ayikla.Imaging.Preview;
using Ayikla.Imaging.Tests.Samples;

namespace Ayikla.Imaging.Tests.Preview;

public sealed class ReadOnlyFileBufferTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ayikla-buffer-" + Guid.NewGuid().ToString("N"));

    public ReadOnlyFileBufferTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true); // yalnızca testin geçici klasörü

    [Theory]
    [InlineData(DriveType.Fixed, true)]
    [InlineData(DriveType.Removable, false)]
    [InlineData(DriveType.Network, false)]
    [InlineData(DriveType.CDRom, false)]
    [InlineData(DriveType.Unknown, false)]
    [InlineData(DriveType.NoRootDirectory, false)]
    public void Memory_maps_only_fixed_drives(DriveType type, bool expected)
    {
        // Eşlenmiş bellekte okuma hatası (kart çıkarıldı, ağ koptu) yakalanamaz ve süreci çökertir.
        Assert.Equal(expected, ReadOnlyFileBuffer.ShouldMemoryMap(type));
    }

    [Fact]
    public void Never_memory_maps_network_share_paths()
    {
        Assert.False(ReadOnlyFileBuffer.ShouldMemoryMap(@"\\nas\fotograflar\IMG_0001.CR2"));
    }

    [Fact]
    public void Memory_maps_local_temp_files()
    {
        Assert.True(ReadOnlyFileBuffer.ShouldMemoryMap(Path.Combine(_dir, "IMG_0001.CR2")));
    }

    [Fact]
    public void Buffered_read_exposes_file_bytes()
    {
        var path = Path.Combine(_dir, "veri.bin");
        var bytes = Enumerable.Range(0, 300_000).Select(i => (byte)(i % 251)).ToArray();
        File.WriteAllBytes(path, bytes);

        using var buffer = new ReadOnlyFileBuffer(path, memoryMap: false);

        Assert.False(buffer.IsMemoryMapped);
        Assert.Equal(bytes.Length, buffer.Length);
        unsafe
        {
            Assert.True(new ReadOnlySpan<byte>((void*)buffer.Pointer, (int)buffer.Length).SequenceEqual(bytes));
        }
    }

    [Fact]
    public void Locked_file_is_a_transient_failure_in_both_modes()
    {
        var path = Path.Combine(_dir, "kilitli.CR2");
        File.WriteAllBytes(path, [1, 2, 3]);
        using var exclusive = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.True(Assert.Throws<PreviewExtractionException>(() => new ReadOnlyFileBuffer(path, memoryMap: true)).IsTransient);
        Assert.True(Assert.Throws<PreviewExtractionException>(() => new ReadOnlyFileBuffer(path, memoryMap: false)).IsTransient);
    }

    [Fact]
    public void Empty_file_is_a_permanent_failure_in_both_modes()
    {
        var path = Path.Combine(_dir, "bos.CR2");
        File.WriteAllBytes(path, []);

        Assert.False(Assert.Throws<PreviewExtractionException>(() => new ReadOnlyFileBuffer(path, memoryMap: true)).IsTransient);
        Assert.False(Assert.Throws<PreviewExtractionException>(() => new ReadOnlyFileBuffer(path, memoryMap: false)).IsTransient);
    }

    [SampleFact]
    public async Task LibRaw_gives_same_preview_from_buffered_read()
    {
        var path = SampleFiles.Path("nikon_z6.NEF");

        var mapped = await new LibRawPreviewExtractor(NullAppLogForTests.Instance).ExtractAsync(path, CancellationToken.None);
        var buffered = await new LibRawPreviewExtractor(NullAppLogForTests.Instance) { MemoryMapPolicy = _ => false }
            .ExtractAsync(path, CancellationToken.None);

        Assert.Equal(mapped.JpegData, buffered.JpegData);
    }

    private static class NullAppLogForTests
    {
        public static Ayikla.Core.IAppLog Instance => Ayikla.Core.NullAppLog.Instance;
    }
}
