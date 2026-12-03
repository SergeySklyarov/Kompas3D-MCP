using KompasMcp.Domain.Geometry;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>What <c>kompas_set_visibility</c> may claim: only the state the kernel's own flag names after
/// the write.</summary>
/// <remarks>INVARIANT: the request and the <c>Update</c> return value are not observations. MEASURED on the
/// documented members: <c>Hidden</c> is a property and <c>Update</c> answers «принято», so the verdict is
/// built from a RE-READ, and an unread flag confirms nothing.
/// History: docs/decisions/adapter-core.md#object-visibility</remarks>
public sealed class VisibilityVerdictTests
{
    [Theory]
    [InlineData(true, VisibilityVerdict.Hidden)]
    [InlineData(false, VisibilityVerdict.Visible)]
    // "Not read" is its own word: an unread flag must not be published as «видно».
    [InlineData(null, VisibilityVerdict.NotRead)]
    public void Describe_names_the_observation(bool? hidden, string expected)
    {
        Assert.Equal(expected, VisibilityVerdict.Describe(hidden));
    }

    [Theory]
    // requestedVisible, hiddenAfter, expected
    // The read-back says exactly what was asked.
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    // The read-back says the opposite: a failed write, not a success with a note.
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    // Nothing was read: a request is not evidence.
    [InlineData(true, null, false)]
    [InlineData(false, null, false)]
    public void Confirmed_requires_a_matching_read_back(bool requestedVisible, bool? hiddenAfter, bool expected)
    {
        Assert.Equal(expected, VisibilityVerdict.Confirmed(requestedVisible, hiddenAfter));
    }

    [Fact]
    public void The_answer_publishes_the_read_back_not_the_request()
    {
        // Checked positionally because the assignment cannot be reached without КОМПАС: the answer's
        // `HiddenAfter` must come from the re-read variable, and never be derived from the requested
        // value — `HiddenAfter = !visible` would report the INTENT as a measurement.
        var source = File.ReadAllText(Path.Combine(
            RepoRoot, "src", "KompasMcp.Api5Adapter", "Api5Session.VisibilityEdit.cs"));
        Assert.Contains("HiddenAfter = hiddenAfter", source, StringComparison.Ordinal);
        Assert.DoesNotContain("HiddenAfter = !visible", source, StringComparison.Ordinal);
        Assert.Contains("var hiddenAfter = read();", source, StringComparison.Ordinal);
    }

    private static readonly string RepoRoot = FindRepoRoot();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "KompasMcp.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException(
            "KompasMcp.sln не найден выше " + AppContext.BaseDirectory);
    }
}
