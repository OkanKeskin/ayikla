using System.Runtime.InteropServices;
using Ayikla.Core;
using Ayikla.Core.Imaging;
using OpenCvSharp;
using Sdcb.LibRaw;
using Sdcb.LibRaw.Natives;

namespace Ayikla.Imaging.Preview;

/// <summary>
/// RAW içindeki en büyük gömülü JPEG'i çıkarır; tam RAW çözümlemesi (demosaic) yapmaz (Bölüm 7.1).
/// Gömülü önizleme <c>minLongEdge</c>'den küçükse RAW yarım boyutta çözülür.
/// </summary>
public sealed class LibRawPreviewExtractor(IAppLog log, int minLongEdge = 1000) : IPreviewExtractor
{
    private const int EncodeQuality = 95;

    /// <summary>Dosyanın belleğe eşlenip eşlenmeyeceğine karar verir; null ise sürücü türüne göre (testler zorlayabilir).</summary>
    internal Func<string, bool>? MemoryMapPolicy { get; init; }

    public Task<PreviewImage> ExtractAsync(string path, CancellationToken ct) =>
        Task.Run(() => Extract(path, ct), ct);

    private PreviewImage Extract(string path, CancellationToken ct)
    {
        try
        {
            using var file = ReadOnlyFileBuffer.Open(path, MemoryMapPolicy);
            using var context = Open(file);
            ct.ThrowIfCancellationRequested();

            var embedded = ExtractLargestEmbedded(context);
            if (embedded is not null && embedded.LongEdge >= minLongEdge)
            {
                return embedded;
            }

            ct.ThrowIfCancellationRequested();
            var halfSize = DecodeHalfSize(context);
            log.Info(embedded is null
                ? $"{Path.GetFileName(path)}: gömülü önizleme yok, RAW yarım boyutta çözüldü ({halfSize.Width}×{halfSize.Height})"
                : $"{Path.GetFileName(path)}: gömülü önizleme {embedded.Width}×{embedded.Height}, RAW yarım boyutta çözüldü ({halfSize.Width}×{halfSize.Height})");
            return halfSize;
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or PreviewExtractionException))
        {
            throw new PreviewExtractionException($"LibRaw önizleme çıkaramadı: {ex.Message}", ex,
                isTransient: ex is IOException or UnauthorizedAccessException);
        }
    }

    private static RawContext Open(ReadOnlyFileBuffer file)
    {
        var handle = LibRawNative.Initialize(LibRawInitFlags.None);
        if (handle == IntPtr.Zero)
        {
            throw new PreviewExtractionException("LibRaw başlatılamadı.");
        }

        var error = LibRawNative.OpenBuffer(handle, file.Pointer, file.Length);
        if (error != LibRawError.Success)
        {
            LibRawNative.Close(handle);
            throw new PreviewExtractionException($"RAW açılamadı ({error}).");
        }

        return new RawContext(handle);
    }

    /// <summary>
    /// Bayt boyutuna göre en büyük JPEG önizleme seçilir. Piksel boyutu güvenilmez: CR3'teki tam boy
    /// önizleme 0×0 boyutlu raporlanıyor. JPEG olmayan küçük resimler yalnızca JPEG yoksa kullanılır.
    /// </summary>
    private static PreviewImage? ExtractLargestEmbedded(RawContext context)
    {
        var list = Marshal.PtrToStructure<LibRawData>(context.UnsafeGetHandle()).ThumbnailList;
        var candidates = (list.ThumbList ?? [])
            .Take(Math.Max(0, list.ThumbCount))
            .Select((item, index) => (Item: item, Index: index))
            .Where(c => c.Item.Length > 0)
            .OrderByDescending(c => c.Item.Format == InternalThumbnailFormat.Jpeg)
            .ThenByDescending(c => c.Item.Length)
            .ToList();

        foreach (var (_, index) in candidates)
        {
            try
            {
                context.UnpackThumbnail(index);
                using var image = context.MakeDcrawMemoryThumbnail();
                var preview = ToPreview(image, PreviewSource.EmbeddedJpeg);
                if (preview is not null)
                {
                    return preview;
                }
            }
            catch (LibRawException)
            {
                // Bu önizleme okunamadı; sıradakini dene.
            }
        }

        return null;
    }

    private static PreviewImage DecodeHalfSize(RawContext context)
    {
        context.Unpack();
        context.DcrawProcess(options =>
        {
            options.HalfSize = true;
            options.UseCameraWb = true;
            options.UserFlip = 0; // döndürmeyi yalnızca küçük resim üretici yapar (EXIF yönü), çift döndürme olmasın
        });

        using var image = context.MakeDcrawMemoryImage();
        return ToPreview(image, PreviewSource.RawHalfSize)
            ?? throw new PreviewExtractionException("RAW yarım boyutta çözülemedi.");
    }

    private static PreviewImage? ToPreview(ProcessedImage image, PreviewSource source)
    {
        if (image.ImageType == ProcessedImageType.Jpeg)
        {
            var bytes = new byte[image.DataSize];
            Marshal.Copy(image.DataPointer, bytes, 0, bytes.Length);
            return JpegInfo.TryReadSize(bytes, out var width, out var height)
                ? new PreviewImage(bytes, width, height, source)
                : null;
        }

        if (image.Bits != 8 || image.Channels is not (1 or 3) || image.Width <= 0 || image.Height <= 0)
        {
            return null;
        }

        using var rgb = Mat.FromPixelData(image.Height, image.Width, image.Channels == 3 ? MatType.CV_8UC3 : MatType.CV_8UC1, image.DataPointer);
        using var bgr = new Mat();
        Cv2.CvtColor(rgb, bgr, image.Channels == 3 ? ColorConversionCodes.RGB2BGR : ColorConversionCodes.GRAY2BGR);
        Cv2.ImEncode(".jpg", bgr, out var jpeg, new ImageEncodingParam(ImwriteFlags.JpegQuality, EncodeQuality));
        return new PreviewImage(jpeg, image.Width, image.Height, source);
    }
}
