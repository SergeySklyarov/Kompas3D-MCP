namespace KompasMcp.Contracts.Ipc;

/// <summary>The detail that marks an error as "the HOST stopped waiting on the caller's budget".</summary>
/// <remarks>INVARIANT: written and read through this ONE place — the channel writes it when its timer fires,
/// the supervisor counts on it. MEASURED: the Worker's own counter read zero exactly after a client timeout,
/// because the budget is applied here and the Worker never learns of it.
/// History: docs/decisions/host.md#late-answer</remarks>
public static class HostTimeout
{
    public const string DetailKey = "host_timeout_ms";

    public static bool IsHostTimeout(IReadOnlyDictionary<string, object?>? details) =>
        details?.ContainsKey(DetailKey) == true;
}
