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

    /// <summary>IFD0'da Model, Exif IFD'de BodySerialNumber (0xA431) olan küçük bir EXIF (little endian).</summary>
    private static byte[] WithModelAndSerial(byte[] jpeg, string model, string? serial)
    {
        var tiff = new List<byte>();
        void U16(int v) => tiff.AddRange(BitConverter.GetBytes((ushort)v));
        void U32(int v) => tiff.AddRange(BitConverter.GetBytes(v));
        var modelBytes = System.Text.Encoding.ASCII.GetBytes(model + "\0");
        var serialBytes = System.Text.Encoding.ASCII.GetBytes((serial ?? string.Empty) + "\0");
        var modelAt = 8 + 30;
        var exifAt = modelAt + modelBytes.Length + (modelBytes.Length % 2);
        var serialAt = exifAt + 18;

        tiff.AddRange("II"u8.ToArray());
        U16(0x2A);
        U32(8);
        U16(2);
        U16(0x0110); U16(2); U32(modelBytes.Length); U32(modelAt); // Model
        U16(0x8769); U16(4); U32(1); U32(exifAt);                  // Exif IFD
        U32(0);
        tiff.AddRange(modelBytes);
        if (modelBytes.Length % 2 == 1)
        {
            tiff.Add(0);
        }

        if (serial is null)
        {
            U16(0); // seri numarası yazmayan kamera
            U32(0);
        }
        else
        {
            U16(1);
            U16(0xA431); U16(2); U32(serialBytes.Length); U32(serialAt); // BodySerialNumber (> 4 bayt: ofsette)
            U32(0);
            tiff.AddRange(serialBytes);
        }

        var length = 2 + 6 + tiff.Count;
        byte[] app1 = [0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. "Exif\0\0"u8.ToArray(), .. tiff];
        return [.. jpeg.AsSpan(0, 2), .. app1, .. jpeg.AsSpan(2)];
    }

    [Fact]
    public void Reads_body_serial_number_to_tell_identical_cameras_apart()
    {
        // Aşama 30: aynı model iki gövdenin saat farkı ayrı bulunur.
        var path = Path.Combine(_dir, "seri.jpg");
        File.WriteAllBytes(path, WithModelAndSerial(TestImages.Jpeg(64, 48), "ILCE-7M4", " 4712345 "));

        var meta = ReadOk(path);

        Assert.Equal("ILCE-7M4", meta.CameraModel);
        Assert.Equal("4712345", meta.CameraSerial);
        Assert.Equal("ILCE-7M4#4712345", meta.CameraKey);
    }

    [Fact]
    public void Camera_without_serial_is_known_by_its_model()
    {
        var path = Path.Combine(_dir, "seri-yok.jpg");
        File.WriteAllBytes(path, WithModelAndSerial(TestImages.Jpeg(64, 48), "NIKON D7500", null));

        var meta = ReadOk(path);

        Assert.Null(meta.CameraSerial);
        Assert.Equal("NIKON D7500", meta.CameraKey);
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

    /// <summary>Aşama 23: beklenen değerler ExifTool'un aynı dosyalar için verdiği değerler.</summary>
    [SampleTheory]
    [InlineData("sony_a7m3.ARW", 3000 / 6000.0, 2000 / 4000.0)] // FocusLocation 6000 4000 3000 2000
    [InlineData("nikon_z6.NEF", 3024 / 6048.0, 1160 / 4024.0)] // AFAreaXPosition / Y, AFImage 6048×4024
    [InlineData("canon_5d4.CR2", 0.5, 0.5)] // AFPointsInFocus 25 (merkez)
    [InlineData("panasonic_g9.RW2", 115 / 256.0, 171 / 256.0)] // AFPointPosition 0.45 0.67
    public void Reads_the_camera_focus_point(string file, double x, double y)
    {
        var focus = ReadOk(SampleFiles.Path(file)).Focus;

        Assert.NotNull(focus);
        Assert.Equal(x, focus.X, 3);
        Assert.Equal(y, focus.Y, 3);
    }

    [SampleTheory]
    [InlineData("canon_r6.CR3")] // AFAreaMode: Off (Manual Focus)
    [InlineData("fuji_xt3.RAF")] // FocusPixel referans boyutu belgesiz
    public void No_focus_point_when_the_camera_did_not_record_a_usable_one(string file) =>
        Assert.Null(ReadOk(SampleFiles.Path(file)).Focus);

    [Fact]
    public void Nikon_dslr_primary_point_from_the_users_shoot()
    {
        // Kullanıcının etiketli D7500 karesi (git'e eklenmez); ExifTool: PrimaryAFPoint B5, AFAreaMode Auto-area
        var path = Path.Combine(SampleFiles.Directory, "ayiklama", "BULANIK1.JPG");
        if (!File.Exists(path))
        {
            return;
        }

        var focus = ReadOk(path).Focus;

        Assert.NotNull(focus);
        Assert.True(focus.Approximate);
        Assert.Equal(0.5 - FocusPointParser.Nikon51ColumnStep, focus.X, 6);
        Assert.Equal(0.5 - FocusPointParser.Nikon51RowStep, focus.Y, 6);
    }
}
