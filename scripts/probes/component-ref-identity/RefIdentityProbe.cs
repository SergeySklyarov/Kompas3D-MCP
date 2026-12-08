using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kompas6API5;
using Kompas6Constants;
using Kompas6Constants3D;
using KompasAPI7;

namespace ComponentRefIdentityProbe;

/// <summary>Is a component's COM identity STABLE between the route that inserted it and the route that
/// enumerates it — and is it the same object on two enumerations?</summary>
/// <remarks>WHY A PROBE: the product minted a second live <c>component_ref</c> for one instance — either a
/// registry key that never consults identity, or an identity that cannot be compared. Identity is stated as
/// the product states it, the COM <c>IUnknown</c> of the wrapper (<c>Marshal.GetIUnknownForObject</c>).
/// DOC: <c>iparts7_addfromfile.html</c>, <c>ipart7_parts.html</c>, <c>iparts7_part.html</c>,
/// <c>kspartcollection_getbyindex.html</c>, <c>ipart7_getsummmatrix.html</c>.
/// History: docs/decisions/assembly.md#one-live-reference</remarks>
internal sealed class RefIdentityProbe : IDisposable
{
    private readonly string _partA;
    private readonly string _partB;
    private readonly string _outPath;
    private readonly JsonArray _instances = new();
    private readonly JsonArray _comparisons = new();
    private readonly JsonArray _addresses = new();
    private readonly JsonArray _rows = new();
    private KompasObject? _app5;
    private IApplication? _app7;
    private ksDocument3D? _doc5;
    private IKompasDocument3D? _doc7;
    private IPart7? _top;

    public RefIdentityProbe(string partA, string partB, string outPath)
    {
        _partA = partA;
        _partB = partB;
        _outPath = outPath;
    }

    public int Run()
    {
        try
        {
            Launch();
            Open();
            Measure();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException
                                       or IOException)
        {
            Row("probe", "проба дошла до конца", "—", Describe(ex));
        }
        finally
        {
            Close();
            Write();
        }

        return _rows.Any(row => row?["verdict"]?.GetValue<string>() == "FAIL") ? 1 : 0;
    }

    // ── environment ─────────────────────────────────────────────────────────────────────────────

    private void Launch()
    {
        foreach (var path in new[] { _partA, _partB })
        {
            if (!File.Exists(path))
            {
                throw new IOException("нет файла-источника: " + path);
            }
        }

        var type = Type.GetTypeFromProgID("KOMPAS.Application.5", throwOnError: false)
                   ?? throw new InvalidOperationException("ProgID KOMPAS.Application.5 не зарегистрирован");
        _app5 = Activator.CreateInstance(type) as KompasObject
                ?? throw new InvalidOperationException("KompasObject недостижим");
        _app5.Visible = false;
        _app7 = _app5.ksGetApplication7() as IApplication
                ?? throw new InvalidOperationException("ksGetApplication7 не дал IApplication");
    }

    private void Open()
    {
        _doc5 = (ksDocument3D)_app5!.Document3D();
        if (!_doc5.Create(true, false))
        {
            throw new InvalidOperationException("ksDocument3D.Create(true, isDetail=false) вернул false");
        }

        _doc7 = _app5.TransferInterface(_doc5, (int)ksAPITypeEnum.ksAPI7Dual, 0) as IKompasDocument3D
                ?? throw new InvalidOperationException("TransferInterface(документ → API7) не дал IKompasDocument3D");
        _top = _doc7.TopPart as IPart7
               ?? throw new InvalidOperationException("IKompasDocument3D.TopPart не даёт IPart7");
    }

    // ── measurement ─────────────────────────────────────────────────────────────────────────────

