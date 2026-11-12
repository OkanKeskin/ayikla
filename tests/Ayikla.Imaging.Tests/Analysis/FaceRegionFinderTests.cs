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

    [Fact]
    public void Too_small_face_is_ignored()
    {
        // 1024×768 karede %0,3: yaklaşık 44×58 piksellik elips.
        using var canvas = Canvas();
        Draw(canvas, new Rect(500, 300, 44, 58), EyeState.Open);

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

    [Fact]
    public void Plain_frame_has_no_faces()
    {
        using var canvas = Canvas();

        Assert.Empty(_finder.Find(canvas));
    }
}
