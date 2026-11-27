using Ayikla.Core.Analysis;
using Ayikla.Core.Review;
using OpenCvSharp;

namespace Ayikla.Core.Tests.Analysis;

public class FaceModelsTests
{
    [Fact]
    public void Scale_multiplies_every_rectangle()
    {
        var face = new FaceCandidate(new Rect(10, 20, 100, 130), new Rect(30, 50, 20, 10), new Rect(70, 50, 20, 10), 0.8);

        var scaled = face.Scale(2);

        Assert.Equal(new Rect(20, 40, 200, 260), scaled.Bounds);
        Assert.Equal(new Rect(60, 100, 40, 20), scaled.LeftEye);
        Assert.Equal(new Rect(140, 100, 40, 20), scaled.RightEye);
        Assert.Equal(0.8, scaled.Fill);
    }

    [Fact]
    public void Analysis_with_and_without_local_models_is_cached_separately()
    {
        // Aşama 26: model dosyaları sonradan eklenir ya da silinirse eski sonuç yeni durumda kullanılmasın.
        var options = new FaceDetectionOptions();

        Assert.NotEqual(AnalysisVersion.Key(options), AnalysisVersion.Key(options with { LocalModels = true }));
    }

    [Fact]
    public void Analysis_version_is_bumped_for_real_shoot_faces()
    {
        Assert.Equal(14, AnalysisVersion.Current); // Aşama 27: Nikon bayt sırası, kalabalıkta kural yüzü eşleşmesi
    }

    [Fact]
    public void PhotoMetrics_sharpness_does_not_depend_on_face_detection()
    {
        // Yüz bulunan karede skor yüz ağırlıklıdır (çoğunlukla düz ten → düşük). Kareler arası karşılaştırma
        // (segment z-skoru, önerilen kare) yüz bulunmayan karelerle adil olmalı: en keskin 3 hücrenin ortalaması.
        var cells = Enumerable.Range(0, 36).Select(i => (double)i).ToArray(); // en keskin 3: 35, 34, 33 → 34
        var withFace = new SharpnessResult(0.7 * 5 + 0.3 * 34, cells, 6, 5, 0.3, 45, BlurKind.Defocus);
        var exposure = new ExposureResult(88, 0.01, 0.02, 0, 0, 0, new int[256], ExposureFlag.None);
        var frame = new FrameAnalysis(withFace, exposure, 1, 1024, 683, [new FaceAnalysis(new Rect(400, 100, 200, 260), null)]);

        var metrics = PhotoMetrics.From("a.NEF", frame, null);

        Assert.Equal(34, metrics.Sharpness, 9);
        Assert.Equal(5, metrics.FaceSharpness);
    }

    [Fact]
    public void PhotoMetrics_normalizes_faces_and_copies_dhash()
    {
        var sharpness = new SharpnessResult(321, new double[36], 6, 250, 0.3, 45, BlurKind.Defocus);
        var exposure = new ExposureResult(88, 0.01, 0.02, 0, 0, 0, new int[256], ExposureFlag.None);
        var eyes = new EyeResult(0.72, []);
        FaceAnalysis[] faces = [new(new Rect(412, 100, 200, 260), eyes), new(new Rect(10, 10, 40, 50), null)];
        var frame = new FrameAnalysis(sharpness, exposure, 0xABCDUL, 1024, 683, faces);

        var metrics = PhotoMetrics.From("a.NEF", frame, null);

        Assert.Equal(0xABCDUL, metrics.DHash);
        Assert.NotNull(metrics.Faces);
        Assert.Equal(2, metrics.Faces!.Count);
        var first = metrics.Faces[0];
        Assert.Equal(0.5, first.CenterX, 6);
        Assert.Equal(230 / 683.0, first.CenterY, 6);
        Assert.Equal(200 / 1024.0, first.Width, 6);
        Assert.Equal(0.72, first.Openness);
        Assert.Null(metrics.Faces[1].Openness);
    }
}
