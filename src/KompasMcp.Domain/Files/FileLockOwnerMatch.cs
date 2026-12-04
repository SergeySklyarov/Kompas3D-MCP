using System.Text.RegularExpressions;

namespace KompasMcp.Domain.Files;

/// <summary>Whether the process holding a locked file is the KOMPAS instance the server is attached to.</summary>
/// <remarks>INVARIANT: the answer comes from the OS-NAMED holder (Restart Manager, «name (pid N)») and the
/// pid of the attached instance — never from a guess that «KOMPAS holds it». MEASURED case: after
/// <c>connect(mode=attach, process_id=&lt;owner&gt;)</c> the holder of the still-open file IS the attached
/// instance, and the refusal has to say so and name what the client can do.
/// TEST: FileLockOwnerMatchTests. History: docs/decisions/files.md#file-locked-guard</remarks>
public static class FileLockOwnerMatch
{
    private static readonly Regex PidPattern = new(@"\(pid (\d+)\)", RegexOptions.CultureInvariant);

    /// <summary>The first pid named in an owner string, or <c>null</c> when none is.</summary>
    public static int? PidOf(string? owner)
    {
        if (string.IsNullOrEmpty(owner))
        {
            return null;
        }

        var match = PidPattern.Match(owner);
        return match.Success && int.TryParse(match.Groups[1].Value, out var pid) ? pid : null;
    }

    /// <summary>True when the named holder is the attached KOMPAS process itself.</summary>
    public static bool IsAttachedApplication(string? owner, int? attachedPid) =>
        attachedPid is int pid && PidOf(owner) == pid;
}