    private void Measure()
    {
        // THREE INSTANCES: A twice (the pair "two instances of one file" is where a wrong match costs the
        // most) and B once (a different file, so "everything is one object" cannot pass unnoticed).
        var inserted = new List<IPart7>
        {
            Insert(_partA),
            Insert(_partA),
            Insert(_partB),
        };
        Row("insert", "вставлено экземпляров", inserted.Count.ToString(CultureInfo.InvariantCulture),
            inserted.Count == 3 ? "PASS" : "FAIL");

        // CONTROL: the SAME wrapper read twice must answer the same pointer, else the very question
        // "same object?" has no instrument and every comparison below would be noise.
        var insertIdentity = inserted.Select(Identity).ToArray();
        var insertAgain = inserted.Select(Identity).ToArray();
        var controlStable = insertIdentity.SequenceEqual(insertAgain);
        Row("control_same_wrapper", "тождество одного и того же объекта COM, прочитанное дважды",
            $"{Short(insertIdentity[0])} / {Short(insertAgain[0])}; совпало {insertIdentity.Zip(insertAgain).Count(pair => pair.First == pair.Second)} из 3",
            controlStable ? "PASS" : "FAIL");

        // The product rebuilds the document between the write and the read-back; a rebuild could hand out
        // new objects, and then identity would be a per-read value rather than a property of the instance.
        _doc5!.RebuildDocument();
        var afterRebuild = inserted.Select(Identity).ToArray();
        Row("insert_after_rebuild", "тождество вставленного объекта переживает RebuildDocument",
            $"{afterRebuild.Zip(insertIdentity).Count(pair => pair.First == pair.Second)} из 3 совпало",
            afterRebuild.Zip(insertIdentity).All(pair => pair.First == pair.Second) ? "PASS" : "FAIL");

        // ENUMERATION #1, the route the product reads a component from.
        var children = Children();
        Row("parts_ex_count", "PartsEx(ksAllParts) перечисляет все вставки", children.Count.ToString(
            CultureInfo.InvariantCulture), children.Count == 3 ? "PASS" : "FAIL");
        var partsEx = children.Select(Identity).ToArray();
        var partsExAgain = children.Select(Identity).ToArray();

        // READING A MATRIX calls into the object; a wrapper whose identity moved on that call would make
        // "read the placement first, then compare" order-dependent.
        var afterMatrix = children.Select(child => IdentityAfterMatrix(child)).ToArray();

        // ENUMERATION #2: a second read of the structure, as a second tool call would do.
        var secondWalk = Children().Select(Identity).ToArray();

        // The documented nested address route, which the product also walks.
        var viaParts = new[]
        {
            Identity(_top!.Parts?.get_Part(0) as IPart7),
            Identity(_top.Parts?.get_Part(1) as IPart7),
            Identity(_top.Parts?.get_Part(2) as IPart7),
        };

        // API5 view of the same instances (the product matches the API5 record to the API7 one by source
        // path and placement, so this route is part of the address rule).
        var part5 = Components();
        var part5Identity = part5.Select(Identity).ToArray();
        var part5IdentityAgain = Components().Select(Identity).ToArray();

        for (var k = 0; k < 3; k++)
        {
            var source = k == 2 ? _partB : _partA;
            _instances.Add(new JsonObject
            {
                ["instance"] = k,
                ["source"] = source,
                ["insert"] = insertIdentity[k],
                ["insert_again"] = insertAgain[k],
                ["insert_after_rebuild"] = afterRebuild[k],
                ["parts_ex_1"] = partsEx[k],
                ["parts_ex_1_again"] = partsExAgain[k],
                ["parts_ex_1_after_matrix"] = afterMatrix[k],
                ["parts_ex_2"] = secondWalk[k],
                ["parts_7_part"] = viaParts[k],
                ["part5_collection_1"] = part5Identity[k],
                ["part5_collection_2"] = part5IdentityAgain[k],
            });

            // Every route against the INSERT route: the question the product asks when it looks a
            // reference up by identity.
            Compare($"insert[{k}]", $"parts_ex_1[{k}]", insertIdentity[k], partsEx[k]);
            Compare($"insert[{k}]", $"parts_7_part[{k}]", insertIdentity[k], viaParts[k]);
            Compare($"insert[{k}]", $"part5_collection_1[{k}]", insertIdentity[k], part5Identity[k]);
            Compare($"parts_ex_1[{k}]", $"parts_ex_1_again[{k}]", partsEx[k], partsExAgain[k]);
            Compare($"parts_ex_1[{k}]", $"parts_ex_1_after_matrix[{k}]", partsEx[k], afterMatrix[k]);
            Compare($"parts_ex_1[{k}]", $"parts_ex_2[{k}]", partsEx[k], secondWalk[k]);
            Compare($"part5_collection_1[{k}]", $"part5_collection_2[{k}]", part5Identity[k],
                part5IdentityAgain[k]);

            // The product's address rule counts, per source file, how many records came before this one;
            // that rank is what separates two identical instances of one file at one placement.
            var rank = children.Take(k).Count(other => SamePath(Text(() => other.FileName), source));
            _addresses.Add(Address(k, children[k], part5, rank));
        }

        // DISTINGUISHING CONTROL: one instance must never be mistaken for the other. If they shared an
        // identity, every comparison above would be true for the wrong reason.
        for (var left = 0; left < 3; left++)
        {
            for (var right = left + 1; right < 3; right++)
            {
                Compare($"parts_ex_1[{left}]", $"parts_ex_1[{right}]", partsEx[left], partsEx[right]);
                Compare($"insert[{left}]", $"insert[{right}]", insertIdentity[left], insertIdentity[right]);
            }
        }

        Row("identity_instrument", "тождество различает экземпляры и не путает их",
            "сравнений " + _comparisons.Count.ToString(CultureInfo.InvariantCulture),
            Distinct(partsEx) && Distinct(insertIdentity) ? "PASS" : "FAIL");
    }

