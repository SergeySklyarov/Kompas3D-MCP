using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Kompas6API5;
using Kompas6Constants;
using KompasAPI7;

namespace SpecProbe;

/// <summary>Creation of MODEL rows through the documented API5 road
/// <c>ksSpecification::ksSpcObjectCreate … ksSpcObjectEnd</c>, which the product does not use yet.</summary>
/// <remarks>WHY: `kompas_specification_add_row` creates rows through API7, and on a PART API7 refuses the
/// second object of one description (and every object of a document opened invisibly). API5 creation is
/// documented and was measured on an assembly by the older BOM probe, so these stages measure whether it
/// answers on a part, on the second and third row, and on a document opened invisibly.
/// DOC: <c>ksspecification_ksspcobjectcreate.html</c> («Объект спецификации - составной объект. Его создание
/// завершается функцией ksSpcObjectEnd»), <c>ksspecification_ksspcobjectend.html</c> («Если объект новый, он
/// подключается к соответствующему описанию спецификации текущего документа»),
/// <c>ksspecification_kssetspcobjectcolumntext.html</c> («тип колонки, номер колонки, номер блока»),
/// <c>ksspecification_ksspccount.html</c>, <c>ksspecification_ksgetspcobject.html</c>,
/// <c>ksspecification_ksgetspcobjectnumber.html</c>, <c>ksspecification_ksgetspcsectionname.html</c>.
/// History: docs/decisions/bom.md#spec-add-row-saved-model</remarks>
internal sealed partial class SpecProbe
{
    private const int Api5CreateSection = 20;

    // Markings do not repeat any other probe's rows, so a row of this stage is never confused with one
    // the document already carries. History: docs/decisions/bom.md#spec-add-row
    private static readonly string[] Api5ThreeMarkings = ["SPC.901.001", "SPC.901.002", "SPC.901.003"];
    private static readonly string[] Api5HiddenPartMarkings = ["SPC.911.001", "SPC.911.002"];
    private static readonly string[] Api5HiddenAssemblyMarkings = ["SPC.921.001", "SPC.921.002"];

    /// <summary>Runs one stage; the files live next to <c>--model</c>, and each stage is its own process.</summary>
    private void RunApi5Stage(string stage, string modelPath)
    {
        var directory = Path.GetDirectoryName(modelPath) ?? ".";
        Directory.CreateDirectory(directory);
        var plainPart = Path.Combine(directory, "api5-plain-part.m3d");
        var plainAssembly = Path.Combine(directory, "api5-plain-asm.m3d");
        switch (stage)
        {
            case "api5-setup":
                Api5SaveEmpty(plainPart, isDetail: true);
                Api5SaveEmpty(plainAssembly, isDetail: false);
                break;
            case "api5-part-three-rows":
                Api5PartThreeRows(Path.Combine(directory, "api5-part-three-rows.m3d"));
                break;
            case "api5-part-three-rows-read":
                Api5FileRead(Path.Combine(directory, "api5-part-three-rows.m3d"), Api5ThreeMarkings,
                    "api5-three-read");
                break;
            case "api5-hidden-part":
                Api5HiddenRows(plainPart, Path.Combine(directory, "api5-hidden-part.m3d"),
                    Api5HiddenPartMarkings, "api5-hidden-part");
                break;
            case "api5-hidden-part-read":
                Api5FileRead(Path.Combine(directory, "api5-hidden-part.m3d"), Api5HiddenPartMarkings,
                    "api5-hidden-part-read");
                break;
            case "api5-hidden-asm":
                Api5HiddenRows(plainAssembly, Path.Combine(directory, "api5-hidden-asm.m3d"),
                    Api5HiddenAssemblyMarkings, "api5-hidden-asm");
                break;
            case "api5-hidden-asm-read":
                Api5FileRead(Path.Combine(directory, "api5-hidden-asm.m3d"), Api5HiddenAssemblyMarkings,
                    "api5-hidden-asm-read");
                break;
            case "api5-part-sections":
                Api5PartSections();
                break;
            case "api5-hidden-part-second":
                Api5HiddenPartSecond(Path.Combine(directory, "api5-hidden-part.m3d"));
                break;
            case "api5-count-default":
                Api5CountDefault();
                break;
            default:
                Record("stage", "известное имя стадии API5", stage, "FAIL");
                break;
        }
    }

