# Карта развития: пробелы и справка КОМПАС (наряд `ROADMAP_DOC_GAPS`, 06.12.2026)

Источник задания - поправка плана сто двадцать пятая (02.12.2026), пункт 1: каждому пробелу карты -
страница справки v24 и v25 либо исключение из карты. Это исследование: `src/` не менялся, `<Version>`
не поднимался, тег и релиз не делались. Ниже - вердикт по шести пунктам, дословные цитаты (одна-две на
пункт), страница-источник и оценка наряда по правилам `AGENTS.md`. Пробы на стенде не запускались:
вопрос каждого пункта решается чтением, а переживание связи строки с компонентом уже измерено нарядом
`SPEC_SPW_LINK_ROW_0_15` (`docs/decisions/bom.md#spec-spw-link-row`), и повторять доказанное запрещено.

## <a id="method"></a>Как проверено

- **Снимок по проводу.** Зеркало v24 не содержало 25 нужных страниц API7; их тексты были только в
  зеркале v25. Страницы v24 сняты тем же способом, что прежние снимки, в
  `reference/kompas-sdk-v24/docs-wire-20261206-roadmap/`: 26 имён, 25 ответов `200`, одно имя
  (`ikompasdocument3d1_addvariable`) - `404`; отрицательные контроли `isymbols2dcontainer_positionleaders`
  и `ipositionleader_create` - `404`. Скрипт - `_fetch_docs_wire_20261206_roadmap.py`, отчёт -
  `wire-report.json`. Каталог `reference/` не публикуется.
- **Сверка v24 и v25.** 24 страницы сверены построчно (текст без навигации): текст членов совпал;
  различие одно - хлебные крошки `iassociationviewelements_projectpositions` («Виды, зоны, слои» в v25
  против «Виды и слои» в v24). Различий формулировок, ограничений и примечаний не найдено.
- **Имена, а не память.** Перечень интерфейсов собран по ссылкам зеркала и по `obj3dtype.html`
  (`o3d_positionLeader3D` = 89 → `IPositionLeader`, `o3d_leader3D` = 86 → `ILeader`), а не по TLB.
- **Что продукт уже умеет** проверено по `docs/TOOLS.md` и записям решений:
  `docs/decisions/bom.md#spec-spw`, `#spec-spw-row-write`, `#spec-spw-columns`, `#spec-spw-link-row`;
  `docs/decisions/assembly-ext.md#nested-components`, `#nested-implemented`;
  `docs/decisions/adapter-sketch.md#sketch-dimension`, `#sketch-dimension-kinds`.

## <a id="assembly-drawing"></a>1. Сборочный чертёж

**Вердикт: маршрут есть** - по всем трём частям (виды сборки, позиционные линии-выноски, связь позиций
с объектами спецификации).

**Виды сборки.** `IViews.AddStandartViews(FileName, ProjectionName, ProjectionsTypes, X, Y, Scale, DX,
DY)` принимает `FileName` - «имя файла модели-источника для проекции»
(`iviews_addstandartviews.html`), а `IAssociationView.SourceFileName` называет файл точнее:
«Свойство позволяет получить и установить полное имя файла модели или сборки, для которой создан
ассоциативный вид» (`iassociationview_sourcefilename.html`). Сборка как источник вида названа прямо.
Инструмент продукта `kompas_create_drawing_views` уже общий: поле `source_path` - «абсолютный путь к
файлу модели», отдельного признака «деталь» в схеме нет.

**Позиционные линии-выноски.** Два входа, оба документированы:

- 3D: `ISymbols3DContainer.Leaders3D` → `ILeaders3D.Add(DimType)`; среди типов -
  `o3d_positionLeader3D` = 89 «Обозначение позиции 3D» (`ileaders3d_add.html`), и «После получения
  нового интерфейса нужно задать параметры и вызвать метод `IModelObject::Update`». Свойства -
  дополнительный интерфейс `IPositionLeader` («Дополнительный интерфейс для IBaseLeader и
  IBaseLeader3D», `ipositionleader.html`): `Positions` - «Свойство позволяет получить интерфейс текста
  позиций» (`ipositionleader_positions.html`), привязка к объекту - `IBaseLeader3D.PositionObject`,
  «объект, на котором будет располагаться плоскость объекта» (`ibaseleader3d_positionobject.html`),
  точка - `SetPosition(x, y, z)`.
