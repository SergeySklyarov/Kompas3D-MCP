# Решения по блоку «спецификация / BOM по сборке»

История решений и ссылки на страницы справки. Код сюда не переносится: в коде остаётся строка
`History: docs/decisions/bom.md#<якорь>`.

Страницы сняты 26.10.2026 нарядом `BOM_RESEARCH` в `reference/kompas-sdk-v24/docs-wire-20261026-bom/`
(735 страниц: поддеревья `spec_work.html`, `ksspcdocument.html`, `ksspecification.html` плюс
семейства `ipropertykeeper`, `iproductdatamanager`, `iembodiment`, `iparts7`, `kspartcollection`,
перечисления раздела и признака использования в спецификации). Сценарий съёмки -
`reference/kompas-sdk-v24/_fetch_docs_wire_20261026_bom.py`, отрицательный контроль - 404 на четыре
выдуманных имени.

## #routes — что документировано

Уровень (а) — BOM, который MCP собирает сам из дерева сборки и свойств компонентов:

| Возможность | Интерфейс и член | Страница | Программный маршрут |
|---|---|---|---|
| экземпляры верхнего уровня | `ksDocument3D.PartCollection(bool)` → `ksPartCollection.GetCount/GetByIndex` | `kspartcollection_getcount.html`, `kspartcollection_getbyindex.html` | есть |
| обозначение, наименование, материал | `ksPart.marking`, `.name`, `.material` | `kspart_props.html` | есть |
| фильтр «скрытый» | `ksPart.hidden`, `SetHidden(bool)` | `kspart_hidden.html` | есть, чтение и запись |
| фильтр «исключён из расчёта» | `ksPart.excluded`, `SetExcluded(bool)` | `kspart_excluded.html` | есть, чтение и запись |
| признак стандартного изделия | `ksPart.standardComponent` | `kspart_props.html` | есть |
| файл компонента (полный путь) | `ksPart.fileName` | `kspart_props.html` | есть |
| вставка компонента из файла | `IPart7.Parts` → `IParts7.AddFromFile(FileName, ExternalFile, Redraw)` | `iparts7_addfromfile.html` | есть |
| признак использования в спецификации | `IProductDataManager.ObjectSpcUsed(PropObject, SpcUsed)`; сам менеджер — `QueryInterface` у `IKompasDocument` | `iproductdatamanager_objectspcused.html`, `iproductdatamanager.html` | есть (значения — `ksSpcUsedTypeEnum`) |
| исполнения | `IEmbodiment`, `IEmbodimentsManager` | `iembodiment.html` | интерфейс есть; точка входа (`IEmbodimentsManager`) страницей не подтверждена |
| номера системных свойств | `SystemPropertyType`: 4 Обозначение, 5 Наименование, 6 Количество, 15 Позиция, 20 Раздел спецификации | `systempropertytype.html` | значения есть, применение в COM не подтверждено (см. ниже) |
| чтение значения свойства по объекту `IProperty` | `IPropertyKeeper.GetPropertyValue(Property, Value, BaseUnit, FromSource)` | `ipropertykeeper_getpropertyvalue.html` | есть; `IProperty` берётся у `IPropertyMng`, а он документирован в COM как QI у `IApplication` (`ipropertymng.html`, поправка 14.11.2026, `#spec-spw`) |

Уровень (б) — родная спецификация КОМПАС:

| Возможность | Интерфейс и член | Страница | Программный маршрут |
|---|---|---|---|
| объекты спецификации в модели (API5) | `ksDocument3D.GetSpecification()` → `ksSpecification` | `ksdocument3d_getspecification.html`, `ksspecification.html` | есть; проба подтвердила, что возвращается `ksSpecification` |
| чтение объекта по номеру, текста колонки, названия раздела | `ksSpecification.ksGetSpcObject`, `ksGetSpcObjectNumber`, `ksGetSpcObjectColumnText`, `ksGetSpcSectionName` | `ksspecification_methods.html` | есть |
| создание и правка объекта | `ksSpcObjectCreate`, `ksSpcObjectEdit`, `ksSpcObjectEnd`, `ksSpcIncludeReference`, `ksSpcVisible` | `ksspecification_methods.html` | есть |
| документ-спецификация `.spw` | `KompasObject.SpcDocument` / `SpcActiveDocument` → `ksSpcDocument` | `kompasobject_spcdocument.html`, `ksspcdocument.html` | есть |
| создание `.spw` | `ksSpcDocument.ksCreateDocument(ksDocumentParam)` | `ksspcdocument_kscreatedocument.html` | есть |
| объекты и листы `.spw` | `ksGetObjParam`, `ksExistObj`, `ksDeleteObj`, `ksGetSpcSheetSB` | `ksspcdocument_*.html` | есть |
| объекты спецификации (API7) | `ISpecificationDescriptions` → `ISpecificationDescription.BaseObjects` → `ISpecificationBaseObjects.Add` → `ISpecificationObject.Update` | `ispecificationbaseobjects.html` | есть |
| поля объекта (API7) | `ISpecificationObject.Section`, `.AdditionalSection`, `.Columns`, `.ObjectType` | `ispecificationobject_props.html` | есть |

## #not-included — что в план не входит

- **KsAPI.** `ksapi_ipropertymng*`, `ksapi_ipropertykeeper*`, `ksapi_iproductdatamanager_getobjectspcused`
  — это C++ KsAPI, а не COM. Страницы сняты, чтобы это было видно по каталогу, а не по памяти; маршрут
  в план не попадает.
- **`IPropertyManager`** (`ksapi_ipropertymanager*`) — Панель свойств, то есть UI, а не метаданные
  объекта. Совпадение имени с `IPropertyMng` — ловушка, а не маршрут.
- **Отчёты КОМПАС.** Документированного программного маршрута в снятом наборе нет (`IReportTable`
  виден только как получатель свойства в `IPropertyMng`), поэтому «BOM через отчёт» в план не входит.

## #levels — два уровня BOM

- **(а) BOM силами MCP.** Обход `ksPartCollection` (рекурсия — открытием каждого файла-подсборки:
  у `ksPart` в API5 коллекции компонентов НЕТ, её члены — свойства и тела), фильтры по `hidden`,
  `excluded`, `standardComponent`, группировка по полному пути файла + обозначению + исполнению,
  отдельно число экземпляров и число уникальных деталей. Пишется в ответ и, по выбору, в CSV/JSON.
- **(б) Родная спецификация.** Чтение и запись объектов спецификации в модели (`ksSpecification`)
  и документа-спецификации `.spw` (`ksSpcDocument`). Ничего не считает: показывает то, что занёс
  конструктор, и служит сверкой для (а).

Уровни не смешиваются в одном инструменте: у (а) источник — дерево и свойства, у (б) — объекты
спецификации; расхождение между ними и есть то, что стоит показывать клиенту.

## #profile — профиль `bom-minimal-v1`

Объём профиля и решения по спорным маршрутам — `#profile-scope`; состав инструментов и их проверки —
`BOM_RESEARCH_REPORT_20261026.md`, раздел «Проект минимального профиля».

## #profile-scope — объём профиля (решение техлида, поправка тридцать третья)

- **Профиль.** `bom-minimal-v1` — три инструмента из §4 отчёта (`kompas_get_bom`,
  `kompas_get_component_properties`, `kompas_export_bom`). Чтение родной спецификации (`BOM_SPEC_READ`)
  — отдельным нарядом после.
- **Раздел спецификации — вне профиля** до появления документированного COM-маршрута (вариант «в»
  вопроса 2 отчёта). Отдельная проба точки входа `IPropertyMng` не делается: это KsAPI, искать COM-вход
  — угадывание.
- **Исполнения отложены:** точка входа `IEmbodimentsManager` страницей не подтверждена, в профиль не
  входят.

## #bom-tool — инструменты `kompas_get_bom` и `kompas_export_bom` (наряд `BOM_MINIMAL`)

- **Требование v1 `docs/01_TECHNICAL_SPEC.md` §1.11 (BOM).** Закрыто строками матрицы
  `BOM-01.bom.summary` и `BOM-02.bom.export`: BOM строится из ФАКТИЧЕСКИХ экземпляров сборки,
  фильтры `hidden`/`excluded`/`standard` задаются явно, рекурсивность — явный флаг, группировка идёт
  по нормализованному по регистру ПОЛНОМУ пути плюс `marking` (одинаковое имя разных файлов не
  объединяется), число экземпляров и уникальных файлов выдаётся отдельно. Вне объёма по
  `#profile-scope`: конфигурации/исполнения (`IEmbodiment`) и классификация покупных, изготовляемых
  и справочных позиций метаданными проекта; раздел спецификации — наряд `BOM_SPEC_READ`.
- **Маршрут чтения.** `ksDocument3D.PartCollection(true)` → `ksPartCollection.GetCount/GetByIndex` →
  `ksPart`: `fileName`, `name`, `marking`, `material`, `hidden`, `excluded`, `standardComponent`.
  Материал читается тем же свойством, что и у `kompas_get_material`.
- **Группировка — по ПОЛНОМУ пути файла**, никогда по имени файла: в постановке лежат два разных
  `part.m3d` из разных папок, и группировка по имени склеивает их в одну строку (измерено: 4 вместо
  3 + 1). Ключ `file+designation` — полный путь плюс `marking`.
- **Фильтры — работа инструмента, не КОМПАС.** Исключённый и скрытый экземпляры остаются в коллекции
  и в числе экземпляров, поэтому пропуск делает код и считает его в `skipped`. Инвариант ответа:
  `сумма instances по строкам + сумма skipped = instances_walked`. Флаг, который не прочитан, экземпляр
  не отбрасывает: «не прочитано» — не «исключено».
- **Исключённый экземпляр не виден в API7-перечислении.** `kompas_list_components` (API7
  `IPart7.PartsEx`) даёт 5 записей на 6 экземпляров `ksPartCollection`: исключённый из расчёта
  компонент в это перечисление не попадает, скрытый — попадает. Отсюда правило сверки: BOM со
  скрытыми, но без исключённых сравнивается с `kompas_list_components` один к одному.
- **Рекурсия — открытием файла компонента.** У `ksPart` в API5 коллекции компонентов нет, а
  документированного признака «деталь или подсборка» без открытия тоже нет, поэтому `recurse`
  открывает файл КАЖДОГО компонента: деталь даёт пустой список вложенных. Документ, открытый для
  обхода, закрывается в `finally` через `IKompasDocument.Close(kdDoNotSaveChanges)` и в списке
  документов сеанса не остаётся; подсборка, уже открытая клиентом, не закрывается. Кратность
  вложенных — произведение по пути, флаги `hidden`/`excluded` родителя распространяются на
  содержимое. Цикл ссылок и ненаходимый файл — отказ с путём, а не молчаливый пропуск.
- **Выгрузка — из тех же строк.** Один построитель строк на оба инструмента, поэтому ответ и файл
  разойтись не могут. Формат выбирается расширением (`.csv` или `.json`), CSV — UTF-8 с BOM-меткой и
  разделителем `;`. Путь проверяется существующей политикой путей записи (поле `output_path`, а не
  `file_path` наряда: политика Host судит поля по имени, и новое имя обошло бы её). Ответ несёт размер
  и SHA256 файла, который лежит на диске.
- **Перезапись — только с флагом `overwrite`** (spec §1.12, наряд `BOM_EXPORT_FIXES`, 27.10.2026).
  Необязательное поле `overwrite` (bool, по умолчанию false) того же вида, что у
  `kompas_export_sheet_metal_flat_dxf`. Существующий файл без флага отвергается `PATH_NOT_ALLOWED` тем
  же текстом, что у DXF-инструмента, ДО построения строк и до записи: файл и модель не тронуты.
  `allowOverwrite` у `AtomicPublish.WriteFrom` берётся из команды, а не литералом. До этого правила у
  инструмента не было, и он молча перезаписывал существующий файл — расхождение с §1.12, поймано
  клиентской приёмкой 0.12.0.

## #component-properties — инструмент `kompas_get_component_properties` (наряд `BOM_PROPERTIES`)

- **Требование v1 `docs/01_TECHNICAL_SPEC.md` §1.11 (BOM)** закрывается третьей строкой матрицы
  `BOM-03.component.properties`: свойства экземпляра читаются по той же ссылке, что выдают
  `kompas_list_components`, а не по имени и не по номеру в чужом перечислении.
