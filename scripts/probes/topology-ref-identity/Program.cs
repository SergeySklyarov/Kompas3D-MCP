using System.Reflection;
using System.Text;

namespace TopologyRefIdentityProbe;

/// <summary>Runs the topology identity probe and writes its evidence JSON.</summary>
/// <remarks>Usage: <c>TopologyRefIdentityProbe [--part PATH] [--out PATH]</c>. Without arguments it
/// opens the tracked part fixture and reads its only body twice.
/// History: docs/status/TECH_DEBT.md line 155.</remarks>
internal static class Program
{
    /// <summary>STA: KOMPAS serves an apartment-threaded COM object, and the probe holds its
    /// interfaces across calls.</summary>
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        ResolveInteropFromInstallation();

        var root = RepoRoot();
        var part = Argument(args, "--part")
                   ?? Path.Combine(root, "docs", "acceptance", "evidence", "20261028-e2-probe-60d9076",
                       "rib.m3d");
        var output = Argument(args, "--out")
                     ?? Path.Combine(root, "scratch", "topology-ref-identity", "probe.json");

        using var probe = new TopologyRefIdentityProbe(Path.GetFullPath(part), Path.GetFullPath(output));
        return probe.Run();
    }

    private static string? Argument(string[] args, string key)
    {
        var index = Array.IndexOf(args, key);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "KompasMcp.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? Directory.GetCurrentDirectory();
    }

    /// <summary>Loads vendor interop from the installation: the project references it with
    /// <c>Private=false</c>, so nothing is copied next to the probe.</summary>
    private static void ResolveInteropFromInstallation()
    {
        var directory = typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "KompasInteropDir")?.Value;
        if (string.IsNullOrEmpty(directory))
        {
            return;
        }

        AppDomain.CurrentDomain.AssemblyResolve += (_, eventArgs) =>
        {
            var name = new AssemblyName(eventArgs.Name).Name;
            var candidate = Path.Combine(directory, name + ".dll");
            return name is not null && File.Exists(candidate) ? Assembly.LoadFrom(candidate) : null;
        };
    }
}