- 2D: `ISymbols2DContainer.Leaders` → `ILeaders.Add(DrawingObjectTypeEnum)`; тип `ksDrPosLeader` = 21
  «Линия-выноска для обозначения позиции» (`ileaders_add.html`), параметры - тот же `IPositionLeader`;
  API5-дорога того же объекта - `ksDocument2D.ksPositionLeader(ksPosLeaderParam)`
  (`ksdocument2d_kspositionleader.html`).
- **Проекция в вид.** `IAssociationViewElements.ProjectPositions` - «Свойство позволяет устанавливать и
  получать признак передачи в вид обозначений позиций» (`iassociationviewelements_projectpositions.html`).
  Позиции сборки, созданные в 3D, попадают в ассоциативный вид этой передачей, а не рисуются в 2D
  заново.

**Связь позиций с объектами спецификации.** `ISpecificationBaseObject.Geometry` - «У базового объекта
СП может быть установлена геометрия, которая ассоциируется с данным объектом… Для 3D документа это
массив объектов: `IPart7` (может быть один компонент), `IBody7` (тела верхнего уровня сборки),
`IPositionLeader` (обозначения позиций верхнего уровня сборки)» (`ispecificationbaseobject_geometry.html`);
для 2D документа это массив `IDrawingObject`, то есть позиционная линия-выноска чертежа. Обратный
вопрос - `ISpecificationBaseObjects.GetSpecificationObjectsForGeom`: «По присланной геометрии получить
массив базовых объектов спецификации, содержащих эту геометрию»
(`ispecificationbaseobjects_getspecificationobjectsforgeom.html`). Что объект спецификации живёт
вместе с геометрией, подтверждает `ISpecificationTuning.DeleteSpcObjectOnDeleteGeometry`: «TRUE - в
результате удаления графического объекта из чертежа должны удаляться соответствующие объекты
спецификации» (`ispecificationtuning_deletespcobjectondeletegeometry.html`).

**Оценка наряда.** Часть «виды сборки» - `PATCH`: контракт не меняется, нужны строка приёмки (вид из
`.a3d`) и проверка, что `kompas_create_drawing_views` сборку принимает; `--all` не нужен, если правка
остаётся в приборе. Части «позиционные выноски» и «связь с объектами спецификации» - `MINOR`: новый
инструмент позиционной выноски 3D (создание/чтение: тип, текст позиций, объект-опора, точка) и/или 2D,
поле `project_positions` у вида (чтение и запись, `IAssociationViewElements`), необязательное поле
`geometry_ref` у `kompas_specification_add_row` и публикация `geometry` у чтения строк. Нужен `--all`
на обеих версиях (`src/` меняется). **Ограничение, названное справкой:** `IPositionLeader` как геометрия
строки - только «обозначения позиций верхнего уровня сборки», вложенные не принимаются.

**Измерено 10.12.2026 (наряд `KIT_ASM_DRAWING_0_19`).** Пункт проверен по частям, и части разошлись:

- **Виды сборки: работают без правок продукта.** `kompas_create_drawing_views` по сохранённому
  `.a3d` создал три вида, и у КАЖДОГО ассоциативного вида `source_path` прочитан равным пути `.a3d` -
  доказательство обратным чтением (`IAssociationView.SourceFileName`), а не успехом вызова. Строки
  прибора - `DRW-01.views.assembly.from_a3d` и `.read_fields`; замер - `scripts/probe-assembly-drawing.py`.