    /// <summary>An empty document saved to disk: the source for the invisibly opened stages.</summary>
    private void Api5SaveEmpty(string path, bool isDetail)
    {
        var (doc5, doc7) = NewDocument(isDetail);
        doc5.RebuildDocument();
        var saved = doc5.SaveAs(Path.GetFullPath(path));
        Record($"api5-setup-save-{Path.GetFileName(path)}", $"SaveAs({Path.GetFileName(path)})",
            saved ? "true" : "false", saved ? "PASS" : "FAIL");
        doc7.Close(DocumentCloseOptions.kdDoNotSaveChanges);
    }

    /// <summary>The first, second and third row of a fresh PART through the API5 road, then a save.</summary>
    private void Api5PartThreeRows(string path)
    {
        var (doc5, doc7) = NewDocument(isDetail: true);
        doc5.RebuildDocument();
        Activate(doc7, "api5-three-activated");
        Api5WriteRows(doc5, doc7, Api5ThreeMarkings, "api5-three");
        var saved = doc5.SaveAs(Path.GetFullPath(path));
        Record("api5-three_save", $"SaveAs({Path.GetFileName(path)})", saved ? "true" : "false",
            saved ? "PASS" : "FAIL");
        doc7.Close(DocumentCloseOptions.kdDoNotSaveChanges);
    }

    /// <summary>Opens a saved document INVISIBLY (the mode the product uses) and creates its rows by API5.</summary>
    private void Api5HiddenRows(string source, string target, IReadOnlyList<string> markings, string label)
    {
        if (!File.Exists(source))
        {
            Record($"{label}_source", "исходный файл существует", source, "FAIL");
            return;
        }

        var doc5 = (ksDocument3D)_app5!.Document3D();
        var opened = doc5.Open(Path.GetFullPath(source), true);
        Record($"{label}_open", $"ksDocument3D.Open({Path.GetFileName(source)}, invisible=true)",
            opened ? "true" : "false", opened ? "PASS" : "FAIL");
        if (!opened)
        {
            return;
        }

        var doc7 = _app5.TransferInterface(doc5, (int)ksAPITypeEnum.ksAPI7Dual, 0) as IKompasDocument
            ?? throw new InvalidOperationException("TransferInterface не дал IKompasDocument");
        Record($"{label}_invisible_mode", "ksDocument3D.invisibleMode (true - документ скрыт)",
            Safe(() => doc5.invisibleMode) ?? "<null>", "INFO");
        Record($"{label}_active", "IKompasDocument.Active", Safe(() => doc7.Active) ?? "<null>", "INFO");
        Api5WriteRows(doc5, doc7, markings, label);
        var saved = doc5.SaveAs(Path.GetFullPath(target));
        Record($"{label}_save", $"SaveAs({Path.GetFileName(target)})", saved ? "true" : "false",
            saved ? "PASS" : "FAIL");
        doc7.Close(DocumentCloseOptions.kdDoNotSaveChanges);
    }

