using KompasMcp.Domain.Files;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The folder a save target lives in: created when absent, named when it was.</summary>
/// <remarks>MEASURED: a save into a missing folder answered target_missing with no reason. TEST: temp
/// directories only, no КОМПАС. History: docs/decisions/files.md#save-directory</remarks>
public class SaveTargetDirectoryTests
{
    [Fact]
    public void AMissingFolder_IsCreatedAndNamed()
    {
        var root = Path.Combine(Path.GetTempPath(), "kompas-save-dir-" + Guid.NewGuid().ToString("N"));
        var target = Path.Combine(root, "out", "korpus.cdw");
        try
        {
            var (directory, created, error) = SaveTargetDirectory.Ensure(target);

            Assert.Null(error);
            Assert.True(created);
            Assert.Equal(Path.Combine(root, "out"), directory);
            Assert.True(Directory.Exists(directory));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void AnExistingFolder_IsNotReportedAsCreated()
    {
        var root = Path.Combine(Path.GetTempPath(), "kompas-save-dir-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var (_, created, error) = SaveTargetDirectory.Ensure(Path.Combine(root, "part.m3d"));

            Assert.Null(error);
            Assert.False(created);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ABareFileName_UsesTheCurrentFolder_AndCreatesNothing()
    {
        var (directory, created, error) = SaveTargetDirectory.Ensure("part.m3d");

        Assert.Null(error);
        Assert.False(created);
        Assert.Equal(".", directory);
    }
}
