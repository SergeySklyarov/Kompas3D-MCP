using System.Diagnostics;
using System.Globalization;
using Kompas6API5;
using Kompas6Constants;
using Kompas6Constants3D;
using KompasAPI7;

namespace KompasMcp.Api7Probe;

/// <summary>Probe PM — HOW an auxiliary plane was built, asked of the object's NATIVE type instead of the
/// set of interfaces it happens to answer.</summary>
/// <remarks>WHY. An acceptance on the second installed version read an OFFSET plane as an ANGLED one while
/// its native type still read <c>o3d_planeOffset</c>: the read decided by the ORDER of QI checks. What the
/// fix rests on is measured here - the native <c>ksObj3dTypeEnum</c> value of a plane built each way, the
/// interfaces it answers, and whether the member of its own interface APPLIES (controls PM.4/PM.5 write and
/// re-read the geometry). LIMIT: only the two build ways the request vocabulary names; other plane types
/// keep <c>mode=null</c> in the product. History: docs/decisions/adapter-api7.md#plane-mode</remarks>
internal sealed class PlaneModeProbe
{
    /// <summary>The API5→API7 transfer mode from the vendor enum, not a literal: a wrong transfer mode does
    /// not error but yields an object that reads and represents something else.</summary>
    private const int DualTransfer = (int)ksAPITypeEnum.ksAPI7Dual;

    private const double OffsetMm = 20d;
    private const double AngleDeg = 30d;
    private const double EditedOffsetMm = 45d;
    private const double EditedAngleDeg = 15d;

    private readonly ProbeReport _report;
    private readonly Options _options;
    private readonly HashSet<int> _pidsBefore = new();

    private KompasObject _app = null!;

    public PlaneModeProbe(ProbeReport report, Options options)
    {
        _report = report;
        _options = options;
    }

    public static void Flush(ProbeReport report, Options options) =>
        report.Flush(
            Path.Combine(options.ReportDir, "plane-mode.json"),
            Path.Combine(options.ReportDir, "plane-mode.md"));

    public void Run()
    {
        foreach (var process in Process.GetProcessesByName("KOMPAS"))
        {
            _pidsBefore.Add(process.Id);
            process.Dispose();
        }

        var session = _report.Begin("PM.0", "Свой невидимый сеанс КОМПАС",
            "Какую версию обслуживает COM-регистрация и поднимается ли сеанс?");
        try
        {
            _app = (KompasObject)Activator.CreateInstance(Type.GetTypeFromProgID("KOMPAS.Application.5")!)!;
            _app.Visible = false;
            session.Observe("Версия по паспорту среды (шаг A7.0): "
                + Api5.Raw(_report.Environment.GetValueOrDefault("kompas_product_version"))
                + ", сервер " + Api5.Raw(_report.Environment.GetValueOrDefault("local_server_path")));
            session.Pass("сеанс поднят");
        }
        catch (Exception ex)
        {
            session.Fail("сеанс не поднялся: " + HResult.Describe(ex));
            return;
        }

        try
        {
            Measure();
        }
        catch (Exception ex)
        {
            var crash = _report.Begin("PM.E", "Необработанное исключение пробы", null);
            crash.Fail("шаг бросил " + HResult.Describe(ex));
            crash.Errors.Add(ex.ToString());
        }
        finally
        {
            try
            {
                _app.Quit();
            }
            catch (Exception)
            {
                // Teardown is not the subject of the measurement.
            }
        }
    }

