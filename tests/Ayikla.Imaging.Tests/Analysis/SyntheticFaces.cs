using OpenCvSharp;

namespace Ayikla.Imaging.Tests.Analysis;

public enum EyeState
{
    Open,
    HalfClosed,
    Closed,
}

/// <summary>
/// Kural tabanlı yüz / göz testleri için çizilmiş yüz: ten renginde elips, kaşlar, gözler, burun ve ağız.
/// Ten rengi BGR (120, 150, 205) → YCrCb ≈ (163, 158, 104): spec'teki ten aralığının içinde.
/// </summary>
public static class SyntheticFaces
{
    public static readonly Scalar Skin = new(120, 150, 205);
    private static readonly Scalar Sclera = new(235, 238, 240);
    private static readonly Scalar Iris = new(40, 60, 95);
    private static readonly Scalar Pupil = new(10, 10, 10);
    private static readonly Scalar Brow = new(30, 40, 55);
    private static readonly Scalar Lid = new(25, 35, 50);
    private static readonly Scalar Lips = new(60, 60, 150);

    /// <summary>Yüzü çizer; gerçek göz merkezlerini döner (sol, sağ).</summary>
    public static (Point Left, Point Right) Draw(Mat canvas, Rect face, EyeState eyes, Scalar? skin = null)
    {
        var w = face.Width;
        var h = face.Height;
        var center = new Point(face.X + (w / 2), face.Y + (h / 2));
        Cv2.Ellipse(canvas, center, new Size(w / 2, h / 2), 0, 0, 360, skin ?? Skin, -1, LineTypes.AntiAlias);

        var eyeY = face.Y + (int)(0.42 * h);
        var left = new Point(face.X + (int)(0.32 * w), eyeY);
        var right = new Point(face.X + (int)(0.68 * w), eyeY);
        foreach (var eye in new[] { left, right })
        {
            DrawBrow(canvas, eye, w);
            DrawEye(canvas, eye, w, eyes, skin);
        }

        // Burun ve ağız alt yarıda: onay yalnız üst yarıdaki boşluklara bakar.
        Cv2.Line(canvas, new Point(center.X - (w / 30), face.Y + (int)(0.66 * h)), new Point(center.X + (w / 30), face.Y + (int)(0.66 * h)), Brow, Math.Max(1, w / 60), LineTypes.AntiAlias);
        Cv2.Ellipse(canvas, new Point(center.X, face.Y + (int)(0.78 * h)), new Size(w / 7, w / 28), 0, 0, 360, Lips, -1, LineTypes.AntiAlias);
        return (left, right);
    }

    /// <summary>Tek göz çizimi (göz analizörü testleri için): <paramref name="faceWidth"/> göz boyutunu belirler.</summary>
    public static void DrawEye(Mat canvas, Point eye, int faceWidth, EyeState state, Scalar? skin = null)
    {
        var a = (int)(0.10 * faceWidth); // yarı genişlik
        var b = (int)(0.045 * faceWidth); // yarı yükseklik
        var lidThickness = Math.Max(2, faceWidth / 70);

        if (state == EyeState.Closed)
        {
            // Kapalı göz: ten üzerinde aşağı kıvrık kapak çizgisi + kirpik.
            Cv2.Ellipse(canvas, eye, new Size(a, Math.Max(1, b / 2)), 0, 0, 180, Lid, lidThickness, LineTypes.AntiAlias);
            return;
        }

        Cv2.Ellipse(canvas, eye, new Size(a, b), 0, 0, 360, Sclera, -1, LineTypes.AntiAlias);
        Cv2.Circle(canvas, eye, Math.Max(2, (int)(b * 0.95)), Iris, -1, LineTypes.AntiAlias);
        Cv2.Circle(canvas, eye, Math.Max(1, (int)(b * 0.45)), Pupil, -1, LineTypes.AntiAlias);
        Cv2.Ellipse(canvas, eye, new Size(a, b), 0, 180, 360, Lid, lidThickness, LineTypes.AntiAlias);

        if (state == EyeState.HalfClosed)
        {
            // Göz kapağı irisin üst yarısını örter.
            using var lid = new Mat(canvas.Size(), MatType.CV_8UC1, Scalar.All(0));
            Cv2.Ellipse(lid, eye, new Size(a + 2, b + 2), 0, 0, 360, Scalar.All(255), -1);
            Cv2.Rectangle(lid, new Rect(0, eye.Y, canvas.Width, canvas.Height - eye.Y), Scalar.All(0), -1);
            canvas.SetTo(skin ?? Skin, lid);
            Cv2.Line(canvas, new Point(eye.X - a, eye.Y), new Point(eye.X + a, eye.Y), Lid, lidThickness, LineTypes.AntiAlias);
        }
    }

    private static void DrawBrow(Mat canvas, Point eye, int w)
    {
        var y = eye.Y - (int)(0.11 * w);
        Cv2.Ellipse(canvas, new Point(eye.X, y), new Size((int)(0.11 * w), (int)(0.02 * w)), 0, 0, 360, Brow, -1, LineTypes.AntiAlias);
    }

    public static Mat Canvas(int width = 1024, int height = 768) => new(height, width, MatType.CV_8UC3, new Scalar(128, 128, 128));
}