    /// <summary>Reads a saved file in a NEW process: what the file holds, through both roads.</summary>
    private void Api5FileRead(string path, IReadOnlyList<string> expected, string label)
    {
        if (!File.Exists(path))
        {
            Record($"{label}_file", "файл существует", path, "FAIL");
            return;
        }

        var doc5 = (ksDocument3D)_app5!.Document3D();
        var opened = doc5.Open(Path.GetFullPath(path), true);
        Record($"{label}_open", $"ksDocument3D.Open({Path.GetFileName(path)}, invisible=true)",
            opened ? "true" : "false", opened ? "PASS" : "FAIL");
        if (!opened)
        {
            return;
        }

        var doc7 = _app5.TransferInterface(doc5, (int)ksAPITypeEnum.ksAPI7Dual, 0) as IKompasDocument
            ?? throw new InvalidOperationException("TransferInterface не дал IKompasDocument");
        var rows = Api5ReadRows(doc5, doc7, label);
        Api5ExpectRows(rows, expected, label);
        doc7.Close(DocumentCloseOptions.kdDoNotSaveChanges);
    }

    /// <summary>Two rows of a part in DIFFERENT sections: whether the refusal is per description or per section.</summary>
    /// <remarks>DOC: <c>ksspecification_ksspcobjectcreate.html</c> takes the SECTION NUMBER, so a different
    /// section is a documented input and not a workaround. History: docs/decisions/bom.md#spec-add-row-saved-model
    /// </remarks>
    private void Api5PartSections()
    {
        var (doc5, doc7) = NewDocument(isDetail: true);
        doc5.RebuildDocument();
        Activate(doc7, "api5-sections-activated");
        var specification = doc5.GetSpecification() as ksSpecification;
        Record("api5-sections_specification", "ksDocument3D.GetSpecification() даёт ksSpecification",
            specification is null ? "null" : "ksSpecification", specification is null ? "FAIL" : "PASS");
        var description = Api5Description(doc7, "api5-sections");
        if (specification is not null && description is not null)
        {
            Api5CreateRow(specification, description, "SPC.931.001", "api5-sections-1", Api5CreateSection);
            Api5CreateRow(specification, description, "SPC.931.002", "api5-sections-2", 15);
            var rows = Api5ReadRows(doc5, doc7, "api5-sections");
            Record("api5-sections_result", "строк в описании после второй попытки в ДРУГОМ разделе",
                rows.Count.ToString(CultureInfo.InvariantCulture), rows.Count == 2 ? "PASS" : "INFO");
        }

        doc7.Close(DocumentCloseOptions.kdDoNotSaveChanges);
    }

    /// <summary>A saved PART that ALREADY holds one row: the second row of the same description, API5 road.</summary>
    /// <remarks>This is the shape the debt named: the model has a file and already holds a row.
    /// History: docs/decisions/bom.md#spec-add-row-saved-model</remarks>
    private void Api5HiddenPartSecond(string path)
    {
        if (!File.Exists(path))
        {
            Record("api5-second_file", "файл с одной строкой существует", path, "FAIL");
            return;
        }

        var doc5 = (ksDocument3D)_app5!.Document3D();
        var opened = doc5.Open(Path.GetFullPath(path), true);
        Record("api5-second_open", $"ksDocument3D.Open({Path.GetFileName(path)}, invisible=true)",
            opened ? "true" : "false", opened ? "PASS" : "FAIL");
        if (!opened)
        {
            return;
        }

        var doc7 = _app5.TransferInterface(doc5, (int)ksAPITypeEnum.ksAPI7Dual, 0) as IKompasDocument
            ?? throw new InvalidOperationException("TransferInterface не дал IKompasDocument");
        var specification = doc5.GetSpecification() as ksSpecification;
        var description = Api5Description(doc7, "api5-second");
        if (specification is not null && description is not null)
        {
            var before = ObjectsOf(description.Objects).Count;
            Api5CreateRow(specification, description, "SPC.941.002", "api5-second", Api5CreateSection);
            Record("api5-second_before_after", "объектов в описании до и после второй попытки",
                $"{before} -> {ObjectsOf(description.Objects).Count}", "INFO");
            Api5ExpectRows(Api5ReadRows(doc5, doc7, "api5-second"), ["SPC.911.001"], "api5-second");
        }

        doc7.Close(DocumentCloseOptions.kdDoNotSaveChanges);
    }