- **Адрес — существующий, но найденный сопоставлением.** `component_ref` разрешается тем же реестром
  ссылок и тем же адресом, что у `kompas_delete_component` (`ksDocument3D.PartCollection(true)` →
  `ksPartCollection.GetByIndex`), включая сверку источника: иначе ответ описал бы ЧУЖОЙ компонент
  после сдвига номеров. Сам адрес — индекс в плоском `PartCollection(true)`, найденный сопоставлением
  записи с экземпляром по полному пути файла и размещению (`assembly.md#identity-address`); счётчик по
  `IPart7.PartsEx` сдвигался на исключённом экземпляре. Нового формата ссылки нет.
- **Восемь полей — восемь страниц `IPart`.** `file` — `kspart_filename.html`, `name` —
  `kspart_name.html`, `marking` — `kspart_marking.html`, `material` — `kspart_material.html`,
  `hidden` — `kspart_hidden.html`, `excluded` — `kspart_excluded.html`, `standard` —
  `kspart_standardcomponent.html`, `multi_body` — `kspart_multibodyparts.html` («MultiBodyParts —
  Признак того, что компонент состоит из нескольких частей», тип `BOOL`). Список полей лежит в
  `ComponentPropertyPages` (Domain), и модульный тест сверяет его с контрактом: поле без страницы в
  контракт не входит. Полей «на будущее» (`null` без маршрута) нет.
- **Материал — тем же свойством, что у `kompas_get_material` и `kompas_get_bom`** (`ksPart.material`):
  расхождение ответов по одному экземпляру было бы дефектом, а не разными источниками.
- **Вложенный компонент отвергается.** Адреса API5 у него нет, а восемь полей документированы только
  на `IPart`; поэтому ответ — `CAPABILITY_UNAVAILABLE` с названной причиной, а не частичный набор
  полей с `null`. Это `LIMIT:` в описании инструмента и в матрице.
- **`excluded` у доступной ссылки всегда `false`.** Исключённый из расчёта экземпляр не попадает в
  API7-перечисление `kompas_list_components` (измерено в `BOM_MINIMAL`), значит ссылки на него не
  существует. Поле остаётся в контракте, потому что оно документировано, но обхода этого предела нет.
- **Непрочитанное поле — `null`.** «Не прочитано» не превращается ни в пустую строку, ни в `false`.

## #probe — прибор

`scripts/probes/bom/` — отдельный проект, не входит в `KompasMcp.sln` и ничего не берёт из `src/`:
прибор, который ехал бы на поставочном графе, не мог бы свидетельствовать о продукте. Строит
постановку документированными маршрутами (`ksDocument3D.Create`, `IParts7.AddFromFile`,
`ksDocument3D.SaveAs`) и читает её обратно документированными свойствами `ksPart`.

Два запуска: первый строит и читает, второй (`--verify <файл сборки>`) переоткрывает сборку
отдельным процессом. Разделение вынужденное: КОМПАС отказывается открывать путь, который ещё
загружен, а закрытый документ остаётся загруженным, пока жив хоть один указатель на него.

Флаги фильтров ставятся документированными сеттерами тех же страниц (`iPart.SetHidden`,
`iEntity.SetExcluded`) на два названных экземпляра: флаг, ни разу не виденный истинным, не доказывает,
что фильтр работает. Проверка сравнивает флаги по номерам экземпляров в порядке коллекции — до и после
переоткрытия.

## #spec-read — чтение родной спецификации (наряд `BOM_SPEC_READ`)

- **Уровень «б» отдельным инструментом.** `kompas_get_specification` показывает объекты спецификации
  модели и ничего не считает; `kompas_get_bom` строит BOM по экземплярам. Общего ключа строк нет,
  сверка — по `marking`+`name`+количеству, и расхождение выдаётся как есть.
- **Перечисление — API7.** `IKompasDocument.SpecificationDescriptions.Active` →
  `ISpecificationDescription.Objects` возвращает ВЕСЬ список объектов (VARIANT: один объект
  `VT_DISPATCH`, несколько — `VT_ARRAY|VT_DISPATCH`) в визуальном порядке
  (`ikompasdocument_specificationdescriptions.html`, `ispecificationdescriptions_active.html`,
  `ispecificationdescription_objects.html`). Пустое описание (`Active` = NULL) — пустой список и
  заметка, а не отказ.
- **Тексты и раздел — API5.** `UniqueNumber` объекта → `ksGetSpcObject` →
  `ksGetSpcObjectColumnText(тип колонки, ispoln=1, block=0)` и `ksGetSpcSectionName`
  (`ksspecification_ksgetspcobject.html`, `_ksgetspcobjectcolumntext.html`, `_ksgetspcsectionname.html`).
  Колонка называется ТИПОМ (`ksspecificationcolumntypeenum.html`), а не номером столбца: номер зависит
  от стиля, тип — нет.
- **Указатель сверяется.** Номер, прочитанный обратно `ksGetSpcObjectNumber`, обязан совпасть с
  `UniqueNumber`: иначе строка не публикуется. Без этой сверки чужой объект ответил бы под чужим
  именем, а это неверный ответ, а не пропуск.
- **Номер раздела принадлежит стилю.** Измерено прибором: Документация 5, Комплексы 10, Сборочные
  единицы 15, Детали 20, Программные изделия 23 — это не порядок разделов ГОСТ. Поэтому раздел
  читается (`section` — название, `section_number` — номер), но не выводится один из другого.
- **`.spw` вне объёма.** Единственный документированный вход `KompasObject.SpcDocument`/
  `SpcActiveDocument` адресует АКТИВНЫЙ документ сеанса, а не запрошенный `document_id`, и типа
  документа для `.spw` у инструментов открытия нет (`DocumentKind`). Обход этого ограничения не
  делается: `LIMIT:` в описании инструмента и в матрице.
- **Запись — только постановка.** Прибор `scripts/probes/bom/` создаёт объекты
  `ksSpcObjectCreate`/`ksSetSpcObjectColumnText`/`ksSpcCount`/`ksSpcPosition`/`ksSpcObjectEnd` и
  читает их обратно независимым маршрутом. Инструмент ничего не пишет.

## #spec-ext — расширение блока «спецификация» (наряд `SPEC_EXT_RESEARCH`, 10.11.2026)

Исследование блока заказчика: создание и правка строк спецификации, чтение `.spw`. Код продукта не
менялся; страницы, маршруты и замеры - `SPEC_EXT_RESEARCH_REPORT_20261110.md`. Доказательства -
`docs/acceptance/evidence/20261110-spec-ext-7d463a0/`, прибор - `scripts/probes/spec/`.

- **Документная сторона снята отдельно.** К наборам `#routes` (API7 «Работа со спецификацией» и API5
  `ksSpecification`/`ksSpcDocument`) добавлен `docs-wire-20261110-spec/`: `IApplication.Documents` →
  `IDocuments` (`Add`, `Open`, `OpenDocument`, `Item`), `IOpenDocumentParam`, `IKompasDocument`,
  `ISpecificationDocument`, `DocumentTypeEnum`, `ksIsSlaveSpcOpened`. Сценарий -
  `_fetch_docs_wire_20261110_spec.py`.
- **`.spw` читается по документной ссылке - предел `#spec-read` снят не обходом, а документом.**
  `IDocuments.Open(PathName, Visible, ReadOnly)` и `IDocuments.Add(ksDocumentSpecification, Visible)`
  дают `IKompasDocument` (`idocuments_open.html`, `idocuments_add.html`, `ikompasdocument.html`:
  «может быть получен … от IDocuments::Item и методов IDocuments::Add, IDocuments::Open»), а
  `SpecificationDescriptions` объявлено свойством БАЗОВОГО `IKompasDocument`
  (`ikompasdocument_specificationdescriptions.html`), не `IKompasDocument3D`. Пункт «`.spw` вне
  объёма» из `#spec-read` относится к `KompasObject.SpcDocument`/`DocumentKind`; новый маршрут его
  не повторяет и прежний `LIMIT:` заменяет на «читается, если документ открыт через `IDocuments`».
- **API5-дорога к `.spw` остаётся активной-документной.** `SpcActiveDocument` при неактивном
  документе-спецификации даёт `NULL` (`kompasobject_spcactivedocument.html`); после
  `IApplication.ActiveDocument = <spw>` измерено чтение через `GetSpecification` +
  `ksGetSpcObjectColumnText`. Поэтому профиль опирается на API7, а API5-чтение - независимая сверка
  при активном документе.
- **Создание строки модели - API7 и API5; сохраняется оба.** API7:
  `BaseObjects.Add(section, attrNumb)` + колонки + `Update()` (`ispecificationbaseobjects_add.html`:
  «объект будет добавлен в коллекцию, но в документе не появится»; `Update` создаёт объект).
  API5: `ksSpcObjectCreate…ksSpcObjectEnd` (прежний прибор `#probe`). Замер: строки переживают
  сохранение и переоткрытие, `ksGetSpcObjectNumber` совпадает с `UniqueNumber`.
- **Правка существующей строки модели сохраняется ТОЛЬКО через API5.** `ksSpcObjectEdit` +
  `ksSetSpcObjectColumnText`/`ksSpcCount` + `ksSpcObjectEnd`. Две документированные записи API7
  (`ISpecificationColumn.Text.Str`, `ISpecificationColumnItems.Item.Value` с `Update()`) отвечают
  `Update() = false`, меняют текст в сессии и НЕ попадают в файл. Причина не установлена; правило для
  инструментов: успех правки подтверждается перечитыванием, а не возвратом `Update`.
- **Раздел строки не переносится.** `Section` - только чтение, «переместить уже созданные объекты из
  одного раздела в другой нельзя» (`ispecificationobject_section.html`); `SetSection` возвращает
  `TRUE` и меняет раздел в сессии, но после переоткрытия раздел прежний. `LIMIT:` - в контракте.
- **Удаление строки - только API7.** `ISpecificationObject.Delete()` сохраняется; `ksDeleteSpcObject`
  в оглавлении v24 отсутствует, `ksSpcDocument.ksDeleteObj` удаляет объект документа-спецификации, не
  строку модели. В «не входит»: удаление строки модели через API5.
- **Связь с компонентом документирована, но не подтверждена постановкой.**
  `ISpecificationBaseObjects.AddWithParam(…, IPropertyKeeper, …)` связывает строку и объект общим
  ключом информационного объекта; точки входа в `IPropertyKeeper` в COM тогда не нашли (в зеркале, как
  считалось, - только KsAPI, `#not-included`). В профиль не входит, вопрос заказчику - в отчёте.
  **Поправка 14.11.2026:** вывод ошибочен - `ipropertykeeper.html` называет `IPart7` и другие
  интерфейсы-владельцы и `IUnknown::QueryInterface`; маршрут измерен, подробности - `#spec-spw`.
- **Связь модели и `.spw`.** `ISpecificationDescription.SpecificationDocumentName` - полное имя
  подключённого `.spw` у чертежа/сборки; `ISpecificationBaseObject.Documents` - документы, чья
  геометрия подключена к строке, «только для объектов в документе спецификации»
  (`ispecificationbaseobject_documents.html`); `ksSpcDocument.ksGetSpcSheetSB` - листы сборочного
  чертежа. Замер: у строк модели и у строки `.spw` без геометрии `Documents = null`, у модели без
  подключённого `.spw` имя пустое.
- **Синхронизация - отдельными свойствами, не побочным эффектом.** `IDocuments.DocumentSynchronize`,
  `ISpecificationDescription.DelegateMode` и режимы 3/4 `ksOpenDocument` («без синхронизации со
  сборочным чертежом») документированы; в профиль входят только как прочитанные значения при
  открытии, без собственного режима.
- **Профиль - предложением:** `spec-ext-v1`, четыре инструмента (`kompas_get_specification_document`,
  `kompas_specification_add_row`/`edit_row`/`delete_row`), контракт аддитивный → MINOR. Порядок
  нарядов - раздел 6 отчёта.

## #spec-read-spw — документ-спецификация `.spw` читается по документной ссылке (наряд `SPEC_READ_SPW`, 11.11.2026)

Первый наряд блока `spec-ext-v1`: вид документа «спецификация» в реестре и `kompas_get_specification_document`.
Предел `#spec-read` («`.spw` вне объёма») снят не обходом, а документом: `IDocuments.Open` отдаёт
`IKompasDocument`, а `SpecificationDescriptions` объявлено свойством БАЗОВОГО `IKompasDocument`, а не
`IKompasDocument3D` (`idocuments_open.html`, `ikompasdocument.html`,
`ikompasdocument_specificationdescriptions.html`).

