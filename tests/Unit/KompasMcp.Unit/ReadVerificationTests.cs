using KompasMcp.Contracts;
using KompasMcp.Domain.Verification;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>INVARIANT: a reading answer's level says what the ANSWER read, not what the call was: a read
/// that returned what it was asked for is structure_checked and no higher, a read that returned short of
/// it is call_returned with the unread part named.</summary>
/// <remarks>MEASURED defect (customer SSZ2, debt row 117): <c>kompas_measure_gap</c> and
/// <c>kompas_get_bom</c> answered <c>verification.level=argument_validated</c> with one
/// <c>host_validation</c> check while the kernel had measured the model, so a client could not tell a
/// performed read from a validated argument. The rule lives in the Domain so it needs no COM.
/// History: docs/decisions/contracts.md#read-verification</remarks>
public sealed class ReadVerificationTests
{
    [Fact]
    public void AReadThatReturnedWhatItWasAskedFor_IsStructureChecked()
    {
        var block = ReadVerification.Build("bom_rows_read", true, "строк 4, экземпляров 6");

        Assert.Equal(VerificationLevel.StructureChecked, block.Level);
        var check = Assert.Single(block.Checks);
        Assert.Equal("bom_rows_read", check.Name);
        Assert.True(check.Passed);
        Assert.Equal("строк 4, экземпляров 6", check.Observed);
        Assert.Equal(ReadVerification.ReadExpected, check.Expected);
        Assert.Empty(block.UnverifiedAspects);
    }

    /// <summary>A read that came back short must not claim the objects it did not read, and the level
    /// drops: <c>structure_checked</c> there would say the unread part had been read.</summary>
    [Fact]
    public void AReadThatReturnedShort_IsCallReturnedAndNamesTheGap()
    {
        var block = ReadVerification.Build(
            "gap_measured", false, "min_distance_mm не прочитан", new[] { "min_distance_unread" });

        Assert.Equal(VerificationLevel.CallReturned, block.Level);
        var check = Assert.Single(block.Checks);
        Assert.False(check.Passed);
        Assert.Equal(ReadVerification.ReadExpected, check.Expected);
        Assert.Equal(new[] { "min_distance_unread" }, block.UnverifiedAspects);
    }

    /// <summary>INVARIANT: a read completeness check names the expectation it was measured against,
    /// whether the read was complete or left a named gap that lowered the level.</summary>
    [Theory]
    [InlineData("drawing_view_rows_read", "строки всех видов чертежа прочитаны", "видов 3")]
    [InlineData("view_contours_read", "контуры всех видов чертежа прочитаны", "контуров 2 из 3")]
    [InlineData("document_counters_read",
        "признаки и тела прочитаны; для сборки - и компоненты",
        "признаков 4, тел 2, компонентов 0")]
    public void EachReadCompletenessCheck_NamesExpectedAndObserved_WhenCompleteAndWhenGap(
        string name, string expected, string observed)
    {
        var complete = ReadVerification.Build(name, true, observed, expected: expected);
        var full = Assert.Single(complete.Checks);
        Assert.Equal(VerificationLevel.StructureChecked, complete.Level);
        Assert.True(full.Passed);
        Assert.Equal(expected, full.Expected);
        Assert.Equal(observed, full.Observed);
        Assert.Empty(complete.UnverifiedAspects);

        var unread = name + "_unread";
        var partial = ReadVerification.Build(name, false, observed, new[] { unread }, expected);
        var failed = Assert.Single(partial.Checks);
        Assert.Equal(VerificationLevel.CallReturned, partial.Level);
        Assert.False(failed.Passed);
        Assert.Equal(expected, failed.Expected);
        Assert.Equal(observed, failed.Observed);
        Assert.Contains(unread, partial.UnverifiedAspects);
        Assert.DoesNotContain(partial.Checks, check => !check.Passed && check.Expected is null);
    }

    /// <summary>A short read that names nothing would read as "everything came back": the rule supplies the
    /// named gap itself rather than publishing an empty list.</summary>
    [Fact]
    public void AShortReadWithoutNamedReasons_GetsTheRuleOwnAspect()
    {
        var block = ReadVerification.Build("view_dimensions_read", false, "коллекция недоступна");

        Assert.Equal(VerificationLevel.CallReturned, block.Level);
        Assert.Contains(block.UnverifiedAspects, aspect =>
            aspect.StartsWith(ReadVerification.IncompletePrefix, StringComparison.Ordinal));
    }

    /// <summary>The level never rises above a read: a full reading answer is structure_checked even when it
    /// names aspects the level does not cover (a kernel-undefined value is not a geometry check).</summary>
    [Fact]
    public void AspectsNamedByAFullRead_DoNotRaiseTheLevel()
    {
        var block = ReadVerification.Build(
            "gap_measured", true, "ksMResCalculate, Lmin=5", new[] { "angle_not_applicable" });

        Assert.Equal(VerificationLevel.StructureChecked, block.Level);
        Assert.True(Assert.Single(block.Checks).Passed);
        Assert.Equal(new[] { "angle_not_applicable" }, block.UnverifiedAspects);
    }

    /// <summary>The Host's floor for a reading tool that got a Worker answer: a COM call DID happen, so
    /// <c>argument_validated</c> there is false. The floor claims nothing about the structure read.</summary>
    [Fact]
    public void TheFloorOfAWorkerRead_IsCallReturned()
    {
        var floor = ResultVerification.Floor(OperationStatus.Succeeded, readOnly: true, argumentsAccepted: true);

        Assert.Equal(VerificationLevel.CallReturned, floor.Level);
        Assert.Equal(new[] { "verification_level_set_by_worker_payload" }, floor.UnverifiedAspects);
        Assert.True(Assert.Single(floor.Checks).Passed);
    }

    /// <summary>A refused call reached no level at all, read or mutation: the refusal is the answer.</summary>
    [Fact]
    public void TheFloorOfARefusedCall_IsNone()
    {
        var floor = ResultVerification.Floor(OperationStatus.Failed, readOnly: true, argumentsAccepted: false);

        Assert.Equal(VerificationLevel.None, floor.Level);
        Assert.False(Assert.Single(floor.Checks).Passed);
    }

    /// <summary>A mutation keeps the aspect naming that no geometry or file effect was verified.</summary>
    [Fact]
    public void TheFloorOfAMutation_KeepsItsOwnAspect()
    {
        var floor = ResultVerification.Floor(OperationStatus.Succeeded, readOnly: false, argumentsAccepted: true);

        Assert.Equal(VerificationLevel.CallReturned, floor.Level);
        Assert.Equal(new[] { "geometry_or_file_effect_verified_in_worker_payload" }, floor.UnverifiedAspects);
    }
}
