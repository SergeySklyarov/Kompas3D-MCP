namespace KompasMcp.Domain.Files;

/// <summary>The folder a save target lives in: created when absent, named in the answer when it was.</summary>
/// <remarks>MEASURED: a save into a missing folder answered <c>SAVE_FAILED</c>/<c>target_missing</c> with no
/// reason, and the same call succeeded once the folder existed — the client had to read "create it" out of a
/// refusal. INVARIANT: the product already answers "what if the folder does not exist" the same way in every
/// export (<c>kompas_export_step</c>, <c>kompas_export_stl</c>, <c>kompas_export_drawing</c>), so a save
/// follows the one answer instead of inventing a second one.
/// History: docs/decisions/files.md#save-directory</remarks>
public static class SaveTargetDirectory
{
    /// <summary>The target's folder, whether it was created, and the failure when it could not be.</summary>
    public static (string Directory, bool Created, string? Error) Ensure(string targetPath)
    {
        var directory = Path.GetDirectoryName(targetPath);
        if (string.IsNullOrEmpty(directory))
        {
            // A bare file name: its folder is the current one, which always exists.
            return (".", false, null);
        }

        if (Directory.Exists(directory))
        {
            return (directory, false, null);
        }

        try
        {
            Directory.CreateDirectory(directory);
            return (directory, true, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
                                       or ArgumentException)
        {
            return (directory, false, ex.Message);
        }
    }
}