- **Ответ называет `document.document_id` (наряд `CLIENT_FINDINGS_0_14_0`, 11.11.2026).** ИЗМЕРЕНО
  клиентской приёмкой 0.14.0: ответ по `path` называл `path`, `kind` и `opened_by_tool`, но не id, и
  закрыть открытый инструментом `.spw` можно было только перебором `kompas_list_documents`. Поле
  аддитивное (MINOR): тем же id документ закрывает `kompas_close_document`, и конверт `document_id`
  тоже его называет - id берётся из ответа, а не угадывается. Строка `SPEC-01.close_by_answer`
  проверяет и поле, и закрытие по нему (закрытие подтверждается списком сеанса, а не кодом ответа).
- **Открытие - документированным `IDocuments.Open(PathName, Visible, ReadOnly)`.** `ReadOnly` = TRUE:
  чтение не пишет файл. Тип подтверждается ответом документа (`DocumentType` →
  `ksDocumentSpecification` = 3, `documenttypeenum.html`), а не расширением: файл другого типа
  закрывается обратно и отвергается `CAPABILITY_UNAVAILABLE` с типом. Значение 3 измерено на
  постановке прибора исследования. Открытие НЕ активирует документ:
  ответ несёт `document.opened_by_tool`, закрытие остаётся за клиентом, как у прочих открытий.
- **Один вход, не два.** Ровно одно из `path` и `document_id`; правило живёт чистым кодом
  (`SpecificationDocumentInput.Parse`), применяется Хостом до журнала и до COM и повторяется Worker-ом.
  Открытие по `path` без `application_id` возможно только при ОДНОМ подключённом экземпляре; при
  нескольких - `AMBIGUOUS_APPLICATION` с выходом «kompas_open_document с application_id, затем чтение
  по document_id».
- **Строки читаются API7, `section` берётся из стиля.** `SpecificationDescriptions.Active` →
  `Objects` → `ISpecificationObject.Columns` → `Column[тип, 1, 0]` → `ColumnItems.Item(i).Value` по
  ТИПУ колонки (`ispecificationobject_columns.html`, `ispecificationcolumns_column.html`,
  `ispecificationcolumnitems_item.html`). Название раздела - `SpecificationStyle.Sections` по номеру
  (`ispecificationstyle_sections.html`, `ispecificationsectionstyle_number.html`,
  `ispecificationsectionstyle_name.html`): api5-дорога требует активного документа, а стиль - нет.
  Колонки, которой нет в стиле, соответствует `null` и заметка `specification_column_absent`; «нет
  колонки» и «колонка пуста» - разные ответы.
- **Объекты без колонок - документированный тип, а не `__ComObject`.** Список описания содержит не
  только базовые объекты: имя раздела, комментарий, начало блока, резервную и пустую строку,
  объект-заготовку (`ksspecificationobjecttypeenum.html`, `ispecificationobject_objecttype.html`).
  Прежняя заметка называла тип .NET-обёртки и скрывала, что именно пропущено; теперь называется
  документированный тип, и это общий код обоих инструментов. Измерено на постановке
  `spec-asm.m3d`: 3 объекта из 7 - «имя раздела (3)», «пустая строка (6)» и «начало блока (4)», при
  4 базовых строках.
- **Вторая дорога - только у активного документа, и это названо.** API5
  `SpcActiveDocument().GetSpecification()` возвращает NULL, если документ не активен
  (`kompasobject_spcactivedocument.html`); чтение его не активирует. Когда дорога доступна, значения
  сверяются (`ksGetSpcObject` + `ksGetSpcObjectNumber` = сверка указателя, `ksGetSpcSectionName`,
  `ksGetSpcObjectColumnText`), и расхождение идёт в `notes`; когда недоступна - в `unverified_aspects`
  приходит `api5_road_unavailable` с причиной. Молчания «дорога одна» нет.
- **Сохранность `.spw` считается по его строкам.** У документа-спецификации нет `ksDocument3D`, поэтому
  отпечаток (`ComputeFingerprint`) строится по числу объектов и текстам их колонок. Измерено: открытый
  по `path` `.spw` показывается в `kompas_list_documents` и `kompas_get_context` как `dirty=false`, и
  `kompas_close_document` с `dirty_policy=refuse` закрывает его; `DOCUMENT_DIRTY` здесь была бы ложью.
  Сохранение идёт документированным `IKompasDocument.Save/SaveAs` и подтверждается файлом, как у
  чертежа; сохранение «на место» у открытого только для чтения документа по-прежнему отвергается.
- **Пределы наряда.** Запись строк `.spw` (создание, правка, удаление) не входит - это наряды
  `SPEC_ADD_ROW`/`SPEC_EDIT_ROW`/`SPEC_DELETE_ROW`. Создание `.spw` инструментом не вводится:
  постановка приёмки берётся копией входа исследования. Синхронизация `.spw` со сборкой и листы
  сборочного чертежа не входят.

## #spec-add-row — создание строки спецификации модели (наряд `SPEC_ADD_ROW`, 11.11.2026)

Второй наряд блока `spec-ext-v1`: `kompas_specification_add_row` создаёт строку МОДЕЛИ (деталь или
сборка). Запись строк `.spw` остаётся вне блока: у документа-спецификации свои строки и свой инструмент
чтения, и инструмент модели их не пишет (`WRONG_DOCUMENT_KIND`).

- **Создание - два шага, и успех мерится ВТОРЫМ.** `ISpecificationDescription.BaseObjects.Add(section, 0)`
  кладёт объект в КОЛЛЕКЦИЮ, а в документе он появляется только после `ISpecificationObject.Update()`
  (`ispecificationbaseobjects_add.html`: «объект будет добавлен в коллекцию, но в документе не появится»;
  `ispecificationobject_update.html`). Поэтому `Update() = false` - отказ `CAPABILITY_UNAVAILABLE` со
  снимком, а не успех, и строка, попавшая в коллекцию, удаляется обратно (`Delete()`); ответ называет,
  удалось ли это (`collection_object_deleted`), а неудалённый объект делает отказ `partial_effects`.
- **Строка публикуется только после ПЕРЕЧИТЫВАНИЯ обеими дорогами.** API7: описание документа заново →
  `Objects` → объект с тем же `UniqueNumber` → `Columns` → `ColumnItems`; API5:
  `ksDocument3D.GetSpecification()` → `ksGetSpcObject(unique)` → `ksGetSpcObjectNumber` (сверка
  указателя) → `ksGetSpcObjectColumnText` + `ksGetSpcSectionName`. Расхождение любого поля с запрошенным
  - `GEOMETRY_FAILED` со снимком (`details.failure_snapshot`: запрос, значения обеих дорог, номера);
  ложного успеха нет.
- **Строка опознаётся как НОВЫЙ объект списка, а не по номеру созданной ручки.** Измерено: `UniqueNumber`
  объекта, который вернул `BaseObjects.Add` (и у которого прочитан уже ПОСЛЕ `Update()`), - номер
  коллекции, а не строки; документ даёт строке другой номер, и поиск по номеру ручки строку не находит,
  тогда как читатель того же документа показывает её сразу. Поэтому проверка берёт описание у документа
  ЗАНОВО, считает номера объектов до создания и объявляет строкой тот единственный объект, которого до
  вызова не было; номер строки берётся у документа (и подтверждается `ksGetSpcObjectNumber`). Запасной
  путь - совпадение записанных значений, и он принимается только при ОДНОМ кандидате: при двух
  одинаковых строках ответ - отказ со списком того, что документ держит, а не выбор. Тот же класс
  ошибки стоил прошлому наряду «трёх не-базовых объектов»: имя .NET-обёртки (`__ComObject`)
  называлось вместо документированного типа (`ksSpecificationObjectTypeEnum`), и история этого разбора
  остаётся здесь, а в коде - один инвариант.
- **У документа нет описания - оно создаётся и это НАЗВАНО.** `ISpecificationDescriptions.Active = NULL`
  у модели - законное состояние (`ispecificationdescriptions_add.html`: «Если LayoutName и StyleID не
  заданы, то добавляется описание спецификации по умолчанию»), поэтому `Add("", 0, "")` вызывается, а
  ответ несёт `specification_description_created`. Отказ вместо создания сделал бы инструмент
  непригодным для свежей детали; молчаливое создание было бы скрытой правкой модели. Измерено на детали,
  созданной `kompas_create_document`: описание создано, строка прочитана обратно обеими дорогами.
- **Раздел проверяется по стилю ДО `Add`.** Номер раздела принадлежит стилю (`ISpecificationStyle.Sections`
  → `Number`/`Name`), а не порядку ГОСТ. Неизвестный номер - `CAPABILITY_UNAVAILABLE` с перечнем
  доступных разделов в причине (измерено: 5 «Документация», 10 «Комплексы», 15 «Сборочные единицы»,
  20 «Детали», 23 «Программные изделия» у постановки). Ноль отвергается `INVALID_ARGUMENT` дословной
  формулировкой справки: «Объект c номером раздела 0.0. добавить нельзя».
- **Колонки проверяются на самом объекте, а не на стиле.** Наличие колонки нужно знать ДО `Update`, и
  спрашивать его надёжнее у объекта (`ISpecificationObject.Columns` → `Column[тип, 1, 0]`), чем у
  раздела стиля, где настройки могут быть частичными. Значение пишется по `ValueType` элемента
  (`ksValueTypeInteger` - VT_I4, `ksValueTypeFloat` - VT_R8, `ksValueTypeString` - VT_BSTR); текст,
  который элемент не принимает, - `INVALID_ARGUMENT`, объект удаляется обратно. Позиция пишется только
  если задана: без неё нумерацию ставит документ. Измерено: строка с позицией 5 читается обратно с
  позицией 5, количество «4» - как «4».
- **Сравнение значений типоспецифично.** Число сравнивается как число («03» и «3» - одно количество),
  текст - как текст («007» и «7» - разные обозначения). Иначе канонический вид, в который документ
  приводит число, отвергал бы законный вызов.
- **Номер строки подтверждается, а не берётся на веру.** `UniqueNumber` читается у созданного объекта и
  сверяется с ответом `ksGetSpcObjectNumber` по указателю; только после этого строка публикуется с
  `row_ref {document_id, unique_number, marking}`. Уровень проверки - `structure_checked`, когда прошли
  все проверки перечитывания.
- **Пределы.** Строка живёт в модели до `kompas_save_document`; переживание сохранения и переоткрытия
  проверяет приёмка (`SPEC-02.save_reopen`), и это названо в `unverified_aspects` самого ответа. Связь
  строки с компонентом (`ISpecificationBaseObjects.AddWithParam` + `IPropertyKeeper`) не создаётся:
  тогда считалось, что точки входа в COM нет, и постановка не измерена. **Поправка 14.11.2026:** точка
  входа документирована (`ipropertykeeper.html`) и измерена - `#spec-spw`; запрет этого наряда остаётся
  историей, а сама возможность входит в следующий блок. Перенос раздела (`SetSection`
  не сохраняется), правка и удаление строк - другие наряды. Удаление объекта, который ещё не создан в
  документе (ветка «нет колонки»), этим нарядом НЕ измерялось: отказ называет результат `Delete()`,
  каким он был.
- **Поля, которые не включены.** `subsection_number`, `additional_section`, `block` из отчёта
  исследования в контракт не вошли: маршрут (`AddWithParam`/`ISpecificationObjectCreateParam`)
  документирован, но постановкой не проверен, и включать его по одному лишь наличию в справке нельзя.

## #spec-add-row-saved-model — поправка к причине находки F1 (наряд `DEBT_SPEC_ADD_ROW_SAVED_0_17`, 02.12.2026)

Строка долга 112 утверждала: `kompas_specification_add_row` не создаёт строку в модели, у которой УЖЕ
есть файл. Проба на обеих версиях (`v24` 24.0.7.0 и `v25` 25.0.5.0, стадии `SpecProbe` из
`scripts/probes/spec/SpecProbe.Saved.cs`, отчёты в `scratch/spec-saved-probe/`) показала, что это
утверждение неверно: файл сам по себе ничему не мешает, а отказов два и они разные.

