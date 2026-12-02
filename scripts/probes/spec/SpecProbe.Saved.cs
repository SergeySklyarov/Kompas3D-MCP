using System.Globalization;
using System.Runtime.InteropServices;
using Kompas6API5;
using Kompas6Constants;
using KompasAPI7;

namespace SpecProbe;

/// <summary>Rows of a model specification on a document that already has a file.</summary>
/// <remarks>WHY: `kompas_specification_add_row` fails on a saved or reopened model and works on a model
/// without a file. These stages measure what differs between the two states - active flag, description,
/// style, sections, collection counts, both API5 roads - instead of guessing from the failure alone.
/// DOC: <c>ispecificationdescriptions_add.html</c>, <c>ispecificationbaseobjects_add.html</c>,
/// <c>ispecificationstyle_sections.html</c>, <c>ksspecification_ksgetspcobject.html</c>.
/// History: docs/decisions/bom.md#spec-add-row</remarks>
internal sealed partial class SpecProbe
{
    private const string SavedName = "Пластина сохранённая";
    private const string SavedQuantity = "2";
    private const int SavedSection = 20;

    /// <summary>Runs one stage of the saved-document probe; the file names live next to <c>--model</c>.</summary>
    private void RunSavedStage(string stage, string modelPath)
    {
        var directory = Path.GetDirectoryName(modelPath) ?? ".";
        Directory.CreateDirectory(directory);
        var plain = Path.Combine(directory, "plain.m3d");
        var described = Path.Combine(directory, "described.m3d");
        var withRow = Path.Combine(directory, "withrow.m3d");
        switch (stage)
        {
            case "unsaved-active":
                UnsavedPart(activate: true, rows: 1);
                break;
            case "unsaved-two-rows":
                UnsavedPart(activate: true, rows: 2);
                break;
            case "unsaved-inactive":
                UnsavedPart(activate: false, rows: 1);
                break;
            case "add-with-param":
                AddWithParamSecondRow();
                break;
            case "part-second-variants":
                PartSecondAddVariants(modelPath);
                break;
            case "two-rows-assembly":
                TwoRowsMinimal(isDetail: false);
                break;
            case "add-variants":
                AddVariants();
                break;
            case "two-rows-minimal":
                TwoRowsMinimal();
                break;
            case "saved-plain":
                SavedPart(plain, description: false, rowBeforeSave: false);
                break;
            case "saved-desc":
                SavedPart(described, description: true, rowBeforeSave: false);
                break;
            case "saved-row":
                SavedPart(withRow, description: false, rowBeforeSave: true);
                break;
            case "open-plain":
                OpenSavedPart(plain, inactiveFirst: false, "SPC.511.001");
                break;
            case "open-desc":
                OpenSavedPart(described, inactiveFirst: false, "SPC.521.001");
                break;
            case "open-row":
                OpenSavedPart(withRow, inactiveFirst: false, "SPC.541.001");
                break;
            case "open-plain-visible":
                OpenSavedPart(plain, inactiveFirst: false, "SPC.551.001", visible: true);
                break;
            case "open-desc-inactive":
                OpenSavedPart(described, inactiveFirst: true, "SPC.531.001");
                break;
            default:
                Record("stage", "известное имя стадии сохранённой модели", stage, "FAIL");
                break;
        }
    }

