using System.Security.Cryptography;
using System.Text;

namespace KompasMcp.Domain.Files;

/// <summary>One checkpoint as the list publishes it, or the NAMED reason it could not be published.</summary>
public sealed record CheckpointEntry(string CheckpointId, string? Reason);

/// <summary>Everything a document's checkpoint folder holds: readable points and unfinished folders.</summary>
public sealed record CheckpointListing(
    string Folder,
    IReadOnlyList<CheckpointManifest> Points,
    IReadOnlyList<CheckpointEntry> Unreadable)
{
    public bool LimitReached => Points.Count + Unreadable.Count >= CheckpointStore.Limit;
}

/// <summary>A point found by its id, or the NAMED reason it was not.</summary>
public sealed record CheckpointLookup(
    CheckpointManifest? Manifest,
    string? Folder,
    string? Problem,
    IReadOnlyList<string> KnownIds);

/// <summary>Where checkpoints live and how a point is named — the layout rules in ONE place.</summary>
/// <remarks>INVARIANT: the key of a document's folder is the hash of its PATH, not its <c>document_id</c>:
/// a restore closes and reopens the document, so its id changes while the path stays, and the list after a
/// restore must find the same points. INVARIANT: a checkpoint id is a folder NAME checked by format before
/// any path is built from it — the id arrives from the client.
/// History: docs/decisions/files.md#checkpoint-store</remarks>
public sealed class CheckpointStore
{
    /// <summary>Points kept per document path. The ninth is refused: dropping the oldest silently would
    /// cancel the point the caller took it for.</summary>
    /// <remarks>LIMIT: 8; more would need an explicit policy and a client that reads the list first.
    /// History: docs/decisions/files.md#checkpoint-store</remarks>
    public const int Limit = 8;

    /// <summary>Sub-folder of the control-copy folder that holds checkpoints.</summary>
    public const string FolderName = "checkpoints";

    public string RootDirectory { get; }

    public CheckpointStore(string controlCopyDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(controlCopyDirectory);
        RootDirectory = Path.GetFullPath(controlCopyDirectory);
    }

    public string Folder => Path.Combine(RootDirectory, DocumentControlCopies.FolderName, FolderName);

    /// <summary>The folder of ONE document's points: <c>&lt;checkpoints&gt;/&lt;hash12 path&gt;</c>.</summary>
    public string DocumentFolder(string documentPath) => Path.Combine(Folder, PathKey(documentPath));

    public string PointFolder(string documentPath, string checkpointId) =>
        Path.Combine(DocumentFolder(documentPath), checkpointId);

    /// <summary>The folder key of a path: twelve hex digits of the SHA256 of the canonical upper-case path.</summary>
    /// <remarks>WHY UPPER-CASE: Windows file names are case-insensitive, so two spellings of one path must
    /// land in ONE folder, else the list would hide points taken through the other spelling.</remarks>
    public static string PathKey(string documentPath) =>
        Hash(Path.GetFullPath(documentPath).ToUpperInvariant(), 12);

    /// <summary>A new checkpoint id: <c>&lt;ГГГГММДД-ЧЧММСС&gt;-&lt;hash6 operation_id&gt;</c>.</summary>
    /// <remarks>WHY THE OPERATION ID IS IN THE NAME: a repeat of the same operation is recognisable by it,
    /// and two points taken in one second for one path stay distinct files.</remarks>
    public static string NewId(DateTimeOffset at, string operationId) =>
        CheckpointManifest.Stamp(at) + "-" + Hash(operationId.ToLowerInvariant(), 6);

    /// <summary>Whether a string is shaped like a checkpoint id — checked BEFORE a path is built from it.</summary>
    public static bool IsValidId(string? id)
    {
        if (id is not { Length: 22 })
        {
            return false;
        }

        for (var index = 0; index < id.Length; index++)
        {
            var character = id[index];
            if (index is 8 or 15)
            {
                if (character != '-')
                {
                    return false;
                }

                continue;
            }

            if (char.IsAsciiDigit(character))
            {
                continue;
            }

            // Only the last six characters carry the hash, and it is written lower-case.
            if (index >= 16 && character is >= 'a' and <= 'f')
            {
                continue;
            }

            return false;
        }

        return true;
    }

    /// <summary>Read one document's points. A folder whose manifest is missing or unparsable is named
    /// unreadable with its reason, never dropped silently.</summary>
    public CheckpointListing List(string documentPath)
    {
        var folder = DocumentFolder(documentPath);
        var points = new List<CheckpointManifest>();
        var unreadable = new List<CheckpointEntry>();
        if (!Directory.Exists(folder))
        {
            return new CheckpointListing(folder, points, unreadable);
        }

        foreach (var pointFolder in Directory.EnumerateDirectories(folder))
        {
            var id = Path.GetFileName(pointFolder);
            var manifest = ReadManifest(pointFolder, id, out var problem);
            if (manifest is null)
            {
                unreadable.Add(new CheckpointEntry(id, problem));
                continue;
            }

            points.Add(manifest);
        }

        points.Sort((left, right) => string.CompareOrdinal(left.CheckpointId, right.CheckpointId));
        unreadable.Sort((left, right) => string.CompareOrdinal(left.CheckpointId, right.CheckpointId));
        return new CheckpointListing(folder, points, unreadable);
    }

