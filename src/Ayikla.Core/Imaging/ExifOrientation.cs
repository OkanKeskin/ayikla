namespace Ayikla.Core.Imaging;

/// <summary>EXIF Orientation (0x0112) değerleri.</summary>
public enum ExifOrientation
{
    Normal = 1,
    FlipHorizontal = 2,
    Rotate180 = 3,
    FlipVertical = 4,
    Transpose = 5,

    /// <summary>Görüntü saat yönünde 90° döndürülerek gösterilmeli.</summary>
    Rotate90 = 6,
    Transverse = 7,

    /// <summary>Görüntü saat yönünde 270° (saat yönünün tersine 90°) döndürülerek gösterilmeli.</summary>
    Rotate270 = 8,
}
