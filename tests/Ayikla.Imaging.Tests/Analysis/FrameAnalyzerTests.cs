using Ayikla.Core;
using Ayikla.Core.Imaging;
using Ayikla.Imaging.Analysis;
using Ayikla.Imaging.Preview;
using Ayikla.Imaging.Tests.Samples;

namespace Ayikla.Imaging.Tests.Analysis;

public class FrameAnalyzerTests
{
    private readonly FrameAnalyzer _analyzer = FrameAnalyzer.CreateDefault();

    public static TheoryData<string> AllRaw => SampleFiles.AllRaw;

    [SampleTheory]
    [MemberData(nameof(AllRaw))]
    public async Task Analyzes_every_raw_format_at_1024(string file)
    {
        var preview = await new LibRawPreviewExtractor(NullAppLog.Instance).ExtractAsync(SampleFiles.Path(file), CancellationToken.None);

        var result = _analyzer.Analyze(preview, ExifOrientation.Normal);
        var frame = result.Analysis;

        Assert.Equal(Math.Min(1024, preview.LongEdge), Math.Max(frame.Width, frame.Height));
        Assert.Equal(36, frame.Sharpness.CellScores.Count);
        Assert.Equal(frame.Width * frame.Height, frame.Exposure.Histogram.Sum());
        Assert.True(JpegInfo.TryReadSize(result.ThumbnailJpeg, out var w, out var h));
        Assert.Equal(320, Math.Max(w, h));
    }

    [Fact]
    public void Applies_orientation_to_analysis_and_thumbnail()
    {
        var jpeg = TestImages.Jpeg(1600, 1200);
        Assert.True(JpegInfo.TryReadSize(jpeg, out var pw, out var ph));

        var result = _analyzer.Analyze(new PreviewImage(jpeg, pw, ph, PreviewSource.JpegFile), ExifOrientation.Rotate90);

        Assert.Equal((768, 1024), (result.Analysis.Width, result.Analysis.Height));
        Assert.True(JpegInfo.TryReadSize(result.ThumbnailJpeg, out var tw, out var th));
        Assert.Equal((240, 320), (tw, th));
    }

    /// <summary>Sentetik yüzlü önizleme JPEG'i (yüz önizleme pikselinde).</summary>
    private static PreviewImage FacePreview(int width, int height, OpenCvSharp.Rect face, EyeState eyes = EyeState.Open)
    {
        using var canvas = SyntheticFaces.Canvas(width, height);
        SyntheticFaces.Draw(canvas, face, eyes);
        OpenCvSharp.Cv2.ImEncode(".jpg", canvas, out var jpeg, new OpenCvSharp.ImageEncodingParam(OpenCvSharp.ImwriteFlags.JpegQuality, 95));
        return new PreviewImage(jpeg, width, height, PreviewSource.JpegFile);
    }

    [Fact]
    public void Face_is_found_and_eyes_measured_from_full_resolution()
    {
        var analyzer = FrameAnalyzer.CreateDefault();

        var frame = analyzer.Analyze(FacePreview(2048, 1536, new OpenCvSharp.Rect(800, 400, 400, 520)), ExifOrientation.Normal).Analysis;

        var face = Assert.Single(frame.Faces);
        Assert.NotNull(face.Eyes);
        Assert.True(face.Eyes!.Openness >= 0.6, $"açıklık {face.Eyes.Openness:F2}");
        Assert.InRange(face.Bounds.Width, 180, 220); // 1024 analiz çözünürlüğünde
        Assert.NotNull(frame.Sharpness.FaceScore);
        Assert.Equal(1, analyzer.FullDecodeCount);
    }

    [Fact]
    public void Eye_pair_face_gets_eye_analysis_but_does_not_set_face_sharpness()
    {
        // Göz çifti geçişinin kutusu göz aralığından kurulur; yarı profil yüzde yanak / kulağa kayar ve düz ten keskinliği
        // ölçer (Aşama 8: etiketli çekimde keskin, parlak bir kare bu yüzden bulanık işaretlendi). Göz analizi yapılır, yüz
        // keskinliği yalnız bileşen geçişinin yüzlerinden ölçülür.
        using var canvas = SyntheticFaces.Canvas(2048, 1536);
        SyntheticFaces.Draw(canvas, new OpenCvSharp.Rect(800, 300, 360, 460), EyeState.Open);
        OpenCvSharp.Cv2.Rectangle(canvas, new OpenCvSharp.Rect(900, 740, 160, 240), SyntheticFaces.Skin, -1);
        OpenCvSharp.Cv2.Rectangle(canvas, new OpenCvSharp.Rect(600, 960, 760, 576), SyntheticFaces.Skin, -1);
        OpenCvSharp.Cv2.ImEncode(".jpg", canvas, out var jpeg, new OpenCvSharp.ImageEncodingParam(OpenCvSharp.ImwriteFlags.JpegQuality, 95));

        var frame = FrameAnalyzer.CreateDefault().Analyze(new PreviewImage(jpeg, 2048, 1536, PreviewSource.JpegFile), ExifOrientation.Normal).Analysis;

        var face = Assert.Single(frame.Faces);
        Assert.NotNull(face.Eyes);
        Assert.Null(frame.Sharpness.FaceScore);
    }

