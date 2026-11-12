using Ayikla.Core.Analysis;
using Ayikla.Core.Imaging;
using Ayikla.Imaging.Analysis;
using Ayikla.Imaging.Preview;
using Ayikla.Imaging.Tests.Samples;
using OpenCvSharp;
using static Ayikla.Imaging.Tests.TestImages;

namespace Ayikla.Imaging.Tests.Analysis;

public class SharpnessAnalyzerTests
{
    private static readonly double[] Sigmas = [0, 0.5, 1, 2, 3, 5, 8];
    private readonly SharpnessAnalyzer _analyzer = new();

    private SharpnessResult Analyze(Mat bgr, IReadOnlyList<Rect>? faces = null)
    {
        using var gray = ToGray(bgr);
        return _analyzer.Analyze(gray, faces);
    }

    private void AssertStrictlyDecreasing(Mat source)
    {
        var scores = Sigmas.Select(sigma =>
        {
            using var blurred = GaussianBlurred(source, sigma);
            return Analyze(blurred).Score;
        }).ToList();

        for (var i = 1; i < scores.Count; i++)
        {
            Assert.True(scores[i] < scores[i - 1], $"σ={Sigmas[i]}: {scores[i]:F1} ≥ σ={Sigmas[i - 1]}: {scores[i - 1]:F1}");
        }
    }

    [Fact]
    public void Score_decreases_monotonically_with_gaussian_blur()
    {
        using var texture = Texture(1024, 768);
        AssertStrictlyDecreasing(texture);
    }

    [SampleFact]
    public async Task Score_decreases_monotonically_on_real_photo()
    {
        var preview = await new LibRawPreviewExtractor(Ayikla.Core.NullAppLog.Instance).ExtractAsync(SampleFiles.Path("nikon_z6.NEF"), CancellationToken.None);
        using var frame = FrameDecoder.Decode(preview, ExifOrientation.Normal, 1024);
        AssertStrictlyDecreasing(frame);
    }

    [Fact]
    public void Returns_36_cells_and_top3_mean()
    {
        using var texture = Texture(1024, 768);

        var result = Analyze(texture);

        Assert.Equal(6, result.GridSize);
        Assert.Equal(36, result.CellScores.Count);
        Assert.Equal(result.CellScores.OrderDescending().Take(3).Average(), result.Score, precision: 6);
    }

    [Fact]
    public void Shallow_depth_of_field_keeps_high_score()
    {
        // Portre: arka plan bilerek bulanık, özne (sağ üst 1/6) keskin. Tüm karenin ortalaması bu kareyi cezalandırırdı.
        using var sharp = Texture(1024, 768);
        using var blurred = GaussianBlurred(sharp, 6);
        using var portrait = blurred.Clone();
        var subject = new Rect(1024 * 2 / 3, 0, 1024 / 3, 768 / 2);
        using (var region = new Mat(sharp, subject))
        {
            region.CopyTo(new Mat(portrait, subject));
        }

        var result = Analyze(portrait);

        // Sentetik doku düzgün dağılmıyor; özne bölgesi aynı bölgenin tamamen keskin halindeki skorla karşılaştırılır.
        var sharpCells = Analyze(sharp).CellScores;
        int[] subjectCells = [4, 5, 10, 11, 16, 17]; // sağ 2 sütun × üst 3 satır
        var subjectScore = subjectCells.Select(i => sharpCells[i]).OrderDescending().Take(3).Average();

        Assert.True(result.Score >= 0.9 * subjectScore, $"portre {result.Score:F1}, özne bölgesi {subjectScore:F1}");
        Assert.True(result.Score >= 5 * Analyze(blurred).Score);
        Assert.True(result.Score >= 5 * result.CellScores.Average(), "tüm karenin ortalaması kullanılmamalı (Bölüm 5.2)");
    }

