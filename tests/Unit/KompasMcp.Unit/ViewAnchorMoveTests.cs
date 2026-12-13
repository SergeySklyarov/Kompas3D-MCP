using KompasMcp.Domain.Drawings;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>Which views a rebuild moved, from two collections of anchors.</summary>
/// <remarks>MEASURED: a rebuild moved А-А and Б-Б while redrawing their pictures. INVARIANT: a view missing from
/// one side is UNREAD, never "moved" with a made-up delta — the collection position is not an identity.
/// TEST: no CAD session. History: docs/decisions/drawings.md#rebuild-moves-views</remarks>
public class ViewAnchorMoveTests
{
    [Fact]
    public void AMovedAnchor_IsNamedWithBothReadings()
    {
        var before = new[] { new ViewAnchor(1, @"c:\m.m3d", 0d, 255d) };
        var after = new[] { new ViewAnchor(1, @"c:\m.m3d", 0d, 199.88d) };

        var (moved, unread) = ViewAnchorChanges.Compare(before, after);

        var move = Assert.Single(moved);
        Assert.Equal((1, 255d, 199.88d), (move.Number!.Value, move.YBefore!.Value, move.YAfter!.Value));
        Assert.Empty(unread);
    }

    [Fact]
    public void AnAnchorThatStayed_IsNotReported()
    {
        var anchors = new[] { new ViewAnchor(1, @"c:\m.m3d", 10d, 20d) };
        Assert.Empty(ViewAnchorChanges.Compare(anchors, anchors).Moved);
    }

    [Fact]
    public void AViewMissingOnOneSide_IsUnread_NotMoved()
    {
        var before = new[] { new ViewAnchor(2, @"c:\m.m3d", 0d, 0d) };
        var after = Array.Empty<ViewAnchor>();

        var (moved, unread) = ViewAnchorChanges.Compare(before, after);

        Assert.Empty(moved);
        Assert.Equal(new[] { 2 }, unread);
    }

    [Fact]
    public void AnUnreadCoordinate_IsUnread_NotMoved()
    {
        var before = new[] { new ViewAnchor(3, @"c:\m.m3d", null, 10d) };
        var after = new[] { new ViewAnchor(3, @"c:\m.m3d", 10d, 10d) };

        var (moved, unread) = ViewAnchorChanges.Compare(before, after);

        Assert.Empty(moved);
        Assert.Equal(new[] { 3 }, unread);
    }
}
