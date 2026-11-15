using Ayikla.Imaging.Analysis;
using OpenCvSharp;
using static Ayikla.Imaging.Tests.Analysis.SyntheticFaces;

namespace Ayikla.Imaging.Tests.Analysis;

public class FaceRegionFinderTests
{
    private readonly FaceRegionFinder _finder = new();

    private static double IoU(Rect a, Rect b)
    {
        var inter = a & b;
        var i = (double)inter.Width * inter.Height;
        return i / ((a.Width * a.Height) + (b.Width * b.Height) - i);
    }

    private static bool Contains(Rect r, Point p) => p.X >= r.Left && p.X <= r.Right && p.Y >= r.Top && p.Y <= r.Bottom;

    [Theory]
    [InlineData(EyeState.Open)]
    [InlineData(EyeState.Closed)]
    public void Finds_synthetic_face_and_its_eyes(EyeState eyes)
    {
        using var canvas = Canvas();
        var face = new Rect(400, 200, 200, 260);
        var (left, right) = Draw(canvas, face, eyes);

        var found = Assert.Single(_finder.Find(canvas));

        Assert.True(IoU(found.Bounds, face) >= 0.7, $"IoU {IoU(found.Bounds, face):F2}, {found.Bounds}");
        Assert.True(Contains(found.LeftEye, left), $"sol göz {found.LeftEye} ∌ {left}");
        Assert.True(Contains(found.RightEye, right), $"sağ göz {found.RightEye} ∌ {right}");
        Assert.True(found.Fill > 0.5);
    }

    [Fact]
    public void Skin_ellipse_without_eye_holes_is_not_a_face()
    {
        using var canvas = Canvas();
        Cv2.Ellipse(canvas, new Point(500, 330), new Size(100, 130), 0, 0, 360, Skin, -1);

        Assert.Empty(_finder.Find(canvas));
    }

    [Fact]
    public void Skin_rectangle_without_holes_is_not_a_face()
    {
        using var canvas = Canvas();
        Cv2.Rectangle(canvas, new Rect(350, 150, 300, 400), Skin, -1);

        Assert.Empty(_finder.Find(canvas));
    }

    [Fact]
    public void Skin_coloured_wood_grain_is_not_a_face()
    {
        // Ten renginde ahşap: koyu dikey damarlar ten olmayan boşluk üretir ama göz gibi değildir.
        using var canvas = Canvas();
        var wood = new Rect(300, 100, 360, 480);
        Cv2.Rectangle(canvas, wood, Skin, -1);
        var random = new Random(3);
        for (var i = 0; i < 40; i++)
        {
            var x = random.Next(wood.Left + 5, wood.Right - 5);
            Cv2.Line(canvas, new Point(x, wood.Top), new Point(x + random.Next(-6, 7), wood.Bottom), new Scalar(60, 80, 120), random.Next(1, 4));
        }

        Assert.Empty(_finder.Find(canvas));
    }

    [Fact]
    public void Skin_blob_with_tiny_dots_is_not_a_face()
    {
        // Ten renkli cephede iki küçük koyu nokta (vida, pencere): göz boşluğu yüz genişliğine göre çok küçük.
        using var canvas = Canvas();
        Cv2.Ellipse(canvas, new Point(500, 330), new Size(100, 130), 0, 0, 360, Skin, -1);
        Cv2.Circle(canvas, new Point(464, 300), 4, new Scalar(20, 20, 20), -1);
        Cv2.Circle(canvas, new Point(536, 300), 4, new Scalar(20, 20, 20), -1);

        Assert.Empty(_finder.Find(canvas));
    }

    public static TheoryData<string> AllRaw => Samples.SampleFiles.AllRaw;

    [Samples.SampleTheory]
    [MemberData(nameof(AllRaw))]
    public async Task Sample_photos_without_people_have_no_faces(string file)
    {
        // Örneklerde insan yok (renk kartı, bina, manzara, oyuncak); ten renkli yüzeyler yüz sayılmamalı.
        var preview = await new Ayikla.Imaging.Preview.LibRawPreviewExtractor(Ayikla.Core.NullAppLog.Instance).ExtractAsync(Samples.SampleFiles.Path(file), CancellationToken.None);
        using var frame = FrameDecoder.Decode(preview, Ayikla.Core.Imaging.ExifOrientation.Normal, 1024);

        Assert.Empty(_finder.Find(frame));
    }

