using Ayikla.Core.Caching;

namespace Ayikla.Core.Tests.Caching;

public sealed class FileStampTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"ayikla-stamp-{Guid.NewGuid():N}.CR2");

    public FileStampTests() => File.WriteAllBytes(_file, [1, 2, 3]);

    public void Dispose() => File.Delete(_file); // yalnızca testin kendi geçici dosyası

    [Fact]
    public void Captures_size_and_last_write_time()
    {
        var stamp = FileStamp.FromFile(_file);

        Assert.Equal(Path.GetFullPath(_file), stamp.Path);
        Assert.Equal(3, stamp.Size);
        Assert.Equal(File.GetLastWriteTimeUtc(_file).Ticks, stamp.LastWriteUtcTicks);
    }

    [Fact]
    public void Changes_when_file_changes()
    {
        var before = FileStamp.FromFile(_file);

        File.AppendAllText(_file, "x");
        File.SetLastWriteTimeUtc(_file, DateTime.UtcNow.AddMinutes(1));

        Assert.NotEqual(before, FileStamp.FromFile(_file));
    }
}
