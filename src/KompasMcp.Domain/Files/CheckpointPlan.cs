using KompasMcp.Contracts;

namespace KompasMcp.Domain.Files;

/// <summary>One file a point will hold: its ORIGINAL path and the name of its copy inside the point.</summary>
public sealed record CheckpointPlannedFile(string Path, string CopyName);

/// <summary>The files a point copies, or the refusal decided before the first write.</summary>
/// <remarks>INVARIANT: a refused plan writes nothing — the caller checks it first and only then copies, so
/// "refused" never leaves a half-written folder behind.
/// History: docs/decisions/files.md#checkpoint-store</remarks>
public sealed record CheckpointPlanResult(
    IReadOnlyList<CheckpointPlannedFile> Files, string? Code, string? Message)
{
    public bool Ok => Code is null;
}

/// <summary>Which files a checkpoint of this document kind copies — decided BEFORE the first write.</summary>
/// <remarks>INVARIANT: a part and a drawing are ONE file; an assembly copies its WHOLE graph — the top file
/// plus every unique component file — or, with <c>external_parts=read_only</c>, the top file alone, and the
/// point then protects no component. INVARIANT: two different component files under one name get distinct
/// copy names, because the point folder holds them side by side. LIMIT: the plan names files; whether they
/// exist on disk is checked by the caller before the first write.
/// History: docs/decisions/files.md#checkpoint-store</remarks>
public static class CheckpointPlan
{
    /// <summary>The file plan, or the refusal code and message.</summary>
    /// <param name="graph">The assembly structure (<c>kompas_list_components</c> with <c>recursive=true</c>);
    /// required for an assembly and ignored for every other kind.</param>
    /// <param name="externalParts"><c>copy</c> or <c>read_only</c>: whether component files of an assembly
    /// are copied into the point.</param>
    public static CheckpointPlanResult Files(DocumentKind kind, string? documentPath,
        IReadOnlyList<AssemblyComponentLink>? graph = null,
        string externalParts = AssemblyCopyPlan.ModeCopy)
    {
        if (string.IsNullOrWhiteSpace(documentPath))
        {
            return new CheckpointPlanResult(Array.Empty<CheckpointPlannedFile>(),
                ErrorCodes.CheckpointNoFile,
                "у документа нет файла на диске: копировать нечего. Сохраните его "
                + "(kompas_save_document с target_path) и повторите: контрольная точка копирует ФАЙЛ, "
                + "а не модель в памяти.");
        }

        if (kind is DocumentKind.Part or DocumentKind.Drawing)
        {
            return new CheckpointPlanResult(
                new[] { new CheckpointPlannedFile(documentPath, Path.GetFileName(documentPath)) },
                null, null);
        }

        if (kind == DocumentKind.Assembly)
        {
            return Assembly(documentPath, graph ?? Array.Empty<AssemblyComponentLink>(), externalParts);
        }

        return new CheckpointPlanResult(Array.Empty<CheckpointPlannedFile>(),
            ErrorCodes.CapabilityUnavailable,
            $"контрольная точка поддерживается для детали, сборки и чертежа; вид «{kind}» — не в этом "
            + "выпуске. Документ не изменён.");
    }

    /// <summary>The plan of an assembly: its top file and, unless the caller set <c>read_only</c>, every
    /// unique component file under its own name.</summary>
    private static CheckpointPlanResult Assembly(
        string topPath, IReadOnlyList<AssemblyComponentLink> graph, string externalParts)
    {
        var files = new List<CheckpointPlannedFile>
        {
            new(topPath, Path.GetFileName(topPath)),
        };

        if (externalParts == AssemblyCopyPlan.ModeReadOnly)
        {
            // read_only keeps the links on the client's files on purpose, so there is nothing to copy and
            // nothing to protect: the point holds the top assembly alone.
            return new CheckpointPlanResult(files, null, null);
        }

        // One file, inserted many times, is ONE file of the graph: the plan is keyed by the source path.
        // The top file is already in the plan, so a graph row that names it adds nothing.
        var sources = graph
            .Select(link => link.SourcePath)
            .Where(path => !string.IsNullOrWhiteSpace(path)
                && !string.Equals(path, topPath, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (sources.Length > AssemblyCopyPlan.MaxFiles)
        {
            return new CheckpointPlanResult(Array.Empty<CheckpointPlannedFile>(),
                ErrorCodes.CapabilityUnavailable,
                $"в графе сборки {sources.Length} файлов при пределе {AssemblyCopyPlan.MaxFiles}: "
                + "контрольная точка не снимается, чтобы вызов не шёл неограниченное время.");
        }

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFileName(topPath) };
        foreach (var source in sources)
        {
            files.Add(new CheckpointPlannedFile(source, UniqueName(Path.GetFileName(source), used)));
        }

        return new CheckpointPlanResult(files, null, null);
    }

    /// <summary>The source name, or the first <c>name-1</c>, <c>name-2</c>… not already taken.</summary>
    /// <remarks>WHY: two files from different folders may share a name, and copying both into one folder
    /// would make the second overwrite the first — a restore would then write one component twice.
    /// History: docs/decisions/files.md#checkpoint-store</remarks>
    private static string UniqueName(string name, HashSet<string> used)
    {
        if (used.Add(name))
        {
            return name;
        }

        var stem = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        for (var suffix = 1; ; suffix++)
        {
            var candidate = $"{stem}-{suffix}{extension}";
            if (used.Add(candidate))
            {
                return candidate;
            }
        }
    }
}