    [Samples.SampleFact]
    public async Task Heic_sample_without_people_has_no_faces()
    {
        var preview = await new Ayikla.Imaging.Preview.ImageFilePreviewExtractor().ExtractAsync(Samples.SampleFiles.Path("libheif_example.heic"), CancellationToken.None);
        using var frame = FrameDecoder.Decode(preview, Ayikla.Core.Imaging.ExifOrientation.Normal, 1024);

        Assert.Empty(_finder.Find(frame));
    }

    [Fact]
    public void Too_small_face_is_ignored()
    {
        // 1024×768 karede %0,12: 30×40 piksellik elips (alt sınır %0,2; Aşama 7.1).
        using var canvas = Canvas();
        Draw(canvas, new Rect(500, 300, 30, 40), EyeState.Open);

        Assert.Empty(_finder.Find(canvas));
    }

    [Fact]
    public void Wide_skin_blob_is_not_a_face()
    {
        using var canvas = Canvas();
        Draw(canvas, new Rect(300, 300, 360, 200), EyeState.Open); // genişlik > yükseklik

        Assert.Empty(_finder.Find(canvas));
    }

    [Fact]
    public void Finds_two_faces()
    {
        using var canvas = Canvas();
        Draw(canvas, new Rect(150, 200, 180, 240), EyeState.Open);
        Draw(canvas, new Rect(650, 220, 190, 250), EyeState.Closed);

        Assert.Equal(2, _finder.Find(canvas).Count);
    }

    /// <summary>Krem / şeftali dekor: ten kutusunun kenarında (Cr ≈ 138) düşük renkli yüzey.</summary>
    private static readonly Scalar Cream = new(201, 214, 225); // YCrCb ≈ (215, 135, 120)

    [Fact]
    public void Face_touching_neck_and_warm_background_is_found()
    {
        // Gerçek çekim (Aşama 7.1): boyun ve krem kazak / sütunlar geniş ten kutusuna düşer, yüz bunlarla tek bileşen olurdu.
        using var canvas = Canvas();
        Cv2.Rectangle(canvas, new Rect(250, 440, 500, 328), Cream, -1); // kazak
        Cv2.Rectangle(canvas, new Rect(330, 100, 72, 340), Cream, -1); // sütun (yüze değer)
        Cv2.Rectangle(canvas, new Rect(598, 100, 72, 340), Cream, -1);
        Cv2.Rectangle(canvas, new Rect(450, 380, 100, 62), Skin, -1); // boyun
        var face = new Rect(400, 150, 200, 260);
        var (left, right) = Draw(canvas, face, EyeState.Open);

        var found = Assert.Single(_finder.Find(canvas));

        Assert.True(IoU(found.Bounds, face) >= 0.7, $"IoU {IoU(found.Bounds, face):F2}, {found.Bounds}");
        Assert.True(Contains(found.LeftEye, left) && Contains(found.RightEye, right));
    }

    [Fact]
    public void Small_face_in_full_body_shot_is_found()
    {
        // Boy çekim: 1024 × 683 karede 45 × 56 px yüz (alanın ~%0,28'i).
        using var canvas = Canvas(1024, 683);
        var face = new Rect(490, 120, 45, 56);
        Draw(canvas, face, EyeState.Open);

        var found = Assert.Single(_finder.Find(canvas));
        Assert.True(IoU(found.Bounds, face) >= 0.6, $"IoU {IoU(found.Bounds, face):F2}, {found.Bounds}");
    }

    [Fact]
    public void Component_wider_than_60_percent_is_rejected()
    {
        // Karenin %62'si genişliğinde ten renkli duvar, üzerinde göz çifti gibi iki koyu leke; ağız ve burun yok. Bileşen
        // geçişi genişlik kuralıyla, göz çifti geçişi yüz yapısıyla reddeder. (Gözlü ve ağızlı çizilmiş aynı genişlikteki
        // yüz artık bulunur: açık setteki "çok geniş" kayıplarının çoğu tam olarak böyle yakın planlardır, Aşama 8.)
        using var canvas = Canvas(640, 480);
        Cv2.Rectangle(canvas, new Rect(120, 10, 400, 460), Skin, -1);
        DrawEye(canvas, new Point(248, 203), 400, EyeState.Open);
        DrawEye(canvas, new Point(392, 203), 400, EyeState.Open);

        Assert.Empty(_finder.Find(canvas));
    }