    [Fact]
    public void Eye_pair_face_without_eye_result_is_dropped()
    {
        // Göz çifti yüzü yalnız göz analizi için kullanılır (yüz keskinliğine girmez). Gözü ölçülemeyen göz çifti yüzü hiçbir
        // karara katkı vermez, sahte yüz sayısını büyütür (Aşama 10: açık sette sahte yüz 17 → 11).
        using var canvas = SyntheticFaces.Canvas(2048, 1536);
        SyntheticFaces.Draw(canvas, new OpenCvSharp.Rect(960, 300, 100, 128), EyeState.Open);
        OpenCvSharp.Cv2.Rectangle(canvas, new OpenCvSharp.Rect(988, 424, 44, 66), SyntheticFaces.Skin, -1);
        OpenCvSharp.Cv2.Rectangle(canvas, new OpenCvSharp.Rect(900, 486, 220, 160), SyntheticFaces.Skin, -1);
        OpenCvSharp.Cv2.ImEncode(".jpg", canvas, out var jpeg, new OpenCvSharp.ImageEncodingParam(OpenCvSharp.ImwriteFlags.JpegQuality, 95));

        var frame = FrameAnalyzer.CreateDefault().Analyze(new PreviewImage(jpeg, 2048, 1536, PreviewSource.JpegFile), ExifOrientation.Normal).Analysis;

        Assert.Empty(frame.Faces);
    }

    [Fact]
    public void Tilted_horizon_is_measured_on_the_analysis_frame()
    {
        // Aşama 32: yön düzeltilmiş analiz karesinde; deniz ufku 4° sağa doğru alçalıyor.
        using var canvas = new OpenCvSharp.Mat(1536, 2048, OpenCvSharp.MatType.CV_8UC3, OpenCvSharp.Scalar.All(210));
        var slope = Math.Tan(4 * Math.PI / 180);
        OpenCvSharp.Point At(int x) => new(x, (int)(768 + ((x - 1024) * slope)));
        OpenCvSharp.Cv2.FillPoly(canvas, [[At(-10), At(2058), new OpenCvSharp.Point(2058, 1546), new OpenCvSharp.Point(-10, 1546)]], new OpenCvSharp.Scalar(90, 60, 30));
        OpenCvSharp.Cv2.ImEncode(".jpg", canvas, out var jpeg, new OpenCvSharp.ImageEncodingParam(OpenCvSharp.ImwriteFlags.JpegQuality, 95));

        var frame = _analyzer.Analyze(new PreviewImage(jpeg, 2048, 1536, PreviewSource.JpegFile), ExifOrientation.Normal).Analysis;

        Assert.NotNull(frame.Horizon);
        Assert.InRange(frame.Horizon.Value, 3.6, 4.4);
    }

    [Fact]
    public void White_shirt_under_a_well_exposed_face_is_not_overexposed()
    {
        // Aşama 12: yüz bulunmuş ve patlak değilse giysideki patlak tek başına "aşırı aydınlık" saymaz (göreceli kural kalır).
        using var canvas = SyntheticFaces.Canvas(2048, 1536);
        SyntheticFaces.Draw(canvas, new OpenCvSharp.Rect(800, 200, 360, 460), EyeState.Open);
        OpenCvSharp.Cv2.Rectangle(canvas, new OpenCvSharp.Rect(500, 800, 1000, 500), OpenCvSharp.Scalar.All(255), -1);
        OpenCvSharp.Cv2.ImEncode(".jpg", canvas, out var jpeg, new OpenCvSharp.ImageEncodingParam(OpenCvSharp.ImwriteFlags.JpegQuality, 95));

        var frame = FrameAnalyzer.CreateDefault().Analyze(new PreviewImage(jpeg, 2048, 1536, PreviewSource.JpegFile), ExifOrientation.Normal).Analysis;

        Assert.NotEmpty(frame.Faces);
        Assert.True(frame.Exposure.ClippedRatio > 0.08, $"patlak {frame.Exposure.ClippedRatio:P1}");
        Assert.Equal(Ayikla.Core.Analysis.ExposureFlag.None, frame.Exposure.Flag);
    }