**Что измерено.** Деталь, созданная и СОХРАНЁННАЯ в этом же сеансе, первую строку принимает
(`Update()` = true, `ksGetSpcObject` отвечает номером). Вторая строка в ТОЙ ЖЕ детали не создаётся
никогда: `ISpecificationBaseObjects.Add(20, 0)` возвращает null, и так же отвечают `Add` с другим
номером раздела и атрибута, `Add` после `Update()` первой строки, после `RebuildDocument()`, после
повторного чтения описания (`Active`, `Item(0)`, `ActiveFromLibStyle`), после `description.Update()` и
документированный `AddWithParam` с `ISpecificationObjectCreateParam` (получен документированным
`IKompasDocument1.GetInterface`). В СБОРКЕ те же вызовы создают строки подряд, без перерыва. Деталь,
ОТКРЫТАЯ из файла в скрытом сеансе (так её открывает `kompas_open_document` при
`documents_visible=false`), не принимает и первой строки: `Update()` отвечает false, объект в
`Objects` не появляется, а открытая ВИДИМО деталь принимает её сразу. Признак `Active` при этом
недостаточен: у скрытого документа с единственным окном он поднимается до true, и строка всё равно не
создаётся.

**Документированного условия нет.** Справка описывает `Add(Section, AttrNumb)` и `Update()` и ничего
не говорит ни о числе объектов в описании, ни о видимости документа; `IKompasDocument.Active` и
`IApplication.ActiveDocument` на измеренную ветку не влияют. Поэтому обход не строится, а предел
назван в описании инструмента: у детали - одна строка на описание, у открытого в скрытом сеансе
документа - ни одной. Обе ветки отвечают НАЗВАННЫМ отказом, а не успехом.

**Что изменено в ответе.** Отказ `ISpecificationBaseObjects.Add(...) вернул null` теперь несёт
перечень разделов стиля (`available_sections`: «20 «Детали», …» или прямое «перечень разделов стиля не
прочитан», `KompasMcp.Domain.Bom.SpecificationStyleSections`) и снимок `failure_snapshot` с
запрошенным разделом, признаком null и этим перечнем; отказ перечитывания называет в снимке
`description_created` и число объектов, оставшихся в описании, чтобы частичный эффект совпадал с
`partial_effects`.

**Решение по долгу.** Строка 112 остаётся ОТКРЫТОЙ: её формулировка исправлена на измеренную, а вопрос
о том, какое требование считать обязательным (одна строка на деталь; строка на открытой скрытой
модели), возвращён техлиду в отчёте наряда. Требование долга исполнитель не переписывает сам.

**API5-дорога создания проверена на обеих версиях (попытка 2 того же наряда).** Замечания техлида
назвали документированный маршрут API5 `ksSpcObjectCreate … ksSpcObjectEnd`, которого в первой пробе не
было. Проба - `scripts/probes/spec/SpecProbe.Api5.cs` (стадии `api5-*`), JSON - `scratch/spec-api5-probe/`,
v24 24.0.7.0 и v25 25.0.5.0.

- **Маршрут и страницы.** `ksDocument3D.GetSpecification()` → `ksSpecification.ksSpcObjectCreate("", 0,
  раздел, 0, 0, 0)` → `ksSetSpcObjectColumnText(тип, 1, 0, текст)` / `ksSpcCount(1, …)` →
  `ksSpcObjectEnd()`: `ksspecification_ksspcobjectcreate.html` («Объект спецификации - составной объект. Его
  создание завершается функцией ksSpcObjectEnd»), `ksspecification_ksspcobjectend.html` («Если объект
  новый, он подключается к соответствующему описанию спецификации текущего документа»),
  `ksspecification_kssetspcobjectcolumntext.html` (тип, номер колонки, номер блока),
  `ksspecification_ksspccount.html`, `ksspecification_ksgetspcobject.html`,
  `ksspecification_ksgetspcobjectnumber.html`, `ksspecification_ksgetspcsectionname.html`.
- **Вторая и третья строка детали - отказ и здесь.** `ksSpcObjectCreate` возвращает `1` для первой строки
  (объект виден и API7, и API5, `ksGetSpcObject` отвечает указателем, `ksGetSpcObjectNumber` - номером),
  а для второй и третьей - `0` (документированное «0 - в случае неудачи»). Так же отвечает другой раздел
  (15 после 20) и переоткрытая деталь, у которой строка уже есть. У сборки вызов создаёт строки подряд.
- **Скрыто открытый документ API5 принимает.** Деталь, ОТКРЫТАЯ из файла при `invisibleMode = true` и
  неактивная (так её открывает `kompas_open_document` при `documents_visible=false`), получает ПЕРВУЮ
  строку через API5; строка читается обеими дорогами, переживает сохранение и переоткрытие другим
  процессом. Сборка, открытая так же, получает две строки подряд, обе переживают сохранение. Значит,
  прежний отказ `Update() = false` у скрыто открытого документа - свойство API7-дороги, а не документа.
- **После отказа API5 чтение падает.** На переоткрытой детали с существующей строкой отказ
  `ksSpcObjectCreate` (`0`) сменяется `RPC_E_SERVERFAULT` (0x80010105) на чтении
  `ISpecificationDescription.Objects` в том же сеансе; повторено дважды на v24 и один раз на v25.
  Инструмент, который перейдёт на API5, обязан на `0` отвечать отказом и НЕ перечитывать документ.
- **Решение маршрута принято техлидом (замечания 2 → 3).** Создание строки МОДЕЛИ переведено на API5:
  это закрывает ветку, ради которой заведён долг, - строку на модели с файлом, в том числе открытой
  скрыто. Вторая строка детали остаётся пределом и называется в описании инструмента; у сборки предела
  нет. `make_visible` клиенту не навязывается, умолчание `kompas_open_document` не меняется.

### Перевод создания строки модели на API5 (попытка 3 того же наряда)

**Что изменено.** `kompas_specification_add_row` создаёт строку МОДЕЛИ документированным API5:
`ksDocument3D.GetSpecification()` → `ksSpcObjectCreate("", 0, раздел, 0, 0, 0)` →
`ksSetSpcObjectColumnText(тип, 1, 0, текст)` / `ksSpcCount(1, …)` / `ksSpcPosition` (и `ksSpcMassa` для
колонки «Масса») → `ksSpcObjectEnd()`. Выбран именно ЦЕЛИКОМ, а не веткой отказа API7: у модели одна
дорога создания - та, что измерена как работающая, - и отказ API7 больше не может оставить объект в
коллекции, который пришлось бы удалять. Строка `.spw` остаётся на прежней дороге API7
(`BaseObjects.Add` + `Update()`): её держит приёмка SPEC-05, а долг её не касается.

**Честность ответа.** `ksSpcObjectCreate` = 0 - отказ `CAPABILITY_UNAVAILABLE` с `create_attempted=true`;
`ksSpcObjectEnd` без указателя или отказ сеттера - отказ с `partial_effects=true`, перечнем применённых
полей и ревизией. После ЛЮБОГО отказа описание НЕ перечитывается: измерено, что на этом маршруте такое
чтение падает `RPC_E_SERVERFAULT`, и отказ несёт снимок попытки, а не перечитанный документ (замечания,
п. 2). Успех по-прежнему решает перечитывание обеими дорогами; номер строки берётся у документа
(`ksGetSpcObjectNumber` указателя), а не у возврата закрывающего вызова.

**Ответ сеттера - не судья записи.** Стадия `api5-count-default` прибора: у НОВОЙ строки количество уже
1, и `ksSpcCount(1, "1")` отвечает 0, хотя значение в документе 1; `"2"` и `"9"` отвечают 1. Поэтому
ответ сеттера при создании отказом не считается: он называется в `notes`
(`specification_setter_answer_not_one`) и в снимке (`setters_answered_not_one`), а решает перечитывание
обеими дорогами. Отказ - только когда вызов прервался и результат не прочитан.

**Вторая строка детали - отказ ДО создания.** `SpecificationRowLimit.Refuse` (чистое правило, модульный
тест) называет предел, если документ - ДЕТАЛЬ и в описании уже есть объект: модель не меняется, а
клиент не теряет чтение уже существующей строки. Если создание всё же отвечает 0 (например, предел не
удалось увидеть по списку), отказ тот же и без перечитывания.

**Описание инструмента.** Из него убран предел «документ, открытый из файла в скрытом сеансе, строку не
принимает»: он относился к API7-дороге и на API5 не действует (измерено). Остался названный предел
«в детали - одна строка, у сборки предела нет».

## #spec-edit-row — правка строки спецификации модели (наряд `SPEC_EDIT_ROW`, 11.11.2026)

Третий наряд блока `spec-ext-v1`: `kompas_specification_edit_row` правит существующую строку МОДЕЛИ.
Маршрут - API5 `ksSpcObjectEdit`...`ksSpcObjectEnd`, тот самый, что в исследовании оказался единственным
сохраняющимся; API7-запись не повторена и здесь.

- **Ссылка на строку, и почему чтение публикует её номер.** Строка адресуется `row_ref
  {document_id, unique_number, marking}`, как его отдаёт создание. Для строки, созданной не этим
  сеансом, брать ссылку было не из чего: обозначение не уникально, других адресов у строки нет. Поэтому
  строки ЧТЕНИЯ (`kompas_get_specification`, `kompas_get_specification_document`) публикуют
  `unique_number` - номер, который документ присвоил строке («присваивается при создании»,
  `ispecificationobject_uniquenumber.html`). Правка адресуется только им и маркировкой; поиск строки
  по обозначению не делается.
- **Маршрут и его члены.** `ksDocument3D.GetSpecification()` → `ksGetSpcObject(unique_number)` →
  `ksGetSpcObjectNumber` (сверка указателя) → `ksSpcObjectEdit` → `ksSetSpcObjectColumnText(тип колонки,
  1, 0)` для обозначения и наименования, `ksSpcCount(1, текст)` для количества, `ksSpcPosition` для
  позиции → `ksSpcObjectEnd`. Справка: «После вызова данного метода у объекта можно изменить атрибуты,
  геометрию, линии выноски, позицию, массу» и «Редактирование объекта завершится вызовом метода
  ksSpecification::ksSpcObjectEnd» (`ksspecification_ksspcobjectedit.html`).
- **`ksSpcObjectEdit = 0` - отказ ДО мутации.** Документ строку на редактирование не открыл, поэтому
  ответ `CAPABILITY_UNAVAILABLE` без частичных эффектов. Отказ сеттера или `ksSpcObjectEnd` посреди
  правки - тот же код, но с частичными эффектами: строка перечитывается, и ответ называет, что в ней
  уже изменилось, со снимком.
- **`ksSpcObjectEnd` вызывается ВСЕГДА, и его возврат - не приговор.** Измерено (и подтверждено прежним
  прибором): функция отвечает указателем, а не `1`, поэтому успех по ней не судится. Вызывается она и
  после отказа сеттера: объект открыт на редактирование, и оставить его открытым значило бы скрыть
  эффект.
- **Успех - перечитывание, и не только запрошенных полей.** После `ksSpcObjectEnd` описание берётся у
  документа заново, строка находится по номеру, указатель подтверждается, и обе дороги (API7 и API5)
  сверяются с запросом. Поля, которых вызов НЕ называл, обязаны совпасть с прежними: изменение
  неназванного поля - `GEOMETRY_FAILED` со снимком, а не «правка удалась». Проверки ответа называют и
  `section_unchanged`/`section_number_unchanged`: перенос раздела этой правкой не делается.
- **Ссылка сверяется ДО правки, тремя признаками.** Строка должна быть в списке описания (ровно одна с
  таким номером), указатель API5 должен ответить тем же номером, а обозначение строки - совпасть с
  `row_ref.marking`. Любое расхождение - `STALE_REFERENCE` без частичных эффектов: так отвергается и
  ссылка, выданная на прежнее состояние строки после правки обозначения.
- **Колонки и тип значения проверяются до `ksSpcObjectEdit`.** Колонка нужного ТИПА ищется на самом
  объекте (`ispecificationcolumns_column.html`), а значение количества проверяется по `ValueType`
  колонки: на постановке приёмки колонка количества числовая, и «не число» отвергается
  `INVALID_ARGUMENT` до мутации (измерено приёмкой, строка `SPEC-03.negative_value_type`).
