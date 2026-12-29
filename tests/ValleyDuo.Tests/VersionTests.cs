using ValleyDuo.Services;

namespace ValleyDuo.Tests;

public sealed class VersionTests
{
    // If these go wrong, people either miss an update or are offered an older one.
    [Theory]
    [InlineData("0.10", "0.9", 1)]
    [InlineData("0.19", "0.20", -1)]
    [InlineData("v0.19", "0.19", 0)]
    [InlineData("1.0", "0.99", 1)]
    [InlineData("0.19", "0.19.0", 0)]
    [InlineData("0.19.1", "0.19", 1)]
    public void Newer_versions_sort_after_older_ones(string a, string b, int expected) =>
        Assert.Equal(expected, Math.Sign(AppUpdaterService.CompareVersions(a, b)));
}
