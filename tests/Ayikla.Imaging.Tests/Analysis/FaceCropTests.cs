using Ayikla.Imaging.Analysis;
using OpenCvSharp;

namespace Ayikla.Imaging.Tests.Analysis;

/// <summary>Kişi seçimi ekranındaki yüz kesiti (Aşama 15): analiz karesindeki sınırlar önizlemeye ölçeklenir.</summary>
public class FaceCropTests
{
    [Fact]
    public void Crop_is_taken_from_the_scaled_face_region()
    {
        // 2048 önizleme, 1024 analiz: yüz (400, 300, 100, 100) önizlemede (800, 600, 200, 200); orası kırmızı, gerisi gri.
        using var preview = new Mat(1536, 2048, MatType.CV_8UC3, Scalar.All(128));
        Cv2.Rectangle(preview, new Rect(800, 600, 200, 200), new Scalar(0, 0, 255), -1);
        Cv2.ImEncode(".jpg", preview, out var jpeg);

        var crop = FaceCrop.Crop(jpeg, new Rect(400, 300, 100, 100), 1024, 160);

        Assert.NotNull(crop);
        using var image = Cv2.ImDecode(crop!, ImreadModes.Color);
        Assert.Equal(160, image.Width);
        var center = image.At<Vec3b>(image.Height / 2, image.Width / 2);
        Assert.True(center.Item2 > 200 && center.Item0 < 60, $"merkez {center.Item0},{center.Item1},{center.Item2}");
    }

    [Fact]
    public void Undecodable_preview_gives_no_crop()
    {
        Assert.Null(FaceCrop.Crop([1, 2, 3], new Rect(0, 0, 10, 10), 1024, 160));
    }
}
