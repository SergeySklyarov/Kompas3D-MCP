using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Kompas6API5;
using Kompas6Constants;
using Kompas6Constants3D;
using KompasAPI7;

namespace PartOpsProbe;

/// <summary>Pipe-element measurements through typed TLB slot twins, before tool code.</summary>
/// <remarks>INVARIANT: every call to the pipe interfaces goes by vtable slot, not IDispatch. The probe
/// measures the installed KOMPAS; it references nothing from src. History:
/// docs/decisions/part-ops.md#pipe-element</remarks>
internal sealed partial class PartOpsProbe
{
    private const int PipeTreeCollection = 110;

    private sealed record PipeAttempt(
        IPipeElementTwin? Pipe, bool? Updated, bool TrajectorySet, string SetFlags, string? Error);

    private IPipeElementsTwin TwinPipes()
    {
        var top = _doc7?.TopPart as IModelContainerTwin
            ?? throw new InvalidOperationException("TopPart не отвечает на IModelContainer twins");
        return top.get_PipeElements()
            ?? throw new InvalidOperationException("IModelContainer.PipeElements → null");
    }

    private object? SketchEdges7(ksEntity sketch)
    {
        var sketch7 = Transfer<ISketch>(sketch)
            ?? throw new InvalidOperationException("эскиз не перенесён в ISketch");
        return sketch7.get_Edges(ksSketchEdgesTypeEnum.ksSketchEdgesFromCurves2D);
    }

    private object[] EdgeArray(object? raw) => ArrayItems(raw).ToArray();

    private PipeAttempt RunTwinPipe(
        IPipeElementsTwin pipes, object trajectory, double outer, double inner, int operation,
        bool setTrajectory = true)
    {
        try
        {
            var pipe = pipes.Add();
            if (pipe is null)
            {
                return new PipeAttempt(null, null, false, "Add → null", null);
            }

            var setTrajectoryValue = false;
            if (setTrajectory)
            {
                pipe.set_Trajectory(trajectory);
                setTrajectoryValue = true;
            }

            pipe.set_Diameter(outer);
            pipe.set_Diameter2(inner);
            pipe.set_BuildingType(0);
            pipe.set_OperationResult((ksOperationResultEnum)operation);
            var updated = pipe.Update();
            return new PipeAttempt(pipe, updated, setTrajectoryValue,
                $"D1={pipe.get_Diameter():0.###}, D2={pipe.get_Diameter2():0.###}, "
                + $"building={pipe.get_BuildingType()}, result={(int)pipe.get_OperationResult()}",
                null);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException)
        {
            return new PipeAttempt(null, null, false, "исключение", Describe(ex));
        }
    }

    private string TreeOperationRows()
    {
        try
        {
            var part = _doc5?.GetPart(-1) as ksPart;
            if (part?.EntityCollection(PipeTreeCollection) is not ksEntityCollection entities)
            {
                return "коллекция операций не прочитана";
            }

            var rows = new List<string>();
            for (var index = 0; index < entities.GetCount(); index++)
            {
                if (entities.GetByIndex(index) is ksEntity entity)
                {
                    rows.Add($"{entity.type}:{entity.name}");
                }
            }

            return rows.Count == 0 ? "операций нет" : string.Join("; ", rows);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return "ошибка: " + Describe(ex);
        }
    }

    private static string PathLengths(IPipeElementTwin pipe)
    {
        var mm = SafeDouble(() => pipe.GetPathLength(ksLengthUnitsEnum.ksLUnMM));
        var cm = SafeDouble(() => pipe.GetPathLength(ksLengthUnitsEnum.ksLUnSM));
        var m = SafeDouble(() => pipe.GetPathLength(ksLengthUnitsEnum.ksLUnM));
        var doc = SafeDouble(() => pipe.GetPathLength(ksLengthUnitsEnum.ksLUnDocument));
        return "mm=" + Format(mm) + ", cm=" + Format(cm) + ", m=" + Format(m) + ", doc=" + Format(doc);
    }

    private static string Format(double? value) =>
        value?.ToString("0.####", CultureInfo.InvariantCulture) ?? "не прочитано";

