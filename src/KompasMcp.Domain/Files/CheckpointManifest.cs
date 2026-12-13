using System.Globalization;
using System.Text.Json;
using KompasMcp.Contracts;

namespace KompasMcp.Domain.Files;

/// <summary>One file of a checkpoint: the ORIGINAL path and what the COPY on disk measures.</summary>
public sealed record CheckpointFile(string Path, long Bytes, string Sha256);

/// <summary>The manifest of one checkpoint — the ONLY source of truth about what the point holds.</summary>
/// <remarks>INVARIANT: the manifest is written LAST, so a folder without one is an unfinished point and the
/// list names it unreadable instead of publishing it as whole. INVARIANT: bytes and sha256 are taken from
/// the COPY, never from the source: a manifest describing the source would prove nothing about the copy.
/// INVARIANT: the copy of a file lives in the point folder under the file's own NAME, so a manifest that
/// names a path outside the folder cannot make a restore read something else.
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
    IReadOnlyList<CheckpointFile> Files)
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

    /// <summary>Where the COPY of one manifest file lives: inside the point folder, under its own name.</summary>
    /// <remarks>INVARIANT: only the NAME is taken from the recorded path. Joining the recorded path itself
    /// would let an edited manifest read a copy from anywhere on disk.
    /// History: docs/decisions/files.md#checkpoint-manifest</remarks>
    public static string CopyPath(string pointFolder, CheckpointFile file) =>
        Path.Combine(pointFolder, Path.GetFileName(file.Path));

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
            var copy = CopyPath(pointFolder, file);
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
