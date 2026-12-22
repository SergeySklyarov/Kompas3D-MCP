using Kompas6API5;
using KompasAPI7;
using KompasMcp.Api5Adapter.Api7;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;

namespace KompasMcp.Api5Adapter;

/// <summary>Array of part operations by a table of coordinates (profile <c>part-ops-v1</c>, SM-18).</summary>
/// <remarks>ROUTE: <c>IModelContainer.FeaturePatterns.Add(o3d_TablePattern=522)</c> →
/// <c>ITablePattern.FileName</c> (<c>.txt</c>, measured encoding/separator) →
/// <c>PointsType=ksPParamCoord</c>, orientation saved → <c>Update()</c>. MEASURED: every data row is an
/// instance; the source operation stays in the model; the file is linked and re-read on open and rebuild.
/// LIMIT: operations only; other formats, non-UTF-8 encodings, cylindrical/spherical coordinates and
/// orientation by normal/object are not part of the tool. History:
/// docs/decisions/part-ops.md#table-implemented</remarks>
public partial class Api5Session
{
    /// <summary>Array of part operations by a table file (SM-18).</summary>
    public PatternResult PatternTable(PatternTableCommand command)
    {
        ValidatePatternTable(command);

        var document = RequireDocument(command.DocumentId);
        var part = document.PartNow();
        var bridge = BridgeFor(document);
        var container = RequirePatternContainer(bridge, document);

        // The table is parsed and checked BEFORE any CAD call: the kernel silently skips malformed rows
        // and answers Update=true for a missing file without changing the model.
        var tableFile = RequirePatternTableFile(command.InputPath);

        var bodiesBefore = CountBodies(document);
        var holesBefore = ReadHoleAxes(part, command.ExpectedHoleRadiusMm, command.ExpectedHoleHeightMm);
        var patternsBefore = Api7Pattern.Count(container);

        RequirePatternOperationSources(document, command.SourceRefs);
        var sources7 = ResolvePatternSources(
            bridge, document, part, command.SourceRefs, PatternCopyKind.Operations);

        ClearKompasResult(document);
        var (pattern, failure) = Api7Pattern.TryCreateTablePattern(container, sources7, tableFile.Path);
        if (pattern is null || failure is not null)
        {
            throw TablePatternCreationFailure(document, container, pattern, failure, command, tableFile,
                patternsBefore);
        }

        var result = FinishPattern(
            document,
            part,
            container,
            pattern,
            null,
            "table",
            bodiesBefore,
            holesBefore,
            command.ExpectedVolumeMm3,
            command.ExpectedBodyCount,
            command.ExpectedHoleCount,
            command.ExpectedHoleRadiusMm,
            command.ExpectedHoleHeightMm,
            command.ExpectedHoleCentersMm,
            Array.Empty<string>(),
            expectedTableFileName: tableFile.Path,
            expectedTablePoints: tableFile.Points);

        RequireTableFileUnchanged(document, tableFile, result);
        return result;
    }

    /// <summary>Shape checks of the table command that need no file or CAD call.</summary>
    internal static void ValidatePatternTable(PatternTableCommand command)
    {
        if (command.SourceRefs.Count == 0)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Массив по таблице без исходных операций не собирается: список source_refs пуст. " +
                "Признак не создавался.",
                RetryPolicy.Never);
        }

        if (string.IsNullOrWhiteSpace(command.InputPath))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Путь к файлу таблицы пуст: нужен абсолютный путь к .txt. Признак не создавался.",
                RetryPolicy.Never);
        }
    }

    private static PatternTableFile RequirePatternTableFile(string path)
    {
        var file = PatternTableFileReader.TryRead(path, out var problem);
        if (file is null)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                problem!.Message + " Признак не создавался.",
                RetryPolicy.Never,
                details: problem.Details);
        }

        ValidateDistinctPatternPoints(file.Points, file.LineNumbers);
        return file;
    }

    private KompasContractException TablePatternCreationFailure(
        DocumentEntry document,
        IModelContainer container,
        ITablePattern? pattern,
        string? failure,
        PatternTableCommand command,
        PatternTableFile tableFile,
        int? patternsBefore)
    {
        var patternName = SafeModelName(pattern);
        string? featureRef = null;
        var patternLeft = pattern is not null;
        if (pattern is not null)
        {
            // The feature was created but not built: it is part of the tree and must be named, not
            // silently left behind. The revision moves before the reference is registered.
            SettleAfterMutation(document);
            BumpRevision(document, "pattern.table.failure");
            var entity = FindUniqueTreeEntity(document, patternName);
            var reference = References.Register("feature", document.Id, document.Revision,
                entity ?? (object)pattern);
            featureRef = reference.Id;
            if (patternsBefore is int before && Api7Pattern.Count(container) is int after)
            {
                patternLeft = after > before;
            }
        }

        var snapshot = new Dictionary<string, object?>
        {
            ["code"] = "table_pattern_not_built",
            ["api7_failure"] = failure,
            ["table_path"] = tableFile.Path,
            ["rows"] = tableFile.Points.Count,
            ["source_refs"] = command.SourceRefs.Count,
            ["pattern_owner"] = patternName,
            ["pattern_left_in_tree"] = patternLeft,
            ["partial_effects"] = patternLeft || featureRef is not null,
        };
        if (featureRef is not null)
        {
            snapshot["feature_ref"] = featureRef;
        }

        AddKompasFailure(snapshot, ReadKompasFailure(document));
        return new KompasContractException(
            ErrorCodes.GeometryFailed,
            "Массив по таблице не построен: " + (failure ?? "фабрика не отдала объект")
            + (featureRef is not null
                ? ". Признак остался в дереве: feature_ref " + featureRef +
                  "; удалите его и повторите вызов."
                : ". Признак не создавался."),
            RetryPolicy.ReacquireContext,
            partialEffects: patternLeft || featureRef is not null,
            details: new Dictionary<string, object?> { ["failure_snapshot"] = snapshot });
    }

    /// <summary>The model is linked to the file: a change during the call is not success.</summary>
    /// <remarks>INVARIANT: a feature left in the tree is named with its reference and partial_effects,
    /// so the caller can delete it before retrying. History:
    /// docs/decisions/part-ops.md#table-implemented</remarks>
    private void RequireTableFileUnchanged(
        DocumentEntry document, PatternTableFile before, PatternResult result)
    {
        var after = PatternTableFileReader.TryRead(before.Path, out var problem);
        if (after is not null && after.Content.AsSpan().SequenceEqual(before.Content))
        {
            return;
        }

        var snapshot = new Dictionary<string, object?>
        {
            ["code"] = "table_file_changed",
            ["table_path"] = before.Path,
            ["change"] = after is null ? problem?.Message : "содержимое файла изменилось во время вызова",
            ["feature_ref"] = result.FeatureRef,
            ["pattern_owner"] = result.Readout.OwnerName,
            ["pattern_left_in_tree"] = true,
            ["partial_effects"] = true,
        };
        AddKompasFailure(snapshot, ReadKompasFailure(document));
        throw new KompasContractException(
            ErrorCodes.VerificationFailed,
            "Файл таблицы изменился между разбором и построением: массив оставлен в дереве, " +
            "feature_ref " + result.FeatureRef.Id + "; удалите его и повторите вызов. " +
            (snapshot["change"]?.ToString() ?? ""),
            RetryPolicy.ReacquireContext,
            partialEffects: true,
            details: new Dictionary<string, object?> { ["failure_snapshot"] = snapshot });
    }
}
