using Ayikla.Core.Analysis;
using OpenCvSharp;

namespace Ayikla.Imaging.Analysis;

/// <summary>
/// 64 bitlik dHash (Bölüm 5.6): gri kare 9×8'e küçültülür, her satırda soldaki piksel sağdakinden koyuysa bit 1.
/// Bit sırası satır öncelikli; ilk karşılaştırma en anlamlı bit.
/// </summary>
public sealed class DifferenceHasher : ISimilarityHasher
{
    private const int Width = 9;
    private const int Height = 8;

    public ulong ComputeDHash(Mat gray)
    {
        ArgumentNullException.ThrowIfNull(gray);
        if (gray.Type() != MatType.CV_8UC1)
        {
            throw new ArgumentException("Gri (CV_8UC1) kare bekleniyor.", nameof(gray));
        }

        using var small = new Mat();
        Cv2.Resize(gray, small, new Size(Width, Height), interpolation: InterpolationFlags.Area);

        ulong hash = 0;
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width - 1; x++)
            {
                hash <<= 1;
                if (small.At<byte>(y, x) < small.At<byte>(y, x + 1))
                {
                    hash |= 1;
                }
            }
        }

        return hash;
    }
}
