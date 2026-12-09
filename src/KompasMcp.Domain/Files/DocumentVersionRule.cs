namespace KompasMcp.Domain.Files;

/// <summary>Whether a document file was written by a NEWER KOMPAS than the one asked to open it.</summary>
/// <remarks>DOC: the SDK help lists the API version gates (`new_properties_v25.html`) but says nothing about
/// opening a file of a newer release; MEASURED: an older release refuses such a file with the same answer the
/// core gives for a damaged one, so the version is read from the file's own marker before the refusal names a
/// cause. INVARIANT: an unread version on either side is NOT "newer" — the refusal is never built on a guess.
/// History: docs/decisions/files.md#open-version-refusal</remarks>
public static class DocumentVersionRule
{
    /// <summary>The version of the KOMPAS that WROTE the file, from its marker entry <c>AppFullVersion</c>
    /// (four numbers), or <c>null</c> when the marker is absent or not a version.</summary>
    public static Version? WriterVersion(string path) =>
        DocumentFileKind.Marker(path) is { } marker
        && marker.TryGetValue("AppFullVersion", out var text)
            ? Parse(text)
            : null;

    /// <summary>A version string as the product and the marker write it, or <c>null</c>.</summary>
    public static Version? Parse(string? text) =>
        Version.TryParse(text?.Trim(), out var version) ? version : null;

    /// <summary>Whether <paramref name="fileVersion"/> is NEWER than <paramref name="applicationVersion"/>.
    /// Compared by major.minor: the format gate of the vendor's documents is the release, not the build
    /// number, and two builds of one release are not a refusal here.</summary>
    public static bool IsWrittenByNewerApplication(Version? fileVersion, Version? applicationVersion) =>
        fileVersion is not null
        && applicationVersion is not null
        && (fileVersion.Major > applicationVersion.Major
            || (fileVersion.Major == applicationVersion.Major && fileVersion.Minor > applicationVersion.Minor));
}
