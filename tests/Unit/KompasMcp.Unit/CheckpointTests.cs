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

    // ---- the file plan ----

    [Fact]
    public void Plan_PartAndDrawing_IsExactlyOneFile()
    {
        var document = DocumentFile();
        foreach (var kind in new[] { DocumentKind.Part, DocumentKind.Drawing })
        {
            var (files, code, message) = CheckpointPlan.Files(kind, document);
            Assert.Null(code);
            Assert.Null(message);
            Assert.Equal(new[] { document }, files);
        }
    }

    [Fact]
    public void Plan_Assembly_RefusesWithTheNamedReason_AndWritesNothing()
    {
        var (files, code, message) = CheckpointPlan.Files(DocumentKind.Assembly, DocumentFile("top.a3d"));

        Assert.Empty(files);
        Assert.Equal(ErrorCodes.CapabilityUnavailable, code);
        Assert.Contains("следующим выпуском", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_DocumentWithoutAFile_IsCheckpointNoFile()
    {
        var (files, code, message) = CheckpointPlan.Files(DocumentKind.Part, null);

        Assert.Empty(files);
        Assert.Equal(ErrorCodes.CheckpointNoFile, code);
        Assert.Contains("kompas_save_document", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_FragmentAndSpecification_AreRefusedByName()
    {
        foreach (var kind in new[] { DocumentKind.Fragment, DocumentKind.Specification })
        {
            var (files, code, _) = CheckpointPlan.Files(kind, DocumentFile());
            Assert.Empty(files);
            Assert.Equal(ErrorCodes.CapabilityUnavailable, code);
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
