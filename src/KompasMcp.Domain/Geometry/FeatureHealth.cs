namespace KompasMcp.Domain.Geometry;

/// <summary>What the kernel says about ONE feature after a rebuild: its own error number and whether it is
/// valid. <c>IsValid = null</c> means the state was NOT READ, which is a gap, not health.</summary>
/// <remarks>INVARIANT: <see cref="IsBroken"/> treats an unread validity as "not broken" on purpose — a
/// refusal may rest only on what was measured, and "could not read" already travels as its own note.
/// History: docs/decisions/adapter-sketch.md#sketch-plane-order</remarks>
public readonly record struct FeatureHealth(string Key, int ObjectError, bool? IsValid)
{
    /// <summary>The kernel reported an error, or reported the feature invalid.</summary>
    public bool IsBroken => ObjectError != 0 || IsValid == false;
}

/// <summary>The rule a mutation that REBUILDS dependent features is judged by: a feature that was NOT
/// broken before and is broken after was broken BY this mutation.</summary>
/// <remarks>WHY BEFORE/AFTER AND NOT "any error": a document can already hold a feature the kernel marks
/// invalid, and refusing every edit of it would blame the caller for a state they did not create. Only a
/// NEW breakage — including a feature the mutation itself created and left broken — is its answer.
/// INVARIANT: the key is the feature NAME, not its position — an inserted feature shifts every later
/// position, and positional keys would compare two different features.
/// History: docs/decisions/adapter-sketch.md#sketch-plane-order</remarks>
public static class FeatureHealthChange
{
    public static IReadOnlyList<string> BrokenBy(
        IEnumerable<FeatureHealth> before,
        IEnumerable<FeatureHealth> after)
    {
        var brokenBefore = new HashSet<string>(StringComparer.Ordinal);
        foreach (var feature in before)
        {
            if (feature.IsBroken)
            {
                brokenBefore.Add(feature.Key);
            }
        }

        var broken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var feature in after)
        {
            if (feature.IsBroken && !brokenBefore.Contains(feature.Key))
            {
                broken.Add(feature.Key);
            }
        }

        return broken.OrderBy(key => key, StringComparer.Ordinal).ToArray();
    }
}
