namespace Ayikla.Imaging.Tests.Samples;

using Ayikla.Core.Review;

public class WeddingShootTests
{
    [Fact]
    public void Marks_are_inside_the_frame_and_left_of_right()
    {
        Assert.All(WeddingShoot.Faces.SelectMany(f => f.Value), face =>
        {
            Assert.InRange(face.LeftEye.X, 0.0, 1.0);
            Assert.InRange(face.LeftEye.Y, 0.0, 1.0);
            Assert.InRange(face.RightEye.X, 0.0, 1.0);
            Assert.InRange(face.RightEye.Y, 0.0, 1.0);
            Assert.True(face.LeftEye.X < face.RightEye.X);
        });
    }

    [WeddingShootFact]
    public void Baseline_is_measured()
    {
        var report = WeddingShoot.Evaluate(CullSettings.Default);
        Assert.True(report.Marked >= 29, $"işaretli {report.Marked}");
        Assert.True(report.Found >= 1, $"bulunan {report.Found} / {report.Marked}, eşleşmeyen aday {report.UnmatchedCandidates}");
    }
}
