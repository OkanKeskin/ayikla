using Ayikla.Core.Imaging;
using Ayikla.Imaging.Preview;
using Ayikla.Imaging.Tests.Samples;

namespace Ayikla.Imaging.Tests.Preview;

public sealed class PreviewExtractorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ayikla-preview-" + Guid.NewGuid().ToString("N"));
    private readonly RecordingLog _log = new();

    public PreviewExtractorTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true); // yalnızca testin geçici klasörü

    public static TheoryData<string> AllRaw => SampleFiles.AllRaw;

    private LibRawPreviewExtractor LibRaw(int minLongEdge = 1000) => new(_log, minLongEdge);

    private static void AssertValidJpeg(PreviewImage preview)
    {
        Assert.Equal(0xFF, preview.JpegData[0]);
        Assert.Equal(0xD8, preview.JpegData[1]);
        Assert.True(JpegInfo.TryReadSize(preview.JpegData, out var w, out var h));
        Assert.Equal((w, h), (preview.Width, preview.Height));
    }

    [SampleTheory]
    [MemberData(nameof(AllRaw))]
    public async Task LibRaw_extracts_largest_embedded_jpeg(string file)
    {
        var preview = await LibRaw().ExtractAsync(SampleFiles.Path(file), CancellationToken.None);

        Assert.Equal(PreviewSource.EmbeddedJpeg, preview.Source);
        AssertValidJpeg(preview);
        Assert.True(preview.LongEdge >= 1000, $"{file}: {preview.Width}x{preview.Height}");
    }

    [SampleFact]
    public async Task LibRaw_picks_full_size_preview_in_cr3()
    {
        // CR3'te tam boy önizleme 0x0 boyutlu görünür; piksel yerine bayta göre seçilmezse 1620 px'lik alınır.
        var preview = await LibRaw().ExtractAsync(SampleFiles.Path("canon_r6.CR3"), CancellationToken.None);

        Assert.True(preview.LongEdge > 1620, $"{preview.Width}x{preview.Height}");
    }

    [SampleFact]
    public async Task LibRaw_falls_back_to_half_size_when_preview_is_small()
    {
        var preview = await LibRaw(minLongEdge: 100_000).ExtractAsync(SampleFiles.Path("olympus_em1m2.ORF"), CancellationToken.None);

        Assert.Equal(PreviewSource.RawHalfSize, preview.Source);
        AssertValidJpeg(preview);
        Assert.InRange(preview.LongEdge, 2000, 3000);
        Assert.Contains(_log.Infos, m => m.Contains("yarım boyut", StringComparison.Ordinal));
    }

    [ExifToolFact]
    public async Task Works_with_turkish_characters_in_path()
    {
        var folder = Path.Combine(_dir, "Düğün ıİşğ");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "IMG ç.CR3");
        File.Copy(SampleFiles.Path("canon_r6.CR3"), path);

        var fromLibRaw = await LibRaw().ExtractAsync(path, CancellationToken.None);
        var fromExifTool = await new ExifToolPreviewExtractor(SampleFiles.ExifToolPath!).ExtractAsync(path, CancellationToken.None);

        AssertValidJpeg(fromLibRaw);
        AssertValidJpeg(fromExifTool);
    }

    [SampleFact]
    public async Task Opens_source_read_only()
    {
        var path = Path.Combine(_dir, "kilitli.NEF");
        File.Copy(SampleFiles.Path("nikon_z6.NEF"), path);

        // Dosyayı başka biri yalnızca okumaya izin vererek açık tutuyor: yazma izni isteyen her açma başarısız olur.
        using var holder = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

        AssertValidJpeg(await LibRaw().ExtractAsync(path, CancellationToken.None));
    }

    [SampleFact]
    public async Task Corrupt_files_throw_preview_extraction_exception()
    {
        var empty = Path.Combine(_dir, "bos.CR2");
        File.WriteAllBytes(empty, []);
        var truncated = Path.Combine(_dir, "yarim.CR2");
        File.WriteAllBytes(truncated, File.ReadAllBytes(SampleFiles.Path("canon_5d4.CR2")).AsSpan(0, 64 * 1024).ToArray());

        await Assert.ThrowsAsync<PreviewExtractionException>(() => LibRaw().ExtractAsync(empty, CancellationToken.None));
        await Assert.ThrowsAsync<PreviewExtractionException>(() => LibRaw().ExtractAsync(truncated, CancellationToken.None));
        await Assert.ThrowsAsync<PreviewExtractionException>(() => LibRaw().ExtractAsync(Path.Combine(_dir, "yok.CR2"), CancellationToken.None));
    }

    [SampleFact]
    public async Task Corrupt_files_are_permanent_failures()
    {
        var empty = Path.Combine(_dir, "bos.CR2");
        File.WriteAllBytes(empty, []);
        var truncated = Path.Combine(_dir, "yarim.CR2");
        File.WriteAllBytes(truncated, File.ReadAllBytes(SampleFiles.Path("canon_5d4.CR2")).AsSpan(0, 64 * 1024).ToArray());

        var emptyError = await Assert.ThrowsAsync<PreviewExtractionException>(() => LibRaw().ExtractAsync(empty, CancellationToken.None));
        var truncatedError = await Assert.ThrowsAsync<PreviewExtractionException>(() => LibRaw().ExtractAsync(truncated, CancellationToken.None));

        Assert.False(emptyError.IsTransient);
        Assert.False(truncatedError.IsTransient);
    }

    [SampleFact]
    public async Task Locked_file_is_a_transient_failure()
    {
        // Başka bir program dosyayı paylaşımsız açmış (ör. kopyalama sürüyor): sonra tekrar denenmeli.
        var path = Path.Combine(_dir, "kilitli.NEF");
        File.Copy(SampleFiles.Path("nikon_z6.NEF"), path);
        using var exclusive = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);

        var libRaw = await Assert.ThrowsAsync<PreviewExtractionException>(() => LibRaw().ExtractAsync(path, CancellationToken.None));
        Assert.True(libRaw.IsTransient);
    }

    [Fact]
    public async Task Locked_jpeg_is_a_transient_failure()
    {
        var path = Path.Combine(_dir, "kilitli.jpg");
        File.WriteAllBytes(path, TestImages.Jpeg(400, 300));
        using var exclusive = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);

        var error = await Assert.ThrowsAsync<PreviewExtractionException>(() => new JpegFilePreviewExtractor().ExtractAsync(path, CancellationToken.None));
        Assert.True(error.IsTransient);
    }

    [Fact]
    public async Task ExifTool_that_cannot_start_is_a_transient_failure()
    {
        var path = Path.Combine(_dir, "foto.NEF");
        File.WriteAllBytes(path, [1, 2, 3]);

        var error = await Assert.ThrowsAsync<PreviewExtractionException>(
            () => new ExifToolPreviewExtractor(Path.Combine(_dir, "yok", "exiftool.exe")).ExtractAsync(path, CancellationToken.None));
        Assert.True(error.IsTransient);
    }

    [ExifToolFact]
    public async Task ExifTool_extracts_jpg_from_raw()
    {
        var preview = await new ExifToolPreviewExtractor(SampleFiles.ExifToolPath!).ExtractAsync(SampleFiles.Path("nikon_z6.NEF"), CancellationToken.None);

        Assert.Equal(PreviewSource.ExifTool, preview.Source);
        AssertValidJpeg(preview);
        Assert.Equal(6048, preview.LongEdge);
    }

    [ExifToolFact]
    public async Task ExifTool_throws_preview_extraction_exception_for_corrupt_file()
    {
        var empty = Path.Combine(_dir, "bos.NEF");
        File.WriteAllBytes(empty, []);

        await Assert.ThrowsAsync<PreviewExtractionException>(
            () => new ExifToolPreviewExtractor(SampleFiles.ExifToolPath!).ExtractAsync(empty, CancellationToken.None));
    }

    [Fact]
    public async Task Jpeg_file_extractor_reads_bytes_and_size()
    {
        var path = Path.Combine(_dir, "foto.JPG");
        File.WriteAllBytes(path, TestImages.Jpeg(800, 600));

        var preview = await new JpegFilePreviewExtractor().ExtractAsync(path, CancellationToken.None);

        Assert.Equal(PreviewSource.JpegFile, preview.Source);
        Assert.Equal((800, 600), (preview.Width, preview.Height));
    }

    [Fact]
    public async Task Jpeg_file_extractor_rejects_non_jpeg_content()
    {
        var path = Path.Combine(_dir, "sahte.jpg");
        File.WriteAllText(path, "jpeg değil");

        await Assert.ThrowsAsync<PreviewExtractionException>(() => new JpegFilePreviewExtractor().ExtractAsync(path, CancellationToken.None));
    }

    [Fact]
    public async Task Composite_uses_fallback_when_primary_fails()
    {
        var expected = new PreviewImage([0xFF, 0xD8], 10, 10, PreviewSource.ExifTool);
        var composite = new CompositePreviewExtractor(new FakeExtractor(), new FakeExtractor(fail: true), new FakeExtractor(result: expected), _log);

        Assert.Same(expected, await composite.ExtractAsync(@"C:\a\IMG_1.CR2", CancellationToken.None));
        Assert.Single(_log.Warnings);
    }

    [Fact]
    public async Task Composite_routes_jpeg_files_to_jpeg_extractor()
    {
        var jpeg = new FakeExtractor();
        var raw = new FakeExtractor();
        var composite = new CompositePreviewExtractor(jpeg, raw, null, _log);

        await composite.ExtractAsync(@"C:\a\IMG_1.JPG", CancellationToken.None);

        Assert.Equal(1, jpeg.Calls);
        Assert.Equal(0, raw.Calls);
    }

    [Fact]
    public async Task Composite_rethrows_when_all_fail()
    {
        var composite = new CompositePreviewExtractor(new FakeExtractor(), new FakeExtractor(fail: true), new FakeExtractor(fail: true), _log);

        await Assert.ThrowsAsync<PreviewExtractionException>(() => composite.ExtractAsync(@"C:\a\IMG_1.NEF", CancellationToken.None));
    }

    [Fact]
    public async Task Composite_failure_is_transient_if_any_attempt_was_transient()
    {
        // Kilitli dosya: LibRaw açamaz (geçici), ExifTool da okuyamaz ve "önizleme yok" der.
        // Kalıcı sayılırsa dosya kilit kalkınca bile bir daha denenmez.
        var composite = new CompositePreviewExtractor(new FakeExtractor(), new FakeExtractor(fail: true, transient: true), new FakeExtractor(fail: true), _log);

        var error = await Assert.ThrowsAsync<PreviewExtractionException>(() => composite.ExtractAsync(@"C:\a\IMG_1.NEF", CancellationToken.None));

        Assert.True(error.IsTransient);
    }

    [Fact]
    public async Task Composite_uses_the_companion_jpeg_when_the_raw_preview_fails()
    {
        // Aşama 19: RAW + JPEG çiftinde RAW'ın önizlemesi alınamazsa (bozuk / desteklenmeyen RAW) kamera JPEG'i analiz edilir.
        var raw = Path.Combine(_dir, "IMG_1.NEF");
        var companion = Path.Combine(_dir, "IMG_1.JPG");
        File.WriteAllBytes(raw, [1]);
        File.WriteAllBytes(companion, [1]);
        File.WriteAllBytes(Path.Combine(_dir, "IMG_10.JPG"), [1]); // aynı önekle başlayan başka kare eşlik eden değildir
        var expected = new PreviewImage([0xFF, 0xD8], 10, 10, PreviewSource.JpegFile);
        var jpeg = new FakeExtractor(result: expected);
        var composite = new CompositePreviewExtractor(jpeg, new FakeExtractor(fail: true), new FakeExtractor(fail: true), _log);

        Assert.Same(expected, await composite.ExtractAsync(raw, CancellationToken.None));
        Assert.Equal(companion, jpeg.LastPath, ignoreCase: true);
        Assert.Contains(_log.Warnings, w => w.Contains("IMG_1.JPG", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Composite_does_not_use_the_companion_when_the_raw_failure_is_transient()
    {
        // Kilitli RAW sonra yeniden denenir; JPEG'le "başarılı" sayılırsa RAW'ın önizlemesi hiç denenmez.
        var raw = Path.Combine(_dir, "IMG_2.NEF");
        File.WriteAllBytes(raw, [1]);
        File.WriteAllBytes(Path.Combine(_dir, "IMG_2.JPG"), [1]);
        var jpeg = new FakeExtractor();
        var composite = new CompositePreviewExtractor(jpeg, new FakeExtractor(fail: true, transient: true), null, _log);

        var error = await Assert.ThrowsAsync<PreviewExtractionException>(() => composite.ExtractAsync(raw, CancellationToken.None));

        Assert.True(error.IsTransient);
        Assert.Equal(0, jpeg.Calls);
    }

    [Fact]
    public async Task Composite_reports_the_raw_error_when_the_companion_also_fails()
    {
        var raw = Path.Combine(_dir, "IMG_3.NEF");
        File.WriteAllBytes(raw, [1]);
        File.WriteAllBytes(Path.Combine(_dir, "IMG_3.JPG"), [1]);
        var composite = new CompositePreviewExtractor(new FakeExtractor(fail: true, message: "jpeg bozuk"), new FakeExtractor(fail: true, message: "raw bozuk"), null, _log);

        var error = await Assert.ThrowsAsync<PreviewExtractionException>(() => composite.ExtractAsync(raw, CancellationToken.None));

        Assert.Equal("raw bozuk", error.Message);
        Assert.False(error.IsTransient);
    }

    [Fact]
    public async Task Composite_uses_a_heif_companion_when_there_is_no_jpeg()
    {
        var raw = Path.Combine(_dir, "IMG_4.CR3");
        var heif = Path.Combine(_dir, "IMG_4.HIF");
        File.WriteAllBytes(raw, [1]);
        File.WriteAllBytes(heif, [1]);
        var images = new FakeExtractor();
        var composite = new CompositePreviewExtractor(new FakeExtractor(), new FakeExtractor(fail: true), null, _log, images);

        await composite.ExtractAsync(raw, CancellationToken.None);

        Assert.Equal(heif, images.LastPath, ignoreCase: true);
    }

    private sealed class FakeExtractor(bool fail = false, PreviewImage? result = null, bool transient = false, string message = "sahte hata") : IPreviewExtractor
    {
        public int Calls { get; private set; }

        public string? LastPath { get; private set; }

        public Task<PreviewImage> ExtractAsync(string path, CancellationToken ct)
        {
            Calls++;
            LastPath = path;
            return fail
                ? Task.FromException<PreviewImage>(new PreviewExtractionException(message, isTransient: transient))
                : Task.FromResult(result ?? new PreviewImage([0xFF, 0xD8], 1, 1, PreviewSource.JpegFile));
        }
    }

    [Fact]
    public async Task Composite_failure_is_transient_when_the_companion_is_briefly_locked()
    {
        // Son inceleme: bozuk RAW + kısa süre kilitli JPEG (Lightroom, virüs tarayıcı) kalıcı hata sayılırsa kare dosya
        // değişene kadar bir daha denenmez; kilit kalkınca JPEG'le açılabilmeli.
        var raw = Path.Combine(_dir, "IMG_5.NEF");
        File.WriteAllBytes(raw, [1]);
        File.WriteAllBytes(Path.Combine(_dir, "IMG_5.JPG"), [1]);
        var composite = new CompositePreviewExtractor(new FakeExtractor(fail: true, transient: true), new FakeExtractor(fail: true), null, _log);

        var error = await Assert.ThrowsAsync<PreviewExtractionException>(() => composite.ExtractAsync(raw, CancellationToken.None));

        Assert.True(error.IsTransient);
    }
}
