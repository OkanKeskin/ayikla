using Ayikla.Imaging.Analysis;
using OpenCvSharp;
using static Ayikla.Imaging.Tests.Analysis.SyntheticFaces;

namespace Ayikla.Imaging.Tests.Analysis;

/// <summary>
/// Yüz görünüm imzası (Aşama 15): kişiyi karelerde kıyafet, saç ve ten renginden tanımak için. Eğitilmiş model yok;
/// renk histogramıdır, sonuç "olası eşleşme"dir.
/// </summary>
public class AppearanceSignatureTests
{
    private static readonly Scalar Hair = new(25, 30, 40);

    /// <summary>Kişi: saç, yüz ve yüzün altında kıyafet.</summary>
    private static Rect Person(Mat canvas, Rect face, Scalar clothing)
    {
        Cv2.Rectangle(canvas, new Rect(face.X - (face.Width / 10), face.Y - (face.Height / 3), face.Width * 6 / 5, face.Height / 2), Hair, -1);
        Draw(canvas, face, EyeState.Open);
        Cv2.Rectangle(canvas, new Rect(face.X - (face.Width / 2), face.Bottom, face.Width * 2, face.Height * 3 / 2), clothing, -1);
        return face;
    }

    private static double L1(float[] a, float[] b) => a.Zip(b).Sum(p => Math.Abs(p.First - p.Second));

    [Fact]
    public void Histograms_are_normalized()
    {
        using var canvas = Canvas(1024, 768);
        var face = Person(canvas, new Rect(400, 150, 120, 156), Scalar.All(245));

        var a = AppearanceSignature.Compute(canvas, face);

        Assert.Equal(AppearanceSignature.Bins, a.Clothing.Length);
        Assert.Equal(AppearanceSignature.Bins, a.Hair.Length);
        Assert.Equal(1.0, a.Clothing.Sum(), 3);
        Assert.Equal(1.0, a.Hair.Sum(), 3);
        Assert.Equal(2, a.Skin.Length);
    }

    [Fact]
    public void Same_person_in_two_frames_has_close_signatures()
    {
        using var first = Canvas(1024, 768);
        using var second = Canvas(1024, 768);
        var a = AppearanceSignature.Compute(first, Person(first, new Rect(200, 100, 120, 156), Scalar.All(245)));
        var b = AppearanceSignature.Compute(second, Person(second, new Rect(650, 180, 90, 117), Scalar.All(245)));

        Assert.True(L1(a.Clothing, b.Clothing) < 0.3, $"kıyafet {L1(a.Clothing, b.Clothing):F2}");
        Assert.True(L1(a.Hair, b.Hair) < 0.5, $"saç {L1(a.Hair, b.Hair):F2}");
    }

    [Fact]
    public void Bride_and_groom_signatures_differ()
    {
        using var canvas = Canvas(1024, 768);
        var bride = AppearanceSignature.Compute(canvas, Person(canvas, new Rect(200, 100, 120, 156), Scalar.All(245)));
        var groom = AppearanceSignature.Compute(canvas, Person(canvas, new Rect(650, 100, 120, 156), new Scalar(20, 20, 22)));

        Assert.True(L1(bride.Clothing, groom.Clothing) > 1.5, $"kıyafet {L1(bride.Clothing, groom.Clothing):F2}");
    }

    [Fact]
    public void Clothing_outside_the_frame_gives_empty_histogram()
    {
        // Yakın plan: yüz karenin altına dayanır, kıyafet kadrajda yok.
        using var canvas = Canvas(1024, 768);
        var face = new Rect(450, 600, 120, 168);
        Draw(canvas, face, EyeState.Open);

        var a = AppearanceSignature.Compute(canvas, face);

        Assert.Empty(a.Clothing);
        Assert.Equal(AppearanceSignature.Bins, a.Hair.Length);
    }

    [Fact]
    public void Darker_exposure_of_the_same_person_stays_close()
    {
        // Aşama 16: etiketli çekimde aynı kişinin "çok karanlık" kareleri ayrı kişi sanılıyordu. Kıyafet ve saç parlaklığı
        // yüzün parlaklığına göre ölçülür: tüm karenin koyulaşması imzayı değiştirmez.
        using var normal = Canvas(1024, 768);
        var face = Person(normal, new Rect(400, 150, 120, 156), new Scalar(200, 200, 205));
        using var dark = new Mat();
        normal.ConvertTo(dark, MatType.CV_8UC3, 0.45);

        var a = AppearanceSignature.Compute(normal, face);
        var b = AppearanceSignature.Compute(dark, face);

        Assert.True(L1(a.Clothing, b.Clothing) < 0.5, $"kıyafet {L1(a.Clothing, b.Clothing):F2}");
        Assert.True(L1(a.Hair, b.Hair) < 0.5, $"saç {L1(a.Hair, b.Hair):F2}");
    }

    [Fact]
    public void Very_dark_frame_of_the_same_person_stays_close()
    {
        // Son inceleme: ten parlaklığı ten maskesinin tabanının (Y 50) altına inince düzeltme hiç uygulanmıyordu.
        using var normal = Canvas(1024, 768);
        var face = Person(normal, new Rect(400, 150, 120, 156), new Scalar(200, 200, 205));
        using var dark = new Mat();
        normal.ConvertTo(dark, MatType.CV_8UC3, 0.28);

        var a = AppearanceSignature.Compute(normal, face);
        var b = AppearanceSignature.Compute(dark, face);

        Assert.True(L1(a.Clothing, b.Clothing) < 0.5, $"kıyafet {L1(a.Clothing, b.Clothing):F2}");
    }

    [Fact]
    public void Flash_bright_frame_of_the_bride_stays_close()
    {
        // Son inceleme: flaşta yüz çok parlakken imza gelinliği koyulaştırıp ortadaki parlaklık kutusuna düşürüyordu.
        using var normal = Canvas(1024, 768);
        var face = Person(normal, new Rect(400, 150, 120, 156), Scalar.All(245));
        using var flash = new Mat();
        normal.ConvertTo(flash, MatType.CV_8UC3, 1.4); // ten ≈ 228, gelinlik 255'te kırpılır

        var a = AppearanceSignature.Compute(normal, face);
        var b = AppearanceSignature.Compute(flash, face);

        Assert.True(L1(a.Clothing, b.Clothing) < 0.5, $"kıyafet {L1(a.Clothing, b.Clothing):F2}");
    }
}
