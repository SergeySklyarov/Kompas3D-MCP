using System.Collections.Concurrent;

namespace KompasMcp.Domain.References;

/// <summary>A minted reference and the state it was valid for.</summary>
/// <param name="Identity">Identity of the OBJECT the reference points at, as the layer that owns the
/// object states it (for a COM object: its IUnknown). <c>null</c> when the object has no identity to
/// state. Two references to one object share it, which is what lets enumeration hand back the handle
/// it already issued instead of minting a second live address for the same object.</param>
public sealed record StoredReference(
    string Id,
    string Kind,
    string DocumentId,
    long Revision,
    string? PersistentFeatureId,
    object? Payload,
    string? Identity = null)
{
    /// <summary>The COM payload is opaque to this layer; only the Worker knows what it points at.</summary>
    public T PayloadAs<T>() =>
        Payload is T typed ? typed : throw new InvalidCastException($"Ссылка {Kind} не содержит {typeof(T).Name}.");
}

/// <summary>Server-side handles for topology elements (spec 1.7): every reference carries the document
/// revision it was minted against, and resolving a reference from an older revision is an error
/// rather than a silent re-lookup.</summary>
/// <remarks>INVARIANT: not a <c>Dictionary&lt;string, object&gt;</c> with an implicit "find something
/// similar" fallback — re-resolving by geometry alone would let a stale face reference pick a different
/// face after a rebuild. Geometric re-search exists only as an explicit operation returning candidates.</remarks>
public sealed class ReferenceRegistry
{
    /// <summary>How many revoked references are remembered for STALE_REFERENCE details.</summary>
    public const int RevokedLimit = 1024;

    /// <summary>A reference removed from the live map, kept to name the refusal after a rebuild.</summary>
    private sealed record RevokedReference(string Kind, string DocumentId, long Revision);

    // INVARIANT: a prefix-derived reference_kind is named only for a kind this server can issue.
    private static readonly HashSet<string> KnownKinds = new(StringComparer.Ordinal)
    {
        "axis", "body", "body_unresolved", "component", "cutline", "dimension", "drawing_symbol",
        "edge", "face", "feature", "input", "loop", "mate", "plane", "point", "sheet_metal_bend",
        "sheet_metal_body", "sheet_metal_cut", "sheet_metal_hole", "sketch", "solid_boolean",
        "solid_cut", "solid_reposition", "solid_split", "vertex", "view",
    };

    private readonly ConcurrentDictionary<string, StoredReference> _byId = new(StringComparer.Ordinal);

    /// <summary>Insertion order, so re-stamping walks references in mint order (a ConcurrentDictionary
    /// enumerates arbitrarily).</summary>
    private readonly ConcurrentDictionary<string, StoredReference> _byOrder = new(StringComparer.Ordinal);

    private readonly object _revokedGate = new();
    private readonly Dictionary<string, RevokedReference> _revoked = new(StringComparer.Ordinal);
    private readonly Queue<string> _revokedOrder = new();

    public int Count => _byId.Count;

