using Ayikla.Core.Analysis;

namespace Ayikla.Core.Tests.Analysis;

public class AnalysisProgressFormatterTests
{
    [Fact]
    public void Formats_running_progress_like_the_spec()
    {
        var progress = new AnalysisProgress(642, 1200, 0, 38.4, TimeSpan.FromSeconds(15));

        Assert.Equal("642/1.200 analiz edildi · 38 kare/sn · Kalan ~15 sn", AnalysisProgressFormatter.Format(progress));
    }

    [Fact]
    public void Omits_remaining_time_when_unknown()
    {
        Assert.Equal("3/10 analiz edildi · 0 kare/sn", AnalysisProgressFormatter.Format(new AnalysisProgress(3, 10, 0, 0, null)));
    }

    [Fact]
    public void Shows_minutes_for_long_remaining_time()
    {
        var progress = new AnalysisProgress(10, 5000, 0, 40, TimeSpan.FromSeconds(125));

        Assert.EndsWith("Kalan ~2 dk", AnalysisProgressFormatter.Format(progress));
    }

    [Fact]
    public void Appends_failure_count()
    {
        var progress = new AnalysisProgress(642, 1200, 3, 38.4, TimeSpan.FromSeconds(15));

        Assert.Equal("642/1.200 analiz edildi · 38 kare/sn · Kalan ~15 sn · 3 hata", AnalysisProgressFormatter.Format(progress));
    }

    [Fact]
    public void Formats_completion()
    {
        Assert.Equal("1.200 kare analiz edildi", AnalysisProgressFormatter.Format(new AnalysisProgress(1200, 1200, 0, 41, null)));
        Assert.Equal("1.200 kare analiz edildi · 2 hata", AnalysisProgressFormatter.Format(new AnalysisProgress(1200, 1200, 2, 41, TimeSpan.Zero)));
    }
}
