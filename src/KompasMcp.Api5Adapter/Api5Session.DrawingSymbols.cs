using System.Globalization;
using System.Runtime.InteropServices;
using Kompas6Constants;
using KompasAPI7;
using KompasMcp.Api5Adapter.Com;
using KompasMcp.Contracts;
using KompasMcp.Domain.References;

namespace KompasMcp.Api5Adapter;

/// <summary>Drawing designations: roughness, datum and form/location tolerance symbols.</summary>
/// <remarks>DOC: <c>isymbols2dcontainer_props.html</c> names the three collections;
/// <c>iroughs_add.html</c>, <c>ibases_add.html</c>, <c>itolerances_add.html</c> create the objects;
/// <c>irough_props.html</c>, <c>ibase_props.html</c>, <c>itolerance_props.html</c> and their extra
/// interfaces publish the writable fields. INVARIANT: every answer is re-read from the created object.
/// History: docs/decisions/drawings.md#drawing-symbols</remarks>
public sealed partial class Api5Session
{
    public AddDrawingSymbolResult AddDrawingSymbol(AddDrawingSymbolCommand command)
    {
        var document = RequireDrawing(command.DocumentId, command.ExpectedRevision);
        var view = ResolveView(document, command.ViewRef);
        try
        {
            return AddDrawingSymbolCore(document, command, view);
        }
        finally
        {
            ComApartment.Release(view);
        }
    }