    /// <summary>Mint an opaque reference id ("<c>kind:uuid</c>") bound to a revision.</summary>
    /// <param name="identity">Identity of the object, when the caller can state one. Stored so that
    /// <see cref="FindLiveByIdentity"/> can hand this reference back instead of minting a second live
    /// address for the same object.</param>
    /// <param name="idSuffix">An ADDRESS the subject publishes, appended to the id verbatim — the path of a
    /// nested component (<see cref="ComponentPath"/>). Additive: a reference minted without it keeps the
    /// old form, so ids issued before the suffix existed stay valid.</param>
    public StoredReference Register(
        string kind, string documentId, long revision, object? payload, string? persistentFeatureId = null,
        string? identity = null, string? idSuffix = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentId);
        if (revision < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(revision), "Ревизия не может быть отрицательной.");
        }

        var stored = new StoredReference(
            $"{kind}:{Guid.NewGuid():N}{idSuffix}", kind, documentId, revision, persistentFeatureId, payload,
            identity);
        if (!_byId.TryAdd(stored.Id, stored))
        {
            throw new InvalidOperationException("Ссылка с таким идентификатором уже существует.");
        }

        _byOrder[stored.Id] = stored;
        return stored;
    }

    public bool TryGet(string id, out StoredReference? reference) => _byId.TryGetValue(id, out reference);

    /// <summary>The live reference to the SAME object, if this document already has one.</summary>
    /// <remarks>INVARIANT: "live" means bound to the CURRENT revision — an older one would be refused as stale
    /// the moment it was used, and two addresses for one object hide the state remembered under the other.
    /// <para>INVARIANT: an unknown identity returns <c>null</c> and a new reference is minted — "no identity to
    /// state" must never collapse two objects into one address.</para>
    /// <para>INVARIANT: the search reads the CURRENT records, never the insertion-order map, which
    /// <see cref="RevisionForward"/> leaves un-restamped.</para>
    /// History: docs/decisions/adapter-sketch.md#one-live-reference</remarks>
    public StoredReference? FindLiveByIdentity(string kind, string documentId, long revision, string identity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(identity);

        return _byId.Values.FirstOrDefault(v =>
            string.Equals(v.Kind, kind, StringComparison.Ordinal)
            && string.Equals(v.DocumentId, documentId, StringComparison.Ordinal)
            && v.Revision == revision
            && string.Equals(v.Identity, identity, StringComparison.Ordinal));
    }

    /// <summary>The live reference to the object <paramref name="identity"/> names, or a newly minted one;
    /// the one place that states "one live reference per object per revision".</summary>
    /// <remarks>INVARIANT: an object the session already addressed must not get a second address — the
    /// client then holds two strings for one object, and the state under one looks absent from the other.
    /// INVARIANT: an unstated identity gets a NEW reference, never a shared one.
    /// MEASURED: the structure read minted a second live reference for a component the insert had just
    /// addressed, at the same revision. A reused reference keeps the id it was minted with, suffix included.
    /// History: docs/decisions/adapter-sketch.md#one-live-reference</remarks>
    public StoredReference RegisterLive(
        string kind, string documentId, long revision, object? payload, string? identity,
        string? idSuffix = null)
    {
        if (identity is not null
            && FindLiveByIdentity(kind, documentId, revision, identity) is { } live)
        {
            return live;
        }

        return Register(kind, documentId, revision, payload, identity: identity, idSuffix: idSuffix);
    }

    /// <summary>Register a reference whose identifier is DETERMINED BY THE SUBJECT, not by a fresh uuid.</summary>
    /// <remarks>Most references are opaque: the caller gets a uuid and hands it back. A fillet's own input
    /// is the exception — the only currency that shrinks a fillet's edge set is the <c>IModelObject</c> set
    /// the feature hands out through <c>IFillet.BaseObjects</c>, addressed by <c>IModelObject.Reference</c>,
    /// which <c>kompas_get_feature</c> reports as <c>base_object_references</c>. The identifier is fixed
    /// by the model, not chosen here; a uuid would carry no address. Re-registration is idempotent and
    /// REFRESHES the revision — the same input read twice is the same reference, and the later read is
    /// the one whose revision must match. Source: docs/acceptance/api7/fillet-base-objects.md</remarks>
    public StoredReference RegisterDeterministic(
        string id, string kind, string documentId, long revision, object? payload,
        string? persistentFeatureId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentId);
        if (revision < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(revision), "Ревизия не может быть отрицательной.");
        }

        var stored = new StoredReference(id, kind, documentId, revision, persistentFeatureId, payload);
        _byId[id] = stored;
        _byOrder[id] = stored;
        return stored;
    }

    /// <summary>Resolve a reference that must still be valid for <paramref name="currentRevision"/>.</summary>
    /// <exception cref="Contracts.KompasContractException">STALE_REFERENCE when the document moved on,
    /// DOCUMENT_NOT_FOUND when the reference was never issued or already dropped. Neither is retried
    /// automatically.</exception>
    public StoredReference Require(string id, string documentId, long currentRevision)
    {
        if (!_byId.TryGetValue(id, out var stored) || stored is null)
        {
            var details = new Dictionary<string, object?>
            {
                ["reference_id"] = id,
                ["current_revision"] = currentRevision,
            };
            // MEASURED: the main STALE_REFERENCE case is a reference revoked by a rebuild; its kind and
            // issue revision are remembered so the refusal names them instead of just its id.
            if (FindRevoked(id) is { } revoked)
            {
                details["reference_kind"] = revoked.Kind;
                details["reference_revision"] = revoked.Revision;
                if (!string.Equals(revoked.DocumentId, documentId, StringComparison.Ordinal))
                {
                    details["reference_document_id"] = revoked.DocumentId;
                    details["requested_document_id"] = documentId;
                }
            }
            else if (KindFromId(id) is { } kind)
            {
                details["reference_kind"] = kind;
            }

            throw new Contracts.KompasContractException(
                Contracts.ErrorCodes.StaleReference,
                $"Ссылка '{id}' не найдена в реестре: она либо выпущена для другой сессии, либо уже отозвана.",
                Contracts.RetryPolicy.ReacquireContext,
                details: details);
        }

        if (!string.Equals(stored.DocumentId, documentId, StringComparison.Ordinal))
        {
            throw new Contracts.KompasContractException(
                Contracts.ErrorCodes.StaleReference,
                $"Ссылка '{id}' выпущена для другого документа.",
                Contracts.RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["reference_kind"] = stored.Kind,
                    ["reference_revision"] = stored.Revision,
                    ["current_revision"] = currentRevision,
                    ["reference_document_id"] = stored.DocumentId,
                    ["requested_document_id"] = documentId,
                });
        }

        if (stored.Revision != currentRevision)
        {
            throw new Contracts.KompasContractException(
                Contracts.ErrorCodes.StaleReference,
                $"Ссылка относится к ревизии {stored.Revision}, текущая {currentRevision}.",
                Contracts.RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["reference_kind"] = stored.Kind,
                    ["reference_revision"] = stored.Revision,
                    ["current_revision"] = currentRevision,
                });
        }

        return stored;
    }

    private RevokedReference? FindRevoked(string id)
    {
        lock (_revokedGate)
        {
            return _revoked.TryGetValue(id, out var revoked) ? revoked : null;
        }
    }

    private static string? KindFromId(string id)
    {
        var separator = id.IndexOf(':');
        if (separator <= 0)
        {
            return null;
        }

        var prefix = id[..separator];
        return KnownKinds.Contains(prefix) ? prefix : null;
    }

    private void RememberRevoked(StoredReference stored)
    {
        lock (_revokedGate)
        {
            if (!_revoked.ContainsKey(stored.Id))
            {
                _revokedOrder.Enqueue(stored.Id);
            }

            _revoked[stored.Id] = new RevokedReference(stored.Kind, stored.DocumentId, stored.Revision);
            while (_revokedOrder.Count > RevokedLimit)
            {
                _revoked.Remove(_revokedOrder.Dequeue());
            }
        }
    }

    /// <summary>Drop selected references, releasing each payload no remaining reference holds.</summary>
    /// <param name="ids">Reference identifiers to drop.</param>
    /// <param name="release">Called once for each payload that no live reference still holds.</param>
    /// <remarks>INVARIANT: a payload shared by several references is released only after the last one is
    /// dropped, so revoking one kind cannot release a wrapper another kind still uses.
    /// History: docs/decisions/adapter-sketch.md#feature-reference-identity</remarks>
    public int Invalidate(IEnumerable<string> ids, Action<object?>? release = null)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var removed = new List<StoredReference>();
        foreach (var id in ids.Distinct(StringComparer.Ordinal))
        {
            if (_byId.TryRemove(id, out var stored))
            {
                removed.Add(stored);
                RememberRevoked(stored);
            }

            _byOrder.TryRemove(id, out _);
        }

        var payloads = removed.Select(reference => reference.Payload).ToList();
        foreach (var payload in payloads.Distinct(ReferenceEqualityComparer.Instance))
        {
            if (!_byId.Values.Any(live => ReferenceEquals(live.Payload, payload)))
            {
                release?.Invoke(payload);
            }
        }

        return removed.Count;
    }

    /// <summary>Drop every reference of a document: called on close and after a reload.</summary>
    /// <param name="release">Called once for each dropped payload, so the owner can release a COM
    /// reference while the object behind it is still alive instead of leaving it to the finalizer.</param>
    /// <remarks>History: docs/decisions/part-ops.md#document-reference-release</remarks>
    public int InvalidateDocument(string documentId, Action<object?>? release = null)
    {
        var ids = _byId.Where(pair => string.Equals(pair.Value.DocumentId, documentId, StringComparison.Ordinal))
            .Select(pair => pair.Key)
            .ToArray();
        return Invalidate(ids, release);
    }

    public static bool IsTopologyHandle(string kind) =>
        kind is "face" or "edge" or "vertex" or "loop" or InputKind;

    /// <summary>Kind of a reference that addresses a FEATURE'S OWN INPUT (an <c>IModelObject</c> from
    /// <c>IFillet.BaseObjects</c>) rather than an element of the body's topology.</summary>
    /// <remarks>INVARIANT: this kind counts as a topology handle — an own input is as perishable as a
    /// body edge, so an ordinary revision bump must DROP these references rather than re-stamp them.
    /// Re-stamping is reserved for handles this server just minted for objects it created or edited.</remarks>
    public const string InputKind = "input";

    /// <summary>Move a document's references to a new revision.</summary>
    /// <param name="documentId">Document whose references are affected.</param>
    /// <param name="newRevision">Revision the surviving references are re-stamped to.</param>
    /// <param name="invalidateAll">True after a rebuild, reload, restore or a detected external change —
    /// nothing from the previous revision survives. False for an ordinary mutation: the model objects it
    /// just created or edited are exactly the handles the next command needs, so they are re-stamped
    /// instead of dropped. Dropping them made create_sketch → edit_sketch → extrude impossible.</param>
    /// <returns>How many references were dropped.</returns>
    public int RevisionForward(string documentId, long newRevision, bool invalidateAll)
    {
        if (invalidateAll)
        {
            return InvalidateDocument(documentId);
        }

        var dropped = 0;
        foreach (var stored in _byOrder.Values.Where(v => string.Equals(v.DocumentId, documentId, StringComparison.Ordinal)).ToArray())
        {
            if (IsTopologyHandle(stored.Kind))
            {
                if (_byId.TryRemove(stored.Id, out var removed))
                {
                    dropped++;
                    RememberRevoked(removed);
                }

                continue;
            }

            _byId[stored.Id] = stored with { Revision = newRevision };
        }

        return dropped;
    }

    public IReadOnlyList<string> ForDocument(string documentId) =>
        _byId.Values.Where(v => string.Equals(v.DocumentId, documentId, StringComparison.Ordinal)).Select(v => v.Id).ToArray();
}