    private IPart7 Insert(string path)
    {
        var parts = _top!.Parts ?? throw new InvalidOperationException("IPart7.Parts не дал IParts7");
        return parts.AddFromFile(path, ExternalFile: true, Redraw: true)
               ?? throw new InvalidOperationException($"AddFromFile({Path.GetFileName(path)}) → null");
    }

    private List<IPart7> Children()
    {
        var children = new List<IPart7>();
        var raw = _top!.get_PartsEx((object)(int)ksPart7CollectionTypeEnum.ksAllParts);
        switch (raw)
        {
            case null:
                break;
            case Array array:
                foreach (var item in array)
                {
                    if (item is IPart7 part)
                    {
                        children.Add(part);
                    }
                }

                break;
            case IPart7 single:
                children.Add(single);
                break;
        }

        return children;
    }

    private List<ksPart> Components()
    {
        var parts = new List<ksPart>();
        if (_doc5!.PartCollection(true) is ksPartCollection collection)
        {
            for (var index = 0; index < collection.GetCount(); index++)
            {
                if (collection.GetByIndex(index) is ksPart part)
                {
                    parts.Add(part);
                }
            }
        }

        return parts;
    }

    /// <summary>Identity after a <c>GetSummMatrix</c> call on the parent — the read the product makes
    /// before it decides whether a reference is still the same instance.</summary>
    private string? IdentityAfterMatrix(IPart7 child)
    {
        if (child is Part7 typed)
        {
            try
            {
                _ = _top!.GetSummMatrix(typed);
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException)
            {
                // Not a measurement: the identity below is still read, and the matrix failure is not the
                // subject of this probe.
            }
        }

        return Identity(child);
    }

    /// <summary>The address rule the product uses instead of identity: source path plus placement matrix,
    /// matched against the flat API5 collection, with the per-file rank breaking a tie.</summary>
    private JsonObject Address(int k, IPart7 child, List<ksPart> part5, int rank)
    {
        var from7 = Text(() => child.FileName);
        var matrix7 = child is Part7 typed
            ? Matrix16(Safe(() => _top!.GetSummMatrix(typed)))
            : null;
        var rows = new JsonArray();
        var bySource = new List<int>();
        var byPlacement = new List<int>();
        for (var index = 0; index < part5.Count; index++)
        {
            var part = part5[index];
            var file = SafeText(() => part.fileName);
            var matrix5 = Matrix16(Safe(() => part.GetPlacement() is ksPlacement placement
                                              && placement.GetMatrix3D(out var raw)
                ? raw
                : null));
            var pathMatch = SamePath(file, from7);
            var matrixMatch = MatrixEquals(matrix5, matrix7);
            if (pathMatch)
            {
                bySource.Add(index);
                if (matrixMatch)
                {
                    byPlacement.Add(index);
                }
            }

            rows.Add(new JsonObject
            {
                ["file"] = file,
                ["matrix"] = matrix5 is null ? null : JsonValue.Create(string.Join(",", matrix5)),
                ["path_matches"] = pathMatch,
                ["matrix_matches"] = matrixMatch,
            });
        }

        // Same last resort as ComponentAddress.Locate: identical instances of one file at one placement are
        // indistinguishable by any documented property, so their relative order decides.
        var pool = byPlacement.Count > 1 ? byPlacement : bySource;
        var chosen = pool.Count > 0 && rank < pool.Count ? pool[rank] : -1;
        Row($"address[{k}]", "адрес по пути, размещению и порядку записи назначается",
            $"по пути {bySource.Count}, из них по размещению {byPlacement.Count}, порядок {rank} → индекс {chosen}",
            chosen >= 0 ? "PASS" : "FAIL");
        return new JsonObject
        {
            ["instance"] = k,
            ["api7_source"] = from7,
            ["api7_matrix"] = matrix7 is null ? null : JsonValue.Create(string.Join(",", matrix7)),
            ["by_source"] = bySource.Count,
            ["by_placement"] = byPlacement.Count,
            ["rank"] = rank,
            ["index"] = chosen,
            ["part5"] = rows,
        };
    }