- **Обозначение позиции создаётся, но цель ему не приписывается документированными членами.**
  `ILeaders3D.Add(o3d_positionLeader3D)` создаёт объект (счётчик коллекции 0 → 1), `IPositionLeader.
  Positions.Str` пишется и читается обратно, `Update()` отвечает TRUE. Но: `IBaseLeader3D.PositionObject`
  и `SetPosition(x, y, z)` отвечают TRUE и НЕ оставляют следа - перечитанное обозначение не отдаёт
  объекта-опоры, `GetPosition` читает `0, 0, 0`; `IBranchs3D.AddBranchByPoint(x, y, z, объект)` и
  `IBranchs3D.AddBranch(points, объект)` отвечают FALSE на компонент, на `null` и на массив точек
  (3 и 6 координат), при всех трёх `IBaseLeader3D.BasePlane` (`o3d_planeXOY/XOZ/YOZ`). Ветвей у
  обозначения остаётся 0, то есть у него нет геометрии.
- **Передача в вид проверить не на чем, и это тоже измерено.** `IAssociationViewElements.ProjectPositions`
  пишется и перечитывается (`False` → `True`, `project_positions_changed` PASS), но `ISymbols2DContainer.
  Leaders` вида остаётся пустым - и до, и после `kompas_rebuild_drawing_views`. Без цели у обозначения
  передавать в вид нечего.
- **Следствие для пункта 3.** Связь строки с обозначением (`geometry_ref` → `ISpecificationBaseObject.
  Geometry`) опирается на обозначение как геометрию строки; обозначения без геометрии она связала бы
  только формально, поэтому вместе с пунктом 2 снят и пункт 3.

**Требование снято** (`AGENTS.md`: документированного маршрута к годному входу нет - не обходить).
Инструмент `kompas_create_position_leader`, поле `project_positions` у вида и поле `geometry_ref` у
строки НЕ добавлены: маршрут, который создаёт объект без цели, клиенту не обещается. Названное
ограничение справки (только обозначения верхнего уровня) к делу не относится - отказ приходит раньше,
на приписывании цели.


## <a id="spw-create"></a>2. Создание `.spw` с нуля

**Вердикт: маршрут есть** - и создание, и подключение к сборке или чертежу.

**Создание.** `IDocuments.Add(Type, Visible)` - «Создать новый документ и добавить его в коллекцию»
(`idocuments_add.html`), тип `ksDocumentSpecification` = 3 «Спецификация» (`documenttypeenum.html`).
API5-дорога - `ksSpcDocument.ksCreateDocument(ksDocumentParam)`; примечание: «Документ становится
текущим (видимым или не видимым)» (`ksspcdocument_kscreatedocument.html`). Продукт уже создаёт
документы через `IDocuments.Add` (`kompas_create_document`), вид `specification` в перечне отсутствует.

**Подключение.** `ISpecificationDescription.SpecificationDocumentName` - «Свойство позволяет получить и
установить полное имя файла документа спецификации подключенной к данному чертежу или сборке. Доступно
только для чертежа или сборки», и «После изменения параметров оформления нужно вызвать метод `Update`»
(`ispecificationdescription_specificationdocumentname.html`). Режим связи -
`ISpecificationTuning.LinkType`: «slOnlyObjects - при сохранении подключенного чертежа, в который
внесены изменения, касающиеся спецификации (созданы или отредактированы объекты спецификации), эти
изменения будут переданы в спецификацию», «slWithPositionCalculate - после передачи изменений из
чертежа в спецификацию в ней будет автоматически произведен расчет номеров позиций… и новые номера
позиций будут переданы в чертеж» (`ispecificationtuning_linktype.html`). Синхронизация -
`IDocuments.DocumentSynchronize`, «Реализовано только для спецификации»
(`idocuments_documentsynchronize.html`); обратная сторона - `ISpecificationDocument.AttachedDocuments`.

**Оценка наряда.** `MINOR`: значение `specification` у `kompas_create_document` (аддитивное) и
необязательные поля подключения (`specification_document_name`, `link_type`) либо отдельный инструмент
подключения; `DocumentSynchronize` - чтение/запись признака. `--all` на обеих версиях. Создание
документа без стиля справкой не описано (страница `IDocuments.Add` называет только тип и видимость) -
это `ASSUMPTION:` наряда реализации, а не догадка в этом решении.