    /// <summary>Boyun ve gövdeyle birleşik yüz (yalnız göz çifti geçişi bulur) ya da tek başına yüz (bileşen geçişi).</summary>
    private static PreviewImage MergedFacePreview(EyeState eyes, bool merged)
    {
        using var canvas = SyntheticFaces.Canvas(2048, 1536);
        SyntheticFaces.Draw(canvas, new OpenCvSharp.Rect(800, 300, 360, 460), eyes);
        if (merged)
        {
            OpenCvSharp.Cv2.Rectangle(canvas, new OpenCvSharp.Rect(900, 740, 160, 240), SyntheticFaces.Skin, -1);
            OpenCvSharp.Cv2.Rectangle(canvas, new OpenCvSharp.Rect(600, 960, 760, 576), SyntheticFaces.Skin, -1);
        }

        OpenCvSharp.Cv2.ImEncode(".jpg", canvas, out var jpeg, new OpenCvSharp.ImageEncodingParam(OpenCvSharp.ImwriteFlags.JpegQuality, 95));
        return new PreviewImage(jpeg, 2048, 1536, PreviewSource.JpegFile);
    }

    [Fact]
    public void Eye_pair_face_openness_is_comparable_to_component_face()
    {
        // Seride aynı kişi bir karede bileşen, öbüründe göz çifti geçişiyle bulunabilir; göreceli kural (Bölüm 5.5.3) iki
        // açıklığı karşılaştırır. Göz çifti geçişinin göz kutusu yalnız koyu lekedir (göz akı hariç): ölçüm penceresi göz
        // akını kapsamazsa açık göz kapalı görünür.
        var analyzer = FrameAnalyzer.CreateDefault();
        var component = Assert.Single(analyzer.Analyze(MergedFacePreview(EyeState.Open, merged: false), ExifOrientation.Normal).Analysis.Faces).Eyes!.Openness;
        var open = Assert.Single(analyzer.Analyze(MergedFacePreview(EyeState.Open, merged: true), ExifOrientation.Normal).Analysis.Faces).Eyes!.Openness;
        var closed = Assert.Single(analyzer.Analyze(MergedFacePreview(EyeState.Closed, merged: true), ExifOrientation.Normal).Analysis.Faces).Eyes!.Openness;

        Assert.True(open >= 0.8 * component, $"göz çifti açık {open:F2}, bileşen açık {component:F2}");
        Assert.True(closed < 0.5 * open, $"göz çifti kapalı {closed:F2}, açık {open:F2}");
    }

    [Fact]
    public void Face_with_small_eyes_has_no_eye_result()
    {
        // 2048 kaynakta 160 px yüz: analizde 80 px (göz analizine girer), kaynakta göz ~35 px. Bu çözünürlükte ölçü açık ile
        // kapalıyı ayırmaz (Aşama 9): yüz bulunur, göz sonucu yoktur.
        var frame = FrameAnalyzer.CreateDefault().Analyze(FacePreview(2048, 1536, new OpenCvSharp.Rect(900, 600, 160, 208)), ExifOrientation.Normal).Analysis;

        var face = Assert.Single(frame.Faces);
        Assert.Null(face.Eyes);
    }

    [Fact]
    public void Closed_eyes_score_low_through_the_pipeline()
    {
        var frame = FrameAnalyzer.CreateDefault()
            .Analyze(FacePreview(2048, 1536, new OpenCvSharp.Rect(800, 400, 400, 520), EyeState.Closed), ExifOrientation.Normal)
            .Analysis;

        Assert.True(Assert.Single(frame.Faces).Eyes!.Openness <= 0.25);
    }

    [Fact]
    public void Faceless_frame_is_not_decoded_twice()
    {
        var analyzer = FrameAnalyzer.CreateDefault();
        var jpeg = TestImages.Jpeg(2048, 1536);
        Assert.True(JpegInfo.TryReadSize(jpeg, out var w, out var h));

        var frame = analyzer.Analyze(new PreviewImage(jpeg, w, h, PreviewSource.JpegFile), ExifOrientation.Normal).Analysis;

        Assert.Empty(frame.Faces);
        Assert.Null(frame.Sharpness.FaceScore);
        Assert.Equal(0, analyzer.FullDecodeCount);
    }

