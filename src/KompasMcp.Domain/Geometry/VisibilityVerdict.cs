namespace KompasMcp.Domain.Geometry;

/// <summary>What a visibility write may claim: only the state a RE-READ of the kernel's own flag
/// names.</summary>
/// <remarks>INVARIANT: the request is not an observation. A write that returned, and an <c>Update</c>
/// that returned TRUE, confirm nothing: the documented member is a property, and a property is
/// measured by reading it back. DOC: <c>imodelobject_hidden.html</c> («TRUE - объект скрыт, FALSE -
/// объект показан»), <c>imodelobject_update.html</c> («метод Update необходимо вызвать … чтобы эти
/// изменения вступили в силу»). History: docs/decisions/adapter-core.md#object-visibility</remarks>
public static class VisibilityVerdict
{
    /// <summary>The kernel reports the object hidden.</summary>
    public const string Hidden = "hidden";

    /// <summary>The kernel reports the object shown.</summary>
    public const string Visible = "visible";

    /// <summary>The flag was not read: neither hidden nor visible is claimed.</summary>
    public const string NotRead = "not_read";

    /// <summary>The observed state as the answer publishes it.</summary>
    public static string Describe(bool? hidden) => hidden switch
    {
        true => Hidden,
        false => Visible,
        _ => NotRead,
    };

    /// <summary>Whether the re-read confirms the write: an unread flag confirms nothing, and a flag that
    /// says the opposite is a failed write, not a success with a note.</summary>
    public static bool Confirmed(bool requestedVisible, bool? hiddenAfter) =>
        hiddenAfter is bool hidden && hidden == !requestedVisible;
}
