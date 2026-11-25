using Ayikla.Core.Imaging;

namespace Ayikla.Core.Tests.Imaging;

/// <summary>
/// Aşama 23: kamera odak noktasını sensör (saklanan piksel) koordinatında yazar; analiz karesi yön düzeltilmiştir. Kullanıcının
/// karelerinin çoğu dikey ("Rotate 270 CW"): dönüşüm yanlışsa odak penceresi arka plana düşer.
/// </summary>
public class FocusPointTests
{
    // Sol üst çeyrekte, köşegen dışında bir nokta: her dönüşüm farklı yere taşır.
    private static readonly FocusPoint Point = new(0.2, 0.1, 0.05);

    [Theory]
    [InlineData(ExifOrientation.Normal, 0.2, 0.1)]
    [InlineData(ExifOrientation.FlipHorizontal, 0.8, 0.1)]
    [InlineData(ExifOrientation.Rotate180, 0.8, 0.9)]
    [InlineData(ExifOrientation.FlipVertical, 0.2, 0.9)]
    [InlineData(ExifOrientation.Transpose, 0.1, 0.2)]
    [InlineData(ExifOrientation.Rotate90, 0.9, 0.2)]
    [InlineData(ExifOrientation.Transverse, 0.9, 0.8)]
    [InlineData(ExifOrientation.Rotate270, 0.1, 0.8)]
    public void Point_follows_the_same_rotation_as_the_decoded_frame(ExifOrientation orientation, double x, double y)
    {
        var oriented = Point.Oriented(orientation);

        Assert.Equal(x, oriented.X, 9);
        Assert.Equal(y, oriented.Y, 9);
        Assert.Equal(Point.Size, oriented.Size);
    }

    [Fact]
    public void Coordinates_outside_the_image_are_not_a_focus_point()
    {
        Assert.Null(FocusPoint.Create(1.2, 0.5));
        Assert.Null(FocusPoint.Create(0.5, -0.1));
        Assert.Null(FocusPoint.Create(double.NaN, 0.5));
        Assert.NotNull(FocusPoint.Create(0, 1));
    }
}
