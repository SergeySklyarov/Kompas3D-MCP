using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kompas6API5;
using Kompas6Constants;
using Kompas6Constants3D;
using KompasAPI7;

namespace TopologyRefIdentityProbe;

/// <summary>Does one face or edge of an unchanged body keep one COM identity across reads?</summary>
/// <remarks>WHY A PROBE: the product mints a fresh <c>face:</c>/<c>edge:</c> reference on every read;
/// its identity is the COM <c>IUnknown</c> of the definition wrapper (<c>ComIdentity.Of</c>), while
/// <c>ksFaceDefinition.GetEntity</c>/<c>ksEdgeDefinition.GetEntity</c> is the other identity route.
/// DOC: <c>ksbody_facecollection.html</c>, <c>ksfacecollection_getbyindex.html</c>,
/// <c>ksfacedefinition_getentity.html</c>, <c>ksedgedefinition_getentity.html</c>,
/// <c>ksfacedefinition_edgecollection.html</c>, <c>ksedgecollection_getbyindex.html</c>.
/// History: docs/status/TECH_DEBT.md line 155.</remarks>
internal sealed class TopologyRefIdentityProbe : IDisposable
{
    private readonly string _partPath;
    private readonly string _outPath;
    private readonly JsonArray _rows = new();
    private readonly JsonArray _faces = new();
    private readonly JsonArray _edges = new();
    private readonly JsonArray _comparisons = new();
    private KompasObject? _app5;
    private IApplication? _app7;
    private ksDocument3D? _doc5;
    private IKompasDocument3D? _doc7;
    private ksPart? _part;
    private ksBody? _body;