    [Fact]
    public void Face_sharpness_adds_no_full_decode_of_its_own()
    {
        // Büyük önizlemede göz analizi için dar yüz (1024'te 48 px, tam çözünürlükte 192 px): yalnız yüz keskinliği için
        // ikinci tam çözme yapılmaz (hız, Bölüm 7.5); kare skoru yüz ağırlıklı kalır.
        var analyzer = FrameAnalyzer.CreateDefault();

        var frame = analyzer.Analyze(FacePreview(4096, 3072, new OpenCvSharp.Rect(1600, 1200, 192, 248)), ExifOrientation.Normal).Analysis;

        var face = Assert.Single(frame.Faces);
        Assert.Null(face.Eyes);
        Assert.Null(frame.Sharpness.FaceScore);
        Assert.Equal(0, analyzer.FullDecodeCount);
    }

    [Fact]
    public void Small_face_weights_sharpness_but_skips_eyes()
    {
        // 640×480 önizleme: 48 px yüz alan sınırını geçer ama göz analizi (< 60 px) ve ölçek normalize yüz keskinliği
        // (tam çözünürlükte < 128 px, Aşama 7.1) için çok dar; kare skoru yine yüz ağırlıklıdır.
        var analyzer = FrameAnalyzer.CreateDefault();

        var frame = analyzer.Analyze(FacePreview(640, 480, new OpenCvSharp.Rect(300, 200, 48, 62)), ExifOrientation.Normal).Analysis;

        var face = Assert.Single(frame.Faces);
        Assert.Null(face.Eyes);
        Assert.Null(frame.Sharpness.FaceScore);
        Assert.Equal(0, analyzer.FullDecodeCount);
    }

    [Theory]
    [InlineData(4, 4)]
    [InlineData(1, 1)]
    [InlineData(3, 200)]
    public void Tiny_or_extreme_aspect_preview_is_analyzed(int width, int height)
    {
        var jpeg = TestImages.Jpeg(width, height);
        Assert.True(JpegInfo.TryReadSize(jpeg, out var w, out var h));

        var result = _analyzer.Analyze(new PreviewImage(jpeg, w, h, PreviewSource.JpegFile), ExifOrientation.Normal);

        Assert.Equal((width, height), (result.Analysis.Width, result.Analysis.Height));
    }

    [Fact]
    public void Undecodable_preview_throws_preview_extraction_exception()
    {
        var broken = new PreviewImage([0xFF, 0xD8, 0x00], 100, 100, PreviewSource.JpegFile);

        Assert.Throws<PreviewExtractionException>(() => _analyzer.Analyze(broken, ExifOrientation.Normal));
    }

    [Fact]
    public void Concurrent_full_decodes_are_capped()
    {
        // Bulgu F6: 15 analizörün hepsi aynı anda 24 MP tam çözme yaparsa özel bellek 3 GB'a çıkıyordu. Tam çözme
        // aynı anda en fazla MaxConcurrentFullDecodes ile sınırlı; analizin geri kalanı paralel sürer.
        var analyzer = FrameAnalyzer.CreateDefault();
        var preview = FacePreview(4096, 3072, new OpenCvSharp.Rect(1600, 800, 800, 1040));

        Parallel.For(0, 48, new ParallelOptions { MaxDegreeOfParallelism = 16 }, _ => analyzer.Analyze(preview, ExifOrientation.Normal));

        Assert.Equal(48, analyzer.FullDecodeCount);
        Assert.InRange(analyzer.PeakConcurrentFullDecodes, 1, FrameAnalyzer.MaxConcurrentFullDecodes);
    }

    /// <summary>Sol yarısı keskin doku, sağ yarısı aynı dokunun bulanığı (saklanan piksel düzeninde).</summary>
    private static PreviewImage HalfSharpPreview(int width = 2400, int height = 1600)
    {
        // Şekilli doku (daireler, çizgiler): gerçek sahne gibi bulanıklaşınca da kontrastı kalır (Aşama 24 ayrıntı oranı).
        using var image = TestImages.Texture(width, height);
        using var right = new OpenCvSharp.Mat(image, new OpenCvSharp.Rect(width / 2, 0, width / 2, height));
        OpenCvSharp.Cv2.GaussianBlur(right, right, new OpenCvSharp.Size(0, 0), 6);
        return new PreviewImage(image.ImEncode(".jpg"), width, height, PreviewSource.JpegFile);
    }