    private string CircleRadiiText()
    {
        var rows = new List<double>();
        try
        {
            var part = _doc5?.GetPart(-1) as ksPart;
            if (part?.BodyCollection() is not ksBodyCollection bodies)
            {
                return "тела не прочитаны";
            }

            for (var bodyIndex = 0; bodyIndex < bodies.GetCount(); bodyIndex++)
            {
                if (bodies.GetByIndex(bodyIndex) is not ksBody body
                    || body.FaceCollection() is not ksFaceCollection faces)
                {
                    continue;
                }

                for (var faceIndex = 0; faceIndex < faces.GetCount(); faceIndex++)
                {
                    if (faces.GetByIndex(faceIndex) is not ksFaceDefinition face
                        || face.EdgeCollection() is not ksEdgeCollection edges)
                    {
                        continue;
                    }

                    for (var edgeIndex = 0; edgeIndex < edges.GetCount(); edgeIndex++)
                    {
                        if (edges.GetByIndex(edgeIndex) is not ksEdgeDefinition edge
                            || edge.GetCurve3D() is not ksCurve3D curve)
                        {
                            continue;
                        }

                        if (curve.IsCircle() && curve.GetCurveParam() is ksCircle3dParam circle)
                        {
                            rows.Add(circle.radius);
                        }
                        else if (curve.IsArc() && curve.GetCurveParam() is ksArc3dParam arc)
                        {
                            rows.Add(arc.radius);
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return "ошибка";
        }

        return rows.Count == 0
            ? "нет круговых рёбер"
            : string.Join(",", rows
                .OrderBy(value => value)
                .Select(value => value.ToString("0.###", CultureInfo.InvariantCulture)));
    }

    private sealed record TwinSketchCase(
        object[] Edges, int PipeCountBefore, int? PipeCountAfter, PipeAttempt Attempt,
        JsonObject State, string Paths, string Tree);

    private TwinSketchCase RunTwinSketchCase(
        Action<ksDocument2D> draw, Func<object[], object> trajectory, double outer, double inner,
        int operation)
    {
        NewDocument(true, false);
        var part = _doc5?.GetPart(-1) as ksPart
            ?? throw new InvalidOperationException("GetPart(-1) → null");
        var sketch = MakeSketch(part, draw);
        _doc5!.RebuildDocument();
        RefreshApi7();
        var edges = EdgeArray(SketchEdges7(sketch));
        var pipes = TwinPipes();
        var before = pipes.get_Count();
        var attempt = RunTwinPipe(pipes, trajectory(edges), outer, inner, operation);
        _doc5.RebuildDocument();
        System.Threading.Thread.Sleep(200);
        var state = State("труба через двойник");
        var after = SafeInt(() => pipes.get_Count());
        var paths = attempt.Pipe is null ? "нет" : PathLengths(attempt.Pipe);
        return new TwinSketchCase(edges, before, after, attempt, state, paths, TreeOperationRows());
    }

    private void PipeTwinTrajectoryScenario()
    {
        const string id = "pipe2";
        const double area = Math.PI / 4 * (10 * 10 - 6 * 6);
        var chain = new Action<ksDocument2D>(editor =>
        {
            editor.ksLineSeg(0, 0, 50, 0, 1);
            editor.ksArcByAngle(50, 50, 50, -90, 0, 1, 1);
            editor.ksLineSeg(100, 50, 150, 50, 1);
        });
        var chainEdges = new Action<ksDocument2D>(chain);
        var ordered = RunTwinSketchCase(chainEdges, edges => edges, 10, 6, 1);
        var chainLength = 50 + 25 * Math.PI + 50;
        Record(id + ".chain",
            "цепочка линия-дуга-линия с касательными стыками одним эскизом",
            $"edges={ordered.Edges.Length}, Update={ordered.Attempt.Updated}, bodies={ordered.State["bodies"]}, "
            + $"faces={ordered.State["faces"]}, V={Volume(ordered.State):0.###}, "
            + $"expected={area * chainLength:0.###}, paths=[{ordered.Paths}], tree=[{ordered.Tree}]",
            ordered.Attempt.Pipe is not null && ordered.Attempt.Updated == true
            && Near(Volume(ordered.State), area * chainLength, 1e-2) ? "PASS" : "MEASURED",
            $"V={area * chainLength:0.###}");
        Record(id + ".chain_length",
            "длина цепочки из трёх рёбер и порядок элементов",
            $"path.mm={(ordered.Attempt.Pipe is null ? "нет" : Format(SafeDouble(() =>
                ordered.Attempt.Pipe.GetPathLength(ksLengthUnitsEnum.ksLUnMM))))}, "
            + $"edges={string.Join(",", ordered.Edges.Select(edge => edge.GetType().Name))}",
            "MEASURED", $"L={chainLength:0.###}");
        var reversed = RunTwinSketchCase(chain, edges => edges.Reverse().ToArray(), 10, 6, 1);
        Record(id + ".chain_reverse",
            "та же цепочка, массив рёбер в обратном порядке",
            $"Update={reversed.Attempt.Updated}, bodies={reversed.State["bodies"]}, "
            + $"V={Volume(reversed.State):0.###}, paths=[{reversed.Paths}], error={reversed.Attempt.Error}",
            reversed.Attempt.Updated == true && Near(Volume(reversed.State), area * chainLength, 1e-2)
            ? "PASS" : "MEASURED");
        var singleEdge = RunTwinSketchCase(chain, edges => edges[0], 10, 6, 1);
        Record(id + ".single_edge",
            "один объект вместо массива: первая линия цепочки",
            $"Update={singleEdge.Attempt.Updated}, bodies={singleEdge.State["bodies"]}, "
            + $"V={Volume(singleEdge.State):0.###}, paths=[{singleEdge.Paths}], "
            + $"error={singleEdge.Attempt.Error}",
            singleEdge.Attempt.Updated == true && Near(Volume(singleEdge.State), area * 50, 1e-2)
            ? "PASS" : "MEASURED", $"V={area * 50:0.###}, L=50");

        var kink = new Action<ksDocument2D>(editor =>
        {
            editor.ksLineSeg(0, 0, 50, 0, 1);
            editor.ksLineSeg(50, 0, 50, 50, 1);
        });
        var kinkCase = RunTwinSketchCase(kink, edges => edges, 10, 6, 1);
        Record(id + ".kink",
            "излом 90° без сопряжения двумя линиями одного эскиза",
            $"edges={kinkCase.Edges.Length}, Update={kinkCase.Attempt.Updated}, "
            + $"bodies={kinkCase.State["bodies"]}, faces={kinkCase.State["faces"]}, "
            + $"V={Volume(kinkCase.State):0.###}, expected={area * 100:0.###}, paths=[{kinkCase.Paths}]",
            "MEASURED", $"V={area * 100:0.###}");

        NewDocument(true, false);
        var boxPart = _doc5?.GetPart(-1) as ksPart
            ?? throw new InvalidOperationException("GetPart(-1) → null");
        AddBoxAt(boxPart, 0, 0, 100, 60, 40);
        var bodyEdge = FindStraightEdge(100)
            ?? throw new InvalidOperationException("ребро 100 мм не найдено");
        var bodyEdge7 = Transfer<IModelObject>(bodyEdge);
        var bodyPipes = TwinPipes();
        var bodyPipe = RunTwinPipe(bodyPipes, bodyEdge7!, 10, 6, 1);
        _doc5!.RebuildDocument();
        System.Threading.Thread.Sleep(200);
        var bodyState = State("труба по ребру тела");
        Record(id + ".body_edge",
            "траектория - ребро тела (один объект IModelObject)",
            $"Update={bodyPipe.Updated}, bodies={bodyState["bodies"]}, faces={bodyState["faces"]}, "
            + $"V={Volume(bodyState):0.###}, paths=[{(bodyPipe.Pipe is null ? "нет" : PathLengths(bodyPipe.Pipe))}], "
            + $"error={bodyPipe.Error}",
            bodyPipe.Pipe is not null && bodyPipe.Updated == true ? "PASS" : "MEASURED");

        var disconnected = new Action<ksDocument2D>(editor =>
        {
            editor.ksLineSeg(0, 0, 50, 0, 1);
            editor.ksLineSeg(0, 20, 50, 20, 1);
        });
        var disconnectedCase = RunTwinSketchCase(disconnected, edges => edges, 10, 6, 1);
        Record(id + ".disconnected",
            "несколько несвязных кривых одним эскизом",
            $"edges={disconnectedCase.Edges.Length}, Update={disconnectedCase.Attempt.Updated}, "
            + $"bodies={disconnectedCase.State["bodies"]}, faces={disconnectedCase.State["faces"]}, "
            + $"V={Volume(disconnectedCase.State):0.###}, paths=[{disconnectedCase.Paths}]",
            "MEASURED");

        var closed = new Action<ksDocument2D>(editor => Rectangle(editor, 0, 0, 100, 60));
        var closedCase = RunTwinSketchCase(closed, edges => edges, 10, 6, 1);
        Record(id + ".closed",
            "замкнутый контур: прямоугольник 100x60 из четырёх линий",
            $"edges={closedCase.Edges.Length}, Update={closedCase.Attempt.Updated}, "
            + $"bodies={closedCase.State["bodies"]}, faces={closedCase.State["faces"]}, "
            + $"V={Volume(closedCase.State):0.###}, expected={area * 320:0.###}, paths=[{closedCase.Paths}]",
            "MEASURED", $"L=320, V={area * 320:0.###}");
    }

