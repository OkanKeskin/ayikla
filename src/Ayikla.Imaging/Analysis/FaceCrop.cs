using OpenCvSharp;

namespace Ayikla.Imaging.Analysis;

/// <summary>
/// Kişi seçimi ekranı için yüz kesiti (Aşama 15): yönü düzeltilmiş önizleme JPEG'inden, analiz karesindeki (1024) yüz
/// sınırları ölçeklenerek ve biraz genişletilerek kare kesit alınır.
/// </summary>
public static class FaceCrop
{
    /// <summary>Kesit yüzün bu katı kadar geniş alınır (saç ve çene görünsün).</summary>
    public const double Margin = 1.6;

    /// <param name="previewJpeg">Yönü düzeltilmiş önizleme.</param>
    /// <param name="face">Analiz karesindeki yüz sınırları.</param>
    /// <param name="analysisWidth">Analiz karesinin genişliği (piksel).</param>
    /// <param name="size">Çıktı kenarı (piksel).</param>
    /// <returns>JPEG; önizleme çözülemezse ya da yüz önizlemenin dışındaysa null.</returns>
    public static byte[]? Crop(byte[] previewJpeg, Rect face, int analysisWidth, int size)
    {
        ArgumentNullException.ThrowIfNull(previewJpeg);
        if (analysisWidth <= 0 || size <= 0)
        {
            return null;
        }

        using var image = Cv2.ImDecode(previewJpeg, ImreadModes.Color);
        if (image.Empty())
        {
            return null;
        }

        var scale = image.Width / (double)analysisWidth;
        var side = (int)(Math.Max(face.Width, face.Height) * scale * Margin);
        var cx = (int)((face.X + (face.Width / 2.0)) * scale);
        var cy = (int)((face.Y + (face.Height / 2.0)) * scale);
        var box = new Rect(cx - (side / 2), cy - (side / 2), side, side) & new Rect(0, 0, image.Width, image.Height);
        if (box.Width < 2 || box.Height < 2)
        {
            return null;
        }

        using var roi = new Mat(image, box);
        using var resized = new Mat();
        Cv2.Resize(roi, resized, new Size(size, size * box.Height / box.Width), 0, 0, InterpolationFlags.Area);
        Cv2.ImEncode(".jpg", resized, out var jpeg, new ImageEncodingParam(ImwriteFlags.JpegQuality, 88));
        return jpeg;
    }
}
