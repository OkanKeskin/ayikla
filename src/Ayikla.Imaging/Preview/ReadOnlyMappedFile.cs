using System.IO.MemoryMappedFiles;
using Ayikla.Core.Imaging;

namespace Ayikla.Imaging.Preview;

/// <summary>
/// Dosyayı yalnızca okuma izniyle (FileAccess.Read, FileShare.Read) belleğe eşler.
/// LibRaw'a yol yerine bellek verilir: hem Türkçe karakterli yollar sorun olmaz hem de
/// LibRaw dosyanın yalnızca ihtiyaç duyduğu sayfalarını okur. SD karta asla yazılmaz (Bölüm 2).
/// </summary>
internal sealed unsafe class ReadOnlyMappedFile : IDisposable
{
    private readonly MemoryMappedFile _map;
    private readonly MemoryMappedViewAccessor _view;
    private byte* _pointer;

    public ReadOnlyMappedFile(string path)
    {
        FileStream stream;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new PreviewExtractionException($"Dosya açılamadı: {ex.Message}", ex, isTransient: true);
        }

        if (stream.Length == 0)
        {
            stream.Dispose();
            throw new PreviewExtractionException("Dosya boş.");
        }

        Length = stream.Length;
        _map = MemoryMappedFile.CreateFromFile(stream, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: false);
        _view = _map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
        _view.SafeMemoryMappedViewHandle.AcquirePointer(ref _pointer);
    }

    public long Length { get; }

    public IntPtr Pointer => (IntPtr)(_pointer + _view.PointerOffset);

    public void Dispose()
    {
        if (_pointer != null)
        {
            _view.SafeMemoryMappedViewHandle.ReleasePointer();
            _pointer = null;
        }

        _view.Dispose();
        _map.Dispose();
    }
}
