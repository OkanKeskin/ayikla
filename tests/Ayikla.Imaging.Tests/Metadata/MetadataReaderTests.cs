using Ayikla.Core.Imaging;
using Ayikla.Imaging.Metadata;
using Ayikla.Imaging.Tests.Samples;

namespace Ayikla.Imaging.Tests.Metadata;

public sealed class MetadataReaderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ayikla-meta-" + Guid.NewGuid().ToString("N"));
    private readonly MetadataReader _reader = new();

    public MetadataReaderTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true); // yalnızca testin geçici klasörü

    public static TheoryData<string> AllRaw => SampleFiles.AllRaw;

    private PhotoMetadata ReadOk(string path)
    {
        var metadata = _reader.Read(path);
        Assert.NotNull(metadata);
        return metadata;
    }

    [SampleTheory]
    [MemberData(nameof(AllRaw))]
    public void Reads_capture_time_and_camera_from_every_raw_format(string file)
    {
        var meta = ReadOk(SampleFiles.Path(file));

        Assert.NotNull(meta.CaptureTime);
        Assert.False(string.IsNullOrWhiteSpace(meta.CameraModel));
        Assert.Equal(ExifOrientation.Normal, meta.Orientation);
    }

    [SampleFact]
    public void Finds_exif_values_outside_first_sub_ifd()
    {
        var meta = ReadOk(SampleFiles.Path("nikon_z6.NEF"));

        Assert.Equal(new DateTime(2019, 11, 29, 17, 13, 55).AddMilliseconds(990), meta.CaptureTime);
        Assert.Equal("NIKON Z 6", meta.CameraModel);
        Assert.Equal(100, meta.Iso);
        Assert.Equal(1.0, meta.ExposureSeconds);
        Assert.Equal(6.7, meta.FNumber!.Value, precision: 1);
        Assert.Equal(52.0, meta.FocalLengthMm);
    }

    [SampleFact]
    public void Trims_padded_camera_model()
    {
        Assert.Equal("E-M1MarkII", ReadOk(SampleFiles.Path("olympus_em1m2.ORF")).CameraModel);
    }

    [Fact]
    public void Reads_orientation_from_jpeg()
    {
        var path = Path.Combine(_dir, "dikey.jpg");
        File.WriteAllBytes(path, TestImages.Jpeg(400, 300, ExifOrientation.Rotate90));

        Assert.Equal(ExifOrientation.Rotate90, ReadOk(path).Orientation);
    }

    [Fact]
    public void Returns_empty_for_file_without_metadata()
    {
        // Dosya okundu ama içinden EXIF çıkmadı: kalıcı sonuç, önbelleğe yazılabilir.
        var path = Path.Combine(_dir, "bos.CR2");
        File.WriteAllBytes(path, []);

        Assert.Equal(PhotoMetadata.Empty, _reader.Read(path));
    }

    [Fact]
    public void Returns_null_when_file_cannot_be_read()
    {
        // Dosya yok ya da başka program kilitlemiş: geçici, önbelleğe yazılmamalı.
        var locked = Path.Combine(_dir, "kilitli.jpg");
        File.WriteAllBytes(locked, TestImages.Jpeg(400, 300, ExifOrientation.Rotate90));
        using var exclusive = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.Null(_reader.Read(locked));
        Assert.Null(_reader.Read(Path.Combine(_dir, "yok.CR2")));
    }

    [Fact]
    public void Opens_source_read_only()
    {
        var path = Path.Combine(_dir, "kilitli.jpg");
        File.WriteAllBytes(path, TestImages.Jpeg(400, 300, ExifOrientation.Rotate180));

        // Başka bir süreç dosyayı yalnızca okumaya izin vererek açık tutuyor (ör. kart okuyucu yazılımı).
        using var holder = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

        Assert.Equal(ExifOrientation.Rotate180, ReadOk(path).Orientation);
    }

    [Fact]
    public void Unreadable_raw_takes_orientation_from_its_companion_jpeg()
    {
        // Son inceleme: RAW bozukken önizleme eşlik eden JPEG'den alınıyor ama yön RAW'dan (boş: Normal) okunuyordu;
        // dikey kare yan dönük çiziliyor ve analiz ediliyordu.
        var raw = Path.Combine(_dir, "IMG_7.CR2");
        File.WriteAllBytes(raw, [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(_dir, "IMG_7.JPG"), TestImages.Jpeg(60, 40, ExifOrientation.Rotate90));

        var meta = ReadOk(raw);

        Assert.Equal(ExifOrientation.Rotate90, meta.Orientation);
    }

    [Fact]
    public void Unreadable_raw_without_companion_is_still_empty()
    {
        var raw = Path.Combine(_dir, "IMG_8.CR2");
        File.WriteAllBytes(raw, [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(_dir, "IMG_80.JPG"), TestImages.Jpeg(60, 40, ExifOrientation.Rotate90));

        Assert.Equal(PhotoMetadata.Empty, ReadOk(raw));
    }
}
