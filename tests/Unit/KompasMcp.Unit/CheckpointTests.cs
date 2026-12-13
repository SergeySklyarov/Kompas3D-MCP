using KompasMcp.Contracts;
using KompasMcp.Domain.Files;
using KompasMcp.Domain.Paths;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>Checkpoints as a FILE contract: the manifest, the file plan, the id, the limit and the pre-write
/// check. The CAD side (closing, reopening, writing back) is held by the `CPK` acceptance group.</summary>
/// <remarks>INVARIANT: nothing is restored from a point whose copies do not match its manifest, and the
/// ninth point of one path is refused rather than making room by deleting the oldest.
/// History: docs/decisions/files.md#checkpoint-store</remarks>
public sealed class CheckpointTests : IDisposable
{
    private readonly string _directory;

    public CheckpointTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "kompas-mcp-tests",
            "checkpoint-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover temp folder is noise, not a failed assertion.
        }
    }

    private string Writable => Path.Combine(_directory, "writable");

    private CheckpointStore Store() => new(Path.Combine(_directory, "service"));

    private string DocumentFile(string name = "part.m3d", string content = "model-bytes")
    {
        Directory.CreateDirectory(Writable);
        var path = Path.Combine(Writable, name);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>Write a point exactly as `create` does: copies first, then the manifest.</summary>
    private CheckpointManifest WritePoint(CheckpointStore store, string documentPath, string id,
        string content = "model-bytes")
    {
        var folder = store.PointFolder(documentPath, id);
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, Path.GetFileName(documentPath));
        File.WriteAllText(copy, content);
        var manifest = new CheckpointManifest(
            id, "2026-12-13T07:00:00.0000000+00:00", "doc-1", documentPath, "part", 3, "app-1",
            false, false, null,
            new[] { new CheckpointFile(documentPath, new FileInfo(copy).Length, FileHash.Sha256(copy)) });
        File.WriteAllText(Path.Combine(folder, CheckpointManifest.FileName), manifest.ToJson());
        return manifest;
    }

    // ---- the manifest ----

    [Fact]
    public void Manifest_IsWrittenInSnakeCase_AndParsesBack()
    {
        var document = DocumentFile();

        var manifest = WritePoint(Store(), document, "20261213-070000-abcdef");

        var json = File.ReadAllText(Path.Combine(
            Store().PointFolder(document, manifest.CheckpointId), CheckpointManifest.FileName));
        Assert.Contains("\"checkpoint_id\"", json, StringComparison.Ordinal);
        Assert.Contains("\"document_path\"", json, StringComparison.Ordinal);
        Assert.Contains("\"dirty_before\"", json, StringComparison.Ordinal);

        var parsed = CheckpointManifest.TryParse(json);
        Assert.NotNull(parsed);
        Assert.Equal(manifest.CheckpointId, parsed!.CheckpointId);
        Assert.Equal(document, parsed.DocumentPath);
        Assert.Equal(3, parsed.Revision);
        Assert.Equal("app-1", parsed.ApplicationId);
        Assert.Single(parsed.Files);
        Assert.Equal(document, parsed.Files[0].Path);
        Assert.Equal(FileHash.Sha256(document), parsed.Files[0].Sha256);
        Assert.Equal(new FileInfo(document).Length, parsed.Files[0].Bytes);
    }

    [Fact]
    public void Manifest_ThatIsNotAManifest_IsNotParsed()
    {
        Assert.Null(CheckpointManifest.TryParse("{ not json"));
        Assert.Null(CheckpointManifest.TryParse("{}"));
    }

    [Fact]
    public void Verify_AcceptsAnIntactPoint()
    {
        var document = DocumentFile();
        var store = Store();
        var manifest = WritePoint(store, document, "20261213-070000-abcdef");

        Assert.Empty(manifest.Verify(store.PointFolder(document, manifest.CheckpointId)));
    }

    [Fact]
    public void Verify_NamesAMissingCopy_ATruncatedCopy_AndAChangedCopy()
    {
        var document = DocumentFile();
        var store = Store();
        var manifest = WritePoint(store, document, "20261213-070000-abcdef");
        var folder = store.PointFolder(document, manifest.CheckpointId);
        var copy = CheckpointManifest.CopyPath(folder, manifest.Files[0]);
        Assert.NotNull(copy);

        // Same SIZE, different bytes: only the sha256 can tell this from an intact copy.
        File.WriteAllText(copy, "model-bytez");
        Assert.Contains(manifest.Verify(folder), reason => reason.Contains("sha256", StringComparison.Ordinal));

        File.WriteAllText(copy, "short");
        Assert.Contains(manifest.Verify(folder), reason => reason.Contains("весит", StringComparison.Ordinal));

        File.Delete(copy);
        Assert.Contains(manifest.Verify(folder), reason => reason.Contains("копии", StringComparison.Ordinal));
    }

    [Fact]
    public void Verify_ReadsOnlyInsideThePointFolder_EvenWhenTheManifestNamesAnotherPath()
    {
        var document = DocumentFile();
        var store = Store();
        var manifest = WritePoint(store, document, "20261213-070000-abcdef");
        var folder = store.PointFolder(document, manifest.CheckpointId);

        // A hand-edited manifest naming a file OUTSIDE the point must not make Verify read that file.
        var foreign = Path.Combine(_directory, "foreign.m3d");
        File.WriteAllText(foreign, "model-bytes");
        var edited = manifest with
        {
            Files = new[]
            {
                new CheckpointFile(foreign, new FileInfo(foreign).Length, FileHash.Sha256(foreign)),
            },
        };

        Assert.Contains(edited.Verify(folder), reason => reason.Contains("копии", StringComparison.Ordinal));
    }

    [Fact]
    public void Verify_RefusesACopyNameThatIsNotABareFileName()
    {
        var document = DocumentFile();
        var store = Store();
        var manifest = WritePoint(store, document, "20261213-070000-abcdef");
        var folder = store.PointFolder(document, manifest.CheckpointId);
        var copy = Path.Combine(folder, Path.GetFileName(document));

        // A copy name with a separator or ".." would make a restore read (and write back) anywhere.
        foreach (var name in new[] { "..\\..\\part.m3d", "files\\part.m3d", "..", "C:\\part.m3d" })
        {
            var edited = manifest with
            {
                Files = new[]
                {
                    new CheckpointFile(document, new FileInfo(copy).Length, FileHash.Sha256(copy), name),
                },
            };

            Assert.Contains(edited.Verify(folder),
                reason => reason.Contains("не именем файла", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Manifest_KeepsTheExternalPartsMode_OfAnAssembly()
    {
        var document = DocumentFile("top.a3d");
        var store = Store();
        var folder = store.PointFolder(document, "20261213-070000-abcdef");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, Path.GetFileName(document));
        File.WriteAllText(copy, "assembly-bytes");
        var manifest = new CheckpointManifest(
            "20261213-070000-abcdef", "2026-12-13T07:00:00.0000000+00:00", "doc-1", document, "assembly",
            3, "app-1", false, false, null,
            new[] { new CheckpointFile(document, new FileInfo(copy).Length, FileHash.Sha256(copy)) },
            AssemblyCopyPlan.ModeReadOnly);
        File.WriteAllText(Path.Combine(folder, CheckpointManifest.FileName), manifest.ToJson());

        var parsed = CheckpointManifest.TryParse(
            File.ReadAllText(Path.Combine(folder, CheckpointManifest.FileName)));

        Assert.NotNull(parsed);
        Assert.Equal(AssemblyCopyPlan.ModeReadOnly, parsed.ExternalParts);
        // A part's manifest has no mode: "not applicable" is null, never a mode that was not chosen.
        Assert.Null(WritePoint(store, DocumentFile("part2.m3d"), "20261213-070001-aaaaaa").ExternalParts);
    }

    // ---- the write-back of a restore ----

    [Fact]
    public void WriteBack_WritesEveryFile_AndNamesTheOneItCannotWrite_WithoutStopping()
    {
        var top = DocumentFile("top.a3d", "top-at-point");
        var component = DocumentFile("component.m3d", "component-at-point");
        var store = Store();
        var folder = store.PointFolder(top, "20261213-070000-abcdef");
        Directory.CreateDirectory(folder);
        var topCopy = Path.Combine(folder, Path.GetFileName(top));
        var componentCopy = Path.Combine(folder, Path.GetFileName(component));
        File.WriteAllText(topCopy, "top-at-point");
        File.WriteAllText(componentCopy, "component-at-point");
        var files = new[]
        {
            new CheckpointFile(top, new FileInfo(topCopy).Length, FileHash.Sha256(topCopy)),
            new CheckpointFile(component, new FileInfo(componentCopy).Length, FileHash.Sha256(componentCopy)),
        };
        var manifest = new CheckpointManifest(
            "20261213-070000-abcdef", "2026-12-13T07:00:00.0000000+00:00", "doc-1", top, "assembly", 3,
            "app-1", false, false, null, files, AssemblyCopyPlan.ModeCopy);

        // The client edited BOTH files after the point, and one of them is now «только чтение».
        File.WriteAllText(top, "top-edited");
        File.WriteAllText(component, "component-edited");
        var info = new FileInfo(component);
        info.IsReadOnly = true;
        try
        {
            var (restored, failed) = CheckpointWriteBack.Write(manifest, folder,
                new PathPolicy(Array.Empty<string>(), new[] { Writable }));

            Assert.Equal(new[] { top }, restored);
            var failure = Assert.Single(failed);
            Assert.Equal(component, failure.Path);
            Assert.Contains("только чтение", failure.Reason, StringComparison.Ordinal);

            // The one file that COULD be written was written: a partial restore is published, not undone.
            Assert.Equal("top-at-point", File.ReadAllText(top));
            Assert.Equal("component-edited", File.ReadAllText(component));
        }
        finally
        {
            info.IsReadOnly = false;
        }
    }

    // ---- the file plan ----

    [Fact]
    public void Plan_PartAndDrawing_IsExactlyOneFile()
    {
        var document = DocumentFile();
        foreach (var kind in new[] { DocumentKind.Part, DocumentKind.Drawing })
        {
            var plan = CheckpointPlan.Files(kind, document);
            Assert.Null(plan.Code);
            Assert.Null(plan.Message);
            var file = Assert.Single(plan.Files);
            Assert.Equal(document, file.Path);
            Assert.Equal(Path.GetFileName(document), file.CopyName);
        }
    }

    [Fact]
    public void Plan_Assembly_IsTheTopFileAndEveryUniqueComponentFile()
    {
        var top = DocumentFile("top.a3d");
        var bracket = DocumentFile("bracket.m3d");
        var plate = DocumentFile("plate.m3d");
        var graph = new[]
        {
            new AssemblyComponentLink(bracket, null, IsAssembly: false, Insertions: 2),
            new AssemblyComponentLink(plate, null, IsAssembly: false, Insertions: 1),
            // The same file inserted twice is ONE file of the graph, not two entries.
            new AssemblyComponentLink(bracket, null, IsAssembly: false, Insertions: 1),
            new AssemblyComponentLink(top, null, IsAssembly: false, Insertions: 1),
        };

        var plan = CheckpointPlan.Files(DocumentKind.Assembly, top, graph);

        Assert.Null(plan.Code);
        Assert.Equal(3, plan.Files.Count);
        Assert.Equal(top, plan.Files[0].Path);
        Assert.Equal(new[] { bracket, plate }, plan.Files.Skip(1).Select(file => file.Path).ToArray());
        Assert.Equal(plan.Files.Count, plan.Files.Select(file => file.CopyName).Distinct().Count());
    }

    [Fact]
    public void Plan_Assembly_KeepsTwoDifferentFilesWithOneName_Apart()
    {
        var top = DocumentFile("top.a3d");
        var first = Path.Combine(Writable, "left", "bracket.m3d");
        var second = Path.Combine(Writable, "right", "bracket.m3d");
        Directory.CreateDirectory(Path.GetDirectoryName(first)!);
        Directory.CreateDirectory(Path.GetDirectoryName(second)!);
        File.WriteAllText(first, "left");
        File.WriteAllText(second, "right");
        var graph = new[]
        {
            new AssemblyComponentLink(first, null, IsAssembly: false, Insertions: 1),
            new AssemblyComponentLink(second, null, IsAssembly: false, Insertions: 1),
        };

        var plan = CheckpointPlan.Files(DocumentKind.Assembly, top, graph);

        Assert.Null(plan.Code);
        var names = plan.Files.Select(file => file.CopyName).ToArray();
        Assert.Equal(3, names.Length);
        Assert.Equal(names.Length, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal("bracket-1.m3d", names[2]);
    }

    [Fact]
    public void Plan_Assembly_ReadOnly_CopiesTheTopFileAlone()
    {
        var top = DocumentFile("top.a3d");
        var graph = new[]
        {
            new AssemblyComponentLink(DocumentFile("bracket.m3d"), null, IsAssembly: false, Insertions: 1),
        };

        var plan = CheckpointPlan.Files(
            DocumentKind.Assembly, top, graph, AssemblyCopyPlan.ModeReadOnly);

        Assert.Null(plan.Code);
        Assert.Equal(top, Assert.Single(plan.Files).Path);
    }

    [Fact]
    public void Plan_DocumentWithoutAFile_IsCheckpointNoFile()
    {
        var plan = CheckpointPlan.Files(DocumentKind.Part, null);

        Assert.Empty(plan.Files);
        Assert.Equal(ErrorCodes.CheckpointNoFile, plan.Code);
        Assert.Contains("kompas_save_document", plan.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_FragmentAndSpecification_AreRefusedByName()
    {
        foreach (var kind in new[] { DocumentKind.Fragment, DocumentKind.Specification })
        {
            var plan = CheckpointPlan.Files(kind, DocumentFile());
            Assert.Empty(plan.Files);
            Assert.Equal(ErrorCodes.CapabilityUnavailable, plan.Code);
        }
    }

    // ---- the id ----

    [Theory]
    [InlineData("20261213-070000-abcdef", true)]
    [InlineData("20261213-070000-abcdeF", false)]
    [InlineData("20261213-070000-abcde", false)]
    [InlineData("2026-12-13-070000-abcde", false)]
    [InlineData("20261213_070000_abcdef", false)]
    [InlineData("..\\20261213-070000-abcdef", false)]
    [InlineData(null, false)]
    public void IdFormat_IsCheckedBeforeAnyPathIsBuilt(string? id, bool valid)
    {
        Assert.Equal(valid, CheckpointStore.IsValidId(id));
    }

    [Fact]
    public void NewId_CarriesTheMomentAndSixHexOfTheOperation()
    {
        var operation = "3F2504E0-4F89-41D3-9A0C-0305E82C3301";
        var at = new DateTimeOffset(2026, 12, 13, 7, 0, 0, TimeSpan.FromHours(1));

        var id = CheckpointStore.NewId(at, operation);

        Assert.Equal("20261213-060000-" + id[16..], id);
        Assert.True(CheckpointStore.IsValidId(id));
        Assert.Equal(id, CheckpointStore.NewId(at, operation.ToLowerInvariant()));
        Assert.NotEqual(id, CheckpointStore.NewId(at.AddSeconds(1), operation));
    }

    [Fact]
    public void PathKey_IsTheSameForBothSpellingsOfOnePath_AndDiffersForAnother()
    {
        var document = DocumentFile();

        Assert.Equal(CheckpointStore.PathKey(document), CheckpointStore.PathKey(document.ToUpperInvariant()));
        Assert.NotEqual(CheckpointStore.PathKey(document),
            CheckpointStore.PathKey(Path.Combine(Writable, "other.m3d")));
        Assert.Equal(12, CheckpointStore.PathKey(document).Length);
    }

    // ---- the store: listing, limit, lookup ----

    [Fact]
    public void List_NamesAPointWithoutAManifest_Unreadable_AndNeverAsAWholePoint()
    {
        var document = DocumentFile();
        var store = Store();
        WritePoint(store, document, "20261213-070000-aaaaaa");
        Directory.CreateDirectory(store.PointFolder(document, "20261213-070001-bbbbbb"));

        var listing = store.List(document);

        Assert.Single(listing.Points);
        var unreadable = Assert.Single(listing.Unreadable);
        Assert.Equal("20261213-070001-bbbbbb", unreadable.CheckpointId);
        Assert.Contains("манифеста нет", unreadable.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Limit_IsEightPoints_AndAnUnfinishedFolderCountsTowardsIt()
    {
        var document = DocumentFile();
        var store = Store();
        for (var index = 0; index < 7; index++)
        {
            WritePoint(store, document, $"20261213-07000{index}-aaaaa{index}");
        }

        Assert.False(store.List(document).LimitReached);
        Assert.Equal(8, CheckpointStore.Limit);

        Directory.CreateDirectory(store.PointFolder(document, "20261213-070008-bbbbbb"));
        Assert.True(store.List(document).LimitReached);
    }

    [Fact]
    public void PointsOfOneDocument_SurviveTheIdChanging_AndDoNotMixWithAnotherPath()
    {
        var first = DocumentFile(content: "first");
        var second = DocumentFile("second.m3d", "second");
        var store = Store();
        WritePoint(store, first, "20261213-070000-aaaaaa");
        WritePoint(store, second, "20261213-070001-bbbbbb");

        // The restore gives the document a NEW id; the folder key follows the PATH, so the point is found.
        Assert.Single(store.List(first).Points);
        Assert.Single(store.List(second).Points);
        Assert.NotEqual(store.DocumentFolder(first), store.DocumentFolder(second));
    }

    [Fact]
    public void Find_ReturnsThePoint_AndNamesTheIdsThatExist_WhenItDoesNot()
    {
        var document = DocumentFile();
        var store = Store();
        WritePoint(store, document, "20261213-070000-aaaaaa");

        var found = store.Find("20261213-070000-aaaaaa");
        Assert.NotNull(found.Manifest);
        Assert.Equal(document, found.Manifest!.DocumentPath);

        var missing = store.Find("20261213-070000-ffffff");
        Assert.Null(missing.Manifest);
        Assert.Null(missing.Folder);
        Assert.Equal(new[] { "20261213-070000-aaaaaa" }, missing.KnownIds);
    }

    [Fact]
    public void Find_RefusesAPointWithoutAManifest_WithItsFolder()
    {
        var document = DocumentFile();
        var store = Store();
        var folder = store.PointFolder(document, "20261213-070000-aaaaaa");
        Directory.CreateDirectory(folder);

        var lookup = store.Find("20261213-070000-aaaaaa");

        Assert.Null(lookup.Manifest);
        Assert.Equal(folder, lookup.Folder);
        Assert.Contains("манифеста нет", lookup.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Find_RefusesAnIdPresentInTwoDocumentFolders_InsteadOfPickingOne()
    {
        var first = DocumentFile(content: "first");
        var second = DocumentFile("second.m3d", "second");
        var store = Store();
        WritePoint(store, first, "20261213-070000-aaaaaa");
        WritePoint(store, second, "20261213-070000-aaaaaa");

        var lookup = store.Find("20261213-070000-aaaaaa");

        Assert.Null(lookup.Manifest);
        Assert.Contains("каталогах", lookup.Problem, StringComparison.Ordinal);
    }

    // ---- what a restore may write ----

    [Fact]
    public void WriteRules_RefuseAPathOutsideTheWritableRoot()
    {
        var policy = new PathPolicy(Array.Empty<string>(), new[] { Writable });

        var refusal = CheckpointWriteRules.Refusal(Path.Combine(_directory, "elsewhere.m3d"), policy);

        Assert.NotNull(refusal);
        Assert.Contains("вне записываемого корня", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void WriteRules_RefuseAReadOnlyFile_AndAllowAWritableOne()
    {
        var policy = new PathPolicy(Array.Empty<string>(), new[] { Writable });
        var document = DocumentFile();

        Assert.Null(CheckpointWriteRules.Refusal(document, policy));

        var info = new FileInfo(document);
        info.IsReadOnly = true;
        try
        {
            var refusal = CheckpointWriteRules.Refusal(document, policy);
            Assert.NotNull(refusal);
            Assert.Contains("только чтение", refusal, StringComparison.Ordinal);
        }
        finally
        {
            info.IsReadOnly = false;
        }
    }
}
