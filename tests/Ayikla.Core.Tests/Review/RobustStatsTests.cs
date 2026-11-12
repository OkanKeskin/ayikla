using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

public class RobustStatsTests
{
    [Fact]
    public void Median_of_odd_count_is_middle_value()
    {
        double[] values = [1, 2, 3, 4, 100];
        Assert.Equal(3, RobustStats.Median(values));
    }

    [Fact]
    public void Median_of_even_count_averages_middle_pair()
    {
        double[] values = [4, 1, 3, 2];
        Assert.Equal(2.5, RobustStats.Median(values));
    }

    [Fact]
    public void Mad_is_median_absolute_deviation()
    {
        double[] values = [1, 2, 3, 4, 100];
        Assert.Equal(1, RobustStats.Mad(values, 3));
    }

    [Fact]
    public void ZScore_scales_mad_by_1_4826()
    {
        Assert.Equal(97 / 1.4826, RobustStats.ZScore(100, 3, 1, 0.05), precision: 6);
    }

    [Fact]
    public void ZScore_at_median_with_zero_mad_is_zero()
    {
        Assert.Equal(0, RobustStats.ZScore(10, 10, 0, 0.05));
    }

    [Fact]
    public void ZScore_with_zero_mad_uses_floor_not_infinity()
    {
        Assert.Equal(-20, RobustStats.ZScore(9, 10, 0, 0.05), precision: 9);
    }
}