    private void Measure()
    {
        var setup = _report.Begin("PM.1", "Деталь и опоры: стандартная плоскость XOY, ось по двум точкам",
            "Удаётся ли получить опоры документированными маршрутами?");
        if (_app.Document3D() is not ksDocument3D doc || !doc.Create(false, false))
        {
            setup.Fail("документ-деталь не создан");
            return;
        }

        try
        {
            if (doc.GetPart(-1) is not ksPart part)
            {
                setup.Fail("GetPart(-1) не дал верхний компонент");
                return;
            }

            if (_app.TransferInterface(doc, DualTransfer, 0) is not IKompasDocument3D document7
                || document7.TopPart is not IModelContainer model)
            {
                setup.Fail("документ не переносится в API7 как IModelContainer");
                return;
            }

            if (model is not IAuxiliaryGeomContainer auxiliary || auxiliary.Planes3D is not { } planes)
            {
                setup.Fail("перенесённая деталь не отвечает IAuxiliaryGeomContainer / Planes3D");
                return;
            }

            if (part.GetDefaultEntity(Api5.PlaneXoy) is not ksEntity xoyEntity
                || _app.TransferInterface(xoyEntity, DualTransfer, 0) is not IModelObject xoy)
            {
                setup.Fail("стандартная плоскость XOY не перенесена в API7");
                return;
            }

            var axis = AxisThroughTwoPoints(auxiliary, model, setup);
            setup.Pass("деталь и опоры получены");

            var offset = CreateOffsetPlane(planes, xoy, setup);
            var angle = axis is null ? null : CreateAnglePlane(planes, xoy, axis, setup);
            if (offset is null)
            {
                return;
            }

            Describe("PM.2", "Плоскость со СМЕЩЕНИЕМ: нативный тип и отвечающие интерфейсы", offset,
                "Что говорит о способе построения нативный тип и какие интерфейсы отвечают на QI?");
            if (angle is not null)
            {
                Describe("PM.3", "Плоскость ПОД УГЛОМ: нативный тип и отвечающие интерфейсы", angle,
                    "Отвечает ли наклонная плоскость интерфейсу смещения, и читается ли её угол?");
            }

            ControlOffset(offset, model, doc);
            if (angle is not null)
            {
                ControlAngle(angle, model, doc);
            }
        }
        finally
        {
            try
            {
                doc.close();
            }
            catch (Exception)
            {
                // Closing the throwaway document is not part of the measurement.
            }
        }
    }

    private IAxis3D? AxisThroughTwoPoints(
        IAuxiliaryGeomContainer auxiliary, IModelContainer model, ProbeStep step)
    {
        try
        {
            if (auxiliary.Axes3D is not { } axes)
            {
                step.Observe("IAxes3D недоступен — наклонная плоскость останется без базовой прямой");
                return null;
            }

            if (model.Points3D is not { } points
                || points.Add() is not IPoint3D p1 || points.Add() is not IPoint3D p2)
            {
                step.Observe("точки оси не созданы — наклонная плоскость останется без базовой прямой");
                return null;
            }

            p1.X = 0d;
            p1.Y = 0d;
            p1.Z = 0d;
            p1.Update();
            p2.X = 100d;
            p2.Y = 0d;
            p2.Z = 0d;
            p2.Update();

            if (axes.Add(ksObj3dTypeEnum.o3d_axis2Points) is not IAxis3D created
                || created is not IAxis3DBy2Points by2)
            {
                step.Observe("ось по двум точкам не создана");
                return null;
            }

            by2.Point1 = p1;
            by2.Point2 = p2;
            var updated = created.Update();
            step.Observe("ось по двум точкам: Update()=" + updated);
            return updated ? created : null;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException)
        {
            step.Observe("ось по двум точкам бросила " + HResult.Describe(ex));
            return null;
        }
    }

    private IPlane3D? CreateOffsetPlane(IPlanes3D planes, IModelObject xoy, ProbeStep step)
    {
        try
        {
            if (planes.Add(ksObj3dTypeEnum.o3d_planeOffset) is not IPlane3D plane
                || plane is not IPlane3DByOffset byOffset)
            {
                step.Observe("смещённая плоскость не создана или не отвечает IPlane3DByOffset");
                return null;
            }

            byOffset.BasePlane = xoy;
            byOffset.Offset = OffsetMm;
            byOffset.Direction = true;
            var updated = plane.Update();
            step.Observe($"смещённая плоскость: Offset={Api5.Num(OffsetMm)}, Update()={updated}");
            return updated ? plane : null;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException)
        {
            step.Observe("создание смещённой плоскости бросило " + HResult.Describe(ex));
            return null;
        }
    }