    /// <summary>What <c>ksSpcCount</c> answers for a new row, with and without the call.</summary>
    /// <remarks>WHY: the product's creation checked the return as a verdict and refused a row that the document
    /// DID create with the requested quantity. The page names only «1 - в случае удачного завершения (если в
    /// объекте существует колонка с типом Количество)», so each quantity's answer is recorded and the document
    /// is read back. History: docs/decisions/bom.md#spec-add-row-saved-model</remarks>
    private void Api5CountDefault()
    {
        foreach (var (label, quantity) in new[]
                 {
                     ("default", (string?)null), ("one", "1"), ("two", "2"), ("nine", "9"),
                 })
        {
            var (doc5, doc7) = NewDocument(isDetail: true);
            doc5.RebuildDocument();
            var specification = doc5.GetSpecification() as ksSpecification;
            var description = Api5Description(doc7, "api5-count-" + label);
            if (specification is null || description is null)
            {
                continue;
            }

            var numbersBefore = ObjectsOf(description.Objects)
                .Select(item => (double)item.UniqueNumber)
                .ToHashSet();
            var create = specification.ksSpcObjectCreate(string.Empty, 0, Api5CreateSection, 0, 0, 0);
            Record($"api5-count-{label}_create", "ksSpcObjectCreate",
                create.ToString(CultureInfo.InvariantCulture), create == 1 ? "PASS" : "FAIL");
            var mark = specification.ksSetSpcObjectColumnText(
                (int)ksSpecificationColumnTypeEnum.ksSColumnMark, 1, 0, "SPC.951.00" + (label.Length + 1));
            var name = specification.ksSetSpcObjectColumnText(
                (int)ksSpecificationColumnTypeEnum.ksSColumnName, 1, 0, Api5Name);
            var answer = quantity is null ? (int?)null : specification.ksSpcCount(1, quantity);
            var pointer = specification.ksSpcObjectEnd();
            var appeared = ObjectsOf(description.Objects)
                .Where(item => !numbersBefore.Contains((double)item.UniqueNumber))
                .ToList();
            var readBack = appeared.Count == 1
                ? ReadColumn(appeared[0], ksSpecificationColumnTypeEnum.ksSColumnCount)
                : null;
            Record($"api5-count-{label}",
                quantity is null
                    ? "ksSpcCount не вызывался; количество новой строки"
                    : $"ksSpcCount(1, \"{quantity}\")",
                $"mark={mark}, name={name}, "
                + $"ksSpcCount={answer?.ToString(CultureInfo.InvariantCulture) ?? "не вызывался"}, "
                + $"end={pointer}, прочитано={readBack ?? "<null>"}",
                "INFO");
            doc7.Close(DocumentCloseOptions.kdDoNotSaveChanges);
        }
    }

    /// <summary>The description the API5 creation attaches to; created by the documented API7 call when absent.</summary>
    private ISpecificationDescription? Api5Description(IKompasDocument doc7, string label)
    {
        ISpecificationDescriptions? descriptions;
        try
        {
            descriptions = doc7.SpecificationDescriptions;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Record($"{label}_descriptions", "IKompasDocument.SpecificationDescriptions", Describe(ex), "FAIL");
            return null;
        }

        if (descriptions is null)
        {
            Record($"{label}_descriptions", "IKompasDocument.SpecificationDescriptions", "null", "FAIL");
            return null;
        }

        var active = descriptions.Active;
        if (active is not null)
        {
            return active;
        }

        var created = descriptions.Add(string.Empty, 0, string.Empty);
        Record($"{label}_description_add", "ISpecificationDescriptions.Add(\"\", 0, \"\")",
            created is null ? "null" : "создано", created is null ? "FAIL" : "PASS");
        return created;
    }

