using Ayikla.Core.Analysis;
using Ayikla.Imaging.Analysis;

namespace Ayikla.Imaging.Tests.Samples;

/// <summary>
/// Örnek set değerlendirmelerinde uygulamanın kullandığı analizör (Aşama 26): yerel yüz / göz modelleri çıktıdaysa onlarla.
/// </summary>
public static class ProductAnalyzer
{
    private static readonly Lazy<LocalFaceModels?> Models = new(() => LocalFaceModels.TryLoad(LocalFaceModels.DefaultDirectory));

    public static FrameAnalyzer Create() =>
        FrameAnalyzer.CreateDefault(new FaceDetectionOptions { LocalModels = Models.Value is not null }, Models.Value);
}