**Реализовано 09.12.2026** (наряд `KIT_DOC_GAPS_0_19`): вид `specification` у
`kompas_create_document`, отдельный инструмент `kompas_link_specification`
(`SpecificationDocumentName` + `LinkType`), чтение связи полем `link` у `kompas_get_specification`.
Строки `SPEC-10.spw_create_save_reopen` и `SPEC-11.link_model_to_spw` измерили создание `.spw` с нуля,
строку после сохранения и переоткрытия и связь сборки с `.spw`. **Названная нормализация:** запрос
`only_objects` перечитывается как `with_position_calculate`, когда у раздела стиля включён пересчёт
позиций (`PutPosition = TRUE`); связь при этом установлена, и ответ несёт прочитанный режим рядом с
запрошенным. Решение - `docs/decisions/bom.md#spec-create`, `#spec-link`.

## <a id="spec-row-component"></a>3. Связь строки спецификации с компонентом

**Вердикт: исключён.**

Маршрут документирован и даже обещает сохранение: `ISpecificationBaseObjects.AddWithParam(Param,
PropertyObject, FillText, Geometry)`, где `PropertyObject` - «объект, связываемый с объектом
спецификации `IPropertyKeeper`»; примечание: «объект спецификации и объект будут иметь общий ключ
информационного объекта. Данные будут сохраняться в общем блоке свойств в метаданных»
(`ispecificationbaseobjects_addwithparam.html`). Вход в `IPropertyKeeper` - `QueryInterface` у `IPart7`
(`ipropertykeeper.html`). Рядом - документированный флаг компонента `IPart7.CreateSpcObjects`:
«Объекты удаляются при перестроении спецификации, если у компонента выключен данный флаг»
(`ipart7_createspcobjects.html`).

**Условие сохранения справка не даёт.** Единственное утверждение о сохранении - «в метаданных»; ни
одна страница не называет условия, при котором общий ключ попадает в файл. Измерение наряда
`SPEC_SPW_LINK_ROW_0_15` (`docs/decisions/bom.md#spec-spw-link-row`) этому утверждению противоречит: ключ строки равен ключу
компонента в СЕАНСЕ, но после `Save()` и переоткрытия - «0 из 5» строк модели и «0 из 2» строк `.spw`,
при обоих значениях `fill_text`, при втором сохранении и при перестроении. Флаг `CreateSpcObjects` в том
замере не трогался, и его влияние на переживание ключа НЕ измерено; он говорит об удалении объектов при
перестроении, а не о записи ключа в файл, поэтому основанием для «маршрут есть» служить не может.

**Причина исключения: справка не даёт условия, при котором общий ключ строки попадает в файл, а
измерение показывает, что он не переживает сохранение, - выдать связанную строку за сохраняемую
нельзя.** Инструмент `kompas_specification_add_linked_row` не заводится; исключённый пункт в долг и в
«отложенное» не переносится (`AGENTS.md`). Документная связь `.spw` с моделью (`LinkType`, пункт 2) -
другой механизм: он передаёт изменения при сохранении и не делает ключ отдельной строки устойчивым.

## <a id="component-variables"></a>4. Переменные компонента сборки

**Вердикт: маршрут есть** - чтение прямое, запись через документ-источник компонента.

**Чтение.** `IPart7.VariableTable` - свойство «только для чтения», даёт `IVariableTable`
(`ipart7_variabletable.html`); тот же интерфейс «позволяет считывать, изменять, добавлять параметры
таблицы переменных компонента, применять параметры из таблицы переменных к компоненту» и берётся «от
интерфейса `IPart7`, используя свойство `IPart7::VariableTable`» (`ivariabletable.html`). Чтение строк -
`RowsCount`, `VarName(column)`, `Cell(rIndex, cIndex)`, `Comment`.

