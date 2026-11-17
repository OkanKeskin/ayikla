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
    public void Marked_faces_are_found()
    {
        // Aşama 10: 6 → 9 / 29. Plan hedefi yarısıydı; kalan kayıplar gözün saç / kaşla tek leke olması (~14 yüz) ve kaş
        // çiftinin seçilmesi. Eşleşmeyen aday ölçülen 1 (işaretsiz gerçek yüzler de buraya düşer).
        var report = WeddingShoot.Evaluate(CullSettings.Default);
        Assert.True(report.Marked >= 29, $"işaretli {report.Marked}");
        Assert.True(report.Found >= 9, $"bulunan {report.Found} / {report.Marked}");
        Assert.True(report.UnmatchedCandidates <= 1, $"eşleşmeyen aday {report.UnmatchedCandidates}");
    }
}
