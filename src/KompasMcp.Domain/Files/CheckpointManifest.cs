using System.Globalization;
using System.Text.Json;
using KompasMcp.Contracts;

namespace KompasMcp.Domain.Files;

/// <summary>One file of a checkpoint: the ORIGINAL path and what the COPY on disk measures.</summary>
/// <param name="CopyName">Name of the copy inside the point folder when it is not the file's own name: an
/// assembly graph may hold two DIFFERENT files under one name, and the point must keep both.</param>
public sealed record CheckpointFile(string Path, long Bytes, string Sha256, string? CopyName = null);

/// <summary>The manifest of one checkpoint — the ONLY source of truth about what the point holds.</summary>
/// <remarks>INVARIANT: the manifest is written LAST, so a folder without one is an unfinished point and the
/// list names it unreadable instead of publishing it as whole. INVARIANT: bytes and sha256 are taken from
/// the COPY, never from the source: a manifest describing the source would prove nothing about the copy.
/// INVARIANT: the copy of a file lives in the point folder under a BARE FILE NAME — the recorded copy name
/// or the file's own — so a manifest cannot make a restore read something outside the folder.
/// History: docs/decisions/files.md#checkpoint-manifest</remarks>
public sealed record CheckpointManifest(
    string CheckpointId,
    string CreatedAt,
    string DocumentId,
    string DocumentPath,
    string Kind,
    long Revision,
    string? ApplicationId,
    bool Saved,
    bool DirtyBefore,
    string? Label,
    IReadOnlyList<CheckpointFile> Files,
    string? ExternalParts = null)
{
    /// <summary>The manifest's own file name inside a checkpoint folder.</summary>
    public const string FileName = "manifest.json";

    public long BytesTotal => Files.Sum(file => file.Bytes);

    public string ToJson() => JsonSerializer.Serialize(this, KompJson.Options);

    /// <summary>Parse a manifest; <c>null</c> when the text is not a manifest at all.</summary>
    public static CheckpointManifest? TryParse(string json)
    {
        try
        {
            var manifest = JsonSerializer.Deserialize<CheckpointManifest>(json, KompJson.Options);
            return manifest is { CheckpointId.Length: > 0, DocumentPath.Length: > 0 } ? manifest : null;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Where the COPY of one manifest file lives, or <c>null</c> when the recorded name is not a bare
    /// file name — the caller NAMES that state instead of reading somewhere else.</summary>
    /// <remarks>INVARIANT: only a BARE FILE NAME is taken — the recorded copy name when it is one, else the
    /// name of the recorded path. Joining a recorded path or a name with a separator would let an edited
    /// manifest read a copy from anywhere on disk.
    /// History: docs/decisions/files.md#checkpoint-manifest</remarks>
    public static string? CopyPath(string pointFolder, CheckpointFile file) =>
        CopyNameOf(file) is { } name ? Path.Combine(pointFolder, name) : null;

    /// <summary>The bare name of a file's copy, or <c>null</c> when the recorded name is not a bare one.</summary>
    public static string? CopyNameOf(CheckpointFile file)
    {
        var name = string.IsNullOrWhiteSpace(file.CopyName) ? Path.GetFileName(file.Path) : file.CopyName;
        return name.Length > 0 && name == Path.GetFileName(name) && name is not "." and not ".."
            ? name
            : null;
    }

    /// <summary>Why the point cannot be restored as recorded: an empty list means it can.</summary>
    /// <remarks>INVARIANT: every check runs BEFORE the first write, so a damaged point writes nothing.
    /// The copy's SIZE and SHA256 are both compared: a same-size overwrite changes the hash, and a
    /// truncated copy changes the size first.
    /// History: docs/decisions/files.md#checkpoint-manifest</remarks>
    public IReadOnlyList<string> Verify(string pointFolder)
    {
        var problems = new List<string>();
        foreach (var file in Files)
        {
            var name = CopyNameOf(file);
            if (name is null)
            {
                problems.Add($"манифест называет копию файла '{file.Path}' не именем файла: "
                    + $"'{file.CopyName}': копия вне каталога точки не читается");
                continue;
            }

            var copy = Path.Combine(pointFolder, name);
            if (!File.Exists(copy))
            {
                problems.Add($"копии '{copy}' точки нет: файл '{file.Path}' восстановить нечем");
                continue;
            }

            var bytes = new FileInfo(copy).Length;
            if (bytes != file.Bytes)
            {
                problems.Add($"копия '{copy}' весит {bytes} байт, в манифесте {file.Bytes}");
                continue;
            }

            string hash;
            try
            {
                hash = FileHash.Sha256(copy);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add($"копия '{copy}' не читается: {ex.Message}");
                continue;
            }

            if (!string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"sha256 копии '{copy}' равен {hash}, в манифесте {file.Sha256}");
            }
        }

        return problems;
    }

    /// <summary>The stamp of a new checkpoint id: UTC, because the id is also a file name and must not
    /// depend on the machine's zone.</summary>
    internal static string Stamp(DateTimeOffset at) =>
        at.UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
}