**Запись в таблицу ВСТАВЛЕННОГО компонента не документирована.** Та же страница: «Доступно
редактирование таблицы переменных только верхнего компонента» (`ivariabletable.html`); `Cell` -
«Установка свойства доступна только для верхнего компонента» (`ivariabletable_cell.html`); `ApplyVars` -
«Метод доступен только для верхнего компонента» (`ivariabletable_applyvars.html`); `AddRow` и
`VarName` (запись) - то же. Это документированное ограничение, а не пробел поиска.

**Запись через документ-источник.** `IPart7` даёт два документированных входа в документ компонента:
`OpenSourceDocument(IOpenDocumentParam)` - «Открытие документа-источника на редактирование», возвращает
`IKompasDocument3D` (`ipart7_opensourcedocument.html`), и `BeginEdit(IOpenDocumentParam)` /
`EndEdit()` - «Войти в режим редактирования компонента сборки» / «Завершить процесс редактирования
компонента сборки» (`ipart7_beginedit.html`, `ipart7_endedit.html`). В полученном документе верхний
компонент - сам компонент, и его таблица переменных попадает под правило «только верхнего компонента»;
значение и выражение пишутся `IVariable7.Value` и `IVariable7.Expression` («Свойство позволяет
устанавливать и получать выражение», `ivariable7_expression.html`).

**Оценка наряда.** `MINOR`: необязательный `component_ref` у `kompas_list_variables` (чтение таблицы
компонента) и у `kompas_set_variable` (запись через документ-источник, с сохранением файла компонента и
перечитыванием). Запись обязана быть замерена до кода: правка через `OpenSourceDocument` - документированный
вход, но переживание её сохранением на вставленном компоненте не измерялось (в отличие от размещения,
где измерено `docs/decisions/assembly-ext.md#nested-implemented`). `--all` на обеих версиях.

## <a id="sketch-dimension-variable"></a>5. Размер эскиза, управляемый переменной

**Вердикт: маршрут есть.** Продукт уже ставит управляющий размер через `ksCDimWithVariable`
(`docs/decisions/adapter-sketch.md#sketch-dimension`, `#sketch-dimension-kinds`), но имя переменной назначает ядро, а выражения у
инструмента нет.

- **Имя переменной.** `IParametriticConstraint.Variable` - «Свойство позволяет установить и получить имя
  переменной. Используется только для ограничения "Размер с переменной" (`ksCDimWithVariable`)»;
  «При создании ограничения `ksCDimWithVariable` автоматически присваивается уникальное имя переменной.
  При установке своего имени нужно следить за уникальностью имени самостоятельно»
  (`iparametriticconstraint_variable.html`).
- **Выражение.** `IParametriticConstraint.Expression` - «Свойство позволяет установить и получить
  выражение. Используется только для ограничения "Размер с переменной" (`ksCDimWithVariable`)»
  (`iparametriticconstraint_expression.html`). Оба свойства: «Изменение параметра возможно на этапе
  создания ограничения»; «Если необходимо отредактировать параметрическое ограничение, то его нужно
  удалить и создать новое с нужными параметрами» (`iparametriticconstraint.html`).
- **Чтение привязки.** `ksDocument2D.ksGetDimensionVariableName(dimObj)` - «Получить имя
  параметрической переменной, связанной с размером» (`ksdocument2d_ksgetdimensionvariablename.html`);
  у 3D-размера - `ISymbols3DContainer.GetDimensionVariable(Dimension)`
  (`isymbols3dcontainer_getdimensionvariable.html`).
- **Переменные документа** (если выражение ссылается на них): `IVariable7.Expression`, таблица -
  `IVariableTable`, у детали - `IPart7.AddVariable(Name, Value, Note)` («добавить переменную в массив
  переменных и документ», `ipart7_addvariable.html`).

**Оценка наряда.** `MINOR`: необязательные `variable_name` и `expression` у
`kompas_create_sketch_dimension` (задаются ДО `Create()`, взаимоисключающие с `value_*`), публикация
`variable` и `expression` в чтении ограничений (`kompas_list_sketch_constraints` уже читает `Variable`).
Перепривязка СУЩЕСТВУЮЩЕГО размера не документирована - удалить и создать заново; это `LIMIT:` описания,
а не отложенная возможность. `--all` на обеих версиях.

