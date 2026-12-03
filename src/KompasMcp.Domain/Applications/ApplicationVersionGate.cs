using KompasMcp.Domain.Interference;

namespace KompasMcp.Domain.Applications;

/// <summary>Whether the connected application is new enough for a member the help documents only from
/// KOMPAS v25.</summary>
/// <remarks>DOC: <c>new_properties_v25.html</c> and <c>new_methods_v25.html</c> are the vendor's list of
/// v25 API additions; the v24 SDK help has no page for <c>IDimensionText.SignText</c>,
/// <c>IThreadsParameters.Designation</c>/<c>Standard</c>, <c>IStamp.TablesGabarits</c> or
/// <c>IThread.GetLimitPoints</c>, and the shipped interop declares none of them.
/// INVARIANT: an unread version is NOT "new enough" - on it the member is never touched.
/// History: docs/decisions/kompas-v25.md#new-members</remarks>
public static class ApplicationVersionGate
{
    /// <summary>The first major version whose help documents these members.</summary>
    public const int V25MembersMinimumMajorVersion = 25;

    /// <summary>Whether a v25-documented member may be read on an application reporting this version.</summary>
    /// <remarks>REUSE: the version string is parsed by <see cref="InterferenceRules.MajorVersion"/>, the
    /// project's single reader of the <c>ksGetSystemVersion</c> form «major.minor.build.revision».</remarks>
    public static bool V25Members(string? applicationVersion) =>
        InterferenceRules.MajorVersion(applicationVersion) is { } major
        && major >= V25MembersMinimumMajorVersion;

    /// <summary>The note a v24 answer carries instead of the value: the field is ABSENT, not zero or empty.</summary>
    /// <param name="members">Field names as the owning tool publishes them.</param>
    /// <param name="applicationVersion">The version the application reported, or null when unread.</param>
    public static string V25MembersUnavailable(IReadOnlyList<string> members, string? applicationVersion) =>
        string.Join(", ", members) + " — поле доступно с КОМПАС v25; подключён v"
        + (applicationVersion ?? "unknown") + ", значения в ответе нет.";
}