    private void Compare(string left, string right, string? a, string? b)
    {
        var same = a is not null && b is not null && string.Equals(a, b, StringComparison.Ordinal);
        _comparisons.Add(new JsonObject { ["left"] = left, ["right"] = right, ["same"] = same });
        Console.WriteLine("   {0,-30} == {1,-30} : {2}", left, right, same ? "ДА" : "нет");
    }

    private static bool Distinct(IReadOnlyList<string?> values) =>
        values.Where(v => v is not null).Distinct(StringComparer.Ordinal).Count() == values.Count;

    /// <summary>Identity exactly as the product states it: the COM <c>IUnknown</c> of the wrapper, released
    /// as soon as it is read.</summary>
    private static string? Identity(object? payload)
    {
        if (payload is null)
        {
            return null;
        }

        try
        {
            var unknown = Marshal.GetIUnknownForObject(payload);
            if (unknown == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                return unknown.ToInt64().ToString("x16", CultureInfo.InvariantCulture);
            }
            finally
            {
                Marshal.Release(unknown);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidCastException or COMException
                                       or NotSupportedException)
        {
            return null;
        }
    }

    private static string Short(string? identity) =>
        identity is null ? "—" : "0x" + identity.TrimStart('0');

    private void Row(string probe, string what, string observed, string verdict)
    {
        _rows.Add(new JsonObject
        {
            ["probe"] = probe,
            ["what"] = what,
            ["observed"] = observed,
            ["verdict"] = verdict,
        });
        Console.WriteLine("{0,-22} {1} | {2}", probe, observed, verdict);
    }

    // ── small COM helpers ───────────────────────────────────────────────────────────────────────

    private static object? Safe(Func<object?> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException)
        {
            return null;
        }
    }

    private static string? Text(Func<string?> read) => SafeText(read);

    private static string? SafeText(Func<string?> read) =>
        Safe(() => read()) as string;

    private static double[]? Matrix16(object? variant)
    {
        if (variant is Array array && array.Length >= 16)
        {
            var result = new double[16];
            for (var i = 0; i < 16; i++)
            {
                result[i] = Convert.ToDouble(array.GetValue(i), CultureInfo.InvariantCulture);
            }

            return result;
        }

        return null;
    }

    private static bool MatrixEquals(double[]? left, double[]? right)
    {
        if (left is null || right is null)
        {
            return false;
        }

        for (var i = 0; i < 16; i++)
        {
            if (Math.Abs(left[i] - right[i]) > 1e-6)
            {
                return false;
            }
        }

        return true;
    }

    private static bool SamePath(string? left, string? right) =>
        !string.IsNullOrWhiteSpace(left) && !string.IsNullOrWhiteSpace(right)
        && string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);

    // ── teardown ───────────────────────────────────────────────────────────────────────────────

    private void Close()
    {
        try
        {
            if (_doc7 is not null)
            {
                _doc7.Close(DocumentCloseOptions.kdDoNotSaveChanges);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // The fixture is unsaved by design: nothing to lose if the close did not take.
        }
    }

    private void Write()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_outPath)!);
        var document = new JsonObject
        {
            ["probe"] = "component-ref-identity",
            ["measured_at"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
            ["kompas"] = Safe(() => _app7?.ApplicationName[true]) as string,
            ["part_a"] = _partA,
            ["part_b"] = _partB,
            ["rows"] = _rows,
            ["instances"] = _instances,
            ["comparisons"] = _comparisons,
            ["addresses"] = _addresses,
        };
        File.WriteAllText(_outPath, document.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
            new System.Text.UTF8Encoding(false));
        Console.WriteLine();
        Console.WriteLine("отчёт: " + _outPath);
        Console.WriteLine("сравнений: {0}, совпало: {1}, разошлось: {2}", _comparisons.Count,
            _comparisons.Count(c => c?["same"]?.GetValue<bool>() == true),
            _comparisons.Count(c => c?["same"]?.GetValue<bool>() == false));
    }

    public void Dispose()
    {
        try
        {
            _app5?.Quit();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // A probe that cannot quit KOMPAS still has its measurements.
        }

        if (_app5 is not null)
        {
            Marshal.FinalReleaseComObject(_app5);
        }
    }

    private static string Describe(Exception ex) => ex.GetType().Name + ": " + ex.Message;
}
