using System.Reflection;
using System.Text;

namespace GapAssemblyComponentProbe;

/// <summary>Runs the gap probe and writes its evidence JSON.</summary>
/// <remarks>Usage: <c>GapAssemblyComponentProbe [--model PATH] [--out PATH] [--chassis NAME] [--names A,B]</c>.
/// Without arguments it opens the saved STEP assembly the research used and measures every top-level component
/// WITHOUT bodies of its own against the component with the most bodies (the chassis).
/// History: docs/decisions/assembly.md#gap-assembly</remarks>
internal static class Program
{
    /// <summary>STA: KOMPAS serves an apartment-threaded COM object, and the probe holds several of its
    /// interfaces at once across calls.</summary>
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        ResolveInteropFromInstallation();

        var model = Argument(args, "--model")
                    ?? Path.Combine("scratch", "aurender-repro", "models", "STEP", "A-boards.a3d");
        var output = Argument(args, "--out") ?? Path.Combine("scratch", "probe-gap-assembly-component.json");
        var chassis = Argument(args, "--chassis");
        var names = Argument(args, "--names")?.Split(',', StringSplitOptions.RemoveEmptyEntries);
        var inventoryOnly = args.Contains("--inventory-only");

        using var probe = new GapProbe(Path.GetFullPath(model), Path.GetFullPath(output), chassis, names,
            inventoryOnly);
        return probe.Run();
    }

    private static string? Argument(string[] args, string key)
    {
        var index = Array.IndexOf(args, key);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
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
