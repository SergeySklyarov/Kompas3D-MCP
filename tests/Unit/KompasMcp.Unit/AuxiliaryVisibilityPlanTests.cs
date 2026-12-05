using KompasMcp.Domain.Imaging;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The auxiliary-geometry swap around a snapshot — what <c>kompas_export_image</c> does with the
/// document flag, decided BEFORE the flag is touched.</summary>
/// <remarks>INVARIANT: an unread previous value refuses the hide, so the document cannot be left in a state
/// nobody can put back. The decision is a PURE function, so the deterministic lane calls it directly; only
/// the one property nothing here can prove without КОМПАС — that the restore runs in the caller's
/// <c>finally</c> and never throws — is checked against the source, and that check is named as such.
/// History: docs/decisions/adapter-core.md#aux-visibility</remarks>
public sealed class AuxiliaryVisibilityPlanTests
{
    [Theory]
    // requested, previousState, expected
    // The caller did not ask: nothing is read and nothing is written.
    [InlineData(false, null, AuxiliaryHideDecision.Skip)]
    [InlineData(false, true, AuxiliaryHideDecision.Skip)]
    [InlineData(false, false, AuxiliaryHideDecision.Skip)]
    // The state was read in BOTH values: hiding is safe because the value to put back is known.
    [InlineData(true, true, AuxiliaryHideDecision.Apply)]
    [InlineData(true, false, AuxiliaryHideDecision.Apply)]
    // The state was NOT read: hiding would be a change nobody can undo, so the call refuses instead.
    [InlineData(true, null, AuxiliaryHideDecision.RefuseUnreadable)]
    public void Decide_returns_the_named_outcome(
        bool requested, bool? previousState, AuxiliaryHideDecision expected)
    {
        Assert.Equal(expected, AuxiliaryVisibilityPlan.Decide(requested, previousState));
    }

    [Theory]
    // previousState, readBack, expected
    [InlineData(true, true, true)]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    // An unread value is confirmed by nothing: neither the previous value nor the read-back may be
    // substituted for a measurement.
    [InlineData(null, null, false)]
    [InlineData(null, true, false)]
    [InlineData(false, null, false)]
    public void Restored_is_confirmed_only_by_a_matching_read_back(
        bool? previousState, bool? readBack, bool expected)
    {
        Assert.Equal(expected, AuxiliaryVisibilityPlan.Restored(previousState, readBack));
    }

    [Fact]
    public void The_restore_runs_from_the_callers_finally_and_survives_a_throwing_kernel()
    {
        // THIS ONE IS READ FROM THE SOURCE, and the reason is named: the restore runs inside the
        // caller's `finally`, and an exception there would replace a finished snapshot's result with a
        // refusal — the picture lost because a display flag could not be put back. Reaching that needs
        // KOMPAS to throw from the setter, which the deterministic lane cannot do. So two guarantees are
        // checked positionally: the call sits in the `finally` block, and `Restore` catches `Exception`
        // (not only `COMException`) and reports `restored = false` instead of rethrowing.
        var swap = File.ReadAllText(Path.Combine(
            RepoRoot, "src", "KompasMcp.Api5Adapter", "AuxiliaryVisibilitySwap.cs"));
        var restore = Body(swap, "public static void Restore(");
        Assert.Contains("catch (Exception ex)", restore, StringComparison.Ordinal);
        Assert.DoesNotContain("catch (COMException", restore, StringComparison.Ordinal);
        Assert.Contains("restored = false;", restore, StringComparison.Ordinal);

        var caller = File.ReadAllText(Path.Combine(
            RepoRoot, "src", "KompasMcp.Api5Adapter", "Api5Session.ImageExport.cs"));
        var finallyBlock = Body(caller, "finally");
        Assert.Contains("AuxiliaryVisibilitySwap.Restore(document, auxiliaryState", finallyBlock,
            StringComparison.Ordinal);

        // The refusal is finished AFTER that block, in a catch around the whole post-hide region: the
        // values a refusal publishes are the state the call leaves, so they cannot be read at the throw.
        var catchBlock = Body(caller, "catch (KompasContractException refusal) when (command.HideAuxiliary)");
        Assert.Contains("WithAuxiliaryOutcome(", catchBlock, StringComparison.Ordinal);
        Assert.True(caller.IndexOf("WithAuxiliaryOutcome(", StringComparison.Ordinal)
            > caller.IndexOf("AuxiliaryVisibilitySwap.Restore(document, auxiliaryState", StringComparison.Ordinal));
        Assert.Contains("AuxiliaryOutcome.Details(", caller, StringComparison.Ordinal);
    }

    [Fact]
    public void The_restore_gate_is_the_attempt_not_the_confirmation()
    {
        // A read-back that did not confirm the write leaves the flag in an UNKNOWN state — exactly when
        // putting it back matters most. Gating the restore on `Applied` would skip it there, so the gate
        // must be `Attempted`; asserted by the name of the guard the caller uses.
        var caller = File.ReadAllText(Path.Combine(
            RepoRoot, "src", "KompasMcp.Api5Adapter", "Api5Session.ImageExport.cs"));
        Assert.Contains("if (auxiliaryState.Attempted)", caller, StringComparison.Ordinal);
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

    /// <summary>Body of a declaration or block: from its opening brace to the matching closing one.</summary>
    /// <remarks>INVARIANT: line breaks are normalised first. `.gitattributes` writes CRLF into `.cs` on
    /// checkout, while the multi-line literals the callers search for are written with "\n" - the same
    /// source then passed on a dev tree and failed on a fresh checkout. History:
    /// docs/decisions/releases.md#ci-cloud</remarks>
    private static string Body(string source, string declaration)
    {
        source = source.Replace("\r\n", "\n", StringComparison.Ordinal);
        var start = source.IndexOf(declaration, StringComparison.Ordinal);
        Assert.True(start >= 0, $"в объявлении не найдено: {declaration}");
        var open = source.IndexOf('{', start);
        Assert.True(open >= 0, $"у объявления нет тела: {declaration}");

        var depth = 0;
        for (var i = open; i < source.Length; i++)
        {
            if (source[i] == '{')
            {
                depth++;
            }
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return source[open..(i + 1)];
                }
            }
        }

        Assert.Fail($"тело объявления не закрыто: {declaration}");
        return string.Empty;
    }
}
