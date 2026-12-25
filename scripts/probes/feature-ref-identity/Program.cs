using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace FeatureRefIdentityProbe;

/// <summary>Runs the feature identity probe and writes its evidence JSON.</summary>
/// <remarks>Usage: <c>FeatureRefIdentityProbe [--out PATH] [--fixture PATH]</c>. The probe builds its own
/// part: an extrusion, two same-size cuts, a fillet, a point pattern and a thread designation.
/// History: docs/status/TECH_DEBT.md line 170.</remarks>
internal static class Program
{
    /// <summary>STA: KOMPAS serves an apartment-threaded COM object, and the probe holds its
    /// interfaces across calls. The flag matches the product's dedicated COM thread.
    /// History: docs/status/TECH_DEBT.md line 170.</summary>
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        ResolveInteropFromInstallation();
        CoInitializeEx(IntPtr.Zero, 0x2 | 0x8);
        try
        {
            var root = RepoRoot();
            var output = Argument(args, "--out")
                         ?? Path.Combine(root, "scratch", "feature-ref-identity", "probe.json");
            var fixture = Argument(args, "--fixture")
                          ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output))!, "feature-identity.m3d");

            using var probe = new FeatureRefIdentityProbe(Path.GetFullPath(output), Path.GetFullPath(fixture));
            return probe.Run();
        }
        finally
        {
            CoUninitialize();
        }
    }

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(IntPtr reserved, uint coInit);

    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();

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
