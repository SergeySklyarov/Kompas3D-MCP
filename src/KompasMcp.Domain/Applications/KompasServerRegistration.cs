using System.Diagnostics;
using Microsoft.Win32;

namespace KompasMcp.Domain.Applications;

/// <summary>The executable name of the registered KOMPAS COM server and where that name came from.</summary>
/// <remarks>INVARIANT: the process name is the file name of the <c>LocalServer32</c> the connection
/// ProgID resolves to, so an edition whose server is <c>kStudy.exe</c> is found the same way as
/// <c>KOMPAS.exe</c>. INVARIANT: a missing registration falls back to <c>KOMPAS</c> and names the
/// fallback in <see cref="Source"/> instead of pretending the name was registered.
/// History: docs/decisions/adapter-core.md#study-edition-process-name</remarks>
public sealed record KompasProcessIdentity(
    string ProcessName,
    string Source,
    string? LocalServerPath,
    string? Clsid);

/// <summary>The single reader of the KOMPAS COM registration: ProgID -> CLSID -> LocalServer32.</summary>
public static class KompasServerRegistration
{
    /// <summary>The ProgID the adapter connects through.</summary>
    public const string DefaultProgId = "KOMPAS.Application.5";

    /// <summary>The process name used when no LocalServer32 can be read.</summary>
    public const string FallbackProcessName = "KOMPAS";

    /// <summary>Resolve the process name from the registration the connection uses.</summary>
    public static KompasProcessIdentity ResolveProcess(string progId = DefaultProgId)
    {
        var clsid = ProgIdToClsid(progId);
        if (clsid is null)
        {
            return Fallback(progId, null, "ProgID не зарегистрирован");
        }

        var raw = LocalServerRaw(clsid);
        var executable = ExecutableFromLocalServer(raw);
        var name = string.IsNullOrWhiteSpace(executable) ? null : Path.GetFileNameWithoutExtension(executable);
        if (string.IsNullOrWhiteSpace(name))
        {
            return Fallback(progId, clsid, raw is null
                ? "LocalServer32 не зарегистрирован"
                : "LocalServer32 не называет исполняемый файл");
        }

        return new KompasProcessIdentity(
            name,
            $"LocalServer32 CLSID {clsid} (ProgID {progId})",
            executable,
            clsid);
    }

    /// <summary>Build the identity for a LocalServer32 value (the test seam without a registry write).</summary>
    public static KompasProcessIdentity FromLocalServer(string? raw, string? clsid, string progId)
    {
        var executable = ExecutableFromLocalServer(raw);
        var name = string.IsNullOrWhiteSpace(executable) ? null : Path.GetFileNameWithoutExtension(executable);
        if (string.IsNullOrWhiteSpace(name))
        {
            return Fallback(progId, clsid, raw is null
                ? "LocalServer32 не зарегистрирован"
                : "LocalServer32 не называет исполняемый файл");
        }

        return new KompasProcessIdentity(
            name,
            clsid is null
                ? $"LocalServer32 (ProgID {progId})"
                : $"LocalServer32 CLSID {clsid} (ProgID {progId})",
            executable,
            clsid);
    }

    /// <summary>CLSID a ProgID resolves to in HKCR, or null.</summary>
    public static string? ProgIdToClsid(string progId)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Registry64);
            using var clsidKey = root.OpenSubKey(progId + "\\CLSID");
            return clsidKey?.GetValue(null) as string;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or ArgumentException or IOException)
        {
            return null;
        }
    }

    /// <summary>Executable registered for a ProgID, or null when it is not registered.</summary>
    public static string? LocalServerPath(string progId) =>
        ExecutableFromLocalServer(LocalServerRaw(ProgIdToClsid(progId)));

    /// <summary>Process ids of a named executable, for launch-PID attribution and instance counting.</summary>
    /// <remarks>INVARIANT: the Host and the Worker use this one enumerator, so `running_instances`
    /// answers the same question in both answers.
    /// History: docs/decisions/host.md#capabilities-cold</remarks>
    public static int[] SnapshotProcessIds(string processName)
    {
        var processes = Process.GetProcessesByName(processName);
        try
        {
            return processes.Select(p => p.Id).OrderBy(id => id).ToArray();
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    private static string? LocalServerRaw(string? clsid)
    {
        if (clsid is null)
        {
            return null;
        }

        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Registry64);
            using var server = root.OpenSubKey("CLSID\\" + clsid + "\\LocalServer32");
            return server?.GetValue(null) as string;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or ArgumentException or IOException)
        {
            // Registry reads can fail on a locked-down machine. "Not registered" and "not
            // readable" are reported the same way here, and the probe distinguishes them.
            return null;
        }
    }

    /// <summary>The executable path from a LocalServer32 value; quotes and arguments are stripped.</summary>
    public static string? ExecutableFromLocalServer(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        raw = raw.Trim();
        if (raw.StartsWith('"'))
        {
            var end = raw.IndexOf('"', 1);
            return end > 1 ? raw[1..end] : raw.Trim('"');
        }

        var space = raw.IndexOf(' ');
        return space > 0 ? raw[..space] : raw;
    }

    private static KompasProcessIdentity Fallback(string progId, string? clsid, string reason) =>
        new(
            FallbackProcessName,
            $"запасное имя '{FallbackProcessName}': {reason} (ProgID {progId}"
            + (clsid is null ? ")" : $", CLSID {clsid})"),
            null,
            clsid);
}