    private void AddCenteredBox(ksPart part, double length, double depth, double height)
    {
        var sketch = MakeSketch(part, editor => Rectangle(editor, -length / 2, -depth / 2,
            length / 2, depth / 2));
        var feature = part.NewEntity(BossExtrusionType) as ksEntity
            ?? throw new InvalidOperationException("NewEntity(o3d_bossExtrusion) → null");
        var definition = feature.GetDefinition() as ksBossExtrusionDefinition
            ?? throw new InvalidOperationException("ksBossExtrusionDefinition не получен");
        definition.SetSketch(sketch);
        definition.directionType = 3;
        if (!definition.SetSideParam(true, 0, height, 0, false))
        {
            throw new InvalidOperationException("SetSideParam центрированного бруска вернул false");
        }

        feature.Create();
        part.Update();
        _doc5!.RebuildDocument();
    }

    private void PipeTwinOperationScenario()
    {
        const string id = "pipe2";
        const double solidArea = Math.PI / 4 * 100;
        const double hollowArea = Math.PI / 4 * (100 - 36);
        var pipeVolume = solidArea * 160;
        var overlap = solidArea * 100;
        var unionExpected = 240000 + pipeVolume - overlap;
        var unionPart = PipeUnionFixture(0, out var unionState);
        Record(id + ".union_intersect",
            "OperationResult=0 с телом, которое труба пересекает: сплошная Ø10",
            $"Update={unionPart.Updated}, V={Volume(unionState):0.###}, expected={unionExpected:0.###}, "
            + $"bodies={unionState["bodies"]}, faces={unionState["faces"]}, "
            + $"result={(unionPart.Pipe is null ? "нет" : ((int)unionPart.Pipe.get_OperationResult()).ToString())}",
            unionPart.Updated == true && Near(Volume(unionState), unionExpected, 1e-2)
            ? "PASS" : "MEASURED", $"V={unionExpected:0.###}");
        var missPart = PipeUnionFixture(100, out var missState);
        Record(id + ".union_miss",
            "OperationResult=0 с телом, которого труба не касается (Y=100)",
            $"Update={missPart.Updated}, V={Volume(missState):0.###}, bodies={missState["bodies"]}, "
            + $"faces={missState["faces"]}, error={missPart.Error}",
            "MEASURED");

        var cutSolid = PipeCutFixture(10, 0, out var cutSolidState);
        var cutSolidExpected = 240000 - solidArea * 100;
        Record(id + ".cut_solid",
            "OperationResult=2: сплошная Ø10 вырезает отверстие в бруске",
            $"Update={cutSolid.Updated}, V={Volume(cutSolidState):0.###}, "
            + $"expected={cutSolidExpected:0.###}, bodies={cutSolidState["bodies"]}, "
            + $"faces={cutSolidState["faces"]}",
            cutSolid.Updated == true && Near(Volume(cutSolidState), cutSolidExpected, 1e-2)
            ? "PASS" : "MEASURED", $"V={cutSolidExpected:0.###}");
        var cutHollow = PipeCutFixture(10, 6, out var cutHollowState);
        var cutHollowExpected = 240000 - hollowArea * 100;
        Record(id + ".cut_hollow",
            "OperationResult=2: полая Ø10/Ø6 оставляет стержень внутри канала",
            $"Update={cutHollow.Updated}, V={Volume(cutHollowState):0.###}, "
            + $"expected={cutHollowExpected:0.###}, bodies={cutHollowState["bodies"]}, "
            + $"faces={cutHollowState["faces"]}",
            "MEASURED", $"V={cutHollowExpected:0.###}, ожидаемое число тел — 2");

        NewDocument(true, false);
        var emptyPart = _doc5?.GetPart(-1) as ksPart
            ?? throw new InvalidOperationException("GetPart(-1) → null");
        var emptySketch = MakeSketch(emptyPart, editor => editor.ksLineSeg(0, 0, 100, 0, 1));
        _doc5!.RebuildDocument();
        RefreshApi7();
        var emptyPipes = TwinPipes();
        var emptyBefore = emptyPipes.get_Count();
        var empty = RunTwinPipe(emptyPipes, EdgeArray(SketchEdges7(emptySketch)), 10, 0, 2);
        _doc5.RebuildDocument();
        var emptyAfter = SafeInt(() => emptyPipes.get_Count());
        var emptyState = State("вырез без тела");
        Record(id + ".cut_no_body",
            "OperationResult=2 без тела в детали: модель и признак",
            $"Update={empty.Updated}, bodies={emptyState["bodies"]}, V={Volume(emptyState):0.###}, "
            + $"pipes={emptyBefore}→{emptyAfter}, tree=[{TreeOperationRows()}], error={empty.Error}",
            "MEASURED");
    }

