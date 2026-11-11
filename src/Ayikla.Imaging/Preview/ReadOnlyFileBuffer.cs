using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using Ayikla.Core.Imaging;

namespace Ayikla.Imaging.Preview;

/// <summary>
/// Dosyayı yalnızca okuma izniyle (FileAccess.Read, FileShare.Read) belleğe getirir; SD karta asla yazılmaz (Bölüm 2).
/// LibRaw'a yol yerine bellek verilir, böylece Türkçe karakterli yollar sorun olmaz.
/// <list type="bullet">
/// <item><b>Sabit yerel disk:</b> bellek eşleme. LibRaw dosyanın yalnızca ihtiyaç duyduğu sayfalarını okur.</item>
/// <item><b>SD kart, USB, ağ, UNC:</b> dosya baştan okunur. Eşlenmiş bellekte okuma hatası (kart çıkarıldı,
/// ağ koptu) yerel kodda EXCEPTION_IN_PAGE_ERROR olur, yakalanamaz ve süreci kayıtsız çökertir; doğrudan
/// okumada aynı durum yakalanabilir bir <see cref="IOException"/> olur.</item>
/// </list>
/// </summary>
internal sealed unsafe class ReadOnlyFileBuffer : IDisposable
{
    private readonly MemoryMappedFile? _map;
    private readonly MemoryMappedViewAccessor? _view;
    private byte* _pointer;

    public ReadOnlyFileBuffer(string path, bool memoryMap)
    {
        var stream = OpenRead(path);
        var streamOwnedByMap = false;
        try
        {
            Length = stream.Length;
            if (Length == 0)
            {
                throw new PreviewExtractionException("Dosya boş.");
            }

            IsMemoryMapped = memoryMap;
            if (memoryMap)
            {
                _map = MemoryMappedFile.CreateFromFile(stream, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: false);
                streamOwnedByMap = true;
                _view = _map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
                _view.SafeMemoryMappedViewHandle.AcquirePointer(ref _pointer);
                _pointer += _view.PointerOffset;
            }
            else
            {
                _pointer = (byte*)NativeMemory.Alloc((nuint)Length);
                stream.ReadExactly(new Span<byte>(_pointer, checked((int)Length)));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Dispose();
            throw new PreviewExtractionException($"Dosya okunamadı: {ex.Message}", ex, isTransient: true);
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            if (!streamOwnedByMap)
            {
                stream.Dispose(); // doğrudan okumada dosya hemen bırakılır; eşlemede akış eşlemeyle birlikte kapanır
            }
        }
    }

    public long Length { get; }

    public bool IsMemoryMapped { get; }

    public IntPtr Pointer => (IntPtr)_pointer;

    public static ReadOnlyFileBuffer Open(string path, Func<string, bool>? memoryMapPolicy = null) =>
        new(path, (memoryMapPolicy ?? ShouldMemoryMap)(path));

    /// <summary>Yalnızca sabit yerel disklerde bellek eşlenir; ağ yolları (UNC) ve belirlenemeyenler doğrudan okunur.</summary>
    public static bool ShouldMemoryMap(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return false;
            }

            return ShouldMemoryMap(new DriveInfo(root).DriveType);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static bool ShouldMemoryMap(DriveType type) => type == DriveType.Fixed;

    public void Dispose()
    {
        if (_view is not null)
        {
            if (_pointer != null)
            {
                _view.SafeMemoryMappedViewHandle.ReleasePointer();
            }

            _view.Dispose();
            _map?.Dispose();
        }
        else if (_pointer != null)
        {
            NativeMemory.Free(_pointer);
        }

        _pointer = null;
    }

    private static FileStream OpenRead(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, FileOptions.SequentialScan);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new PreviewExtractionException($"Dosya açılamadı: {ex.Message}", ex, isTransient: true);
        }
    }
}
