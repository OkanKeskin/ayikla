using Ayikla.Core.Analysis;
using Ayikla.Core.Caching;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

public class CullSettingsTests
{
    [Theory]
    [InlineData(Sensitivity.Low, 3.5)]
    [InlineData(Sensitivity.Medium, 2.5)]
    [InlineData(Sensitivity.High, 1.8)]
    public void Sensitivity_maps_to_spec_k(Sensitivity sensitivity, double k)
    {
        Assert.Equal(k, sensitivity.K());
    }

    [Fact]
    public void Default_enables_all_categories_at_medium_with_15_minute_gap()
    {
        var settings = CullSettings.Default;

        Assert.Equal(new CategorySettings(true, Sensitivity.Medium), settings.Blurry);
        Assert.Equal(new CategorySettings(true, Sensitivity.Medium), settings.Dark);
        Assert.Equal(new CategorySettings(true, Sensitivity.Medium), settings.Bright);
        Assert.Equal(TimeSpan.FromMinutes(15), settings.SegmentGap);
    }

    [Fact]
    public void PhotoMetrics_copies_frame_fields()
    {
        var sharpness = new SharpnessResult(321, Enumerable.Repeat(321.0, 36).ToArray(), 6, null, 0.3, 45, BlurKind.Motion);
        var exposure = new ExposureResult(88, 0.09, 0.02, 0.1, 0.1, 0.1, new int[256], ExposureFlag.Overexposed);
        var frame = new FrameAnalysis(sharpness, exposure, 42, 1024, 683, []);
        var time = new DateTime(2026, 5, 1, 14, 3, 7);

        var metrics = PhotoMetrics.From(@"C:\a\b.NEF", frame, time);

        Assert.Equal(new PhotoMetrics(@"C:\a\b.NEF", time, 321, BlurKind.Motion, 88, 0.09, 0.02, ExposureFlag.Overexposed, 42, metrics.Faces, OverallSharpness: metrics.OverallSharpness), metrics);
        Assert.Equal(322, metrics.OverallSharpness!.Value, 6);
        Assert.Empty(metrics.Faces!);
    }
}