    /// <summary>Find a point by its id across every document folder.</summary>
    /// <remarks>WHY A SCAN: the id carries the moment and the operation, not the document's path hash, so
    /// the document cannot be derived from it — and a restore is allowed to name only the id. INVARIANT: an
    /// id found in two document folders is REFUSED, not picked: the point would be guessed.
    /// History: docs/decisions/files.md#checkpoint-store</remarks>
    public CheckpointLookup Find(string checkpointId)
    {
        var known = KnownIds();
        if (!IsValidId(checkpointId))
        {
            return new CheckpointLookup(null, null, "идентификатор контрольной точки не соответствует "
                + "формату ГГГГММДД-ЧЧММСС-hash6", known);
        }

        var matches = new List<string>();
        if (Directory.Exists(Folder))
        {
            foreach (var documentFolder in Directory.EnumerateDirectories(Folder))
            {
                var candidate = Path.Combine(documentFolder, checkpointId);
                if (Directory.Exists(candidate))
                {
                    matches.Add(candidate);
                }
            }
        }

        if (matches.Count == 0)
        {
            return new CheckpointLookup(null, null, $"контрольной точки '{checkpointId}' нет", known);
        }

        if (matches.Count > 1)
        {
            return new CheckpointLookup(null, null, $"идентификатор '{checkpointId}' найден в "
                + $"{matches.Count} каталогах документов: {string.Join("; ", matches)}", known);
        }

        var folder = matches[0];
        var manifest = ReadManifest(folder, checkpointId, out var problem);
        return manifest is null
            ? new CheckpointLookup(null, folder, problem, known)
            : new CheckpointLookup(manifest, folder, null, known);
    }

    /// <summary>Every readable id, for a refusal that names what does exist.</summary>
    public IReadOnlyList<string> KnownIds()
    {
        var ids = new List<string>();
        if (!Directory.Exists(Folder))
        {
            return ids;
        }

        foreach (var documentFolder in Directory.EnumerateDirectories(Folder))
        {
            ids.AddRange(Directory.EnumerateDirectories(documentFolder).Select(Path.GetFileName)
                .Where(name => name is not null && IsValidId(name))!);
        }

        ids.Sort(StringComparer.Ordinal);
        return ids;
    }

    /// <summary>The manifest of a point folder, or <c>null</c> with the reason it is not published.</summary>
    private static CheckpointManifest? ReadManifest(string pointFolder, string expectedId, out string? problem)
    {
        problem = null;
        var path = Path.Combine(pointFolder, CheckpointManifest.FileName);
        if (!File.Exists(path))
        {
            problem = "манифеста нет: точка не досоздана";
            return null;
        }

        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problem = $"манифест не читается: {ex.Message}";
            return null;
        }

        var manifest = CheckpointManifest.TryParse(json);
        if (manifest is null)
        {
            problem = "манифест не разобран";
            return null;
        }

        if (!string.Equals(manifest.CheckpointId, expectedId, StringComparison.Ordinal))
        {
            problem = $"манифест называет точку '{manifest.CheckpointId}', а каталог — '{expectedId}'";
            return null;
        }

        return manifest;
    }

    private static string Hash(string text, int length)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(digest)[..length].ToLowerInvariant();
    }
}

/// <summary>One file a restore could not write back, with the NAMED reason.</summary>
public sealed record CheckpointWriteFailure(string Path, string Reason);

/// <summary>Writes the copies of a point back over the paths its manifest recorded.</summary>
/// <remarks>INVARIANT: every target is judged by the writable-root policy and the read-only attribute BEFORE
/// it is written, and one failure does not stop the others: the caller publishes the partial result instead
/// of promising an atomic restore. INVARIANT: the source is always the copy inside the point folder, never
/// the recorded path.
/// History: docs/decisions/files.md#checkpoint-tool</remarks>
public static class CheckpointWriteBack
{
    public static (IReadOnlyList<string> Restored, IReadOnlyList<CheckpointWriteFailure> Failed) Write(
        CheckpointManifest manifest, string pointFolder, KompasMcp.Domain.Paths.PathPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        var restored = new List<string>();
        var failed = new List<CheckpointWriteFailure>();
        foreach (var file in manifest.Files)
        {
            var copy = CheckpointManifest.CopyPath(pointFolder, file);
            if (copy is null)
            {
                failed.Add(new CheckpointWriteFailure(file.Path,
                    $"манифест называет копию не именем файла: '{file.CopyName}'"));
                continue;
            }

            var refusal = CheckpointWriteRules.Refusal(file.Path, policy);
            if (refusal is not null)
            {
                failed.Add(new CheckpointWriteFailure(file.Path, refusal));
                continue;
            }

            try
            {
                File.Copy(copy, file.Path, overwrite: true);
                restored.Add(file.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                failed.Add(new CheckpointWriteFailure(file.Path, $"{ex.GetType().Name}: {ex.Message}"));
            }
        }

        return (restored, failed);
    }
}

/// <summary>Whether a recorded path may be written back, and the NAMED reason it may not.</summary>
/// <remarks>INVARIANT: restoring is a WRITE, so the writable-root policy and the read-only attribute are
/// both checked before the copy lands — a point must not turn into a write into a protected tree.
/// History: docs/decisions/files.md#checkpoint-store</remarks>
public static class CheckpointWriteRules
{
    /// <summary><c>null</c> when the file may be written back, else the reason it may not.</summary>
    public static string? Refusal(string path, KompasMcp.Domain.Paths.PathPolicy policy)
    {
        var decision = policy.Evaluate(path, intendToWrite: true);
        if (decision.Access != KompasMcp.Domain.Paths.PathAccess.Writable)
        {
            return $"путь '{path}' вне записываемого корня или отвергнут политикой путей: "
                + decision.DeniedReason;
        }

        try
        {
            if (File.Exists(path) && new FileInfo(path).IsReadOnly)
            {
                return $"файл '{path}' помечен «только чтение»: восстановление в него не пишется";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"атрибуты файла '{path}' не прочитаны: {ex.Message}";
        }

        return null;
    }
}
