using Ayikla.Core.Analysis;
using Ayikla.Core.Imaging;
using Ayikla.Imaging.Analysis;
using Ayikla.Imaging.Metadata;
using Ayikla.Imaging.Preview;
using Ayikla.Imaging.Tests.Samples;

namespace Ayikla.Imaging.Tests.Analysis;

/// <summary>
/// Aşama 26 (Kural 1 istisnası, kullanıcı onayı 2026-11-27): yerel YuNet yüz bulucu ve MediaPipe Face Mesh V2 göz kapağı
/// noktaları. Model dosyaları yoksa uygulama kural tabanlı çalışır.
/// </summary>
public sealed class LocalFaceModelsTests
{
    private static LocalFaceModels Models() =>
        LocalFaceModels.TryLoad(LocalFaceModels.DefaultDirectory) ?? throw new InvalidOperationException("models/ çıktıya kopyalanmadı");

    [Fact]
    public void Missing_model_files_mean_rule_based_analysis()
    {
        var missing = Path.Combine(Path.GetTempPath(), "ayikla-model-yok-" + Guid.NewGuid().ToString("N"));

        Assert.Null(LocalFaceModels.TryLoad(missing));
        Assert.Contains("bulunamadı", LocalFaceModels.Load(missing).Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Files_with_the_right_names_but_other_content_are_not_loaded()
    {
        // Aşama 26 incelemesi: "yalnız listelenen modeller" kuralı yayında da geçerli olsun: SHA-256 yüklerken denetlenir.
        var dir = Directory.CreateTempSubdirectory("ayikla-model").FullName;
        try
        {
            File.Copy(Path.Combine(LocalFaceModels.DefaultDirectory, LocalFaceModels.DetectorFile), Path.Combine(dir, LocalFaceModels.DetectorFile));
            File.Copy(Path.Combine(LocalFaceModels.DefaultDirectory, LocalFaceModels.DetectorFile), Path.Combine(dir, LocalFaceModels.MeshFile));

            Assert.Null(LocalFaceModels.TryLoad(dir));
            var (models, problem) = LocalFaceModels.Load(dir);
            Assert.Null(models);
            Assert.Contains("SHA-256", problem, StringComparison.Ordinal); // "bulunamadı" değil (Aşama 27 incelemesi)
        }
        finally
        {
            Directory.Delete(dir, recursive: true); // yalnızca testin geçici klasörü
        }
    }

    [Fact]
    public void Model_files_ship_next_to_the_application()
    {
        using var models = LocalFaceModels.TryLoad(LocalFaceModels.DefaultDirectory);

        Assert.NotNull(models);
    }

    [Fact]
    public void Model_copies_are_bounded_whatever_threads_run_the_analysis()
    {
        // Son inceleme: iş parçacığı başına kopya (ThreadLocal) havuz iş parçacığı sayısı kadar büyüyor ve bırakılmıyordu;
        // her kopya ~37 MB (15 kopya ~560 MB, tekrar eden analizlerde 1 GB üstü). Kopya sayısı analiz işçisiyle sınırlı.
        using var models = LocalFaceModels.TryLoad(LocalFaceModels.DefaultDirectory, maxWorkers: 2)!;
        using var texture = TestImages.Texture(640, 480);

        Parallel.For(0, 32, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ => models.Detect(texture));

        Assert.InRange(models.CreatedWorkers, 1, 2);
    }

    [Fact]
    public void Faceless_image_has_no_model_faces()
    {
        using var models = Models();
        using var texture = TestImages.Texture(1024, 683);

        Assert.Empty(models.Detect(texture));
    }

    [Fact]
    public void Rule_measure_stands_in_when_the_mesh_cannot_measure_the_eyes()
    {
        // Son inceleme: el yüzün yarısını kapatınca / baş çok dönükken mesh ölçemiyor; örtülen kural yüzünün kapalı göz
        // ölçüsü kayboluyordu (ana dalda yakalanan durum). Kural ölçüsü yüzün göz sonucu olur.
        var bounds = new OpenCvSharp.Rect(10, 10, 80, 100);
        var rule = new EyeResult(0.05, []);

        var noMesh = FrameAnalyzer.WithRuleEyes(new FaceAnalysis(bounds, null, ByModel: true), rule);
        var withMesh = FrameAnalyzer.WithRuleEyes(new FaceAnalysis(bounds, new EyeResult(0.02, []), ByModel: true), rule);

        Assert.Equal((rule, false, (double?)null), (noMesh.Eyes, noMesh.ByModel, noMesh.RuleOpenness));
        Assert.Equal((0.02, true, (double?)0.05), (withMesh.Eyes!.Openness, withMesh.ByModel, withMesh.RuleOpenness));
    }

    [Fact]
    public void Rule_face_joins_the_nearest_model_face_in_a_crowd()
    {
        // Aşama 26 incelemesi: yan yana başlarda genişletilmiş model kutuları örtüşüyor; kural yüzü ilk kutuya veriliyor,
        // B kişisinin kural ölçüsü A'nın ikinci kanıtı oluyordu. En yakın merkezli model yüzüne verilir.
        FaceCandidate Model(int x) => new(new OpenCvSharp.Rect(x, 0, 100, 100), default, default, 0.9, ByModel: true);
        var rule = new FaceCandidate(new OpenCvSharp.Rect(60, 10, 80, 80), default, default, 0.7); // merkez 100: iki kutunun da içinde

        var (faces, covered) = FrameAnalyzer.Merge([Model(0), Model(60)], [rule]);

        Assert.Equal(2, faces.Count);
        Assert.Equal(rule, Assert.Single(covered).Value);
        Assert.Equal(1, covered.Keys.Single());
    }

    [Theory]
    [InlineData(0.10, 0.0)]
    [InlineData(0.15, 0.0)]
    [InlineData(0.19, 0.2)]
    [InlineData(0.25, 0.5)]
    [InlineData(0.35, 1.0)]
    [InlineData(0.50, 1.0)]
    public void Eye_aspect_ratio_maps_to_openness(double ear, double openness)
    {
        // Düğün seti: kapalı / kısık göz EAR 0,15–0,21, açık 0,24–0,34. Orta'nın tekil eşiği (açıklık 0,20) EAR 0,19'a düşer.
        Assert.Equal(openness, LocalFaceModels.Openness(ear), 6);
    }

    [WeddingShootFact]
    public void Closed_eyes_score_below_open_eyes_on_marked_wedding_faces()
    {
        // Kural tabanlı göz ölçüsü bu ışıkta 29 işaretli yüzden 9'unu ölçebiliyordu; kapalı gözlerin çoğu bulunamıyordu.
        using var models = Models();
        var reader = new MetadataReader();
        var open = new List<double>();
        var closed = new List<double>();
        foreach (var (file, marks) in WeddingShoot.Faces)
        {
            var path = Path.Combine(WeddingShoot.Directory, file);
            var meta = reader.Read(path) ?? PhotoMetadata.Empty;
            var preview = new JpegFilePreviewExtractor().ExtractAsync(path, CancellationToken.None).GetAwaiter().GetResult();
            using var full = FrameDecoder.Decode(preview, meta.Orientation, int.MaxValue);
            using var frame = FrameDecoder.Resize(full, FrameAnalyzer.AnalysisLongEdge);
            var faces = models.Detect(frame);
            foreach (var mark in marks.Where(m => m.Eyes != EyeMark.Unsure))
            {
                var face = faces.FirstOrDefault(f => f.Bounds.Contains(new OpenCvSharp.Point((int)(mark.LeftEye.X * frame.Width), (int)(mark.LeftEye.Y * frame.Height)))
                    && f.Bounds.Contains(new OpenCvSharp.Point((int)(mark.RightEye.X * frame.Width), (int)(mark.RightEye.Y * frame.Height))));
                if (face is not null && models.Eyes(frame, face) is { } eyes) // uygulamadaki gibi analiz karesinde (son inceleme)
                {
                    (mark.Eyes == EyeMark.Closed ? closed : open).Add(eyes.Openness);
                }
            }
        }

        Assert.True(open.Count >= 15, $"ölçülen açık göz {open.Count}");
        Assert.True(closed.Count >= 3, $"ölçülen kapalı göz {closed.Count}");
        Assert.True(closed.Max() < open.Order().ElementAt(1), $"kapalı en yüksek {closed.Max():F2}, açık en düşük ikinci {open.Order().ElementAt(1):F2}");
        Assert.True(closed.Average() < 0.5 * open.Average(), $"kapalı ort. {closed.Average():F2}, açık ort. {open.Average():F2}");
    }

    [WeddingShootFact]
    public void Frame_analysis_uses_the_models_and_keeps_rule_faces_they_miss()
    {
        // DSC08881: gelinin gözü kapalı; DSC03301: YuNet bulmuyor, kural tabanlı bulucu buluyor (kapalı göz 0,05).
        using var models = Models();
        var analyzer = FrameAnalyzer.CreateDefault(new FaceDetectionOptions { LocalModels = true }, models);
        var reader = new MetadataReader();
        FrameAnalysis Analyze(string file)
        {
            var path = Path.Combine(WeddingShoot.Directory, file);
            var meta = reader.Read(path) ?? PhotoMetadata.Empty;
            var preview = new JpegFilePreviewExtractor().ExtractAsync(path, CancellationToken.None).GetAwaiter().GetResult();
            return analyzer.Analyze(preview, meta.Orientation, meta.Focus).Analysis;
        }

        FaceAnalysis? Marked(FrameAnalysis frame, string file) => WeddingShoot.Faces[file]
            .Select(m => frame.Faces.FirstOrDefault(f =>
                f.Bounds.Contains(new OpenCvSharp.Point((int)(m.LeftEye.X * frame.Width), (int)(m.LeftEye.Y * frame.Height)))))
            .FirstOrDefault(f => f is not null);

        var closed = Marked(Analyze("DSC08881.JPG"), "DSC08881.JPG");
        Assert.NotNull(closed?.Eyes);
        Assert.True(closed.Eyes.Openness < 0.2, $"kapalı göz açıklığı {closed.Eyes.Openness:F2}");

        var ruleOnly = Marked(Analyze("DSC03301.JPG"), "DSC03301.JPG");
        Assert.NotNull(ruleOnly?.Eyes);
        Assert.True(ruleOnly.Eyes.Openness < 0.2, $"kural tabanlı kapalı göz {ruleOnly.Eyes.Openness:F2}");

        var open = Marked(Analyze("DSC03269.JPG"), "DSC03269.JPG");
        Assert.True(open?.Eyes?.Openness > 0.4, $"açık göz açıklığı {open?.Eyes?.Openness:F2}");
    }
}
