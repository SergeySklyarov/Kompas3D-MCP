using KompasMcp.Contracts;

namespace KompasMcp.Domain.Files;

/// <summary>Which files a checkpoint of this document kind copies — decided BEFORE the first write.</summary>
/// <remarks>INVARIANT: a part and a drawing are ONE file; every other kind is refused with a NAMED reason,
/// so an assembly is not silently copied as its top file only. The assembly graph copy is a separate order.
/// History: docs/decisions/files.md#checkpoint-plan</remarks>
public static class CheckpointPlan
{
    /// <summary>The file plan, or the refusal code and message.</summary>
    public static (IReadOnlyList<string> Files, string? Code, string? Message) Files(
        DocumentKind kind, string? documentPath)
    {
        if (string.IsNullOrWhiteSpace(documentPath))
        {
            return (Array.Empty<string>(), ErrorCodes.CheckpointNoFile,
                "у документа нет файла на диске: копировать нечего. Сохраните его "
                + "(kompas_save_document с target_path) и повторите: контрольная точка копирует ФАЙЛ, "
                + "а не модель в памяти.");
        }

        if (kind is DocumentKind.Part or DocumentKind.Drawing)
        {
            return (new[] { documentPath }, null, null);
        }

        return (Array.Empty<string>(), ErrorCodes.CapabilityUnavailable, kind == DocumentKind.Assembly
            ? "контрольная точка сборки — следующим выпуском инструмента: копия одного верхнего файла "
              + "не содержит компонентов, поэтому точка сборки обещала бы больше, чем держит. Документ "
              + "не изменён."
            : $"контрольная точка поддерживается для детали и чертежа; вид «{kind}» — не в этом выпуске. "
              + "Документ не изменён.");
    }
}
