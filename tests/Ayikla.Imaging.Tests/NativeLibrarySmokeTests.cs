using OpenCvSharp;
using Sdcb.LibRaw;

namespace Ayikla.Imaging.Tests;

/// <summary>
/// Yerel (native) kütüphanelerin bu makinede yüklenebildiğini doğrular.
/// Paket veya runtime eksikse ileriki aşamalarda belirsiz hatalar yerine burada net bir hata alınır.
/// </summary>
public class NativeLibrarySmokeTests
{
    [Fact]
    public void OpenCv_native_library_loads()
    {
        Assert.StartsWith("4.13", Cv2.GetVersionString());
    }

    [Fact]
    public void LibRaw_native_library_loads()
    {
        Assert.StartsWith("0.21", RawContext.Version);
    }
}