**Реализовано 09.12.2026** (наряд `KIT_DOC_GAPS_0_19`): поля `variable_name` и `expression` у
`kompas_create_sketch_dimension`, имя переменной и выражение пишутся до `Create()`; строка
`SKC.48.dimension_variable_binding` измерила `d1`/`L`, длину `40 → 50` при `L=50`, `60` после `L=60` и
переживание связи сохранением и переоткрытием. Решение и маршрут - `docs/decisions/adapter-sketch.md#sketch-dimension-variable`.

## <a id="nested-assembly"></a>6. Вложенные сборки

**Вердикт пересмотрен измерением 09.12.2026 (наряд `KIT_DOC_GAPS_0_19`): сопряжения через уровни
ИСКЛЮЧЕНЫ — документированного маршрута к грани вложенного компонента нет.** Вставка, обход дерева,
адрес второго уровня, размещение и замена остаются реализованными и измеренными
(`docs/decisions/assembly-ext.md#nested-components`, `#nested-implemented`).

**Почему вердикт снят.** Грань для сопряжения берётся из `ksPart.BodyCollection() → ksBody.FaceCollection()`
— это API5-маршрут по ПЛОСКОМУ `ksDocument3D.PartCollection(true)`, а вложенный компонент в нём не
адресуется: адрес продукта — путь индексов `IPart7.Parts`, и число тел и граней у него не читается
(названо в `kompas_list_components`). На стороне API7 `IPart7` реализует `IModelContainer`, но коллекции
тел у него нет; тело берётся `GetBodyById`/`FindBody` по идентификатору, а документированного источника
этого идентификатора для вложенного компонента справка не называет. Собирать грань из двух
документированных половин здесь нечего: второй половины (грани вложенного компонента как `IModelObject`)
нет ни на одной из дорог. Поэтому требование «сопряжение с гранью компонента подсборки» удаляется, а не
обходится: `AGENTS.md` запрещает подбирать недокументированные постановки.

**Замер, который это подтверждает.** Строка `ASM.11.nested_mate_measurement` группы `asm_nested`
вызывает `kompas_create_mate` на вложенном компоненте: вызов отвергается `CAPABILITY_UNAVAILABLE` ДО
записи, а число сопряжений не меняется. Это граница адреса, названная продуктом; чтение сопряжений
(`kompas_list_mates`) на верхней сборке работает и после отказа.

**Что осталось от пункта.** Вставка подсборки, обход дерева, размещение и замена вложенного компонента —
`PATCH`-объём (`docs/decisions/assembly-ext.md#nested-implemented`); новых инструментов они не требуют.
Сопряжения через уровни в долг и в «отложенное» не переносятся (`AGENTS.md`).

## <a id="kit"></a>Сквозной комплект документации (пункт 4 карты)

Сценарий идёт от деталей к сборке, проверке пересечений, чертежу и спецификации; каждый шаг -
существующий инструмент или пункт «маршрут есть» этого решения. Числа и допуски проверок - в приёмке
наряда комплекта, не здесь.