    private PipeAttempt PipeUnionFixture(double y, out JsonObject state)
    {
        NewDocument(true, false);
        var part = _doc5?.GetPart(-1) as ksPart
            ?? throw new InvalidOperationException("GetPart(-1) → null");
        AddCenteredBox(part, 100, 60, 40);
        var sketch = MakeSketch(part, editor => editor.ksLineSeg(-80, y, 80, y, 1));
        _doc5!.RebuildDocument();
        RefreshApi7();
        var attempt = RunTwinPipe(TwinPipes(), EdgeArray(SketchEdges7(sketch)), 10, 0, 0);
        _doc5.RebuildDocument();
        System.Threading.Thread.Sleep(200);
        state = State("объединение трубчатого элемента");
        return attempt;
    }

    private PipeAttempt PipeCutFixture(double outer, double inner, out JsonObject state)
    {
        NewDocument(true, false);
        var part = _doc5?.GetPart(-1) as ksPart
            ?? throw new InvalidOperationException("GetPart(-1) → null");
        AddCenteredBox(part, 100, 60, 40);
        var sketch = MakeSketch(part, editor => editor.ksLineSeg(-80, 0, 80, 0, 1));
        _doc5!.RebuildDocument();
        RefreshApi7();
        var attempt = RunTwinPipe(TwinPipes(), EdgeArray(SketchEdges7(sketch)), outer, inner, 2);
        _doc5.RebuildDocument();
        System.Threading.Thread.Sleep(200);
        state = State("вырез трубчатым элементом");
        return attempt;
    }