- **Происхождение строки: документ называет только то, что называет.** Строки, которые КОМПАС ведёт от
  компонентов, правятся как обычные: документированного признака связи с КОМПОНЕНТОМ в COM нет (точки
  входа в `IPropertyKeeper` нет, решение наряда `SPEC_EXT_RESEARCH`). Читаются и попадают в `notes` два
  документированных члена, которые о происхождении говорят: `ISpecificationObject.State`
  (`ispecificationobject_state.html`: создан в данном документе / пришёл из вставки / из вставки, но
  редактировался здесь) и `ISpecificationBaseObject.SyncronizeWithProperties`
  (`ispecificationbaseobject_syncronizewithproperties.html`: «Брать данные из свойств и передавать данные
  в свойства объекта»). Ни один не называет компонент, и ответ этого не утверждает. Значение состояния,
  которое объявлено в interop, но не описано справкой, называется номером, а не выдуманным смыслом.
- **Поля, которые не включены.** `subsection_number`, `additional_section`, `block` не вошли: их
  документированный маршрут (`AddWithParam`/`ISpecificationObjectCreateParam`) описан для СОЗДАНИЯ, а
  перенос раздела у существующей строки справка запрещает (`ispecificationobject_section.html`) и
  `SetSection` не сохраняется (измерено). Масса (`ksSpcMassa`) и составные значения
  (`ksSpcChangeValue`) не измерены. Удаление строки - наряд `SPEC_DELETE_ROW`.
- **Пределы ответа.** Правка живёт в модели до `kompas_save_document`; её переживание сохранением и
  переоткрытием проверяет приёмка (`SPEC-03.save_reopen`), и это названо в `unverified_aspects` самого
  ответа. Ревизия следующего вызова приходит ревизией конверта, как у всякой мутации, а не отдельным
  полем результата.

## #spec-delete-row — удаление строки спецификации модели (наряд `SPEC_DELETE_ROW`, 11.11.2026)

Четвёртый, последний наряд блока `spec-ext-v1`: `kompas_specification_delete_row` удаляет строку МОДЕЛИ
документированным API7 `ISpecificationObject.Delete()`. Вход - только та ссылка, которую выдали
создание, правка и чтение: удаление значений не меняет, и других полей у него нет.

- **Маршрут - API7, и это единственный документированный.** `ispecificationobject_delete.html`:
  «Метод позволяет удалить базовый или вспомогательный объект спецификации из документа и из
  коллекции», то есть базовая строка удаляется тем же членом, что и вспомогательный объект. API5-дороги
  нет: страницы `ksDeleteSpcObject` в оглавлении v24 не существует, а `ksSpcDocument.ksDeleteObj`
  удаляет объект ДОКУМЕНТА-спецификации `.spw`. Замер исследования (раздел 4, факт 4) подтвердил, что
  удаление сохраняется: после переоткрытия строки нет, остальные на месте.
- **Ссылка сверяется до вызова, тремя признаками.** Строка должна быть в списке описания ровно одна с
  таким номером, указатель API5 должен ответить тем же номером, а обозначение строки - совпасть с
  `row_ref.marking`. Любое расхождение - `STALE_REFERENCE` без частичных эффектов: так отвергается и
  ссылка на уже удалённую строку, и ссылка, выданная на прежнее состояние строки после правки
  обозначения.
- **Значения строки читаются обеими дорогами ДО удаления.** После `Delete()` строку не прочитать
  вовсе, поэтому расхождение дорог видно только до неё: проверки ответа `marking_read_back` и т. д.
  сравнивают API7 и API5 значения на живой строке, а `row` ответа - это она же, какой её увидели.
- **Успех - отсутствие, прочитанное обеими дорогами, а не возврат `Delete()`.** После вызова список
  перечитывается: API7 `Objects` (строки с этим номером нет), API5 `ksGetSpcObject` по удалённому
  номеру (указателя нет), строк ровно на одну меньше, прочие строки на месте по номеру и значениям,
  новых строк нет. `Delete() = false` или исключение - отказ `CAPABILITY_UNAVAILABLE` со снимком;
  `true` при оставшейся строке или исчезнувшая не та строка - `GEOMETRY_FAILED` со снимком. Ложного
  успеха нет ни в одной ветке.
- **Соседние строки сверяются по номеру И значениям.** Перепись берётся одним и тем же извлекателем до
  и после вызова, поэтому разница двух списков - это удаление и ничего больше. Изменение или пропажа
  чужой строки, как и появление новой, названы в отказе по номерам, а не спрятаны в «строк стало
  меньше».
- **Происхождение строки: читается то, что документ говорит, и ничего не додумывается.** `State`
  (`ispecificationobject_state.html`: создан в данном документе / пришёл из вставки / из вставки, но
  редактировался здесь) и `SyncronizeWithProperties`
  (`ispecificationbaseobject_syncronizewithproperties.html`) читаются у объекта ДО удаления и попадают
  в `notes`. Если документ не называет строку своей либо синхронизация включена, ответ добавляет
  предупреждение `specification_row_may_return`: КОМПАС может восстановить строку от компонента при
  перестроении или сохранении. Сама строка при этом удаляется - запрета на такое удаление справка не
  даёт, а документированного признака связи с КОМПОНЕНТОМ в COM нет (точки входа в `IPropertyKeeper`
  нет, решение наряда `SPEC_EXT_RESEARCH`), поэтому он и не ищется.
- **Восстанавливается ли строка от компонента - не измерено, и вот почему.** Постановка приёмки
  (`spec-asm.m3d` входа исследования) содержит строки, созданные `BaseObjects.Add`, - все они
  `ssIndependent`. Строку, которую КОМПАС ведёт от компонента, документированным маршрутом не создать:
  `AddWithParam` требует `IPropertyKeeper`, у которого в COM нет точки входа, а «заполнить
  спецификацию из состава» программного маршрута в профиле нет. Поэтому измерено только то, что
  измеримо: состояние строки читается и называется, а восстановление остаётся названным риском, а не
  проверенным фактом. Это `LIMIT:`, а не долг - недокументированный маршрут не подбирается.
- **Измерено приёмкой: `SyncronizeWithProperties` включён у строки, созданной `BaseObjects.Add`.** Её
  `State` при этом `ssIndependent` - документ называет строку своей, но синхронизация со свойствами у
  неё включена. Поэтому предупреждение `specification_row_may_return` выдаётся и на такой строке, и его
  текст говорит ровно то, что следует из двух прочитанных членов: данные могут быть перезаполнены из
  свойств, а строка, которую документ ведёт от компонента, - восстановлена; связи с компонентом у
  конкретной строки инструмент не утверждает.
- **Отказы до мутации и после.** `INVALID_ARGUMENT` (нет `row_ref`, чужой `document_id`, не задано
  обозначение, номер не положителен) - до журнала и до COM; `DOCUMENT_NOT_FOUND`,
  `WRONG_DOCUMENT_KIND` (не модель), `STALE_REFERENCE` - до вызова; `REVISION_CONFLICT` - до COM;
  `CAPABILITY_UNAVAILABLE`/`GEOMETRY_FAILED` - после вызова, со снимком того, что документ держит.
- **Пределы.** Перенумерация позиций после удаления не делается: позиции остальных строк остаются
  теми, что записал документ. Удаление объектов `.spw` (`ksSpcDocument.ksDeleteObj`), запись строк
  `.spw` и удаление описания спецификации (`ISpecificationDescription.Delete()`) не входят. Удаление
  живёт в модели до `kompas_save_document`; его переживание сохранением и переоткрытием проверяет
  приёмка (`SPEC-04.save_reopen`), и это названо в `unverified_aspects` самого ответа.

## #spec-spw — документ-спецификация `.spw` (наряд `SPEC_SPW_RESEARCH_0_15`, 14.11.2026)

Первый наряд новых возможностей цикла 0.15: заказчик выбрал блок «Спецификация `.spw`» (поправка плана
сто одиннадцатая). Код продукта не менялся; страницы, маршруты и замеры —
`SPEC_SPW_RESEARCH_0_15_REPORT_20261114.md`, доказательства —
`docs/acceptance/evidence/20261114-spec-spw-aa0f7eb/`, прибор — `scripts/probes/spec/` (стадии `spw-*`).

- **Строки `.spw` пишутся теми же интерфейсами, что строки модели.** `ISpecificationDescriptions` —
  свойство БАЗОВОГО `IKompasDocument` (`ikompasdocument_specificationdescriptions.html`); строка
  создаётся `ISpecificationBaseObjects.Add(section, attrNumb)` + `ISpecificationObject.Update()`
  («объект будет добавлен в коллекцию, но в документе не появится» — `ispecificationbaseobjects_add.html`)
  и удаляется `ISpecificationObject.Delete()` (`ispecificationobject_delete.html`). Порядок шагов тот
  же, что у модели, поэтому профиль расширяет существующие инструменты, а не заводит второй набор.
- **Новый `.spw` уже имеет описание.** Измерено: `IDocuments.Add(ksDocumentSpecification, …)` даёт
  документ с непустым `SpecificationDescriptions.Active` (`StyleID` = 1), поэтому вызов
  `Add("", 0, "")` для `.spw` не нужен; у стиля 12 разделов, 7 основных колонок (Формат, Зона, Позиция,
  Обозначение, Наименование, Количество, Примечание) и 9 дополнительных (Масса + 8 пользовательских).
- **Колонки сверх четырёх адресуются ТИПОМ и номером типа.** `ISpecificationColumns.Column(type,
  ColumnNumber, BlockNumber)` (`ispecificationcolumns_column.html`), 17 типов
  (`ksspecificationcolumntypeenum.html`): Формат 1, Зона 2, Позиция 3, Обозначение 4, Наименование 5,
  Количество 6, Примечание 7, Масса 8, Материал 9, Пользовательская 10, Код 11, Завод 12, Номер
  документа 13, Наименование документа 14, Код документа 15, Код ОКП 16. Основные колонки —
  `ISpecificationObject.Columns`, дополнительные — `AdditionalColumns`
  (`ispecificationobject_additionalcolumns.html`): «Дополнительные колонки содержат сведения,
  дополняющие информацию, включаемую в стандартный бланк. В таблице спецификации такие колонки не видны
  и на печать не выводятся» (`ispecificationcolumns.html`). Значение пишется и читается через
  `ISpecificationColumnItems.Item(index).Value` по типу значения `ValueType`
  (`ispecificationcolumnitem_value.html`).
- **Запись основной колонки проходит при СОЗДАНИИ строки; после неё — только API5.** Измерено: Формат
  «А4» и Примечание, записанные до первого `Update()`, читаются списком документа, через API5 и после
  переоткрытия; те же две колонки, записанные у уже созданной строки, в файл не попадают и список теряет
  их сразу, тогда как дополнительная Масса, записанная в том же состоянии, в файле остаётся (1,25).
  Правка существующей строки через API7 (`Update()` = false) в файл не попадает; через API5
  (`ksSpcObjectEdit` → `ksSetSpcObjectColumnText`/`ksSpcCount`/`ksSpcMassa` → `ksSpcObjectEnd`) —
  попадает. Два FAIL прибора — это и есть два расхождения с документированной записью API7, а не дефект
  прибора; правило для профиля одно: строка пишется целиком при создании, правится через API5.
- **Раздел и вид строки при создании.** Раздел задаёт `BaseObjects.Add(section, attrNumb)`; номер
  принадлежит стилю, ноль отвергается («Объект c номером раздела 0.0. добавить нельзя»); расширенные
  параметры (подраздел, дополнительный раздел, блок, вложенный раздел и блок, признак «заполнить
  наименование по материалу») задаёт `ISpecificationObjectCreateParam`, который получают
  `IKompasDocument1.GetInterface(ksSpecificationObjectCreateParam)` («Данный интерфейс можно получить
  с помощью метода IKompasDocument1::GetInterface», `ispecificationobjectcreateparam.html`) и передают
  в `AddWithParam`. Тип строки читается у `ISpecificationObject.ObjectType`.