    /// <summary>Two adds in a row with NO read between them: the shortest form of the documented route.</summary>
    private void TwoRowsMinimal(bool isDetail = true)
    {
        var (doc5, doc7) = NewDocument(isDetail: isDetail);
        doc5.RebuildDocument();
        Activate(doc7, "minimal-activated");
        var description = doc7.SpecificationDescriptions?.Active
            ?? doc7.SpecificationDescriptions?.Add(string.Empty, 0, string.Empty);
        if (description?.BaseObjects is not ISpecificationBaseObjects baseObjects)
        {
            Record("minimal_baseobjects", "BaseObjects", "нет", "FAIL");
            return;
        }

        for (var index = 1; index <= 2; index++)
        {
            var created = baseObjects.Add(SavedSection, 0);
            Record($"minimal_add_{index}", $"BaseObjects.Add({SavedSection}, 0) #{index}",
                created is null ? "null" : "объект", created is null ? "FAIL" : "PASS");
            if (created is null)
            {
                continue;
            }

            SetText(created, ksSpecificationColumnTypeEnum.ksSColumnMark, $"SPC.600.00{index}");
            SetText(created, ksSpecificationColumnTypeEnum.ksSColumnName, SavedName);
            SetText(created, ksSpecificationColumnTypeEnum.ksSColumnCount, SavedQuantity);
            var updated = created.Update();
            Record($"minimal_update_{index}", "ISpecificationObject.Update()", updated.ToString(),
                updated ? "PASS" : "FAIL");
        }

        Record("minimal_objects", "объектов в описании", ObjectsOf(description.Objects).Count.ToString(
            CultureInfo.InvariantCulture), "INFO");
        doc7.Close(DocumentCloseOptions.kdDoNotSaveChanges);
    }
    /// <summary>The SECOND row of a part through the documented extended-parameter route
    /// <c>AddWithParam</c>, with the create-param obtained by <c>IKompasDocument1.GetInterface</c>.</summary>
    /// <remarks>DOC: <c>ikompasdocument1_getinterface.html</c> (ksSpecificationObjectCreateParam),
    /// <c>ispecificationobjectcreateparam.html</c>, <c>ispecificationbaseobjects_addwithparam.html</c>
    /// («Если объект не передается, то объект спецификации может иметь произвольную геометрию для подсветки»).
    /// History: docs/decisions/bom.md#spec-add-row</remarks>
    private void AddWithParamSecondRow()
    {
        var (doc5, doc7) = NewDocument(isDetail: true);
        doc5.RebuildDocument();
        Activate(doc7, "param-activated");
        var description = doc7.SpecificationDescriptions?.Active
            ?? doc7.SpecificationDescriptions?.Add(string.Empty, 0, string.Empty)
            ?? throw new InvalidOperationException("описание не создано");
        var baseObjects = description.BaseObjects as ISpecificationBaseObjects
            ?? throw new InvalidOperationException("BaseObjects == null");
        FirstRow(baseObjects, "param");

        if (doc7 is not IKompasDocument1 document1)
        {
            Record("param_document1", "IKompasDocument приводится к IKompasDocument1", "нет", "FAIL");
            doc7.Close(DocumentCloseOptions.kdDoNotSaveChanges);
            return;
        }

        IKompasAPIObject? helper = null;
        try
        {
            helper = document1.GetInterface(KompasAPIObjectTypeEnum.ksSpecificationObjectCreateParam);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Record("param_getinterface", "IKompasDocument1.GetInterface(ksSpecificationObjectCreateParam)",
                Describe(ex), "FAIL");
        }

        Record("param_getinterface", "IKompasDocument1.GetInterface(ksSpecificationObjectCreateParam)",
            helper is null ? "null" : helper.GetType().Name, helper is null ? "FAIL" : "PASS");
        if (helper is not SpecificationObjectCreateParam createParam)
        {
            Record("param_interface", "приведение к ISpecificationObjectCreateParam", "не приводится", "FAIL");
            doc7.Close(DocumentCloseOptions.kdDoNotSaveChanges);
            return;
        }

        createParam.Section = SavedSection;
        Record("param_section", "ISpecificationObjectCreateParam.Section", Safe(() => createParam.Section), "INFO");
        ISpecificationBaseObject? created = null;
        try
        {
            created = baseObjects.AddWithParam(createParam, null, false, null);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Record("param_addwithparam", "BaseObjects.AddWithParam(param, null, false, null)", Describe(ex), "FAIL");
        }

        Record("param_addwithparam", "BaseObjects.AddWithParam(param, null, false, null) даёт объект",
            created is null ? "null" : "объект", created is null ? "FAIL" : "PASS");
        if (created is null)
        {
            Record("param_objects", "объектов в описании", ObjectsOf(description.Objects).Count.ToString(
                CultureInfo.InvariantCulture), "INFO");
            doc7.Close(DocumentCloseOptions.kdDoNotSaveChanges);
            return;
        }

        SetText(created, ksSpecificationColumnTypeEnum.ksSColumnMark, "SPC.800.002");
        SetText(created, ksSpecificationColumnTypeEnum.ksSColumnName, SavedName);
        SetText(created, ksSpecificationColumnTypeEnum.ksSColumnCount, SavedQuantity);
        var updated = created.Update();
        Record("param_update", "Update() второй строки", updated.ToString(), updated ? "PASS" : "FAIL");
        Record("param_objects", "объектов в описании", ObjectsOf(description.Objects).Count.ToString(
            CultureInfo.InvariantCulture), "INFO");
        doc7.Close(DocumentCloseOptions.kdDoNotSaveChanges);
    }
    /// <summary>Documented re-entries that might make the SECOND row of a part possible: a document
    /// rebuild, a document taken from the application's own collection, a save.</summary>
    /// <remarks>DOC: <c>ksdocument3d_rebuilddocument.html</c> (API5), <c>iapplication_documents.html</c>,
    /// <c>idocuments_item.html</c>, <c>ispecificationbaseobjects_add.html</c>.
    /// History: docs/decisions/bom.md#spec-add-row</remarks>
    private void PartSecondAddVariants(string modelPath)
    {
        var (doc5, doc7) = NewDocument(isDetail: true);
        doc5.RebuildDocument();
        Activate(doc7, "second-variants-activated");
        var descriptions = doc7.SpecificationDescriptions
            ?? throw new InvalidOperationException("SpecificationDescriptions == null");
        var description = descriptions.Active ?? descriptions.Add(string.Empty, 0, string.Empty)
            ?? throw new InvalidOperationException("описание не создано");
        FirstRow(description.BaseObjects as ISpecificationBaseObjects
            ?? throw new InvalidOperationException("BaseObjects == null"), "second");

        var rebuilt = doc5.RebuildDocument();
        Record("second_rebuild", "ksDocument3D.RebuildDocument() после первой строки", rebuilt ? "true" : "false",
            "INFO");
        Variant("after-rebuild",
            () => (descriptions.Active?.BaseObjects as ISpecificationBaseObjects)?.Add(SavedSection, 0));

        var fromDocuments = _app7!.Documents as IDocuments;
        IKompasDocument? documentFromCollection = null;
        try
        {
            var count = fromDocuments?.Count ?? 0;
            for (var index = 0; index < count; index++)
            {
                var candidate = fromDocuments?[index];
                if (candidate is not null && string.Equals(candidate.PathName, doc7.PathName, StringComparison.Ordinal))
                {
                    documentFromCollection = candidate;
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Record("second_documents_item", "IDocuments[index] по пути документа", Describe(ex), "FAIL");
        }

        Record("second_documents_item", "документ получен из IDocuments по своему пути",
            documentFromCollection is null ? "не найден" : "IKompasDocument", "INFO");
        Variant("from-documents",
            () => (documentFromCollection?.SpecificationDescriptions?.Active?.BaseObjects
                as ISpecificationBaseObjects)?.Add(SavedSection, 0));

        var savePath = Path.GetFullPath(modelPath);
        Directory.CreateDirectory(Path.GetDirectoryName(savePath) ?? ".");
        var saved = doc5.SaveAs(savePath);
        Record("second_save", $"SaveAs({Path.GetFileName(savePath)})", saved ? "true" : "false", "INFO");
        Variant("after-save", () => (descriptions.Active?.BaseObjects as ISpecificationBaseObjects)?.Add(SavedSection, 0));
        Record("second_objects", "объектов в описании", ObjectsOf(descriptions.Active?.Objects).Count.ToString(
            CultureInfo.InvariantCulture), "INFO");
        doc7.Close(DocumentCloseOptions.kdDoNotSaveChanges);
    }
    /// <summary>Which documented variant of the second add creates a row: attribute number, section,
    /// description instance, or an explicit description Update.</summary>
    /// <remarks>DOC: <c>ispecificationbaseobjects_add.html</c> (Section, AttrNumb),
    /// <c>ispecificationdescriptions_item.html</c>, <c>ispecificationdescription_update.html</c>,
    /// <c>ispecificationdescriptions_activefromlibstyle.html</c>.
    /// History: docs/decisions/bom.md#spec-add-row</remarks>
    private void AddVariants()
    {
        var (doc5, doc7) = NewDocument(isDetail: true);
        doc5.RebuildDocument();
        Activate(doc7, "variants-activated");
        var descriptions = doc7.SpecificationDescriptions
            ?? throw new InvalidOperationException("SpecificationDescriptions == null");
        var description = descriptions.Active ?? descriptions.Add(string.Empty, 0, string.Empty)
            ?? throw new InvalidOperationException("описание не создано");
        var baseObjects = description.BaseObjects as ISpecificationBaseObjects
            ?? throw new InvalidOperationException("BaseObjects == null");
        FirstRow(baseObjects, "variants");

        Variant("attr1", () => baseObjects.Add(SavedSection, 1));
        Variant("attr-half", () => baseObjects.Add(SavedSection, 0.5));
        Variant("section15", () => baseObjects.Add(15, 0));
        var item = descriptions[0];
        Variant("item0", () => (item?.BaseObjects as ISpecificationBaseObjects)?.Add(SavedSection, 0));
        Record("variants_description_update", "ISpecificationDescription.Update()",
            Safe(() => descriptions.Active?.Update()), "INFO");
        Variant("after-description-update", () => baseObjects.Add(SavedSection, 0));
        var fromLibrary = descriptions.ActiveFromLibStyle;
        Record("variants_active_from_lib_style", "ActiveFromLibStyle", fromLibrary is null ? "null" : "описание",
            "INFO");
        Variant("from-lib-style",
            () => (fromLibrary?.BaseObjects as ISpecificationBaseObjects)?.Add(SavedSection, 0));
        Record("variants_objects", "объектов в описании", ObjectsOf(descriptions.Active?.Objects).Count.ToString(
            CultureInfo.InvariantCulture), "INFO");
        doc7.Close(DocumentCloseOptions.kdDoNotSaveChanges);
    }

    private void FirstRow(ISpecificationBaseObjects baseObjects, string label)
    {
        var created = baseObjects.Add(SavedSection, 0);
        Record($"{label}_first_add", "первая строка создаётся", created is null ? "null" : "объект",
            created is null ? "FAIL" : "PASS");
        if (created is null)
        {
            return;
        }

        SetText(created, ksSpecificationColumnTypeEnum.ksSColumnMark, "SPC.700.001");
        SetText(created, ksSpecificationColumnTypeEnum.ksSColumnName, SavedName);
        SetText(created, ksSpecificationColumnTypeEnum.ksSColumnCount, SavedQuantity);
        var updated = created.Update();
        Record($"{label}_first_update", "Update() первой строки", updated.ToString(), updated ? "PASS" : "FAIL");
    }

    private void Variant(string name, Func<ISpecificationBaseObject?> add)
    {
        ISpecificationBaseObject? created = null;
        try
        {
            created = add();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Record($"variants_{name}", name, Describe(ex), "FAIL");
            return;
        }

        Record($"variants_{name}", name, created is null ? "null" : "объект", created is null ? "FAIL" : "INFO");
        if (created is null)
        {
            return;
        }

        SetText(created, ksSpecificationColumnTypeEnum.ksSColumnMark, "SPC.700.0" + name.Length);
        SetText(created, ksSpecificationColumnTypeEnum.ksSColumnName, SavedName);
        SetText(created, ksSpecificationColumnTypeEnum.ksSColumnCount, SavedQuantity);
        Record($"variants_{name}_update", "Update()", created.Update().ToString(), "INFO");
    }
    /// <summary>Control: a fresh part with no file, active or not.</summary>
    private void UnsavedPart(bool activate, int rows)
    {
        var (doc5, doc7) = NewDocument(isDetail: true);
        doc5.RebuildDocument();
        Record("unsaved_path", "у детали нет файла",
            string.IsNullOrEmpty(Safe(() => doc7.PathName)) ? "<пустой>" : "есть",
            string.IsNullOrEmpty(Safe(() => doc7.PathName)) ? "PASS" : "FAIL");
        Activate(doc7, activate ? "unsaved-activated" : "unsaved-as-is");
        InspectPart(doc5, doc7, "unsaved");
        for (var index = 1; index <= rows; index++)
        {
            TryAddRow(doc5, doc7, $"unsaved-{index}", $"SPC.500.00{index}", createDescriptionIfMissing: true);
        }

        doc7.Close(DocumentCloseOptions.kdDoNotSaveChanges);
    }

    /// <summary>A part saved in THIS session, with or without a specification description before the save.</summary>
    private void SavedPart(string path, bool description, bool rowBeforeSave)
    {
        var (doc5, doc7) = NewDocument(isDetail: true);
        doc5.RebuildDocument();
        if (description)
        {
            var created = doc7.SpecificationDescriptions?.Add(string.Empty, 0, string.Empty);
            Record("saved_desc_add", "ISpecificationDescriptions.Add(\"\", 0, \"\") до сохранения",
                created is null ? "null" : $"StyleID={Safe(() => created.StyleID)}",
                created is null ? "FAIL" : "PASS");
        }

        Activate(doc7, "saved-activated");
        if (rowBeforeSave)
        {
            TryAddRow(doc5, doc7, "before-save-row", "SPC.500.009", createDescriptionIfMissing: true);
        }

        InspectPart(doc5, doc7, "before-save");
        var saved = doc5.SaveAs(Path.GetFullPath(path));
        Record("saved_save", $"SaveAs({Path.GetFileName(path)})", saved ? "true" : "false", saved ? "PASS" : "FAIL");
        InspectPart(doc5, doc7, "after-save");
        TryAddRow(doc5, doc7, "after-save", description ? "SPC.502.001" : "SPC.501.001",
            createDescriptionIfMissing: !description);
        doc7.Close(DocumentCloseOptions.kdDoNotSaveChanges);
    }

    /// <summary>A document opened from a file on disk; <paramref name="inactiveFirst"/> opens another document
    /// first so the write of an INACTIVE document is measured apart from an active one.</summary>
    private void OpenSavedPart(string path, bool inactiveFirst, string marking, bool visible = false)
    {
        if (!File.Exists(path))
        {
            Record("open_file", "файл модели существует", path, "FAIL");
            return;
        }

        var doc5 = (ksDocument3D)_app5!.Document3D();
        var opened = doc5.Open(Path.GetFullPath(path), !visible);
        Record("open", $"ksDocument3D.Open({Path.GetFileName(path)}, invisible={!visible})", opened ? "true" : "false",
            opened ? "PASS" : "FAIL");
        if (!opened)
        {
            return;
        }

        var doc7 = _app5.TransferInterface(doc5, (int)ksAPITypeEnum.ksAPI7Dual, 0) as IKompasDocument
            ?? throw new InvalidOperationException("TransferInterface не дал IKompasDocument");
        InspectPart(doc5, doc7, "opened");

        IKompasDocument? other = null;
        if (inactiveFirst)
        {
            other = NewDocument(isDetail: true).Doc7;
            Record("open_inactive", "открытый документ перестал быть активным", Safe(() => doc7.Active), "INFO");
            InspectPart(doc5, doc7, "inactive");
            TryAddRow(doc5, doc7, "inactive", marking, createDescriptionIfMissing: true);
        }

        Activate(doc7, "activated");
        InspectPart(doc5, doc7, "activated");
        TryAddRow(doc5, doc7, "activated", marking + "-A", createDescriptionIfMissing: true);
        other?.Close(DocumentCloseOptions.kdDoNotSaveChanges);
        doc7.Close(DocumentCloseOptions.kdDoNotSaveChanges);
    }

    /// <summary>Makes the document active: first through its own documented <c>Active</c> setter, then
    /// through <c>IApplication.ActiveDocument</c> if the document still reports itself inactive.</summary>
    /// <remarks>DOC: <c>ikompasdocument_active.html</c> («Установить можно только значение TRUE»),
    /// <c>iapplication_activedocument.html</c>. History: docs/decisions/bom.md#spec-add-row</remarks>
    private void Activate(IKompasDocument doc7, string label)
    {
        Record($"{label}_before", "IKompasDocument.Active до активации", Safe(() => doc7.Active), "INFO");
        if (Safe(() => doc7.Active) == "True")
        {
            return;
        }

        try
        {
            doc7.Active = true;
            Record($"{label}_after_document_property", "IKompasDocument.Active = TRUE", Safe(() => doc7.Active), "INFO");
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Record($"{label}_document_property", "IKompasDocument.Active = TRUE", Describe(ex), "FAIL");
        }

        if (Safe(() => doc7.Active) == "True")
        {
            return;
        }

        try
        {
            _app7!.ActiveDocument = doc7;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Record($"{label}_set", "IApplication.ActiveDocument = документ", Describe(ex), "FAIL");
            return;
        }

        Record($"{label}_after", "IApplication.ActiveDocument = документ", Safe(() => doc7.Active), "INFO");
    }

    /// <summary>Every documented property that could tell a document with a file from one without.</summary>
    private void InspectPart(ksDocument3D doc5, IKompasDocument doc7, string label)
    {
        ISpecificationDescriptions? descriptions = null;
        try
        {
            descriptions = doc7.SpecificationDescriptions;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Record($"{label}_descriptions", "IKompasDocument.SpecificationDescriptions", Describe(ex), "FAIL");
        }

        Record($"{label}_doc_active", "IKompasDocument.Active", Safe(() => doc7.Active), "INFO");
        Record($"{label}_descriptions", "число описаний спецификации",
            descriptions is null ? "коллекция null" : Safe(() => descriptions.Count) ?? "?", "INFO");
        if (descriptions is null)
        {
            return;
        }

        ISpecificationDescription? description = null;
        try
        {
            description = descriptions.Active;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Record($"{label}_description", "ISpecificationDescriptions.Active", Describe(ex), "FAIL");
        }

        Record($"{label}_description", "текущее описание спецификации",
            description is null ? "null" : $"StyleID={Safe(() => description.StyleID)}, "
                + $"LayoutName={Safe(() => description.LayoutName) ?? "<null>"}", "INFO");
        var specification = doc5.GetSpecification() as ksSpecification;
        Record($"{label}_api5_specification", "ksDocument3D.GetSpecification()",
            specification is null ? "null" : "ksSpecification", "INFO");
        if (description is null)
        {
            return;
        }

        var sections = StyleSections(description);
        Record($"{label}_sections", "разделы стиля описания",
            $"{sections.Count}: " + string.Join("; ", sections.Select(section => $"{section.Number}={section.Name}")),
            sections.Count > 0 ? "PASS" : "INFO");
        Record($"{label}_style_compare", "CompareStyleWithLibStyle (0 - совпадает, 1 - отличается, -1 - не найден)",
            Safe(() => description.CompareStyleWithLibStyle()), "INFO");
        Record($"{label}_style_id", "ISpecificationStyle.StyleID1", Safe(() => description.SpecificationStyle?.StyleID1),
            "INFO");
        Record($"{label}_need_rebuild", "NeedRebuild", Safe(() => description.NeedRebuild), "INFO");
        Record($"{label}_show_on_sheet", "ShowOnSheet", Safe(() => description.ShowOnSheet), "INFO");
        Record($"{label}_baseobjects", "ISpecificationDescription.BaseObjects.Count",
            description.BaseObjects is ISpecificationBaseObjects baseObjects ? Safe(() => baseObjects.Count) : "null",
            "INFO");
        Record($"{label}_objects", "ISpecificationDescription.Objects.Count",
            ObjectsOf(description.Objects).Count.ToString(CultureInfo.InvariantCulture), "INFO");
    }

    /// <summary>The row write of the tool, step by step: description, Add, fields, Update, API5 pointer.</summary>
    /// <remarks>DOC: <c>ispecificationbaseobjects_add.html</c> («После вызова метода Add объект будет
    /// добавлен в коллекцию, но в документе не появится»), <c>ispecificationobject_update.html</c>,
    /// <c>ksspecification_ksgetspcobject.html</c>. History: docs/decisions/bom.md#spec-add-row</remarks>
    private void TryAddRow(ksDocument3D doc5, IKompasDocument doc7, string label, string marking,
        bool createDescriptionIfMissing)
    {
        var description = doc7.SpecificationDescriptions?.Active;
        if (description is null && createDescriptionIfMissing)
        {
            description = doc7.SpecificationDescriptions?.Add(string.Empty, 0, string.Empty);
            Record($"{label}_description_add", "Add(\"\", 0, \"\") вместо отсутствующего описания",
                description is null ? "null" : "создано", description is null ? "FAIL" : "PASS");
            if (description is null)
            {
                return;
            }

            var createdSections = StyleSections(description);
            Record($"{label}_created_sections", "разделы стиля СОЗДАННОГО описания",
                $"{createdSections.Count}: "
                + string.Join("; ", createdSections.Select(section => $"{section.Number}={section.Name}")),
                createdSections.Count > 0 ? "PASS" : "INFO");
        }

        if (description?.BaseObjects is not ISpecificationBaseObjects baseObjects)
        {
            Record($"{label}_baseobjects", "ISpecificationDescription.BaseObjects", "нет", "FAIL");
            return;
        }

        var countBefore = Safe(() => baseObjects.Count);
        ISpecificationBaseObject? created = null;
        try
        {
            created = baseObjects.Add(SavedSection, 0);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Record($"{label}_add", $"BaseObjects.Add({SavedSection}, 0)", Describe(ex), "FAIL");
        }

        Record($"{label}_add", $"BaseObjects.Add({SavedSection}, 0) даёт объект",
            created is null ? "null" : "ISpecificationBaseObject", created is null ? "FAIL" : "PASS");
        Record($"{label}_count_after_add", "BaseObjects.Count до и после Add",
            $"{countBefore} -> {Safe(() => baseObjects.Count)}", "INFO");
        Record($"{label}_objects_after_add", "Objects.Count после Add",
            ObjectsOf(description.Objects).Count.ToString(CultureInfo.InvariantCulture), "INFO");
        if (created is null)
        {
            return;
        }

        SetText(created, ksSpecificationColumnTypeEnum.ksSColumnMark, marking);
        SetText(created, ksSpecificationColumnTypeEnum.ksSColumnName, SavedName);
        SetText(created, ksSpecificationColumnTypeEnum.ksSColumnCount, SavedQuantity);
        var updated = created.Update();
        Record($"{label}_update", "ISpecificationObject.Update()", updated.ToString(), updated ? "PASS" : "FAIL");
        var unique = (double)created.UniqueNumber;
        var specification = doc5.GetSpecification() as ksSpecification;
        var pointer = specification?.ksGetSpcObject(unique) ?? 0;
        Record($"{label}_api5_pointer", $"ksGetSpcObject({unique.ToString(CultureInfo.InvariantCulture)})",
            pointer.ToString(CultureInfo.InvariantCulture), pointer != 0 ? "PASS" : "FAIL");
        Record($"{label}_objects_after_update", "Objects.Count после Update",
            ObjectsOf(description.Objects).Count.ToString(CultureInfo.InvariantCulture), "INFO");
    }
}
