using KompasMcp.Contracts;

namespace KompasMcp.Domain.Verification;

/// <summary>The verification a READING answer publishes for its own payload: what it read, and what it
/// did not read.</summary>
/// <remarks>INVARIANT: the level describes the ANSWER, not the call. A read that returned the objects it
/// was asked for is <c>structure_checked</c> and nothing higher — the rows came out of the live model,
/// which proves nothing about geometry. A read that returned without reading what it asked for is
/// <c>call_returned</c>, and the unread part is NAMED: silence would read as "everything was confirmed".
/// A refusal is never a block with a low level — the call throws instead.
/// TEST: ReadVerificationTests. History: docs/decisions/contracts.md#read-verification</remarks>
public static class ReadVerification
{
    /// <summary>Aspect naming a read that returned without saying what it failed to read; a bare empty
    /// list of aspects would read as "everything was read".</summary>
    public const string IncompletePrefix = "read_incomplete";

    /// <summary>Default expectation of a read completeness check: the requested property was read.</summary>
    public const string ReadExpected = "прочитано";

    /// <summary>Named check for what a reading answer set out to confirm.</summary>
    /// <remarks>INVARIANT: Expected is always named. A failed check without one reads as an unmet
    /// expectation the answer never stated; the unread part is also named in UnverifiedAspects.
    /// History: docs/decisions/contracts.md#read-check-expectation</remarks>
    public static NamedCheck Check(
        string check, bool read, string? observed, string? expected = null) =>
        new(check, read, Observed: observed, Expected: expected ?? ReadExpected);

    /// <summary>Block of one reading answer.</summary>
    /// <param name="check">Name of the property read, identical in every tool that reads it, so a client
    /// matches on the name and not on the tool.</param>
    /// <param name="read">True only when the answer carries what it was asked to read.</param>
    /// <param name="observed">What came back, as one short measurement.</param>
    /// <param name="unread">Every part the level does not cover, named by the tool that knows it.</param>
    /// <param name="expected">What the read set out to confirm; the default names the read itself.</param>
    public static VerificationDto Build(
        string check, bool read, string? observed, IReadOnlyList<string>? unread = null,
        string? expected = null)
    {
        var aspects = unread is null ? new List<string>() : new List<string>(unread);
        if (!read && aspects.Count == 0)
        {
            aspects.Add(IncompletePrefix + " — " + check
                + ": чтение не состоялось, и ответ не называет, что именно осталось непрочитанным");
        }

        return new VerificationDto(
            read ? VerificationLevel.StructureChecked : VerificationLevel.CallReturned,
            new[] { Check(check, read, observed, expected) },
            aspects);
    }
}