    [Fact]
    public void Focus_point_sharpness_is_measured_where_the_camera_focused()
    {
        // Aşama 23: kare keskinliği en keskin hücrelerden gelir; kameranın odaklandığı yer ayrıca ölçülür.
        var preview = HalfSharpPreview();

        var sharp = _analyzer.Analyze(preview, ExifOrientation.Normal, new FocusPoint(0.25, 0.5)).Analysis.Focus;
        var soft = _analyzer.Analyze(preview, ExifOrientation.Normal, new FocusPoint(0.75, 0.5)).Analysis.Focus;

        Assert.NotNull(sharp?.Score);
        Assert.NotNull(soft?.Score);
        Assert.True(sharp.Score > 2 * soft.Score, $"keskin {sharp.Score}, bulanık {soft.Score}");
    }

    [Fact]
    public void Focus_point_is_measured_in_the_rotated_frame()
    {
        // Kullanıcının karelerinin çoğu dikey: saklanan sol yarı (keskin) Rotate90 sonrası üst yarıdır.
        var preview = HalfSharpPreview();

        var sharp = _analyzer.Analyze(preview, ExifOrientation.Rotate90, new FocusPoint(0.25, 0.5)).Analysis.Focus;
        var soft = _analyzer.Analyze(preview, ExifOrientation.Rotate90, new FocusPoint(0.75, 0.5)).Analysis.Focus;

        Assert.NotNull(sharp);
        Assert.Equal(0.5, sharp.X, 3);
        Assert.Equal(0.25, sharp.Y, 3);
        Assert.True(sharp.Score > 2 * soft!.Score, $"keskin {sharp.Score}, bulanık {soft.Score}");
    }

    [Fact]
    public void Approximate_point_gets_a_larger_window()
    {
        var preview = HalfSharpPreview();

        var exact = _analyzer.Analyze(preview, ExifOrientation.Normal, new FocusPoint(0.25, 0.5)).Analysis.Focus!;
        var grid = _analyzer.Analyze(preview, ExifOrientation.Normal, new FocusPoint(0.25, 0.5, Approximate: true)).Analysis.Focus!;

        Assert.Equal(FrameAnalyzer.FocusWindow, exact.Size, 6);
        Assert.Equal(FrameAnalyzer.ApproximateFocusWindow, grid.Size, 6);
        Assert.True(grid.Approximate);
    }

    [Fact]
    public void Focus_score_is_measured_on_the_analysis_frame()
    {
        // Son inceleme (Aşama 23): odak skoru önizlemenin çözülen boyunda (1024–2047 px, kaynağa göre) ölçülüyordu; pencere
        // kaynağa göre farklı oranda büyütülüyordu. Bölüm 5.1: tüm metrikler aynı (analiz, uzun kenar 1024) çözünürlükte.
        var preview = HalfSharpPreview(2400, 1600);
        using var frame = FrameDecoder.Decode(preview, ExifOrientation.Normal, FrameAnalyzer.AnalysisLongEdge);
        var side = (int)Math.Round(FrameAnalyzer.FocusWindow * frame.Width);
        var expected = new SharpnessAnalyzer().FocusDetail(frame, new OpenCvSharp.Rect((int)Math.Round((0.25 * frame.Width) - (side / 2.0)), (int)Math.Round((0.5 * frame.Height) - (side / 2.0)), side, side));

        var focus = _analyzer.Analyze(preview, ExifOrientation.Normal, new FocusPoint(0.25, 0.5)).Analysis.Focus;

        Assert.Equal(expected, focus!.Score);
    }

    [Fact]
    public void Focus_point_of_a_differently_shaped_image_is_dropped()
    {
        // Son inceleme: kırpılmış / döndürülüp kaydedilmiş dışa aktarım ya da APS-C / 1:1 kipinde kameranın koordinat alanı
        // görüntüyle örtüşmez; nokta arka plana düşer. En-boy oranı %2'den çok farklıysa nokta kullanılmaz.
        var preview = HalfSharpPreview(2400, 1600);

        Assert.Null(_analyzer.Analyze(preview, ExifOrientation.Normal, new FocusPoint(0.25, 0.5, Aspect: 1.0)).Analysis.Focus);
        Assert.Null(_analyzer.Analyze(preview, ExifOrientation.Normal, new FocusPoint(0.25, 0.5, Aspect: 4160 / 6240.0)).Analysis.Focus);
        Assert.NotNull(_analyzer.Analyze(preview, ExifOrientation.Rotate90, new FocusPoint(0.25, 0.5, Aspect: 6240 / 4160.0)).Analysis.Focus);
    }

    [Fact]
    public void No_focus_point_means_no_focus_measurement()
    {
        Assert.Null(_analyzer.Analyze(HalfSharpPreview(), ExifOrientation.Normal).Analysis.Focus);
    }
}
