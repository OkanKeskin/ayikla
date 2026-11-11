using Ayikla.Core.Analysis;

namespace Ayikla.Core.Tests.Analysis;

public class DHashTests
{
    [Theory]
    [InlineData(0UL, 0UL, 0)]
    [InlineData(0UL, ulong.MaxValue, 64)]
    [InlineData(0b1011UL, 0b0001UL, 2)]
    [InlineData(0x8000000000000000UL, 0UL, 1)]
    public void Distance_counts_differing_bits(ulong a, ulong b, int expected)
    {
        Assert.Equal(expected, DHash.Distance(a, b));
        Assert.Equal(expected, DHash.Distance(b, a));
    }
}
