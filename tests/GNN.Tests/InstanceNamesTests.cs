using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class InstanceNamesTests
{
    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("trailing.")]
    [InlineData("trailing ")]
    [InlineData("COM1")]
    [InlineData("COM1.foo")]
    [InlineData("bad<name")]
    public void InvalidInstanceNamesAreRejected(string name)
    {
        var valid = InstanceNames.IsValidUserInstanceName(name, out var reason);

        Assert.False(valid);
        Assert.NotEmpty(reason);
    }

    [Fact]
    public void ValidInstanceNamePreservesReadableInstanceIdentity()
    {
        var valid = InstanceNames.IsValidUserInstanceName("My Instance_1.20.1", out var reason);

        Assert.True(valid);
        Assert.Empty(reason);
    }

    [Fact]
    public void SanitizeReplacesPathSeparatorsReservesWindowsNamesAndFallsBackToDefault()
    {
        Assert.Equal("Instance", InstanceNames.Sanitize(""));
        Assert.Equal("a_b_c", InstanceNames.Sanitize("a/b\\c"));
        Assert.Equal("_COM1", InstanceNames.Sanitize("COM1"));
    }

    [Fact]
    public void SanitizeTruncatesLongNameToFilesystemSafeLength()
    {
        var longName = new string('x', 100);

        var sanitized = InstanceNames.Sanitize(longName);

        Assert.Equal(80, sanitized.Length);
        Assert.All(sanitized, character => Assert.DoesNotContain(character, Path.GetInvalidFileNameChars()));
    }

    [Fact]
    public void EnsureWithinAcceptsNestedPathUnderRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gnn-name-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var candidate = Path.Combine(root, "versions", "deep", "nested.json");

        var resolved = InstanceNames.EnsureWithin(root, candidate);

        Assert.StartsWith(Path.GetFullPath(root), resolved, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EnsureWithinRejectsPathEscapingRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gnn-name-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var escaped = Path.GetFullPath(Path.Combine(root, "..", "escaped-instance"));

        Assert.Throws<InvalidOperationException>(() => InstanceNames.EnsureWithin(root, escaped));
    }
}