    [Fact]
    public void Face_with_glasses_is_found()
    {
        // Gözlük çerçevesi iki gözün boşluğunu köprüden birleştirir; köprü kesilince göz çifti bulunur.
        using var canvas = Canvas();
        var face = new Rect(400, 200, 200, 260);
        var (left, right) = Draw(canvas, face, EyeState.Open);
        var frame = new Scalar(30, 30, 35);
        var lens = new Size((int)(0.15 * face.Width), (int)(0.08 * face.Width));
        Cv2.Ellipse(canvas, left, lens, 0, 0, 360, frame, 3, LineTypes.AntiAlias);
        Cv2.Ellipse(canvas, right, lens, 0, 0, 360, frame, 3, LineTypes.AntiAlias);
        Cv2.Line(canvas, new Point(left.X + lens.Width, left.Y), new Point(right.X - lens.Width, right.Y), frame, 3, LineTypes.AntiAlias);

        var found = Assert.Single(_finder.Find(canvas));

        Assert.True(IoU(found.Bounds, face) >= 0.7, $"IoU {IoU(found.Bounds, face):F2}, {found.Bounds}");
        Assert.True(Contains(found.LeftEye, left), $"sol göz {found.LeftEye} ∌ {left}");
        Assert.True(Contains(found.RightEye, right), $"sağ göz {found.RightEye} ∌ {right}");
    }

    [Fact]
    public void Lowered_skin_box_lowers_the_redness_floor()
    {
        // Gölge / flaş: kullanıcı "Cr alt"ı 125'e indirir. Cr ≈ 136 ten varsayılanda dekor sayılır, indirilmiş ayarda yüzdür.
        var coolSkin = new Scalar(118, 151, 161); // YCrCb ≈ (150, 136, 110)
        using var canvas = Canvas();
        Draw(canvas, new Rect(400, 200, 200, 260), EyeState.Open, coolSkin);

        Assert.Empty(_finder.Find(canvas));
        Assert.Single(new FaceRegionFinder(new Ayikla.Core.Analysis.FaceDetectionOptions(CrMin: 125)).Find(canvas));
    }

    [Fact]
    public void Skin_blob_cut_by_the_side_edge_is_not_a_face()
    {
        // Karenin yan kenarına dayanan bileşen kadrajın dışına taşan arka plandır (kenardaki kuru çiçek dekoru).
        using var canvas = Canvas();
        Draw(canvas, new Rect(-20, 250, 200, 260), EyeState.Open);
        Draw(canvas, new Rect(844, 250, 200, 260), EyeState.Open);

        Assert.Empty(_finder.Find(canvas));
    }

    [Fact]
    public void Skin_blob_rising_from_the_bottom_edge_in_the_lower_half_is_not_a_face()
    {
        // Aşama 7.2 (F2): JPEG q60 sonrası sağ alt köşedeki çiçek dekoru yüz sayılıyordu; yüz alt kenardan taşıyorsa
        // gözleri karenin en alt çeyreğindedir: gerçek bir özne değil, kadrajın dışına taşan arka plan.
        using var canvas = Canvas();
        Draw(canvas, new Rect(700, 560, 200, 260), EyeState.Open);

        Assert.Empty(_finder.Find(canvas));
    }

    [Fact]
    public void Close_up_face_whose_neck_leaves_the_bottom_edge_is_found()
    {
        // Yakın plan: boyun alt kenardan taşar, yüz karenin üst yarısında başlar (alt kenar kuralı bunu elememeli).
        using var canvas = Canvas();
        Cv2.Rectangle(canvas, new Rect(400, 560, 160, 208), Skin, -1); // boyun, alt kenara kadar
        var face = new Rect(300, 150, 360, 470);
        Draw(canvas, face, EyeState.Open);

        var found = Assert.Single(_finder.Find(canvas));
        Assert.True(IoU(found.Bounds, face) >= 0.6, $"IoU {IoU(found.Bounds, face):F2}, {found.Bounds}");
    }

    [Fact]
    public void Low_chroma_decor_with_eye_like_gaps_is_not_a_face()
    {
        // Şeftali / krem çiçek: ten kutusunun kenarında (Cr ≈ 138), yaprak aralıkları göz gibi boşluk verir.
        using var canvas = Canvas();
        Draw(canvas, new Rect(400, 200, 200, 260), EyeState.Open, new Scalar(138, 169, 184)); // YCrCb ≈ (170, 138, 110)

        Assert.Empty(_finder.Find(canvas));
    }

    [Fact]
    public void Plain_frame_has_no_faces()
    {
        using var canvas = Canvas();

        Assert.Empty(_finder.Find(canvas));
    }
}