    private IPlane3D? CreateAnglePlane(IPlanes3D planes, IModelObject xoy, IAxis3D axis, ProbeStep step)
    {
        try
        {
            if (planes.Add(ksObj3dTypeEnum.o3d_planeAngle) is not IPlane3D plane
                || plane is not IPlane3DByAngle byAngle)
            {
                step.Observe("наклонная плоскость не создана или не отвечает IPlane3DByAngle");
                return null;
            }

            byAngle.BasePlane = xoy;
            byAngle.BaseLine = axis;
            byAngle.Angle = AngleDeg;
            byAngle.Direction = true;
            var updated = plane.Update();
            step.Observe($"наклонная плоскость: Angle={Api5.Num(AngleDeg)}, Update()={updated}");
            return updated ? plane : null;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException)
        {
            step.Observe("создание наклонной плоскости бросило " + HResult.Describe(ex));
            return null;
        }
    }

    /// <summary>The measurement itself: the native type plus every interface that answers, with the values
    /// each of them reports. Values are read through BOTH interfaces on purpose — a member that answers on a
    /// foreign plane is exactly what made the QI order decide the answer.</summary>
    private void Describe(string id, string title, IPlane3D plane, string question)
    {
        var step = _report.Begin(id, title, question);
        var type = SafeI(() => (int)plane.ModelObjectType);
        var typeName = SafeS(() => plane.ModelObjectType.ToString());
        step.Data["model_object_type"] = type;
        step.Data["model_object_type_name"] = typeName;
        step.Observe($"ModelObjectType = {Api5.Raw(type)}, «{Api5.Raw(typeName)}» (14 = o3d_planeOffset, "
            + "15 = o3d_planeAngle по obj3dtype.html)");

        var asOffset = plane as IPlane3DByOffset;
        var asAngle = plane as IPlane3DByAngle;
        step.Data["answers_by_offset"] = asOffset is not null;
        step.Data["answers_by_angle"] = asAngle is not null;
        step.Observe("QI(IPlane3DByOffset): " + (asOffset is null ? "не отвечает" : "отвечает")
            + "; QI(IPlane3DByAngle): " + (asAngle is null ? "не отвечает" : "отвечает"));

        if (asOffset is not null)
        {
            var offset = SafeD(() => asOffset.Offset);
            var direction = SafeB(() => asOffset.Direction);
            var baseName = SafeS(() => asOffset.BasePlane?.Name);
            step.Data["by_offset_offset_mm"] = offset;
            step.Observe($"  через IPlane3DByOffset: Offset={Api5.Raw(offset)}, Direction={Api5.Raw(direction)}, "
                + $"BasePlane=«{Api5.Raw(baseName)}»");
        }

        if (asAngle is not null)
        {
            var angle = SafeD(() => asAngle.Angle);
            var direction = SafeB(() => asAngle.Direction);
            var lineName = SafeS(() => asAngle.BaseLine?.Name);
            step.Data["by_angle_angle_deg"] = angle;
            step.Observe($"  через IPlane3DByAngle: Angle={Api5.Raw(angle)}, Direction={Api5.Raw(direction)}, "
                + $"BaseLine=«{Api5.Raw(lineName)}»");
        }

        var origin = Origin(plane);
        step.Data["origin_mm"] = origin;
        step.Observe("точка поверхности: " + Point(origin));

        if (type is null)
        {
            step.Unknown("нативный тип не прочитан — способ построения этим маршрутом не устанавливается");
            return;
        }

        var expected = type == 14 ? "IPlane3DByOffset" : type == 15 ? "IPlane3DByAngle" : "<вне словаря>";
        step.Pass($"нативный тип {type} «{typeName}»; интерфейс своего типа: {expected}; "
            + $"всего отвечают: {(asOffset is null ? "" : "ByOffset ")}{(asAngle is null ? "" : "ByAngle")}".TrimEnd());
    }