    /// <summary>Writes every marking through API5, then reads the document back through both roads.</summary>
    private void Api5WriteRows(ksDocument3D doc5, IKompasDocument doc7, IReadOnlyList<string> markings, string label)
    {
        var specification = doc5.GetSpecification() as ksSpecification;
        Record($"{label}_specification", "ksDocument3D.GetSpecification() даёт ksSpecification",
            specification is null ? "null" : "ksSpecification", specification is null ? "FAIL" : "PASS");
        var description = Api5Description(doc7, label);
        if (specification is null || description is null)
        {
            return;
        }

        for (var index = 0; index < markings.Count; index++)
        {
            Api5CreateRow(specification, description, markings[index], $"{label}-{index + 1}", Api5CreateSection);
        }

        var rows = Api5ReadRows(doc5, doc7, label);
        Api5ExpectRows(rows, markings, label);
    }

    /// <summary>One row: <c>ksSpcObjectCreate</c>, the columns, <c>ksSpcObjectEnd</c>, then the pointer and the
    /// values read back. The row is found as the object the description did NOT have before the call.</summary>
    /// <remarks>MEASURED: the pointer <c>ksSpcObjectEnd</c> answers is not documented as a value that means
    /// success on its own, so the row is confirmed by the list of objects and by
    /// <c>ksGetSpcObject</c>+<c>ksGetSpcObjectNumber</c>, not by the return of the closing call.
    /// History: docs/decisions/bom.md#spec-add-row-saved-model</remarks>
    private void Api5CreateRow(ksSpecification specification, ISpecificationDescription description,
        string marking, string label, int section)
    {
        var numbersBefore = ObjectsOf(description.Objects)
            .Select(item => (double)item.UniqueNumber)
            .ToHashSet();

        var create = specification.ksSpcObjectCreate(string.Empty, 0, section, 0, 0, 0);
        Record($"{label}_create", $"ksSpcObjectCreate(\"\", 0, {section}, 0, 0, 0)",
            create.ToString(CultureInfo.InvariantCulture), create == 1 ? "PASS" : "FAIL");
        if (create != 1)
        {
            return;
        }

        var mark = specification.ksSetSpcObjectColumnText(
            (int)ksSpecificationColumnTypeEnum.ksSColumnMark, 1, 0, marking);
        var name = specification.ksSetSpcObjectColumnText(
            (int)ksSpecificationColumnTypeEnum.ksSColumnName, 1, 0, Api5Name);
        var count = specification.ksSpcCount(1, Api5Quantity);
        Record($"{label}_columns", "ksSetSpcObjectColumnText(обозначение, наименование) + ksSpcCount(1)",
            $"mark={mark}, name={name}, count={count}",
            mark == 1 && name == 1 && count == 1 ? "PASS" : "FAIL");

        var pointer = specification.ksSpcObjectEnd();
        Record($"{label}_end", "ksSpcObjectEnd()", pointer.ToString(CultureInfo.InvariantCulture),
            pointer != 0 ? "PASS" : "INFO");

        var appeared = ObjectsOf(description.Objects)
            .Where(item => !numbersBefore.Contains((double)item.UniqueNumber))
            .ToList();
        Record($"{label}_appeared", "API7: в описании появилась ровно одна новая строка",
            $"{appeared.Count}: " + string.Join("; ",
                appeared.Select(item => ReadColumn(item, ksSpecificationColumnTypeEnum.ksSColumnMark))),
            appeared.Count == 1 ? "PASS" : "FAIL");
        if (appeared.Count != 1)
        {
            return;
        }

        var unique = (double)appeared[0].UniqueNumber;
        var resolved = specification.ksGetSpcObject(unique);
        var number = resolved == 0 ? 0 : specification.ksGetSpcObjectNumber(resolved);
        var readMarking = resolved == 0
            ? null
            : Safe(() => specification.ksGetSpcObjectColumnText(
                resolved, (int)ksSpecificationColumnTypeEnum.ksSColumnMark, 1, 0));
        Record($"{label}_api5_row", $"API5: ksGetSpcObject({unique.ToString(CultureInfo.InvariantCulture)})"
            + " и его номер/обозначение",
            $"pointer={resolved}, number={number.ToString(CultureInfo.InvariantCulture)}, marking={readMarking}",
            resolved != 0 && Math.Abs(number - unique) <= double.Epsilon && readMarking == marking
                ? "PASS"
                : "FAIL");
    }