    private void PipeTwinDiameterScenario()
    {
        const string id = "pipe2";
        const double area = Math.PI / 4 * 100;
        var solid = RunTwinSketchCase(editor => editor.ksLineSeg(0, 0, 100, 0, 1),
            edges => edges, 10, 0, 1);
        Record(id + ".diameter_inner_zero",
            "внутренний диаметр 0: сплошная труба Ø10",
            $"Update={solid.Attempt.Updated}, V={Volume(solid.State):0.###}, expected={area * 100:0.###}, "
            + $"bodies={solid.State["bodies"]}, faces={solid.State["faces"]}, "
            + $"D2={(solid.Attempt.Pipe is null ? "нет" : Format(SafeDouble(() => solid.Attempt.Pipe.get_Diameter2())))}",
            solid.Attempt.Updated == true && Near(Volume(solid.State), area * 100, 1e-2)
            ? "PASS" : "MEASURED", $"V={area * 100:0.###}");

        var equal = RunTwinSketchCase(editor => editor.ksLineSeg(0, 0, 100, 0, 1),
            edges => edges, 10, 10, 1);
        Record(id + ".diameter_equal",
            "внутренний диаметр равен наружному (10/10)",
            $"Update={equal.Attempt.Updated}, V={Volume(equal.State):0.###}, bodies={equal.State["bodies"]}, "
            + $"faces={equal.State["faces"]}, error={equal.Attempt.Error}",
            "MEASURED");
        var greater = RunTwinSketchCase(editor => editor.ksLineSeg(0, 0, 100, 0, 1),
            edges => edges, 10, 12, 1);
        Record(id + ".diameter_greater",
            "внутренний диаметр больше наружного (10/12)",
            $"Update={greater.Attempt.Updated}, V={Volume(greater.State):0.###}, bodies={greater.State["bodies"]}, "
            + $"faces={greater.State["faces"]}, error={greater.Attempt.Error}",
            "MEASURED");
        var negativeOuter = RunTwinSketchCase(editor => editor.ksLineSeg(0, 0, 100, 0, 1),
            edges => edges, -10, 0, 1);
        Record(id + ".diameter_negative_outer",
            "отрицательный наружный диаметр (-10)",
            $"Update={negativeOuter.Attempt.Updated}, V={Volume(negativeOuter.State):0.###}, "
            + $"bodies={negativeOuter.State["bodies"]}, faces={negativeOuter.State["faces"]}, "
            + $"error={negativeOuter.Attempt.Error}",
            "MEASURED");
        var negativeInner = RunTwinSketchCase(editor => editor.ksLineSeg(0, 0, 100, 0, 1),
            edges => edges, 10, -2, 1);
        Record(id + ".diameter_negative_inner",
            "отрицательный внутренний диаметр (-2)",
            $"Update={negativeInner.Attempt.Updated}, V={Volume(negativeInner.State):0.###}, "
            + $"bodies={negativeInner.State["bodies"]}, faces={negativeInner.State["faces"]}, "
            + $"error={negativeInner.Attempt.Error}",
            "MEASURED");

        var self = RunTwinSketchCase(editor => editor.ksArcByAngle(0, 0, 50, 0, 90, 1, 1),
            edges => edges, 120, 0, 1);
        Record(id + ".arc_self_intersection",
            "радиус трубы больше радиуса дуги: дуга R50, наружный Ø120",
            $"Update={self.Attempt.Updated}, V={Volume(self.State):0.###}, bodies={self.State["bodies"]}, "
            + $"faces={self.State["faces"]}, paths=[{self.Paths}], error={self.Attempt.Error}",
            "MEASURED");
    }

