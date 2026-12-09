using System.IO.Compression;
using System.Text;
using KompasMcp.Domain.Files;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>Whether a file was written by a NEWER KOMPAS than the one asked to open it.</summary>
/// <remarks>MEASURED: v24 refuses a file written by v25 with the same answer the core gives for a damaged
/// one, so a healthy file was reported as damaged; the version comes from the file's own marker
/// (<c>AppFullVersion</c>). INVARIANT: an unread version on either side is NOT "newer" — the refusal is
/// never built on a guess.
/// History: docs/decisions/files.md#open-version-refusal</remarks>
public class DocumentVersionRuleTests
{
    [Theory]
    [InlineData("25.0.5.2780", "24.0.7.2919", true)]
    [InlineData("24.0.7.2919", "25.0.5.2780", false)]
    [InlineData("25.1.0.1", "25.0.9.9", true)]
    [InlineData("25.0.5.2780", "25.0.5.1", false)]
    [InlineData("24.0.7.2919", "24.0.7.2919", false)]
    public void OnlyANewerReleaseIsAReasonToRefuse(string fileVersion, string applicationVersion, bool newer)
    {
        Assert.Equal(
            newer,
            DocumentVersionRule.IsWrittenByNewerApplication(
                DocumentVersionRule.Parse(fileVersion), DocumentVersionRule.Parse(applicationVersion)));
    }

    [Fact]
    public void AnUnreadVersionIsNeverNewer()
    {
        var version = DocumentVersionRule.Parse("25.0.5.0");

        Assert.False(DocumentVersionRule.IsWrittenByNewerApplication(null, version));
        Assert.False(DocumentVersionRule.IsWrittenByNewerApplication(version, null));
        Assert.False(DocumentVersionRule.IsWrittenByNewerApplication(null, null));
        Assert.Null(DocumentVersionRule.Parse("не версия"));
        Assert.Null(DocumentVersionRule.Parse(""));
        Assert.Null(DocumentVersionRule.Parse(null));
    }

    [Fact]
    public void TheWriterVersionIsReadFromTheFilesOwnMarker()
    {
        var path = WriteContainer("AppFullVersion=25.0.5.2780\nFileTypeName=Kompas.m3d\n");

        Assert.Equal(new Version(25, 0, 5, 2780), DocumentVersionRule.WriterVersion(path));
    }

    [Fact]
    public void AContainerWithoutTheVersionEntryOrWithoutTheMarkerHasNoWriterVersion()
    {
        Assert.Null(DocumentVersionRule.WriterVersion(WriteContainer("FileTypeName=Kompas.m3d\n")));
        Assert.Null(DocumentVersionRule.WriterVersion(
            Path.Combine(Path.GetTempPath(), "kompas-mcp-absent-" + Guid.NewGuid().ToString("N") + ".m3d")));
    }

    private static string WriteContainer(string fileInfo)
    {
        var path = Path.Combine(Path.GetTempPath(), "kompas-mcp-tests", Guid.NewGuid().ToString("N") + ".m3d");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        var entry = archive.CreateEntry("FileInfo");
        using var writer = new StreamWriter(entry.Open(), Encoding.Unicode);
        writer.Write("[FileInfo]\n" + fileInfo);
        return path;
    }
}