    /// <summary>CONTROL: the offset written through <c>IPlane3DByOffset.Offset</c> must MOVE the plane. Without
    /// it "the offset plane answers IPlane3DByOffset" would be a statement about QI, not about the editing
    /// route the acceptance exercises.</summary>
    private void ControlOffset(IPlane3D plane, IModelContainer model, ksDocument3D doc)
    {
        var step = _report.Begin("PM.4", "Контроль: правка смещения через IPlane3DByOffset.Offset",
            $"Меняет ли запись Offset={Api5.Num(EditedOffsetMm)} положение плоскости?");
        var before = Origin(plane);
        step.Observe("до правки: " + Point(before));
        try
        {
            if (plane is not IPlane3DByOffset byOffset)
            {
                step.Fail("плоскость не отвечает IPlane3DByOffset — правка смещения недоступна");
                return;
            }

            byOffset.Offset = EditedOffsetMm;
            var updated = plane.Update();
            Rebuild(model, doc);
            var after = Origin(plane);
            var readBack = SafeD(() => byOffset.Offset);
            var moved = before is { Length: 3 } b && after is { Length: 3 } a
                && Math.Abs(Math.Abs(a[2] - b[2]) - (EditedOffsetMm - OffsetMm)) < 0.01;
            step.Data["offset_before_mm"] = OffsetMm;
            step.Data["offset_requested_mm"] = EditedOffsetMm;
            step.Data["offset_read_back_mm"] = readBack;
            step.Data["origin_after_mm"] = after;
            step.Data["geometry_moved"] = moved;
            step.Observe($"Update()={updated}, Offset прочитан {Api5.Raw(readBack)}, после правки: {Point(after)}");
            if (updated && moved && readBack is { } value && Math.Abs(value - EditedOffsetMm) < 1e-9)
            {
                step.Pass("правка смещения применена: значение прочитано обратно, поверхность сдвинулась");
            }
            else
            {
                step.Fail("Update()/значение/геометрия не подтвердили правку смещения");
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException)
        {
            step.Fail("правка смещения бросила " + HResult.Describe(ex));
        }
    }

    /// <summary>CONTROL for the tilted plane: the angle written through <c>IPlane3DByAngle.Angle</c> must be
    /// read back, so "the angled plane is described by ByAngle" is a measured statement, not a QI one.</summary>
    private void ControlAngle(IPlane3D plane, IModelContainer model, ksDocument3D doc)
    {
        var step = _report.Begin("PM.5", "Контроль: правка угла через IPlane3DByAngle.Angle",
            $"Читается ли обратно запись Angle={Api5.Num(EditedAngleDeg)}?");
        try
        {
            if (plane is not IPlane3DByAngle byAngle)
            {
                step.Fail("плоскость не отвечает IPlane3DByAngle — правка угла недоступна");
                return;
            }

            byAngle.Angle = EditedAngleDeg;
            var updated = plane.Update();
            Rebuild(model, doc);
            var readBack = SafeD(() => byAngle.Angle);
            step.Data["angle_requested_deg"] = EditedAngleDeg;
            step.Data["angle_read_back_deg"] = readBack;
            step.Observe($"Update()={updated}, Angle прочитан {Api5.Raw(readBack)}");
            if (updated && readBack is { } value && Math.Abs(value - EditedAngleDeg) < 1e-9)
            {
                step.Pass("правка угла применена и прочитана обратно");
            }
            else
            {
                step.Fail("правка угла не подтверждена повторным чтением");
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException)
        {
            step.Fail("правка угла бросила " + HResult.Describe(ex));
        }
    }

    private void Rebuild(IModelContainer model, ksDocument3D doc)
    {
        if (model is IPart7 part7)
        {
            part7.RebuildModel(true);
        }

        doc.RebuildDocument();
    }

    /// <summary>The plane's surface point, read at the START of the parametric domain — the same route the
    /// product uses, so the control measures the geometry a client would see.</summary>
    private static double[]? Origin(IPlane3D plane)
    {
        try
        {
            if (plane.Surface is not IMathSurface3D surface)
            {
                return null;
            }

            return surface.GetPoint(surface.ParamUMin, surface.ParamVMin, out var x, out var y, out var z)
                ? [x, y, z]
                : null;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException)
        {
            return null;
        }
    }

    private static string Point(double[]? value) =>
        value is { Length: 3 }
            ? "(" + string.Join(", ", value.Select(v => v.ToString("0.###", CultureInfo.InvariantCulture))) + ")"
            : "<не прочитана>";

    private static T? Safe<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException)
        {
            return default;
        }
    }

    private static int? SafeI(Func<int> read) => Safe(read);

    private static double? SafeD(Func<double> read) => Safe(read);

    private static bool? SafeB(Func<bool> read) => Safe(read);

    private static string? SafeS(Func<string?> read) => Safe(read);
}