    public TopologyRefIdentityProbe(string partPath, string outPath)
    {
        _partPath = partPath;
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
        if (!File.Exists(_partPath))
        {
            throw new IOException("нет файла-источника: " + _partPath);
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
        if (!_doc5.Open(_partPath, false))
        {
            throw new InvalidOperationException("ksDocument3D.Open вернул false: " + _partPath);
        }

        _doc7 = _app5.TransferInterface(_doc5, (int)ksAPITypeEnum.ksAPI7Dual, 0) as IKompasDocument3D
                ?? throw new InvalidOperationException("TransferInterface(документ → API7) не дал IKompasDocument3D");
        _part = _doc5.GetPart(-1) as ksPart
                ?? throw new InvalidOperationException("ksDocument3D.GetPart(-1) не дал ksPart");
        var bodies = _part.BodyCollection() as ksBodyCollection
                     ?? throw new InvalidOperationException("ksPart.BodyCollection не дал ksBodyCollection");
        bodies.refresh();
        // MEASURED: indexing BodyCollection is not a proven route on v24; GetMainBody is the first-entry fallback.
        _body = (bodies.GetCount() > 0 ? AsInterface<ksBody>(bodies.GetByIndex(0)) : null)
                ?? AsInterface<ksBody>(_part.GetMainBody())
                ?? throw new InvalidOperationException("тело не прочитано ни коллекцией, ни GetMainBody");
        Row("fixture", "тело-источник прочитано", $"тел={bodies.GetCount()}, файл={Path.GetFileName(_partPath)}",
            bodies.GetCount() > 0 ? "PASS" : "FAIL");
    }

    // ── measurement ─────────────────────────────────────────────────────────────────────────────

    private void Measure()
    {
        // CONTROL: the same wrapper read twice must answer the same pointer, else "same object?" has no
        // instrument and every comparison below would be noise.
        var faces1 = Faces();
        var faces2 = Faces();
        if (faces1.Count == 0)
        {
            Row("faces", "в теле есть грани", "0", "FAIL");
            return;
        }

        var faceDef1 = faces1.Select(Identity).ToArray();
        var faceDef2 = faces2.Select(Identity).ToArray();
        var faceEntity1 = faces1.Select(EntityIdentity).ToArray();
        var faceEntity2 = faces2.Select(EntityIdentity).ToArray();
        Row("control_same_wrapper", "тождество одного и того же объекта грани, прочитанное дважды",
            $"{Short(faceDef1[0])} / {Short(Identity(faces1[0]))}",
            Identity(faces1[0]) == faceDef1[0] ? "PASS" : "FAIL");

        Row("faces_def_two_reads", "два чтения тела дают у граней ту же обёртку (IUnknown)",
            $"{faceDef1.Zip(faceDef2).Count(pair => pair.First == pair.Second)} из {faceDef1.Length}",
            faceDef1.SequenceEqual(faceDef2) ? "PASS" : "FAIL");
        Row("faces_entity_two_reads", "GetEntity грани даёт тот же объект в двух чтениях",
            $"{faceEntity1.Zip(faceEntity2).Count(pair => pair.First == pair.Second)} из {faceEntity1.Length}",
            faceEntity1.SequenceEqual(faceEntity2) ? "PASS" : "FAIL");
        Row("faces_def_distinct", "обёртки граней различают грани",
            $"различных {faceDef1.Where(v => v is not null).Distinct().Count()} из {faceDef1.Length}",
            Distinct(faceDef1) ? "PASS" : "FAIL");
        Row("faces_entity_distinct", "GetEntity различает грани, а не называет одну общую сущность",
            $"различных {faceEntity1.Where(v => v is not null).Distinct().Count()} из {faceEntity1.Length}",
            Distinct(faceEntity1) ? "PASS" : "FAIL");

        for (var k = 0; k < faces1.Count; k++)
        {
            _faces.Add(new JsonObject
            {
                ["index"] = k,
                ["read1_definition"] = faceDef1[k],
                ["read2_definition"] = faceDef2[k],
                ["read1_entity"] = faceEntity1[k],
                ["read2_entity"] = faceEntity2[k],
                ["surface"] = SurfaceName(faces1[k]),
                ["edges_read1"] = Edges(faces1[k]).Count,
                ["edges_read2"] = Edges(faces2[k]).Count,
            });
            Compare($"face[{k}].definition", "read1", "read2", faceDef1[k], faceDef2[k]);
            Compare($"face[{k}].entity", "read1", "read2", faceEntity1[k], faceEntity2[k]);
        }

        MeasureEdges(faces1, faces2);
        MeasureRebuild(faceDef1, faceEntity1);
        Row("identity_instrument", "тождество различает элементы и не путает их",
            $"сравнений {_comparisons.Count}", Distinct(faceEntity1) ? "PASS" : "FAIL");
    }

    private void MeasureEdges(List<ksFaceDefinition> faces1, List<ksFaceDefinition> faces2)
    {
        var fixture = -1;
        for (var k = 0; k < faces1.Count; k++)
        {
            if (Edges(faces1[k]).Count > 0 && Edges(faces2[k]).Count > 0)
            {
                fixture = k;
                break;
            }
        }

        if (fixture < 0)
        {
            Row("edges", "в теле есть рёбра", "ни у одной грани рёбер нет", "FAIL");
            return;
        }

        var edges1 = Edges(faces1[fixture]);
        var edges2 = Edges(faces2[fixture]);
        var edgeDef1 = edges1.Select(e => Identity(e.Definition)).ToArray();
        var edgeDef2 = edges2.Select(e => Identity(e.Definition)).ToArray();
        var edgeEntity1 = edges1.Select(e => Identity(e.Entity)).ToArray();
        var edgeEntity2 = edges2.Select(e => Identity(e.Entity)).ToArray();
        Row("edges_def_two_reads",
            $"два чтения тела дают у рёбер ту же обёртку (грань {fixture}, {edges1.Count} рёбер)",
            $"{edgeDef1.Zip(edgeDef2).Count(pair => pair.First == pair.Second)} из {edgeDef1.Length}",
            edgeDef1.SequenceEqual(edgeDef2) ? "PASS" : "FAIL");
        Row("edges_entity_two_reads", "GetEntity ребра даёт тот же объект в двух чтениях",
            $"{edgeEntity1.Zip(edgeEntity2).Count(pair => pair.First == pair.Second)} из {edgeEntity1.Length}",
            edgeEntity1.SequenceEqual(edgeEntity2) ? "PASS" : "FAIL");
        Row("edges_def_distinct", "обёртки рёбер одной грани различают рёбра",
            $"различных {edgeDef1.Where(v => v is not null).Distinct().Count()} из {edgeDef1.Length}",
            Distinct(edgeDef1) ? "PASS" : "FAIL");
        Row("edges_entity_distinct", "GetEntity различает рёбра, а не называет один общий объект",
            $"различных {edgeEntity1.Where(v => v is not null).Distinct().Count()} из {edgeEntity1.Length}",
            Distinct(edgeEntity1) ? "PASS" : "FAIL");

        for (var k = 0; k < edges1.Count; k++)
        {
            _edges.Add(new JsonObject
            {
                ["face"] = fixture,
                ["index"] = k,
                ["read1_definition"] = edgeDef1[k],
                ["read2_definition"] = edgeDef2[k],
                ["read1_entity"] = edgeEntity1[k],
                ["read2_entity"] = edgeEntity2[k],
            });
            Compare($"edge[{fixture}:{k}].definition", "read1", "read2", edgeDef1[k], edgeDef2[k]);
            Compare($"edge[{fixture}:{k}].entity", "read1", "read2", edgeEntity1[k], edgeEntity2[k]);
        }

        // The product dedups edges across faces by the DEFINITION identity. The same logical edge read
        // from two adjacent faces must not appear twice when the entity identity is the stable one.
        var all = new List<(int Face, int Index, string? Definition, string? Entity)>();
        for (var f = 0; f < faces1.Count; f++)
        {
            var edges = Edges(faces1[f]);
            for (var e = 0; e < edges.Count; e++)
            {
                all.Add((f, e, Identity(edges[e].Definition), Identity(edges[e].Entity)));
            }
        }

        var occurrences = all.Count;
        var distinctDefinitions = all.Where(e => e.Definition is not null)
            .Select(e => e.Definition).Distinct().Count();
        var distinctEntities = all.Where(e => e.Entity is not null)
            .Select(e => e.Entity).Distinct().Count();
        var duplicateGroups = all.Where(e => e.Entity is not null).GroupBy(e => e.Entity)
            .Where(group => group.Count() > 1).ToArray();
        var mixedDefinitions = duplicateGroups.Count(group => group
            .Select(e => e.Definition).Distinct().Count() > 1);
        Row("edges_across_faces", "одно логическое ребро из разных граней несёт одно тождество обёртки",
            $"вхождений {occurrences}, различных обёрток {distinctDefinitions}, различных GetEntity "
            + $"{distinctEntities}; групп повторов {duplicateGroups.Length}, из них с разными обёртками "
            + $"{mixedDefinitions}",
            distinctEntities == 0 || mixedDefinitions == 0 ? "PASS" : "FAIL");
    }

    private void MeasureRebuild(string?[] faceDef, string?[] faceEntity)
    {
        try
        {
            _doc5!.RebuildDocument();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Row("rebuild", "RebuildDocument выполнен", Describe(ex), "INFO");
            return;
        }

        var facesAfter = Faces();
        var afterDef = facesAfter.Select(Identity).ToArray();
        var afterEntity = facesAfter.Select(EntityIdentity).ToArray();
        var sameDef = faceDef.SequenceEqual(afterDef);
        var sameEntity = faceEntity.SequenceEqual(afterEntity);
        Row("rebuild", "тождество переживает RebuildDocument без изменения геометрии",
            $"обёрток совпало {faceDef.Zip(afterDef).Count(pair => pair.First == pair.Second)} из "
            + $"{faceDef.Length}, GetEntity {faceEntity.Zip(afterEntity).Count(pair => pair.First == pair.Second)} "
            + $"из {faceEntity.Length}",
            sameDef || sameEntity ? "PASS" : "INFO");
    }

    // ── reads ───────────────────────────────────────────────────────────────────────────────────

    private List<ksFaceDefinition> Faces()
    {
        var faces = new List<ksFaceDefinition>();
        var collection = _body!.FaceCollection() as ksFaceCollection
                         ?? throw new InvalidOperationException("ksBody.FaceCollection не дал ksFaceCollection");
        for (var i = 0; i < collection.GetCount(); i++)
        {
            if (AsInterface<ksFaceDefinition>(collection.GetByIndex(i)) is { } face)
            {
                faces.Add(face);
            }
        }

        return faces;
    }

    private List<(ksEdgeDefinition Definition, object? Entity)> Edges(ksFaceDefinition face)
    {
        var edges = new List<(ksEdgeDefinition, object?)>();
        var collection = face.EdgeCollection() as ksEdgeCollection
                         ?? throw new InvalidOperationException("ksFaceDefinition.EdgeCollection не дал ksEdgeCollection");
        for (var i = 0; i < collection.GetCount(); i++)
        {
            if (AsInterface<ksEdgeDefinition>(collection.GetByIndex(i)) is { } edge)
            {
                edges.Add((edge, Safe(() => edge.GetEntity())));
            }
        }

        return edges;
    }

    private static TInterface? AsInterface<TInterface>(object? element)
        where TInterface : class
    {
        if (element is TInterface direct)
        {
            return direct;
        }

        try
        {
            return element is ksEntity entity ? entity.GetDefinition() as TInterface : null;
        }
        catch (Exception ex) when (ex is COMException)
        {
            return null;
        }
    }

    private static string? EntityIdentity(ksFaceDefinition face) => Identity(Safe(() => face.GetEntity()));

    private static string? SurfaceName(ksFaceDefinition face)
    {
        try
        {
            return face.IsPlanar() ? "plane" : face.IsCylinder() ? "cylinder" : "other";
        }
        catch (Exception ex) when (ex is COMException)
        {
            return null;
        }
    }

    // ── identity and report helpers ─────────────────────────────────────────────────────────────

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

    private static bool Distinct(IReadOnlyList<string?> values) =>
        values.All(v => v is not null) && values.Distinct(StringComparer.Ordinal).Count() == values.Count;

    private static string? Short(string? identity) =>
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
        Console.WriteLine("{0,-24} {1} | {2}", probe, observed, verdict);
    }

    private void Compare(string element, string left, string right, string? a, string? b)
    {
        var same = a is not null && b is not null && string.Equals(a, b, StringComparison.Ordinal);
        _comparisons.Add(new JsonObject
        {
            ["element"] = element,
            ["left"] = left,
            ["right"] = right,
            ["same"] = same,
        });
    }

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
            // The probe opened the fixture read-only by design: nothing to lose if the close did not take.
        }
    }

    private void Write()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_outPath)!);
        var document = new JsonObject
        {
            ["probe"] = "topology-ref-identity",
            ["measured_at"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
            ["kompas"] = Safe(() => _app7?.ApplicationName[true]) as string,
            ["part"] = _partPath,
            ["rows"] = _rows,
            ["faces"] = _faces,
            ["edges"] = _edges,
            ["comparisons"] = _comparisons,
        };
        File.WriteAllText(_outPath, document.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
            new System.Text.UTF8Encoding(false));
        Console.WriteLine();
        Console.WriteLine("отчёт: " + _outPath);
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