    [Fact]
    public void Cell_scores_map_where_the_blur_is()
    {
        using var sharp = Texture(1024, 768);
        using var blurred = GaussianBlurred(sharp, 6);
        using var half = sharp.Clone();
        var left = new Rect(0, 0, 512, 768);
        using (var region = new Mat(blurred, left))
        {
            region.CopyTo(new Mat(half, left));
        }

        var cells = Analyze(half).CellScores;
        double Column(int c) => Enumerable.Range(0, 6).Average(r => cells[(r * 6) + c]);

        Assert.True(Enumerable.Range(0, 3).Average(Column) < 0.2 * Enumerable.Range(3, 3).Average(Column));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(45)]
    [InlineData(90)]
    [InlineData(135)]
    public void Motion_blur_is_labelled_motion(double angle)
    {
        using var texture = Texture(1024, 768);
        using var moved = MotionBlurred(texture, 31, angle);

        var result = Analyze(moved);

        Assert.Equal(BlurKind.Motion, result.Kind);
        var error = Math.Abs(result.MotionAngleDegrees - angle) % 180;
        Assert.True(Math.Min(error, 180 - error) <= 15, $"açı {result.MotionAngleDegrees:F0}°, beklenen {angle}°");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    public void Gaussian_blur_is_labelled_defocus(double sigma)
    {
        using var texture = Texture(1024, 768);
        using var blurred = GaussianBlurred(texture, sigma);

        Assert.Equal(BlurKind.Defocus, Analyze(blurred).Kind);
    }

    public static TheoryData<string> AllRaw => SampleFiles.AllRaw;

    private static async Task<Mat> RealFrame(string file)
    {
        var preview = await new LibRawPreviewExtractor(Ayikla.Core.NullAppLog.Instance).ExtractAsync(SampleFiles.Path(file), CancellationToken.None);
        return FrameDecoder.Decode(preview, ExifOrientation.Normal, 1024);
    }

    [SampleTheory]
    [MemberData(nameof(AllRaw))]
    public async Task Strong_defocus_on_real_photo_is_labelled_defocus(string file)
    {
        // Sahnenin kendi yapısı (bina, ufuk) yön histogramını yanıltıyordu; ölçek oranı yöntemi bunu ayırmalı.
        using var frame = await RealFrame(file);
        using var blurred = GaussianBlurred(frame, 4);

        Assert.Equal(BlurKind.Defocus, Analyze(blurred).Kind);
    }

    [SampleTheory]
    [MemberData(nameof(AllRaw))]
    public async Task Camera_shake_on_real_photo_is_labelled_motion(string file)
    {
        using var frame = await RealFrame(file);
        using var shaken = MotionBlurred(frame, 7, 120);

        // Yalnızca etiket doğrulanır: gerçek fotoğrafta sahnenin yapısı açı tahminini ~25°'ye kadar kaydırabiliyor
        // (ölçüm: ledger, Task 3). Açı doğruluğu sentetik dokuda ±15° ile sınanır.
        Assert.Equal(BlurKind.Motion, Analyze(shaken).Kind);
    }

    /// <summary>
    /// Gerçek fotoğraflarda hareket / odak dışı ayrımının dürüst doğruluk tabanı: 9 örnek × uzunluk (7, 15, 31) ×
    /// açı (0–150°, 30° adım) = 162 hareket vakasının en az %90'ı "Motion"; güçlü odak dışı (σ = 4) %100 "Defocus".
    /// Bilinen sınırlamalar (bağımsız inceleme ölçümü): Canon 5D4 sahnesinde 30°/150° ve uzun hareketin 60°/120°
    /// açıları 0,09–0,15 okunur (8 hata); hafif odak dışı (σ 1–2) Pentax / Olympus sahnelerinde 0,19–0,22 okunup
    /// "Motion" sayılabilir. Etiket bilgi amaçlıdır, tek başına eleme sebebi değildir (Bölüm 5.2).
    /// </summary>
    [SampleFact]
    public async Task Motion_label_accuracy_floor_on_real_photos()
    {
        var motionCorrect = 0;
        var motionTotal = 0;
        var defocusWrong = new List<string>();
        foreach (var file in SampleFiles.RawFileNames)
        {
            using var frame = await RealFrame(file);
            foreach (var length in new[] { 7, 15, 31 })
            {
                foreach (var angle in new[] { 0, 30, 60, 90, 120, 150 })
                {
                    using var moved = MotionBlurred(frame, length, angle);
                    motionTotal++;
                    if (Analyze(moved).Kind == BlurKind.Motion)
                    {
                        motionCorrect++;
                    }
                }
            }

            using var defocused = GaussianBlurred(frame, 4);
            if (Analyze(defocused).Kind != BlurKind.Defocus)
            {
                defocusWrong.Add(file);
            }
        }

        Assert.True(motionCorrect >= 0.9 * motionTotal, $"hareket doğruluğu {motionCorrect}/{motionTotal}");
        Assert.Empty(defocusWrong);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 4)]
    [InlineData(5, 5)]
    [InlineData(3, 200)]
    [InlineData(200, 3)]
    public void Frames_smaller_than_the_grid_do_not_throw(int width, int height)
    {
        // 6×6 ızgarada boş hücre oluşur; OpenCV boş bölgede istisna fırlatıyordu.
        using var tiny = Texture(Math.Max(width, 1), Math.Max(height, 1));

        var result = Analyze(tiny);

        Assert.Equal(36, result.CellScores.Count);
        Assert.True(double.IsFinite(result.Score));
    }

    [Fact]
    public void Sharp_texture_is_not_directional()
    {
        using var texture = Texture(1024, 768);

        Assert.Equal(BlurKind.Defocus, Analyze(texture).Kind);
    }

    [Fact]
    public void Face_region_dominates_score()
    {
        // Arka plan keskin, yüz bulanık: odak yanlış yere düşmüş, kare kötü sayılmalı.
        using var sharp = Texture(1024, 768);
        using var blurred = GaussianBlurred(sharp, 6);
        using var image = sharp.Clone();
        var face = new Rect(400, 250, 200, 250);
        using (var region = new Mat(blurred, face))
        {
            region.CopyTo(new Mat(image, face));
        }

        var withoutFace = Analyze(image);
        var withFace = Analyze(image, [face]);

        Assert.Null(withoutFace.FaceScore);
        Assert.NotNull(withFace.FaceScore);
        Assert.True(withFace.Score < 0.5 * withoutFace.Score);
    }
}