    private AddDrawingSymbolResult AddDrawingSymbolCore(
        DocumentEntry document, AddDrawingSymbolCommand command, IView view)
    {
        if (command.Position is not { Count: >= 2 })
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Положение обозначения (position) задаётся двумя координатами в миллиметрах вида.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["position"] = command.Position });
        }

        var kind = command.Kind.Trim().ToLowerInvariant();
        var contract = view as ISymbols2DContainer
            ?? throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Вид не отдал ISymbols2DContainer: контейнер обозначений недостижим.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["view_ref"] = command.ViewRef });

        return kind switch
        {
            "roughness" => AddRoughness(document, command, contract),
            "base" => AddDatum(document, command, contract),
            "tolerance" => AddTolerance(document, command, contract),
            _ => throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Вид обозначения '{command.Kind}' не документирован: опубликованы roughness, base, tolerance.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["kind"] = command.Kind,
                    ["supported_kinds"] = new[] { "roughness", "base", "tolerance" },
                }),
        };
    }

    private AddDrawingSymbolResult AddRoughness(
        DocumentEntry document, AddDrawingSymbolCommand command, ISymbols2DContainer contract)
    {
        if (command.AngleDeg is not null)
        {
            // DOC: irough_angle.html (v25) publishes Angle; the v24 interop declares no Angle on
            // IRough (measured by reflection), so the request is refused before creating an object.
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Угол значка шероховатости (IRough.Angle) не объявлен в поставляемом v24 interop: "
                + "наклон значка не задаётся этим инструментом.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["field"] = "angle_deg" });
        }

        if (command.Sign is int requestedSign && requestedSign is < 0 or > 2)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Тип значка шероховатости {requestedSign} вне ksRoughSignEnum: 0, 1 или 2.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["sign"] = requestedSign });
        }

        var collection = contract.Roughs
            ?? throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Вид не отдал коллекцию Roughs: обозначение шероховатости не создать.",
                RetryPolicy.Never);
        var rough = collection.Add() as IRough
            ?? throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "IRoughs.Add() не вернул IRough.",
                RetryPolicy.SameOperationId);
        try
        {
            var branch = command.BranchPoint is { Count: >= 2 }
                ? new[] { command.BranchPoint[0], command.BranchPoint[1] }
                : new[] { command.Position[0], command.Position[1] };
            rough.BranchX0 = branch[0];
            rough.BranchY0 = branch[1];
            rough.ShelfX = command.Position[0];
            rough.ShelfY = command.Position[1];

            if (rough is IRoughParams parameters)
            {
                if (command.Sign is int sign)
                {
                    parameters.SignType = (ksRoughSignEnum)sign;
                }

                if (command.Text is not null)
                {
                    if (parameters.RoughParamText is not IText text)
                    {
                        throw new KompasContractException(
                            ErrorCodes.CapabilityUnavailable,
                            "IRoughParams.RoughParamText не отдал IText: текст шероховатости не записать.",
                            RetryPolicy.Never);
                    }

                    text.Str = command.Text;
                }

                if (command.LeaderLength is double length)
                {
                    parameters.LeaderLength = length;
                }

                if (command.LeaderAngleDeg is double leaderAngle)
                {
                    parameters.LeaderAngle = leaderAngle;
                }
            }

            ConfirmUpdate(rough.Update(), "roughness");
            BumpRevision(document, "drawing.add_symbol");
            var readText = rough is IRoughParams readParams
                && readParams.RoughParamText is IText readTextObject
                ? SafeString(() => readTextObject.Str)
                : null;
            var readSign = rough is IRoughParams readSignParams
                ? SafeInt(() => (int)readSignParams.SignType)
                : null;
            var position = SafePair(() => rough.ShelfX, () => rough.ShelfY)
                ?? new[] { command.Position[0], command.Position[1] };
            var checks = new List<NamedCheck>
            {
                new("text_read_back", command.Text is null || readText == command.Text,
                    readText ?? "не прочитан", command.Text ?? "—"),
                new("sign_read_back", command.Sign is null || readSign == command.Sign,
                    readSign?.ToString(CultureInfo.InvariantCulture) ?? "не прочитан",
                    command.Sign?.ToString(CultureInfo.InvariantCulture) ?? "—"),
            };
            var verification = new VerificationDto(
                checks.All(check => check.Passed) ? VerificationLevel.StructureChecked : VerificationLevel.CallReturned,
                checks,
                new List<string>
                {
                    "symbol_geometry_not_checked — обозначение подтверждено чтением полей, его "
                    + "отрисовка на листе не сверялась",
                });
            return new AddDrawingSymbolResult(
                SymbolReference(document, rough), "roughness", readText, readSign, position, verification);
        }
        finally
        {
            ComApartment.Release(rough);
        }
    }

    private AddDrawingSymbolResult AddDatum(
        DocumentEntry document, AddDrawingSymbolCommand command, ISymbols2DContainer contract)
    {
        var collection = contract.Bases
            ?? throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Вид не отдал коллекцию Bases: обозначение базы не создать.",
                RetryPolicy.Never);
        var datum = collection.Add() as IBase
            ?? throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "IBases.Add() не вернул IBase.",
                RetryPolicy.SameOperationId);
        try
        {
            datum.X0 = command.Position[0];
            datum.Y0 = command.Position[1];
            if (command.BranchPoint is { Count: >= 2 } branch)
            {
                datum.BranchX = branch[0];
                datum.BranchY = branch[1];
            }

            if (command.DrawType is bool drawType)
            {
                datum.DrawType = drawType;
            }

            if (command.Text is not null || command.AutoSorted is not null)
            {
                datum.AutoSorted = command.AutoSorted ?? false;
            }

            if (command.Text is not null)
            {
                if (datum.Text is not IText text)
                {
                    throw new KompasContractException(
                        ErrorCodes.CapabilityUnavailable,
                        "IBase.Text не отдал IText: текст базы не записать (AutoSorted должен быть false; "
                        + "ibase_text.html).",
                        RetryPolicy.Never);
                }

                text.Str = command.Text;
            }

            ConfirmUpdate(datum.Update(), "base");
            BumpRevision(document, "drawing.add_symbol");
            var readText = datum.Text is IText readTextObject
                ? SafeString(() => readTextObject.Str)
                : null;
            var position = SafePair(() => datum.X0, () => datum.Y0)
                ?? new[] { command.Position[0], command.Position[1] };
            var checks = new List<NamedCheck>
            {
                new("text_read_back", command.Text is null || readText == command.Text,
                    readText ?? "не прочитан", command.Text ?? "—"),
            };
            var verification = new VerificationDto(
                checks.All(check => check.Passed) ? VerificationLevel.StructureChecked : VerificationLevel.CallReturned,
                checks,
                new List<string>
                {
                    "symbol_geometry_not_checked — обозначение базы подтверждено чтением полей, его "
                    + "отрисовка на листе не сверялась",
                });
            return new AddDrawingSymbolResult(
                SymbolReference(document, datum), "base", readText, null, position, verification);
        }
        finally
        {
            ComApartment.Release(datum);
        }
    }

    private AddDrawingSymbolResult AddTolerance(
        DocumentEntry document, AddDrawingSymbolCommand command, ISymbols2DContainer contract)
    {
        var collection = contract.Tolerances
            ?? throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Вид не отдал коллекцию Tolerances: допуск формы не создать.",
                RetryPolicy.Never);
        var tolerance = collection.Add() as ITolerance
            ?? throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "ITolerances.Add() не вернул ITolerance.",
                RetryPolicy.SameOperationId);
        try
        {
            if (tolerance is not IBranchs branches || tolerance is not IToleranceParam parameters)
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Допуск формы не отдал IBranchs/IToleranceParam: положение или текст не записать.",
                    RetryPolicy.Never);
            }

            branches.X0 = command.Position[0];
            branches.Y0 = command.Position[1];
            if (command.BranchPoint is { Count: >= 2 } branch
                && !branches.AddBranchByPoint(0, branch[0], branch[1]))
            {
                throw new KompasContractException(
                    ErrorCodes.GeometryFailed,
                    "IBranchs.AddBranchByPoint вернул false: ответвление допуска не добавлено.",
                    RetryPolicy.SameOperationId);
            }

            if (command.Sign is int sign)
            {
                parameters.Sign = sign;
            }

            if (command.Text is not null)
            {
                parameters.Value = command.Text;
            }

            if (command.PrefixSign is int prefixSign)
            {
                parameters.PrefixSign = (ksTolerancePrefixSignEnum)prefixSign;
            }

            if (command.SuffixSign is int suffixSign)
            {
                parameters.SuffixSign = (ksToleranceSuffixSignEnum)suffixSign;
            }

            tolerance.FormatTolerance();
            ConfirmUpdate(tolerance.Update(), "tolerance");
            BumpRevision(document, "drawing.add_symbol");
            var readText = SafeString(() => parameters.Value);
            var readSign = SafeInt(() => parameters.Sign);
            var position = SafePair(() => branches.X0, () => branches.Y0)
                ?? new[] { command.Position[0], command.Position[1] };
            var checks = new List<NamedCheck>
            {
                new("text_read_back", command.Text is null || readText == command.Text,
                    readText ?? "не прочитан", command.Text ?? "—"),
                new("sign_read_back", command.Sign is null || readSign == command.Sign,
                    readSign?.ToString(CultureInfo.InvariantCulture) ?? "не прочитан",
                    command.Sign?.ToString(CultureInfo.InvariantCulture) ?? "—"),
            };
            var verification = new VerificationDto(
                checks.All(check => check.Passed) ? VerificationLevel.StructureChecked : VerificationLevel.CallReturned,
                checks,
                new List<string>
                {
                    "symbol_geometry_not_checked — допуск формы подтверждён чтением полей, его "
                    + "отрисовка на листе не сверялась",
                });
            return new AddDrawingSymbolResult(
                SymbolReference(document, tolerance), "tolerance", readText, readSign, position, verification);
        }
        finally
        {
            ComApartment.Release(tolerance);
        }
    }

    private string SymbolReference(DocumentEntry document, object symbol)
    {
        var address = symbol is IKompasAPIObject api ? SafeInt(() => api.Reference) : null;
        return References.Register("drawing_symbol", document.Id, document.Revision, address).Id;
    }
}