- **Связь строки с компонентом документирована И измерена — прежняя запись `#spec-ext` ошибочна.**
  `ipropertykeeper.html`: «Данный интерфейс можно получить у IPart7, IBody7, IEmbodiment, IMacroObject,
  IInsertionObject или IKompasDocument2D посредством вызова метода IUnknown::QueryInterface» — точка
  входа в COM ЕСТЬ, и эта страница лежала в зеркале с наряда `BOM_RESEARCH`; вывод «точки входа нет»
  был ошибкой поиска, а не границей документации. `AddWithParam(Param, PropertyObject, FillText,
  Geometry)` — «объект спецификации и объект будут иметь общий ключ информационного объекта»,
  «изменения будут передаваться в объект спецификации» (`ispecificationbaseobjects_addwithparam.html`).
  Измерено: `IKompasDocument3D.TopPart` → `IPart7` → QI `IPropertyKeeper` (ключ `984eae75-…`),
  `AddWithParam` создаёт строку `.spw` с ТЕМ ЖЕ `UniqueMetaObjectKey` и `SyncronizeWithProperties` = True;
  переживание связанной строки сохранением не измерено (замер наряда SPEC_SPW_LINK_ROW_0_15
  показал, что связь НЕ переживает сохранение, и инструмент не заведён - #spec-spw-link-row). Флаг
  синхронизации в API5 —
  `ksGetSpcPropertyFill`/`ksSetSpcPropertyFill` («Синхронизировать со свойствами компонента»).
  **Ту же поправку получает `#routes`:** `IPropertyMng` документирован в COM (`ipropertymng.html` — QI у
  `IApplication`), `IProperty` берётся у него (`iproperty.html`), поэтому запись «только KsAPI» снята.
- **Связь `.spw` с моделью документирована с обеих сторон.** `SpecificationDocumentName` —
  «получить и установить полное имя файла документа спецификации подключенной к данному чертежу или
  сборке. Доступно только для чертежа или сборки», и «После изменения параметров оформления нужно
  вызвать метод Update» (`ispecificationdescription_specificationdocumentname.html`): подключение
  `.spw` к модели программное. `ISpecificationTuning.LinkType` — «Позволяет включать и блокировать
  связь, подключенных друг к другу документов - спецификации и модели (сборочного чертежа)», значения
  `slNone`/`slOnlyObjects`/`slWithPositionCalculate` (`ispecificationtuning_linktype.html`,
  `ksspecificationlinktypeenum.html`); `IDocuments.DocumentSynchronize` — «Реализовано только для
  спецификации» (`idocuments_documentsynchronize.html`); `ISpecificationDocument.AttachedDocuments`
  (`ispecificationdocument_attacheddocuments.html`) и `RebuildDocument`.
- **Перестроение и переоткрытие строку не теряют.** Измерено: `RebuildDocument()` при живой строке
  вернул false, `Crossed` = False, строка на месте; после `Save()`, переоткрытия и перестроения строка
  со значениями в файле. У нового `.spw` `LinkType` = `ksLinkWithPositionCalculate`,
  `DocumentSynchronize` = True. Влияние синхронизации на записанную строку НЕ измерено: у постановки нет
  подключённой модели, синхронизировать нечего — это `LIMIT:`, а не долг.
- **Создание `.spw` с нуля тоже документировано.** `IDocuments.Add(ksDocumentSpecification, Visible)`
  (`idocuments_add.html`) и `ksSpcDocument.ksCreateDocument(ksDocumentParam)` («Документ становится
  текущим (видимым или не видимым)», `ksspcdocument_kscreatedocument.html`), поэтому исключение
  «создание `.spw` с нуля, если справка не даёт маршрута» к этому блоку не относится: маршрут есть.
  Листы сборочного чертежа (`ksGetSpcSheetSB`/`ksSetSpcSheetSB`) и исполнения остаются вне блока.
- **Профиль — предложением: `spec-spw-v1`.** Четыре существующих инструмента `kompas_specification_*`
  расширяются видом документа «спецификация» и дополнительными колонками (адресуются типом), чтение
  `.spw` публикует их и `unique_number`; пятый, `kompas_specification_add_linked_row`, — единственный новый
  (связь с компонентом). Контракт аддитивный → MINOR. Состав и порядок нарядов — раздел 6 отчёта.
- **Пределы.** Причина, по которой `Update()` не сохраняет правку API7, не установлена (тот же класс, что
  `#spec-edit-row`). Страниц `ksspcdocument_methods` и `ksspcobjparam_subsectionname` в v24 нет
  (404, `wire-report.json`): перечень методов `ksSpcDocument` собран по страницам членов, свойство
  `subSectionName` документировано только списком свойств. Удаления строки МОДЕЛИ через API5 нет
  (`ksSpecification - методы` такого члена не содержит); удаление строки `.spw` — API7 `Delete()` или
  API5 `ksSpcDocument.ksDeleteObj`.

## #spec-spw-row-write - запись строк документа-спецификации `.spw` (наряд `SPEC_SPW_ROW_WRITE_0_15`, 17.11.2026)

Второй наряд блока `spec-spw-v1` и первый, который меняет код продукта: три инструмента строк
принимают `document_id` документа-спецификации, у создания появились колонки сверх четырёх полей, у
чтения - публикация колонок. Основа - `SPEC_SPW_RESEARCH_0_15` (`#spec-spw`), прибор -
`scripts/probes/spec/SpecProbe.Spw.cs`, доказательства - `docs/acceptance/evidence/20261114-spec-spw-aa0f7eb/`.

- **Один код на два вида документа.** Вид документа решает только, откуда взять описание
  спецификации и API5-дорогу (`ksDocument3D.GetSpecification()` у модели,
  `SpcActiveDocument().GetSpecification()` у `.spw`); маршрут записи, сверка ссылки и перечитывание
  общие. `WRONG_DOCUMENT_KIND` теперь отвечает на чертёж, а не на `.spw`; `supported_kinds` -
  `assembly`, `part`, `specification`.
- **API5-дорога `.spw` существует только у активного документа, и это названный отказ.**
  `kompasobject_spcactivedocument.html`: «Если документ спецификации не активен, функция возвращает
  NULL». ИЗМЕРЕНО на постановке: `.spw`, открытый `kompas_open_document`, дорогу даёт, а после
  открытия другого документа чтение называет `api5_road_unavailable`. Справка v24 не документирует
  вызова, который делает документ активным, поэтому неактивный `.spw` - `CAPABILITY_UNAVAILABLE` ДО
  мутации с названным выходом (закрыть и открыть `kompas_open_document`), а не запись, у которой
  вторая дорога отсутствует. Документ, открытый `access=read_only`, отвергается тем же кодом: строку
  писать некуда.
- **`extra_columns` пишутся ДО первого `Update()`, потому что после него в файл не попадают.**
  ИЗМЕРЕНО прибором (`spw-extra`, `spw-extra-final`): Формат и Примечание, записанные до первого
  `Update()`, читаются списком, API5 и после переоткрытия; те же колонки, записанные у созданной
  строки, в файл не попадают. Поэтому наряд `SPEC_SPW_ROW_WRITE_0_15` дал поле только созданию, а правку
  доп. колонок сделал наряд `SPEC_SPW_COLUMNS_0_15` своим маршрутом API5 (`#spec-spw-columns`).
- **Колонка ищется в двух коллекциях и адресуется типом.** Основные - `ISpecificationObject.Columns`,
  дополнительные - `AdditionalColumns` (`ispecificationobject_additionalcolumns.html`: такие колонки «в
  таблице спецификации не видны и на печать не выводятся»); у постановки Формат, Зона и Примечание -
  основные, Масса и восемь пользовательских - дополнительные. Адрес - `Column[тип, номер, блок]`
  (`ispecificationcolumns_column.html`), ключи контракта - стабильные латинские имена 16 типов из
  `ksspecificationcolumntypeenum.html`; четыре поля строки в `extra_columns` отвергаются, потому что у
  них свои поля.
- **Сравнение значений типоспецифично.** Число сверяется как число, текст как текст: «1,25» и «1.25» -
  одна масса, «007» и «7» - два обозначения. Значение типа `ksValueTypeInteger` и `ksValueTypeFloat`
  принимается и с запятой: русский стиль отвечает «1,25», и отказ на законном вызове был бы ложным.
- **Публикация колонок - три РАЗНЫХ ответа чтения.** `columns` - значения по ключу типа и номера
  (`user`, `user2`, ...), `column_types` - какие колонки у объекта есть и тип значения каждой. `null`
  (ключа нет) - колонки у объекта нет, `""` - колонка есть и пуста, `0` у массы после сохранения -
  пусто: колонка числовая, и пустое число документ отвечает нулём (наблюдение `spw-sync-final`,
  раздел 8 отчёта исследования).
- **Блок исполнений - названное упрощение.** Значение колонки пишется в элемент с индексом блока, а
  несколько элементов одной колонки чтение склеивает через «|». У постановки все колонки одноблочные;
  колонка, у которой блока нет, отвергается `CAPABILITY_UNAVAILABLE`, а не пишется в чужой элемент.
  Это `ASSUMPTION:` о порядке элементов, а не измеренный факт.
- **Позиция `.spw` не переживает сохранение как записанное значение.** ИЗМЕРЕНО приёмкой
  (`SPEC-06.position_after_reopen`): правка ставит позицию 4, обе дороги читают её в сеансе, а после
  `kompas_save_document` переоткрытый файл показывает 2 - номер строки в разделе. Причина установлена
  нарядом `SPEC_SPW_COLUMNS_0_15` документированным чтением настроек и записана в `#spec-spw-columns`
  (номер строки ставит документ: `PutPosition` раздела = TRUE, `InitialPosition` = 1). Профиль называет
  следствие, а не выдаёт его за успех: позицию строки `.spw` ставит документ, и правку позиции не следует
  считать сохраняемой. Обозначение, наименование и количество сохранение переживают (`SPEC-06.save_reopen`).
- **Пределы.** Правка доп. колонок существующей строки, связь строки с компонентом (`AddWithParam` +
  `IPropertyKeeper` - отдельный наряд `SPEC_SPW_LINK_ROW`), создание `.spw` с нуля, подключение `.spw`
  к модели и режим связи (`SpecificationDocumentName`, `LinkType`), `SetSection`, листы сборочного
  чертежа и исполнения не входят. Строка живёт в документе до `kompas_save_document`; переживание
  сохранения и переоткрытия проверяет приёмка (`SPEC-05..07.save_reopen`).

## #spec-spw-columns - правка дополнительных колонок строки (наряд `SPEC_SPW_COLUMNS_0_15`, 17.11.2026)

Третий наряд блока `spec-spw-v1`: у правки строки появилось поле `extra_columns` - те же колонки, которые
создание принимает с наряда `SPEC_SPW_ROW_WRITE_0_15`, - а чтение публикует `column_editable` - какие из
них правка пишет. Начало блока - `#spec-spw` (разделы 3.2, 4.2, 4.5) и `#spec-spw-row-write`; прибор -
`scripts/probes/spec/SpecProbe.Columns.cs` (стадии `spw-columns-write`, `spw-columns-read`,
`spw-columns-final`, `model-columns-write`, `model-columns-read`), доказательства -
`docs/acceptance/evidence/20261117-spec-spw-columns-5ae6c9a/`; замер - тот же прибор на постановке
`scratch/spec-spw-probe/` (пустой `.spw` стиля 1) и на модели `scratch/spec-probe/fixture/spec-asm.m3d`.

- **Маршрут правки тот же, что у четырёх полей строки.** `ksSpcObjectEdit` → для текстовых колонок
  `ksSetSpcObjectColumnText(тип, номер, блок, текст)` → для массы `ksSpcMassa(текст)` → `ksSpcObjectEnd`
  (`ksspecification_kssetspcobjectcolumntext.html`: «1 - в случае удачного завершения», входы «тип
  колонки, номер колонки данного типа, номер блока исполнений, строка»; `ksspecification_ksspcmassa.html`:
  «1 - ... если в объекте существует колонка с типом Масса»). Все названные колонки пишутся В ОДНОМ
  открытом редактировании, поэтому строка - один объект правки, а не серия.
- **Замер тип за типом: что правка действительно пишет в файл.** Каждый тип писался своим вызовом
  правки, затем `Save()`, затем ДРУГОЙ процесс открывал файл и читал колонку обеими дорогами (API7
  `Columns/AdditionalColumns` → `ColumnItems.Value` и API5 `ksGetSpcObjectColumnText`):

  | Тип (ключ) | Документ-спецификация `.spw` | Модель |
  |---|---|---|
  | Формат (`format`, 1) | записан и в файле (значение помещается в ячейку: до 3 символов, см. `#spec-spw-zone-text`) | записан и в файле |
  | Зона (`zone`, 2) | записан и в файле (значение помещается в ячейку: до 3 символов, см. `#spec-spw-zone-text`) | **НЕ записан**: сеттер отвечает 1, колонка пуста и в сеансе, и в файле |
  | Примечание (`note`, 7) | записан и в файле | записан и в файле |
  | Масса (`mass`, 8, `ksSpcMassa`) | записан и в файле | записан и в файле |
  | Пользовательская (`user`, 10) | записан и в файле | записан и в файле |
  | Материал, Код, Завод, Номер/Наименование/Код документа, Код ОКП (9, 11-16) | колонки нет в стиле постановки - не проверено | то же |
- **Зона - измеренная дыра У МОДЕЛИ, и она названа отказом.** В модели `ksSetSpcObjectColumnText(zone, …)`
  отвечает 1 и не пишет ничего (и в сеансе, и в файле), тогда как в `.spw` тот же вызов заполняет колонку;
  причина не устанавливалась (в блоке нет модели с подключённым чертежом). Правило: правка модели
  отвергает `zone` кодом `CAPABILITY_UNAVAILABLE` ДО мутации - запись, которая ничего не пишет, не
  выдаётся за успех и не обнаруживается отказом ПОСЛЕ мутации.
- **Перечень пишущихся живёт в одном месте.** `SpecificationColumnKeys.Editable` (типы 1-8, 10) и
  `NotWrittenInModel` (зона, 2) - единственный источник и для отказа, и для признака `column_editable`,
  и для текста описания инструмента; `DescribeEditableExtra(model)` собирает из них перечень, который
  цитирует отказ. Типы 9 и 11-16 в перечень не входят, потому что колонок этих типов нет ни в одной
  постановке: непроверенное не выдаётся за пишущееся.
- **Колонка типа «Запись» - `LIMIT:`.** `ksValueTypeRecord` - составной элемент, а контракт пишет текст;
  постановки с такой колонкой нет, поэтому `EnsureValueFits` отвергает её кодом
  `CAPABILITY_UNAVAILABLE` с названной причиной, а не пишет в неё строку
  (`ispecificationcolumn_valuetype.html`, `ispecificationcolumn_attributenumber.html`).
- **Перечитывание: запрошенное сверяется, неназванное - нет.** После `ksSpcObjectEnd` строка читается
  ОБЕИМИ дорогами; каждая запрошенная колонка сверяется типоспецифично (`ColumnValueMatches`: «2,5» и
  2.5 - одна масса), а колонки, которых вызов не называл, сравниваются с прочитанными ДО правки
  (`SameColumnValue`); расхождение - `GEOMETRY_FAILED` со снимком. Ответ правки теперь публикует
  колонки строки (`columns`, `column_types`, `column_editable`), как ответ создания.
- **Позицию строки `.spw` ставит документ, и причина установлена документированным чтением.**
  `ISpecificationTuningSection.PutPosition` у раздела 20 = TRUE - «в разделе возможен автоматический
  расчет номеров позиций» (`ispecificationtuningsection_putposition.html`); `ISpecificationTuning.
  InitialPosition` = 1 - «номер позиции, который должен иметь первый объект спецификации»
  (`ispecificationtuning_initialposition.html`). ИЗМЕРЕНО (стадии `spw-columns-*`): правка `ksSpcPosition(4)`
  читается обеими дорогами в сеансе, а после `Save()` и переоткрытия строка показывает 2 - свой номер в
  разделе (соседи: 1 и 2). Поэтому правка позиции у `.spw` отвечает предупреждением
  `specification_position_set_by_document` в `warnings`, названа неприменимой в `unverified_aspects`, а
  строка приёмки `SPEC-06.position_after_reopen` ждёт ОДНО значение - номер документа. `CalculatePosition`
  = TRUE в этой постановке, и его страница («TRUE - расчет позиций автоматически ... не происходит»)
  относится к пересчёту после сортировки, а не к нумерации строки; на поведение она не опирается.
- **Пределы.** Типы колонок, которых нет в постановке (9, 11-16), правкой не пишутся: замер их не
  подтверждает, и `CAPABILITY_UNAVAILABLE` называет перечень пишущихся. Масса адресуется только первой
  колонкой основного блока: `ksSpcMassa` не принимает ни номера, ни блока. Колонка с несколькими блоками
  исполнений пишется в элемент своего блока (`ASSUMPTION:` о порядке элементов, как у создания).
  Запись в модель зоны и переживание сохранения проверены прибором; строка живёт в документе до
  `kompas_save_document`, и переживание проверяет приёмка (`SPEC-06.save_reopen`, `SPEC-09.save_reopen`).

## #spec-spw-zone-text - текст колонки «Зона» и ёмкость ячейки (дефект клиентской приёмки 0.15.0, наряд `DEFECT_ACCEPTANCE_0_15`, 26.11.2026)

Клиентская приёмка 0.15.0 (строка `R1.model_zone_refused`, находка `F3`) записала в «Зону» строки `.spw`
значение «Зона А» и получила не текст, а `zone = "@100~)"` и `note = "правка приёмки @100~)Зона А"` - порча
сохранилась в файл. Замер этого наряда назвал причину, и она НЕ про не-ASCII: граница - ДЛИНА значения.

- **Причина измерена, а не выведена из текста.** Прибор `scripts/probes/spec/SpecProbe.Text.cs` (стадии
  `spw-columns-text`, `spw-columns-text-limits`, `spw-columns-text-width`, `spw-columns-text-wide`,
  `spw-columns-text-create`, `spw-columns-text-read`), постановка - копии `.spw` стиля 1 в
  `scratch/spec-spw-probe/sandbox/texts*.spw`. `ksSetSpcObjectColumnText` отвечает 1 ВСЕГДА, а ячейки
  «Формат» и «Зона» этой постановки вмещают 3 символа: значение до 3 символов пишется в колонку как есть,
  4 и более КОМПАС кладёт в колонку `@100~)` и дописывает весь текст в «Примечание». Алфавит ни при чём:
  «А3», «А3А», «Z1Z», «123» пишутся, «1234», «Zona», «Зона», «АБВГ», «А3-А5» - нет.
- **Тот же дефект у «Формата», и он НЕ у широких колонок.** «АБВГ» в «Формат» даёт то же (`@100~)` плюс
  текст в «Примечании»), а «Примечание» держит 60 символов, пользовательская колонка - не менее 8.
  Поэтому правило узкое: типы 1 и 2, до 3 символов (`SpecificationColumnKeys.NarrowTextTypes`,
  `NarrowTextCapacity`).
- **Обе дороги ведут себя одинаково.** Запись при СОЗДАНИИ строки (API7 `ColumnItems.Value` до первого
  `Update()`) и правка (API5 `ksSetSpcObjectColumnText`) портят одинаково, поэтому правило проверяется в
  обеих точках ДО записи.
- **Отказ до мутации, с названным классом.** `INVALID_ARGUMENT` (существующий код: значение не проходит
  проверку входа) с текстом, который называет ёмкость, наблюдаемое поведение КОМПАС и выход - длинный текст
  писать в `note`. `column_editable` остаётся `true` для «Зоны»/«Формата»: колонка пишется, но только
  значением, которое в ячейку помещается, и это сказано в описании инструментов и в отказе.
- **Код расхождения перечитывания - `VERIFICATION_FAILED`, а не `GEOMETRY_FAILED`.** Геометрии в строке нет:
  не прошла ЗАЯВЛЕННАЯ проверка результата. Ответ называет каждую не прошедшую проверку (в том числе
  соседнюю колонку, которую вызов не называл) в `details.changed_columns` и в снимке. Это изменение
  контракта: тот же отказ раньше приходил кодом `GEOMETRY_FAILED`.
- **Предел правила.** Ёмкость 3 символа - измеренная ёмкость ячейки постановки приёмки (стиль 1). Справка
  v24 не даёт ширины ячейки по ТИПУ колонки, поэтому более широкая постановка получит ложный отказ, пока её
  не измерят заново. Модель по-прежнему отвергает «Зону» целиком (`#spec-spw-columns`): там сеттер не
  пишет ничего.
- **Строки приёмки.** `SPEC-09.zone_cyrillic_written` (кириллица «А3» в пределах ёмкости, «Примечание» не
  тронуто), `SPEC-09.zone_over_cell_refused` (отказ до мутации, документ не изменён),
  `SPEC-09.save_reopen` (кириллическая зона переживает сохранение). Доказательства замера -
  `docs/acceptance/evidence/20261126-defect-acceptance-0-15/`.

## #spec-spw-link-row - связь строки с компонентом: переживание сохранением (наряд `SPEC_SPW_LINK_ROW_0_15`, 17.11.2026)

Третий наряд блока `spec-spw-v1` начинался с замера, без которого код не пишется: переживает ли
связанная с компонентом строка (`AddWithParam` + `IPropertyKeeper`) сохранение и переоткрытие. Замер
ответил «нет» для ОБОИХ видов документа, поэтому `kompas_specification_add_linked_row` не заведён, код
продукта не менялся, полный прогон не запускался. Прибор - `scripts/probes/spec/SpecProbe.Link.cs`
(стадии `link-model-write`, `link-model-write-twice`, `link-spw-write`, `link-spw-write-twice`,
`link-model-read`, `link-spw-read`, `link-key-check`), доказательства -
`docs/acceptance/evidence/20261117-spec-spw-link-50d4348/`, постановка - КОПИИ в песочнице
(`scratch/spec-link-probe/`): сборка `spec-asm.m3d` со своей спецификацией и пустой `.spw` стиля 1.

- **Маршрут замера - документированный.** `IKompasDocument.SpecificationDescriptions.Active`
  (`ikompasdocument_specificationdescriptions.html`) → `BaseObjects.AddWithParam(Param, PropertyObject,
  FillText, Geometry)` (`ispecificationbaseobjects_addwithparam.html`) → `Update()`
  (`ispecificationobject_update.html`). `PropertyObject` - QI `IPropertyKeeper` у `IPart7` компонента
  (`ipropertykeeper.html`: «можно получить у IPart7 ... посредством вызова метода
  IUnknown::QueryInterface»); компонент адресуется документированной рекурсивной коллекцией
  `IPart7.Parts` → `IParts7.Part(index)` (`iparts7_part.html`: «VT_I4 - индекс компонента»);
  `Param` - `IKompasDocument1.GetInterface(ksSpecificationObjectCreateParam)`
  (`ispecificationobjectcreateparam.html`), раздел - `ispecificationobjectcreateparam_section.html`;
  ноль отвергается так же, как у `Add` (`ispecificationbaseobjects_add.html`).
- **Как мерилось.** Для каждого вида документа - две строки: одна с ЯВНЫМИ текстами, вторая с
  `fill_text=true`; у каждой доп. колонка «Примечание» записана ДО первого `Update()`. В СЕАНСЕ
  записаны ключ строки (`ispecificationbaseobject_uniquemetaobjectkey.html` - «Уникальный
  идентификатор объекта»), ключ компонента, `SyncronizeWithProperties`
  (`ispecificationbaseobject_syncronizewithproperties.html`) и поля строки. Затем `Save()`, закрытие и
  чтение файла ДРУГИМ процессом, где ключи компонентов читаются заново. Оба варианта сохранения - ОДНО
  и ДВА `Save()`: строка модели в этом проекте попадала в файл только на следующем сохранении, и
  «не пережило» надо было отделить от «ещё не записано». Дополнительно - перестроение переоткрытого
  документа (`ISpecificationDocument.RebuildDocument` у `.spw`, `ksDocument3D.RebuildDocument()` у
  модели, `ispecificationdocument_rebuilddocument.html`) и два чтения подряд в одном процессе.
- **Таблица замера «вид документа x fill_text - связь пережила / нет»:**

  | Вид документа | `fill_text` | Ключ строки = ключ компонента В СЕАНСЕ | После `Save()` и переоткрытия | Связь пережила |
  |---|---|---|---|---|
  | модель (сборка) | `false` | да | 0 из 5 строк несут ключ компонента | **нет** |
  | модель (сборка) | `true` | да | 0 из 5 строк | **нет** |
  | `.spw` | `false` | да | 0 из 2 строк | **нет** |
  | `.spw` | `true` | да | 0 из 2 строк | **нет** |

  Второй `Save()`, перестроение и повторное чтение ответ не меняют: ключ компонента не возвращается ни
  в одном из четырёх случаев.
- **В сеансе связь есть ровно та, которую обещает справка.** `AddWithParam` создаёт строку,
  `Update()` отвечает True, `UniqueMetaObjectKey` строки РАВЕН ключу `IPropertyKeeper` компонента, поля
  читаются. То есть маршрут найден верно и работает - не переживает ФАЙЛ, а не вызов.
- **Ключ строки - устойчивая величина, и после переоткрытия он свой.** Два чтения одного файла в одном
  процессе дают одни и те же ключи строк (5 из 5, 2 из 2), ключи компонентов между процессами тоже
  совпадают: это не «свежий GUID на каждое обращение», а именно разные объекты. Сохранённая строка
  держит собственный ключ и не связана с компонентом по опубликованной идентичности.
- **`SyncronizeWithProperties` доказательством связи не является.** Свойство равно True у КАЖДОЙ
  строки, включая строки постановки, созданные без связи (`SPC.301.001`, `SPC.301.002`): в сеансе и
  после переоткрытия. По нему нельзя отличить связанную строку от обычной.
- **`fill_text=true` тексты при создании НЕ заполняет.** У такой строки обозначение и наименование
  пусты, количество = 1, доп. колонка на месте - и в сеансе, и в файле, у обоих видов документа.
  Страница обещает «заполнить тексты колонок объекта спецификации по свойствам объекта», а передачу
  изменений связывает с РЕДАКТИРОВАНИЕМ свойств; на постановке при создании заполнять нечего, и
  выдавать такую строку за строку с текстами нельзя.
- **Явные тексты и доп. колонка сохранение переживают** (`LNK.601.001` / `LNK.602.001`, примечание
  `LNK.NOTE`): теряется не строка, а её ключ. Значит, `AddWithParam` пишет строку в файл так же, как
  `Add`, - расходится только связь.
- **Почему инструмент не заведён.** Наряд закрывает этот случай прямо: «вид, где связь не переживает
  сохранение, в инструмент НЕ входит» и «не пережило нигде - инструмент не делать, наряд закрыть
  отчётом замера и записью решения». Проверка перечитыванием В СЕАНСЕ здесь ничего не доказывает: после
  сохранения строка без связи выглядела бы связанной - это ложный успех (`AGENTS.md`, честность
  ответа). Поэтому `kompas_specification_add_linked_row` не заводится, строки `SPEC-10.spw.row.link` в
  матрице нет, каталог, схемы и `docs/02_TOOL_CONTRACTS.md` не менялись, `<Version>` не поднимался.
  Профиль `spec-spw-v1` остаётся на строках `SPEC-05`..`SPEC-09`
  (`coverage/solid-v24/release-profiles/spec-spw-v1.json`), и `explicitly_out_of_scope` называет связь
  строки с компонентом со ссылкой сюда.
- **Пределы замера.** Постановка собрана прибором: компоненты - внешние файлы `p1.m3d`/`p2.m3d`, и их
  блок свойств мог быть пустым, поэтому передача ТЕКСТОВ по свойствам не наблюдалась вовсе. Сохраняет
  ли ключ строка, у компонента которой блок свойств заполнен (сборка, сделанная в КОМПАС вручную), НЕ
  измерено; не измерена и передача изменений свойств после переоткрытия, и флаг `IPart7.CreateSpcObjects`
  («Объекты удаляются при перестроении спецификации, если у компонента выключен данный флаг»,
  `ipart7_createspcobjects.html`) не трогался. Решение наряда опирается на опубликованную идентичность
  (`UniqueMetaObjectKey`) и на текст наряда, а не на догадку о внутреннем хранилище свойств.
- **Для справки: API5-флаг синхронизации** - `ksGetSpcPropertyFill`/`ksSetSpcPropertyFill`
  (`ksspecification_ksgetspcpropertyfill.html`, «Синхронизировать со свойствами компонента»): замером
  не пользовались, потому что он не входит в маршрут наряда; назван, чтобы следующий наряд не искал его
  заново.

## #spec-model-columns - колонки строк модели в `kompas_get_specification` (наряд `DEBT_SPEC_TRUTH_0_17`, 28.11.2026)

Клиентская приёмка 0.15.0 (строка `R1.spec_model_rows`, находка `F1`) увидела у ПРОЧИТАННЫХ строк модели
`columns = column_types = column_editable = null`, тогда как ответы `kompas_specification_add_row` и
`_edit_row` по той же строке несут три заполненных словаря. По смыслу контракта `null` значит «колонки у
объекта нет», а колонки у модельной строки есть и пишутся: дефект поля ответа, а не свойство строки.

- **Причина.** `ReadSpecificationLine` собирает только четыре поля и `unique_number`; блок колонок
  собирает `Api7ColumnPublication`, и читатель списка его не вызывал, хотя оба пишущих ответа вызывают.
- **Правка.** Читатель модели прикрепляет блок к строке ТЕМ ЖЕ помощником и той же формой, что пишущие
  ответы (`Api7ColumnPublication(item, model: true)` плюс `with { Columns, ColumnTypes, ColumnEditable }`);
  второго читателя колонок нет. `model: true` - не догадка: `GetSpecification` пускает только сборку и
  деталь (`RequireModelForSpecification`), а этот признак и есть то, что называет «Зону» неписаной.
- **Маршрут документирован.** `ispecificationobject_columns.html`,
  `ispecificationobject_additionalcolumns.html`, `ispecificationcolumn_columntype.html`,
  `ispecificationcolumn_columntypenumber.html`, `ispecificationcolumn_valuetype.html`,
  `ispecificationcolumnitems_item.html`, `ispecificationcolumnitem_value.html`,
  `ksspecificationcolumntypeenum.html` (зеркало v24, каталог `docs-wire-20261026-bom`). Значение
  публикуется как документ его отдаёт: текст - текстом, число - числом; колонка без элементов остаётся
  `null` («не прочитано»), пустой текст - `""`, пустое число - `0`.
- **Заметки.** Колонка стиля без элементов называется один раз, а не по разу на строку: `notes` ответа
  дедуплицируются так же, как в ответе чтения `.spw`.
- **Строка приёмки усилена.** `SPEC-02.read_by_other_tool` теперь требует у ПРОЧИТАННОЙ строки модели
  три словаря, четыре поля строки среди ключей и `column_editable.zone = false`; до правки она
  проверяла только значения полей и дефект пропускала.
- **Модульный тест.** `[ComImport]`-интерфейсы не реализуются тестовой подменой, поэтому связка держится
  чтением источника (`SpecificationReadTests`): читатель модели обязан звать тот же помощник с
  `model: true`. Значения доказаны живой строкой приёмки.

## #spec-refusal-column-name - имя колонки в отказе о ёмкости ячейки (наряд `DEBT_SPEC_TRUTH_0_17`, 28.11.2026)

Строка 108: текст отказа `INVALID_ARGUMENT` о ёмкости ячейки нёс неподставленное `«{key}»` вместо имени
колонки. Вторая часть сообщения была склеена обычной строковой константой (без `$`), поэтому подстановка
не выполнялась, а в первой части подставлялась. Клиент видел `{key}`, а не `zone`.

- **Правка.** Вторая часть стала интерполированной строкой: обе половины текста называют одну и ту же
  колонку. Текст остаётся русским; код, ёмкость, наблюдаемое поведение и выход (`note`) не менялись.
- **Тест.** `SpecificationExtraColumnTests` требует `«zone»` и ЗАПРЕЩАЕТ `{key}` в тексте. Строки
  приёмки `SPEC-09.zone_over_cell_refused` (`.spw`) и `SPEC-09.model_zone_refused` (модель) названы так
  же - отказ без имени колонки ловится и прибором.

## #spec-create - создание документа-спецификации `.spw` с нуля (наряд `KIT_DOC_GAPS_0_19`, 09.12.2026)

**Что решено.** `kompas_create_document` принимает `kind=specification` и создаёт документ-спецификацию
документированным `IDocuments.Add(long Type, BOOL Visible)` с типом `ksDocumentSpecification` = 3
(`idocuments_add.html`, `documenttypeenum.html`). Поля `name` и `marking` у этого вида ОТВЕРГАЮТСЯ: у
документа-спецификации нет ни имени объекта (`ksPart.name`), ни обозначения детали, и молчаливое
игнорирование выглядело бы применённым.

**Почему это отдельная ветка, а не `Document3D.Create`.** `ksDocument3D.Create` создаёт только деталь
или сборку; спецификация - 2D-документ, и её создаёт коллекция документов API7. Вид подтверждается
собственным `DocumentType` созданного документа, а документ другого вида закрывается обратно и
называется отказом, а не выдаётся за спецификацию.

**Предел, названный прямо.** `IDocuments.Add` называет только тип и видимость; стиль и оформление
созданного документа - умолчание ядра, выбора стиля у инструмента нет (`ASSUMPTION:` наряда реализации).

**Чем подтверждено.** Строка `SPEC-10.spw_create_save_reopen`: документ создан с нуля, получил строку
через `kompas_specification_add_row`, сохранён `kompas_save_document`, закрыт и открыт заново
`kompas_open_document` по `.spw`; после переоткрытия строка `SPC.910.001` / «Строка новой спецификации» /
3 прочитана `kompas_get_specification_document`.

## #spec-link - подключение сборки или чертежа к спецификации (наряд `KIT_DOC_GAPS_0_19`, 09.12.2026)

**Что решено.** `kompas_link_specification` записывает `ISpecificationDescription.SpecificationDocumentName`
(полное имя файла `.spw`) и `ISpecificationTuning.LinkType` (режим связи), затем вызывает
`ISpecificationDescription.Update()` и ПЕРЕЧИТЫВАЕТ оба значения. Успех - прочитанное, а не возврат
сеттера: измерено, что `Update()` отвечает FALSE на применённой записи (`LinkType = ksLinkNone` и
`ksLinkWithPositionCalculate` записались, а вернули FALSE).

**Документированная граница.** `SpecificationDocumentName` доступно «только для чертежа или сборки»
(`ispecificationdescription_specificationdocumentname.html`); деталь, документ-спецификация и фрагмент
отвергаются `WRONG_DOCUMENT_KIND`. Режимы - `slNone` / `slOnlyObjects` / `slWithPositionCalculate`
(`ispecificationtuning_linktype.html`); имена клиента `none` / `only_objects` /
`with_position_calculate`, умолчание - `only_objects`. Файл обязан существовать: связь с отсутствующим
файлом читалась бы именем, но ничего не передавала.

**ИЗМЕРЕННАЯ НОРМАЛИЗАЦИЯ РЕЖИМА.** Запрос `only_objects` перечитывается как `with_position_calculate`:
у раздела 20 стиля включён пересчёт позиций (`ISpecificationTuningSection.PutPosition = TRUE`), и
КОМПАС ведёт связь в режиме пересчёта. Связь при этом УСТАНОВЛЕНА, поэтому ответ несёт прочитанный
`link_type` рядом с `link_type_requested`, а разница названа в `notes` (`link_type_normalised`), а не
превращена в отказ уже установленной связи. Режимы `none` и `with_position_calculate` записываются как
запрошены - то есть сеттер действует, и нормализация относится именно к `only_objects`.

**Повтор не пишет (клиентская приёмка 0.19.0, 11.12.2026).** ИЗМЕРЕНО: повтор с тем же именем и
режимом, которые документ УЖЕ держит, отвечает `Update() → False`, но всё равно помечает документ
изменённым и поднимает ревизию (1 → 2 на чистом переоткрытом документе). Прежний ответ при этом нёс
`revision_after = null`, и следующая мутация с ревизией из контекста получала `REVISION_CONFLICT`.
Поэтому связь читается ДО записи: если имя файла (полный путь, без учёта регистра) и режим совпали,
вызов не пишет, отвечает `document_changed = false` и текущей `revision_after`, а в `notes` называет
`specification_link_already_set`. Выполненная запись отвечает `document_changed = true` и фактической
`revision_after`; отказ после частичной записи поднимает ревизию ДО выброса и называет её в
`details.revision_after`. Контракт мутации (поля `document_changed`, `revision_after`) теперь
соблюдается и этим инструментом.

**Где читается связь.** Полем `link` ответа `kompas_get_specification`: `specification_document_name`,
`link_type`, `link_type_code`, `notes`. Связь переживает сохранение и переоткрытие модели. Синхронизация
документов (`IDocuments.DocumentSynchronize`) этим вызовом НЕ выполняется: передача идёт сохранением
модели, и поле признака синхронизации не входит в контракт.

**Чем подтверждено.** Строка `SPEC-11.link_model_to_spw`: три записи режима (`only_objects`, `none`,
`with_position_calculate`) с перечитыванием каждого, связь в `kompas_get_specification`, сохранение и
переоткрытие сборки, отказы `INVALID_ARGUMENT` (неизвестный режим) и `DOCUMENT_NOT_FOUND`
(отсутствующий файл) до записи. `specification_path` входит в список полей политики путей
(`ToolInvoker.PathFields`) как путь ЧТЕНИЯ.
