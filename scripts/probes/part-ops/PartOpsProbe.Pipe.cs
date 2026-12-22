using System.Globalization;
using System.Runtime.InteropServices;
using Kompas6API5;
using Kompas6Constants;
using Kompas6Constants3D;
using KompasAPI7;

namespace PartOpsProbe;

/// <summary>Pipe element scenario. The installed interop does not declare IPipeElement, so this
/// isolated probe reaches the documented live member through IDispatch.</summary>
internal sealed partial class PartOpsProbe
{
    private const double PipeOuterDiameter = 10;
    private const double PipeInnerDiameter = 6;
    private const double PipeLineLength = 100;
    private const double PipeArcRadius = 50;
    private bool _lastTrajectorySet;

    private object? SketchEdges(ksEntity sketch) =>
        Transfer<ISketch>(sketch)?.get_Edges(ksSketchEdgesTypeEnum.ksSketchEdgesFromCurves2D);

    private static object? LateGet(object target, string member)
    {
        try
        {
            return Late.Get(target, member);
        }
        catch (COMException)
        {
            return null;
        }
    }

    private static object? LateGetIndexed(object target, string member, int index)
    {
        try
        {
            return Late.GetWithArgs(target, member, index);
        }
        catch (COMException)
        {
            return null;
        }
    }

    private static object? LatePipeElement(object pipes, int index)
    {
        return LateGetIndexed(pipes, "PipeElement", index)
               ?? LateCall(pipes, "PipeElement", index)
               ?? LateGetIndexed(pipes, "Item", index)
               ?? LateCall(pipes, "Item", index)
               ?? LateGetIndexed(pipes, "PipeElement", index + 1)
               ?? LateCall(pipes, "PipeElement", index + 1);
    }

    private static bool LateSet(object target, string member, object? value)
    {
        try
        {
            Late.Set(target, member, value);
            return true;
        }
        catch (COMException)
        {
            return false;
        }
    }

    private static object? LateCall(object target, string member, params object?[] arguments)
    {
        try
        {
            return Late.Call(target, member, arguments);
        }
        catch (COMException)
        {
            return null;
        }
    }

    private static double LateDouble(object target, string member)
    {
        var value = LateGet(target, member);
        return value is null ? double.NaN : Convert.ToDouble(value, CultureInfo.InvariantCulture);
    }

