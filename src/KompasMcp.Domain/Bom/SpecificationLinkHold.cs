namespace KompasMcp.Domain.Bom;

/// <summary>Whether the link a model reads back already satisfies a write request.</summary>
/// <remarks>INVARIANT: a request the model already holds writes NOTHING. MEASURED: re-writing the same
/// name and mode marks the document changed and moves its revision even when
/// <c>ISpecificationDescription.Update()</c> answers FALSE, so the repeat used to invalidate the
/// client's revision for no change. A name that cannot be read is never "the same file".
/// History: docs/decisions/bom.md#spec-link</remarks>
public static class SpecificationLinkHold
{
    /// <summary>True when the read-back name addresses <paramref name="requestedPath"/> AND the read mode
    /// equals <paramref name="requestedCode"/>.</summary>
    public static bool Holds(string? readName, int? readCode, string? requestedPath, int requestedCode) =>
        readCode == requestedCode && SameFile(readName, requestedPath);

    /// <summary>Two file names address the same file; an empty, unreadable or malformed name is never a
    /// match. Case is ignored because the kernel's own name is not guaranteed to keep it.</summary>
    public static bool SameFile(string? first, string? second)
    {
        if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second))
        {
            return false;
        }

        try
        {
            return string.Equals(Path.GetFullPath(first), Path.GetFullPath(second),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
