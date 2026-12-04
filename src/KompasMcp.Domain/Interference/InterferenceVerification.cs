using KompasMcp.Contracts;

namespace KompasMcp.Domain.Interference;

/// <summary>What the interference answer actually verified: one check per pair, and the pairs nobody
/// answered.</summary>
/// <remarks>INVARIANT: the level describes the ANSWER, not the call. A pair the kernel answered — by an
/// intersection or by the documented NULL — is checked; a pair whose call failed is UNKNOWN and is named
/// in <c>unverified_aspects</c>. INVARIANT: one unknown pair withholds the geometry level from the whole
/// answer, because the caller filters on the level, not on individual rows.
/// TEST: InterferenceVerificationTests. History: docs/decisions/assembly.md#interference-verification</remarks>
public static class InterferenceVerification
{
    /// <summary>Aspect naming one pair whose outcome was not read.</summary>
    public const string PairUnknownPrefix = "pair_outcome_unknown";

    /// <summary>Level, checks and unverified aspects of a pair-wise answer.</summary>
    public static (VerificationLevel Level, IReadOnlyList<NamedCheck> Checks,
        IReadOnlyList<string> Unverified) Build(IReadOnlyList<InterferencePairDto> pairs)
    {
        var checks = new List<NamedCheck>(pairs.Count);
        var unverified = new List<string>();
        for (var index = 0; index < pairs.Count; index++)
        {
            var pair = pairs[index];
            var answered = pair.Intersecting is not null;
            checks.Add(new NamedCheck(
                "pair_" + index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                answered,
                Observed: pair.ComponentA + "/" + pair.ComponentB + ": " + pair.Basis,
                Expected: "ядро ответило на пару (пересечение или документированный NULL)"));
            if (!answered)
            {
                unverified.Add(PairUnknownPrefix + " — пара «" + pair.ComponentA + "»/«" + pair.ComponentB
                    + "»: " + pair.Basis + "; исход пары не прочитан и «пересечения нет» не утверждается");
            }
        }

        var level = pairs.Count > 0 && pairs.All(pair => pair.Intersecting is not null)
            ? VerificationLevel.GeometryChecked
            : VerificationLevel.CallReturned;
        return (level, checks, unverified);
    }
}