    private string DeleteSketchDrawingObjects(ksEntity sketch)
    {
        var sketch7 = Transfer<ISketch>(sketch)
            ?? throw new InvalidOperationException("эскиз не перенесён в ISketch");
        var fragment = sketch7.BeginEdit()
            ?? throw new InvalidOperationException("ISketch.BeginEdit() → null");
        try
        {
            if (fragment is not IKompasDocument2D document2D)
            {
                return "фрагмент не отвечает IKompasDocument2D";
            }

            var views = document2D.ViewsAndLayersManager?.Views as IViews;
            if (views is null)
            {
                return "Views не получены";
            }

            var removed = 0;
            for (var viewIndex = 0; viewIndex < views.Count; viewIndex++)
            {
                if (views.get_View(viewIndex) is not IDrawingContainer container)
                {
                    continue;
                }

                var raw = container.get_Objects(new[] { (int)DrawingObjectTypeEnum.ksAllObj });
                foreach (var item in ArrayItems(raw))
                {
                    if (item is IDrawingObject drawing)
                    {
                        drawing.Delete();
                        removed++;
                    }
                }
            }

            return "удалено=" + removed;
        }
        finally
        {
            sketch7.EndEdit();
        }
    }

    private void PipeTwinEditScenario()
    {
        const string id = "pipe2";
        NewDocument(true, false);
        var part = _doc5?.GetPart(-1) as ksPart
            ?? throw new InvalidOperationException("GetPart(-1) → null");
        var sketch = MakeSketch(part, editor => editor.ksLineSeg(0, 0, 100, 0, 1));
        _doc5!.RebuildDocument();
        RefreshApi7();
        var pipes = TwinPipes();
        var created = RunTwinPipe(pipes, EdgeArray(SketchEdges7(sketch)), 10, 6, 1);
        _doc5.RebuildDocument();
        var pipe = pipes.get_PipeElement(0) as IPipeElementTwin ?? created.Pipe;
        if (pipe is null)
        {
            Record(id + ".edit_missing", "трубчатый элемент не создан для правки", "нет", "FAIL");
            return;
        }

        pipe.set_Diameter(12);
        var editedUpdate = pipe.Update();
        _doc5.RebuildDocument();
        System.Threading.Thread.Sleep(200);
        var editedState = State("после правки диаметра");
        var editedExpected = Math.PI / 4 * (144 - 36) * 100;
        Record(id + ".edit_diameter",
            "правка диаметра признака 10→12 с перечитыванием",
            $"Update={editedUpdate}, V={Volume(editedState):0.###}, expected={editedExpected:0.###}, "
            + $"D1={Format(SafeDouble(() => pipe.get_Diameter()))}, "
            + $"D2={Format(SafeDouble(() => pipe.get_Diameter2()))}, paths=[{PathLengths(pipe)}]",
            editedUpdate && Near(Volume(editedState), editedExpected, 1e-2)
            && Near(pipe.get_Diameter(), 12) ? "PASS" : "MEASURED", $"V={editedExpected:0.###}");

        var definition = sketch.GetDefinition() as ksSketchDefinition
            ?? throw new InvalidOperationException("ksSketchDefinition не получен");
        var beforeEdit = Volume(State("до правки опоры"));
        var deleted = DeleteSketchDrawingObjects(sketch);
        var editor2 = definition.BeginEdit() as ksDocument2D
            ?? throw new InvalidOperationException("BeginEdit() → не ksDocument2D");
        var replaced = editor2.ksLineSeg(0, 0, 150, 0, 1);
        definition.EndEdit();
        part.Update();
        _doc5.RebuildDocument();
        System.Threading.Thread.Sleep(200);
        var automatic = State("после правки эскиза без Update признака");
        var autoPipe = pipes.get_PipeElement(0) as IPipeElementTwin;
        var autoLength = autoPipe is null
            ? "нет"
            : Format(SafeDouble(() => autoPipe.GetPathLength(ksLengthUnitsEnum.ksLUnMM)));
        var afterUpdate = autoPipe is null ? false : autoPipe.Update();
        _doc5.RebuildDocument();
        System.Threading.Thread.Sleep(200);
        var after = State("после правки эскиза и Update признака");
        Record(id + ".edit_support",
            "правка эскиза траектории 100→150 мм и перестроение",
            $"delete={deleted}, newLine={replaced}, V до={beforeEdit:0.###}, "
            + $"без Update признака V={Volume(automatic):0.###}, path.mm={autoLength}, "
            + $"после Update={afterUpdate}, V={Volume(after):0.###}, "
            + $"path.mm={(autoPipe is null ? "нет" : Format(SafeDouble(() => autoPipe.GetPathLength(ksLengthUnitsEnum.ksLUnMM))))}",
            "MEASURED");
    }