    private sealed record Api5RowRead(string? Marking, string? Name, string? Quantity, double Unique,
        int Pointer, string? SectionName, string? Api5Marking, string? Api5Count);

    /// <summary>Every object of the description, read through API7 and, by pointer, through API5.</summary>
    private List<Api5RowRead> Api5ReadRows(ksDocument3D doc5, IKompasDocument doc7, string label)
    {
        var specification = doc5.GetSpecification() as ksSpecification;
        var rows = new List<Api5RowRead>();
        var json = new JsonArray();
        foreach (var item in ObjectsOf(doc7.SpecificationDescriptions?.Active?.Objects))
        {
            var unique = (double)item.UniqueNumber;
            var pointer = specification?.ksGetSpcObject(unique) ?? 0;
            var row = new Api5RowRead(
                ReadColumn(item, ksSpecificationColumnTypeEnum.ksSColumnMark),
                ReadColumn(item, ksSpecificationColumnTypeEnum.ksSColumnName),
                ReadColumn(item, ksSpecificationColumnTypeEnum.ksSColumnCount),
                unique,
                pointer,
                specification is null ? null : Safe(() => specification.ksGetSpcSectionName(pointer)),
                specification is null
                    ? null
                    : Safe(() => specification.ksGetSpcObjectColumnText(
                        pointer, (int)ksSpecificationColumnTypeEnum.ksSColumnMark, 1, 0)),
                specification is null
                    ? null
                    : Safe(() => specification.ksGetSpcObjectColumnText(
                        pointer, (int)ksSpecificationColumnTypeEnum.ksSColumnCount, 1, 0)));
            rows.Add(row);
            json.Add(new JsonObject
            {
                ["unique"] = unique,
                ["pointer"] = pointer,
                ["section_name"] = row.SectionName,
                ["marking_api7"] = row.Marking,
                ["name_api7"] = row.Name,
                ["quantity_api7"] = row.Quantity,
                ["marking_api5"] = row.Api5Marking,
                ["quantity_api5"] = row.Api5Count,
            });
        }

        _reads.Add(new JsonObject { ["label"] = label, ["rows"] = json.DeepClone() });
        Record($"{label}_rows", "строк в описании",
            $"{rows.Count}: " + string.Join(", ", rows.Select(row => row.Marking ?? "<null>")),
            rows.Count > 0 ? "PASS" : "FAIL");
        return rows;
    }

    /// <summary>Each expected marking is one row, and BOTH roads see it with the written values.</summary>
    private void Api5ExpectRows(List<Api5RowRead> rows, IReadOnlyList<string> expected, string label)
    {
        Record($"{label}_count", $"строк в описании {expected.Count}",
            rows.Count.ToString(CultureInfo.InvariantCulture), rows.Count == expected.Count ? "PASS" : "FAIL");
        foreach (var marking in expected)
        {
            var found = rows.FirstOrDefault(row => row.Marking == marking);
            var ok = found is not null && found.Api5Marking == marking && found.Pointer != 0;
            Record($"{label}_row_{marking}", $"«{Api5Name}» {Api5Quantity} видна ОБЕИМИ дорогами",
                found is null
                    ? "<строка не найдена>"
                    : $"api7={found.Marking}/{found.Name}/{found.Quantity}, "
                      + $"api5={found.Api5Marking}/{found.Api5Count}, pointer={found.Pointer}, "
                      + $"section={found.SectionName}",
                ok ? "PASS" : "FAIL");
        }
    }
}