| № | Шаг | Чем | Что доказывает |
|---:|---|---|---|
| 1 | Деталь A: эскиз, выдавливание, отверстие, фаска | `kompas_create_document(part)`, `kompas_create_sketch`, `kompas_extrude`, `kompas_hole`, `kompas_chamfer` | тело и дерево построения читаются (`kompas_get_context`, `kompas_list_features`) |
| 2 | Деталь A параметрическая: переменная, привязка параметра операции, размер эскиза с переменной | `kompas_create_variable`, `kompas_bind_parameter`, `kompas_create_sketch_dimension` (пункт 5) | правка переменной меняет геометрию; переживание сохранением |
| 3 | Деталь B тем же путём; материал и цвет | те же + `kompas_set_material`, `kompas_set_color` | свойства читаются обратно |
| 4 | Сборка: вставка A и B, размещение, сопряжение, параметр сопряжения | `kompas_create_document(assembly)`, `kompas_insert_component`, `kompas_set_component_placement`, `kompas_create_mate`, `kompas_set_mate_parameter` | `kompas_list_mates` и `kompas_get_component_properties` подтверждают |
| 5 | Подсборка и сопряжение через уровень | пункт 6: `kompas_insert_component` подсборки, `kompas_list_components`, `kompas_create_mate` | вложенный адрес и сопряжение переживают сохранение |
| 6 | Проверка пересечений и зазоров | `kompas_check_interference`, `kompas_measure_gap` | отчёт без пересечений и минимальный зазор |
| 7 | Спецификация модели: строки, позиции, связь позиции со строкой | `kompas_specification_add_row`, `kompas_specification_edit_row`, `kompas_get_specification`, `geometry_ref` (пункт 1) | строка и её геометрия читаются обратно; позицию ставит документ (`docs/decisions/bom.md#spec-spw-columns`) |
| 8 | Позиционные выноски сборки и их передача в вид | пункт 1: выноска 3D, `project_positions` | `kompas_list_drawing_views` видит вид, выноски читаются |
| 9 | Чертёж: виды сборки, основная надпись, размеры, выгрузка | `kompas_create_document(drawing)`, `kompas_create_drawing_views` (`source_path` = `.a3d`), `kompas_set_title_block`, `kompas_add_dimension`, `kompas_export_drawing`, `kompas_export_image` | вид из сборки, надпись и выгрузка |
| 10 | Документ-спецификация `.spw` с нуля и подключение к сборке | пункт 2: `kompas_create_document(specification)`, подключение (`SpecificationDocumentName`, `LinkType`), `kompas_save_document` | строки `.spw` после сохранения и переоткрытия; связь с моделью |
| 11 | Итог комплекта: BOM и файлы | `kompas_get_bom`, `kompas_save_document` | состав сборки совпадает со спецификацией |

Пункт 3 в комплект не входит: связанная строка, созданная `AddWithParam`, не переживает сохранение.
Связь «компонент - позиция - строка» в комплекте идёт документированной цепочкой: `PositionObject`
выноски (компонент) → `Geometry` строки (выноска).

## <a id="uncertain"></a>Где вердикт держится на трактовке

- **Пункт 6, сопряжения через уровни.** Трактовка снята измерением 09.12.2026: грани вложенного
  компонента нет ни на API5-дороге (плоский `PartCollection`), ни на API7 (у `IPart7` нет коллекции тел;
  `GetBodyById` требует идентификатора, документированного источника которого для вложенного компонента
  нет). Пункт исключён, а не перенесён в долг; см. раздел 6.
- **Пункт 4, запись.** «Только верхнего компонента» прочитано как «верхний компонент ТОГО документа,
  который открыт»; поэтому запись через `OpenSourceDocument`/`BeginEdit` считается документированной.
  Если техлид прочитает иначе, запись исключается, а чтение остаётся.
- **Пункт 1, `ProjectPositions`.** Свойство названо признаком передачи обозначений позиций в вид; что
  оно передаёт именно 3D-выноски сборки, а не только 2D-объекты, страница не уточняет.

## <a id="not-measured"></a>Что не измерено

- Переживание сохранением: позиционная выноска и её `PositionObject`; `Geometry` строки спецификации;
  `project_positions`; переменные компонента, записанные через `OpenSourceDocument`. Связь `.spw` и
  привязка размера к переменной измерены 09.12.2026 (разделы 2 и 5).
- Влияние `IPart7.CreateSpcObjects` на переживание общего ключа строки (в замере
  `SPEC_SPW_LINK_ROW_0_15` флаг не трогался; страница говорит об удалении при перестроении).

Создание `.spw` без стиля измерено 09.12.2026: `IDocuments.Add(ksDocumentSpecification)` создаёт документ
с умолчанием ядра, строка пишется и переживает сохранение (раздел 2).

Всё перечисленное - вход нарядов реализации (проверяется приёмкой каждого), а не основание считать
возможность уже работающей.