    private static int LateInt(object target, string member)
    {
        var value = LateGet(target, member);
        return value is null ? -1 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    private static bool LateBool(object target, string member)
    {
        var value = LateCall(target, member);
        return value is not null && Convert.ToBoolean(value, CultureInfo.InvariantCulture);
    }

    private void PipeRebuild()
    {
        _doc5?.RebuildDocument();
        System.Threading.Thread.Sleep(600);
        _doc5?.RebuildDocument();
        System.Threading.Thread.Sleep(200);
    }

    private object? NewPipe(IPart7 top, object? trajectory)
    {
        var container = top as IModelContainer ?? (object)top;
        var pipes = LateGet(container, "PipeElements");
        if (pipes is null)
        {
            return null;
        }

        var pipe = LateCall(pipes, "Add");
        if (pipe is null)
        {
            return null;
        }

        var single = trajectory is Array array && array.Length == 1 ? array.GetValue(0) : trajectory;
        _lastTrajectorySet = LateSet(pipe, "Trajectory", single);
        return pipe;
    }

    private static double PipeVolume(double length, double outerDiameter, double innerDiameter)
    {
        var area = Math.PI / 4 * (outerDiameter * outerDiameter - innerDiameter * innerDiameter);
        return area * length;
    }

    private void PipeScenario()
    {
        const string id = "pipe";
        var linePath = Path.Combine(_work, "pipe-line.m3d");

        // Straight trajectory, two diameters.
        NewDocument(true, false);
        var part = _doc5?.GetPart(-1) as ksPart
            ?? throw new InvalidOperationException("GetPart(-1) → null");
        var lineSketch = MakeSketch(part, editor => editor.ksLineSeg(0, 0, PipeLineLength, 0, 1));
        _doc5!.RebuildDocument();
        var top = RefreshApi7();
        var lineEdges = SketchEdges(lineSketch);
        Record(id + ".edges", "эскиз-линия отдаёт рёбра через ISketch.Edges",
            $"edges={ArrayItems(lineEdges).Count}, types={string.Join(",", ArrayItems(lineEdges).Select(e => e.GetType().Name).Distinct())}",
            ArrayItems(lineEdges).Count >= 1 ? "PASS" : "FAIL", "не менее одного ребра");

        var pipe = NewPipe(top, lineEdges);
        Record(id + ".add", "IModelContainer.PipeElements.Add() через IDispatch даёт IPipeElement",
            pipe is null ? "null" : pipe.GetType().Name, pipe is null ? "FAIL" : "PASS");
        if (pipe is null)
        {
            Record(id + ".unavailable", "живой член PipeElements недоступен", "маршрут не подтверждён", "FAIL");
            return;
        }

        var setD1 = LateSet(pipe, "Diameter", PipeOuterDiameter);
        var setD2 = LateSet(pipe, "Diameter2", PipeInnerDiameter);
        var setBuilding = LateSet(pipe, "BuildingType", 0);
        var setResult = LateSet(pipe, "OperationResult", 1);
        var updated = LateBool(pipe, "Update");
        PipeRebuild();
        var straight = State(id + ": прямая траектория");
        var expected = PipeVolume(PipeLineLength, PipeOuterDiameter, PipeInnerDiameter);
        Record(id + ".straight_create", "прямая траектория 100 мм, наружный Ø10, внутренний Ø6: новое тело",
            $"traj={_lastTrajectorySet}, set={setD1}/{setD2}/{setBuilding}/{setResult}, Update={updated}, " +
            $"bodies={straight["bodies"]}, faces={straight["faces"]}, V={Volume(straight):0.###}, " +
            $"D1={LateDouble(pipe, "Diameter"):0.###}, D2={LateDouble(pipe, "Diameter2"):0.###}, " +
            $"building={LateInt(pipe, "BuildingType")}, result={LateInt(pipe, "OperationResult")}",
            updated && Near(Volume(straight), expected) && Near(LateDouble(pipe, "Diameter"), PipeOuterDiameter)
            && Near(LateDouble(pipe, "Diameter2"), PipeInnerDiameter)
            && LateInt(pipe, "BuildingType") == 0 && LateInt(pipe, "OperationResult") == 1 ? "PASS" : "FAIL",
            $"V={expected:0.###}, count=1 тело");

        var pathValue = LateCall(pipe, "GetPathLength", 1);
        Record(id + ".path_length", "GetPathLength(1) через позднее связывание",
            pathValue is null ? "null" : $"{pathValue.GetType().Name}={pathValue}",
            "MEASURED", "TLB описывает double, позднее связывание вернуло не число");

        var topNow = _doc7?.TopPart as IPart7 ?? top;
        var pipesNow = LateGet(topNow as IModelContainer ?? (object)topNow, "PipeElements");
        var pipeEdit = pipesNow is null ? pipe : LatePipeElement(pipesNow, 0) ?? pipe;
        LateSet(pipeEdit, "Diameter", 12.0);
        var edited = LateBool(pipeEdit, "Update");
        PipeRebuild();
        var afterEdit = State(id + ": после правки диаметра");
        var expectedEdited = PipeVolume(PipeLineLength, 12, PipeInnerDiameter);
        Record(id + ".edit", "правка того же IPipeElement: наружный диаметр 10→12",
            $"Update={edited}, bodies={afterEdit["bodies"]}, faces={afterEdit["faces"]}, V={Volume(afterEdit):0.###}, " +
            $"D1={LateDouble(pipeEdit, "Diameter"):0.###}",
            edited && Near(Volume(afterEdit), expectedEdited) && Near(LateDouble(pipeEdit, "Diameter"), 12) ? "PASS" : "FAIL",
            $"V={expectedEdited:0.###}");

        var saved = _doc5.SaveAs(linePath);
        System.Threading.Thread.Sleep(500);
        Record(id + ".save", "SaveAs детали с трубчатым элементом", $"{saved}", saved ? "PASS" : "FAIL", "true");
        CloseCurrent();
        if (Reopen(linePath))
        {
            var top2 = _doc7?.TopPart as IPart7;
            var pipes2 = top2 is null ? null : LateGet(top2 as IModelContainer ?? (object)top2, "PipeElements");
            var count2 = pipes2 is null ? -1 : LateInt(pipes2, "Count");
            var pipe2 = pipes2 is null ? null : LatePipeElement(pipes2, 0);
            var reopened = State(id + ": после повторного открытия");
            Record(id + ".reopen", "трубчатый элемент сохраняется после повторного открытия",
                $"count={count2}, D1={(pipe2 is null ? "null" : LateDouble(pipe2, "Diameter").ToString("0.###", CultureInfo.InvariantCulture))}, " +
                $"D2={(pipe2 is null ? "null" : LateDouble(pipe2, "Diameter2").ToString("0.###", CultureInfo.InvariantCulture))}, " +
                $"V={Volume(reopened):0.###}",
                count2 == 1 && pipe2 is not null && Near(Volume(reopened), expectedEdited)
                && Near(LateDouble(pipe2, "Diameter"), 12) && Near(LateDouble(pipe2, "Diameter2"), PipeInnerDiameter) ? "PASS" : "FAIL",
                $"V={expectedEdited:0.###}");
        }
        else
        {
            Record(id + ".reopen", "повторное открытие", "не открылась", "FAIL");
        }

        // Arc trajectory, two diameters.
        NewDocument(true, false);
        var arcPart = _doc5?.GetPart(-1) as ksPart
            ?? throw new InvalidOperationException("GetPart(-1) → null");
        var arcSketch = MakeSketch(arcPart,
            editor => editor.ksArcByAngle(0, 0, PipeArcRadius, 0, 90, 1, 1));
        _doc5!.RebuildDocument();
        var arcTop = RefreshApi7();
        var arcEdges = SketchEdges(arcSketch);
        var arcPipe = NewPipe(arcTop, arcEdges);
        if (arcPipe is null)
        {
            Record(id + ".arc_create", "дуговая траектория: трубчатый элемент создан", "не создан", "FAIL");
            return;
        }

        LateSet(arcPipe, "Diameter", PipeOuterDiameter);
        LateSet(arcPipe, "Diameter2", PipeInnerDiameter);
        LateSet(arcPipe, "BuildingType", 0);
        LateSet(arcPipe, "OperationResult", 1);
        var arcUpdated = LateBool(arcPipe, "Update");
        PipeRebuild();
        var arcState = State(id + ": дуговая траектория");
        var arcLength = PipeArcRadius * Math.PI / 2;
        var arcExpected = PipeVolume(arcLength, PipeOuterDiameter, PipeInnerDiameter);
        Record(id + ".arc_create", "дуга R50, 90° (длина 25π): наружный Ø10, внутренний Ø6",
            $"Update={arcUpdated}, bodies={arcState["bodies"]}, V={Volume(arcState):0.###}, expected={arcExpected:0.###}",
            arcUpdated && Near(Volume(arcState), arcExpected) ? "PASS" : "FAIL",
            $"V={arcExpected:0.###}");

        // Cut mode: a solid pipe through a box centred on XOY.
        NewDocument(true, false);
        var cutPart = _doc5?.GetPart(-1) as ksPart
            ?? throw new InvalidOperationException("GetPart(-1) → null");
        var plateSketch = MakeSketch(cutPart, editor => Rectangle(editor, -50, -30, 50, 30));
        var plateFeature = cutPart.NewEntity(BossExtrusionType) as ksEntity
            ?? throw new InvalidOperationException("NewEntity(o3d_bossExtrusion) → null");
        var plateDefinition = plateFeature.GetDefinition() as ksBossExtrusionDefinition
            ?? throw new InvalidOperationException("ksBossExtrusionDefinition не получен");
        plateDefinition.SetSketch(plateSketch);
        plateDefinition.directionType = 3;
        plateDefinition.SetSideParam(true, 0, 40, 0, false);
        plateFeature.Create();
        var cutSketch = MakeSketch(cutPart, editor => editor.ksLineSeg(-80, 0, 80, 0, 1));
        cutPart.Update();
        _doc5!.RebuildDocument();
        var boxBefore = State(id + ": тело до выреза трубчатым элементом");
        Record(id + ".cut_fixture", "брусок 100x60x40 центрирован по XOY",
            $"V={Volume(boxBefore):0.###}, gabarit={GabText(Gabarit(boxBefore))}",
            Near(Volume(boxBefore), 240000) ? "PASS" : "FAIL", "240000");

        var cutTop = RefreshApi7();
        var cutEdges = SketchEdges(cutSketch);
        var cutPipe = NewPipe(cutTop, cutEdges);
        if (cutPipe is null)
        {
            Record(id + ".cut_create", "режим выреза: трубчатый элемент создан", "не создан", "FAIL");
            return;
        }

        LateSet(cutPipe, "Diameter", PipeOuterDiameter);
        LateSet(cutPipe, "Diameter2", 0);
        LateSet(cutPipe, "BuildingType", 0);
        LateSet(cutPipe, "OperationResult", 2);
        var cutUpdated = LateBool(cutPipe, "Update");
        PipeRebuild();
        var boxAfter = State(id + ": после выреза");
        var cutExpected = 240000 - PipeVolume(100, PipeOuterDiameter, 0);
        Record(id + ".cut_create", "OperationResult=2: сплошная труба Ø10 вырезает материал из бруска",
            $"Update={cutUpdated}, result={LateInt(cutPipe, "OperationResult")}, bodies={boxAfter["bodies"]}, " +
            $"V={Volume(boxAfter):0.###}, removed={Volume(boxBefore) - Volume(boxAfter):0.###}",
            cutUpdated && LateInt(cutPipe, "OperationResult") == 2
            && Near(Volume(boxAfter), cutExpected) ? "PASS" : "FAIL",
            $"V={cutExpected:0.###}");

        // Negative: negative diameter.
        NewDocument(true, false);
        var badPart = _doc5?.GetPart(-1) as ksPart
            ?? throw new InvalidOperationException("GetPart(-1) → null");
        var badSketch = MakeSketch(badPart, editor => editor.ksLineSeg(0, 0, PipeLineLength, 0, 1));
        _doc5!.RebuildDocument();
        var badTop = RefreshApi7();
        var badPipe = NewPipe(badTop, SketchEdges(badSketch));
        if (badPipe is null)
        {
            Record(id + ".negative", "трубчатый элемент для негодного входа создан", "не создан", "FAIL");
            return;
        }

        LateSet(badPipe, "Diameter", -5.0);
        LateSet(badPipe, "Diameter2", 0);
        LateSet(badPipe, "BuildingType", 0);
        LateSet(badPipe, "OperationResult", 1);
        var badUpdated = LateBool(badPipe, "Update");
        PipeRebuild();
        var badState = State(id + ": после негодного входа");
        Record(id + ".negative", "отрицательный наружный диаметр: материала нет (Update=True)",
            $"Update={badUpdated}, bodies={badState["bodies"]}, V={Volume(badState):0.###}",
            !badUpdated || Volume(badState) < 1e-6 ? "PASS" : "FAIL");
    }
}