    private void PipeTwinScenario()
    {
        const string id = "pipe2";
        PipeTwinTrajectoryScenario();
        PipeTwinOperationScenario();
        PipeTwinDiameterScenario();
        PipeTwinEditScenario();
        var expected = Math.PI / 4 * (10 * 10 - 6 * 6) * 100;

        NewDocument(true, false);
        var part = _doc5?.GetPart(-1) as ksPart
            ?? throw new InvalidOperationException("GetPart(-1) → null");
        var sketch = MakeSketch(part, editor => editor.ksLineSeg(0, 0, 100, 0, 1));
        _doc5!.RebuildDocument();
        RefreshApi7();
        var edges = SketchEdges7(sketch);
        var pipes = TwinPipes();
        var beforeCount = pipes.get_Count();
        var attempt = RunTwinPipe(pipes, EdgeArray(edges), 10, 6, 1);
        _doc5.RebuildDocument();
        System.Threading.Thread.Sleep(200);
        var state = State("труба через двойник: прямая");
        var afterCount = SafeInt(() => pipes.get_Count());
        Record(id + ".straight",
            "прямая 100 мм Ø10/Ø6 через двойник: новое тело, объём, диаметры, грани",
            $"edges={EdgeArray(edges).Length}, Add={attempt.Pipe is not null}, set={attempt.SetFlags}, "
            + $"Update={attempt.Updated}, pipes={beforeCount}→{afterCount}, bodies={state["bodies"]}, "
            + $"faces={state["faces"]}, V={Volume(state):0.###}, expected={expected:0.###}, "
            + $"path=[{PathLengths(attempt.Pipe!)}], circle_radii=[{CircleRadiiText()}], "
            + $"tree=[{TreeOperationRows()}]",
            attempt.Pipe is not null && attempt.Updated == true && Near(Volume(state), expected)
            && attempt.Pipe.get_Name().Length > 0 && Near(attempt.Pipe.get_Diameter(), 10)
            && Near(attempt.Pipe.get_Diameter2(), 6) && Near(attempt.Pipe.get_BuildingType(), 0)
            && attempt.Pipe.get_OperationResult() == ksOperationResultEnum.ksOperationNewBody
            ? "PASS" : "FAIL",
            $"V={expected:0.###}, 1 тело, 4 грани, path.mm=100");
        Record(id + ".tree",
            "дерево: тип признака трубчатого элемента после Add и Update",
            TreeOperationRows(), "MEASURED");

        var arcExpected = Math.PI / 4 * (10 * 10 - 6 * 6) * 25 * Math.PI;
        NewDocument(true, false);
        var arcPart = _doc5?.GetPart(-1) as ksPart
            ?? throw new InvalidOperationException("GetPart(-1) → null");
        var arcSketch = MakeSketch(arcPart, editor => editor.ksArcByAngle(0, 0, 50, 0, 90, 1, 1));
        _doc5!.RebuildDocument();
        RefreshApi7();
        var arcEdges = SketchEdges7(arcSketch);
        var arcAttempt = RunTwinPipe(TwinPipes(), EdgeArray(arcEdges), 10, 6, 1);
        _doc5.RebuildDocument();
        System.Threading.Thread.Sleep(200);
        var arcState = State("труба через двойник: дуга");
        var arcFirst = EdgeArray(arcEdges).FirstOrDefault() as IEdge;
        var arcCurve = arcFirst?.MathCurve as IMathCurve3D;
        Record(id + ".arc_curve",
            "ребро дуги через IEdge.MathCurve: радиус читается",
            $"edge={(arcFirst is null ? "нет" : "IEdge")}, curve={(arcCurve is null ? "нет" : "IMathCurve3D")}, "
            + $"radius={(arcCurve is null ? "нет" : Format(SafeDouble(() => arcCurve.Radius)))}",
            "MEASURED");
        Record(id + ".arc",
            "дуга R50 90° (длина 25π) Ø10/Ø6 через двойник",
            $"edges={EdgeArray(arcEdges).Length}, Update={arcAttempt.Updated}, bodies={arcState["bodies"]}, "
            + $"faces={arcState["faces"]}, V={Volume(arcState):0.###}, expected={arcExpected:0.###}, "
            + $"path=[{(arcAttempt.Pipe is null ? "нет" : PathLengths(arcAttempt.Pipe))}], "
            + $"circle_radii=[{CircleRadiiText()}]",
            arcAttempt.Pipe is not null && arcAttempt.Updated == true
            && Near(Volume(arcState), arcExpected) ? "PASS" : "FAIL",
            $"V={arcExpected:0.###}, path.mm={50 * Math.PI / 2:0.###}");
    }
}
