using System.Reflection;
using System.Text;

namespace ComponentRefIdentityProbe;

/// <summary>Runs the component-identity probe and writes its evidence JSON.</summary>
/// <remarks>Usage: <c>ComponentRefIdentityProbe [--part-a PATH] [--part-b PATH] [--out PATH]</c>. Without
/// arguments it opens two small parts kept as tracked acceptance fixtures and inserts A twice, B once.
/// History: docs/status/TECH_DEBT.md line 125.</remarks>
internal static class Program
{
    /// <summary>STA: KOMPAS serves an apartment-threaded COM object, and the probe holds several of its
    /// interfaces at once across calls.</summary>
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        ResolveInteropFromInstallation();

        var root = RepoRoot();
        var partA = Argument(args, "--part-a")
                    ?? Path.Combine(root, "docs", "acceptance", "evidence", "20261117-spec-spw-link-50d4348",
                        "p1.m3d");
        var partB = Argument(args, "--part-b")
                    ?? Path.Combine(root, "docs", "acceptance", "evidence", "20261117-spec-spw-link-50d4348",
                        "p2.m3d");
        var output = Argument(args, "--out")
                     ?? Path.Combine(root, "scratch", "component-ref-identity", "probe.json");

        using var probe = new RefIdentityProbe(Path.GetFullPath(partA), Path.GetFullPath(partB),
            Path.GetFullPath(output));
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

    /// <summary>Loads the vendor interop from the installation: the project references it with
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
