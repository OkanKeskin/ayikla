using System.Text.Json;
using Ayikla.Core.Review;

namespace Ayikla.Imaging.Tests.Samples;

public class QualityScorecardTests
{
    [LabeledShootFact]
    public void Writes_machine_readable_accuracy_scorecard()
    {
        var report = LabeledShoot.Evaluate(CullSettings.Default);
        var categories = new[] { CullReason.Blurry, CullReason.Dark, CullReason.Bright, CullReason.ClosedEyes }
            .Select(reason => new
            {
                Reason = reason.ToString(),
                TruePositives = report.Hits(reason),
                FalseNegatives = report.Misses(reason),
                FalsePositives = report.FalsePositives(reason),
            }).ToArray();
        var destination = Path.Combine(SampleFiles.RepositoryRoot, "artifacts", "quality");
        Directory.CreateDirectory(destination);
        File.WriteAllText(Path.Combine(destination, "labeled.json"), JsonSerializer.Serialize(new
        {
            SchemaVersion = 1,
            LabelPolicy = "Filename labels are not exhaustive: unexpected eye findings in expression examples require manual review.",
            Frames = report.Rows.Count,
            report.FacesFound, report.FaceVisibleCount, report.FalseFaces,
            Violations = report.MustNotViolations().Count,
            Categories = categories,
        }, new JsonSerializerOptions { WriteIndented = true }));
        Assert.Equal(33, report.Rows.Count);
        Assert.Empty(report.MustNotViolations());
        Assert.Equal(0, report.Misses(CullReason.Blurry));
        Assert.Equal(0, report.Misses(CullReason.Dark));
        Assert.Equal(0, report.Misses(CullReason.Bright));
        Assert.Equal(0, report.Misses(CullReason.ClosedEyes));
    }
}
