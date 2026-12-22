# Инструменты Kompas3D MCP

Полный список инструментов сервера. Схемы аргументов каждого инструмента лежат в
[`schemas/`](../schemas/), подробные контракты описаны в [02_TOOL_CONTRACTS.md](02_TOOL_CONTRACTS.md).

<!-- Всё между метками НИЖЕ сгенерировано из реестра инструментов. Правка внутри меток запрещена:
     следующая генерация её затрёт. Обновить блок: python scripts/update-tool-listing.py
     Источник - src/KompasMcp.Host/Catalog/ToolCatalog.cs. -->

<!-- BEGIN TOOL LISTING -->
Всего инструментов: 147.

| Инструмент | Путь вызова | Назначение | Что делает |
|---|---|---|---|
| `kompas_health` | direct | Состояние сервера | Жив ли Host, в каком состоянии Worker и очередь. |
| `kompas_diagnostic_package` | run | Диагностический пакет | Собирает zip для разбора неполадки: манифест, окружение, процессы КОМПАС и сервера, хвосты журнала операций и журнала Хоста. |
| `kompas_capabilities` | direct | Что реально поддержано | Перечень инструментов ЭТОЙ сборки (те же имена, что в tools/list), версия сервера (та же, что в serverInfo.version) и среда исполнения. host_runtime и host_process_bitness приходят от Хоста всегда; machine_bitness, os, local_server,… |
| `kompas_session_status` | direct | Состояние сеанса | Кто владеет сеансом КОМПАС и можно ли его занять. |
| `kompas_acquire_session` | direct | Занять сеанс | Явный захват CAD-сеанса. |
| `kompas_release_session` | direct | Освободить сеанс | Отдать CAD-сеанс другому чату, не завершая приложение-клиент. |
| `kompas_operation_status` | run | Состояние операции | Состояние одной операции по operation_id: queued (стоит в очереди Хоста и в Worker не уходила), running (передана в Worker), succeeded, failed, cancelled, outcome_unknown. |
| `kompas_operation_cancel` | run | Отменить операцию | Просит прекратить операцию по operation_id. |
| `kompas_operation_reconcile` | run | Согласовать исход операции | Определяет фактический исход операции, у которой он неизвестен (outcome_unknown): сравнивает записанные в журнале документ и исходную ревизию с текущей ревизией документа. |
| `kompas_connect` | direct | Подключиться к КОМПАС | attach - подключиться к уже запущенному экземпляру (нужен однозначный выбор, иначе AMBIGUOUS_APPLICATION; при НУЛЕ кандидатов код APPLICATION_DISCONNECTED с причиной reason: kompas_process_not_running - процесс не запущен,… |
| `kompas_disconnect` | direct | Отсоединиться | По умолчанию только отсоединяет сервер. close_owned_application закрывает тот экземпляр, который сервер запустил сам; пользовательский КОМПАС не завершается никогда. |
| `kompas_create_document` | direct | Создать документ | Новый несохранённый документ с UUID. |
| `kompas_open_document` | direct | Открыть документ | Открывает файл из разрешённого корня. |
| `kompas_list_documents` | run | Список документов | Документы, зарегистрированные сервером в этом экземпляре. |
| `kompas_get_context` | direct | Контекст документа | Тип, путь, признак изменения, ревизия, число тел и признаков. feature_count считает ТЕ ЖЕ операции дерева (o3d_operationElement = 110), что и kompas_list_features, и эскизы в него НЕ входят - их перечисляет kompas_list_sketches. |
| `kompas_save_document` | run | Сохранить документ | Save без пути или SaveAs с путём. |
| `kompas_close_document` | direct | Закрыть документ | Без явной dirty_policy изменённый документ - DOCUMENT_DIRTY; неподтверждённое закрытие - OUTCOME_UNKNOWN, а не успех. |
| `kompas_checkpoint` | run | Контрольная точка документа | Контрольная точка - КОПИЯ ФАЙЛА документа в служебном каталоге, а не снимок модели в памяти: create копирует файл с диска, restore пишет его обратно и открывает заново, drop удаляет точку. |
| `kompas_list_checkpoints` | run | Список контрольных точек | Точки одного документа: те же, что снимает kompas_checkpoint (копии ФАЙЛА в служебном каталоге; у сборки - несколько файлов графа). |
| `kompas_list_features` | run | Признаки | ОПЕРАЦИИ дерева модели с непрозрачными ссылками, привязанными к ревизии: перечисляется коллекция типа o3d_operationElement = 110 - по obj3dtype.html «Операции (от o3d_baseExtrusion до o3d_cylindricSpiral)». |
| `kompas_list_sketches` | run | Эскизы | Перечисляет ЭСКИЗЫ детали с непрозрачными ссылками, привязанными к текущей ревизии. |
| `kompas_list_bodies` | run | Тела | Тела документа: тип, габарит, число граней и уникальных рёбер. |
| `kompas_set_visibility` | run | Скрыть или показать экземпляр или тело | Меняет признак видимости ОДНОГО объекта по адресу, которым уже пользуются инструменты продукта: component_ref из kompas_list_components (вложенный экземпляр тоже - маршрут API7, адрес API5 не нужен) либо body_ref из kompas_list_bodies. |
| `kompas_get_color` | run | Цвет и оптика объекта | Читает цвет и оптические свойства ОДНОГО объекта: самой модели (верхний компонент документа - «деталь целиком»), экземпляра сборки (component_ref из kompas_list_components, вложенный тоже) или тела (body_ref из kompas_list_bodies). |
| `kompas_set_color` | run | Задать цвет и оптику объекта | Меняет цвет и оптические свойства ОДНОГО объекта: самой модели (верхний компонент документа - «деталь целиком»), экземпляра сборки (component_ref, вложенный тоже) либо тела (body_ref). |
| `kompas_get_bom` | run | Сводка BOM по сборке | Сводка состава сборки: строки {file, name, marking, material, instances} и итоги {instances, unique_files, skipped}. |
| `kompas_export_bom` | run | Выгрузить BOM в файл | Пишет те же строки, что kompas_get_bom, в файл: формат выбирается расширением - .csv или .json (иное расширение отвергается). |
| `kompas_get_component_properties` | run | Свойства компонента | Свойства одного экземпляра сборки: {file, name, marking, material, hidden, excluded, standard, multi_body}. |
| `kompas_get_specification` | run | Спецификация модели | Объекты родной спецификации КОМПАС в открытой модели: {section, section_number, position, marking, name, quantity, unique_number, columns, column_types, column_editable} - то, что занёс конструктор. columns - значения КОЛОНОК по ключу ТИПА… |
| `kompas_get_specification_document` | run | Строки документа-спецификации (.spw) | Объекты родной спецификации ДОКУМЕНТА .spw: {section, section_number, position, marking, name, quantity, unique_number, columns, column_types} - тот же вид строк, что у kompas_get_specification, но прочитанный у самого… |
| `kompas_link_specification` | run | Подключить спецификацию к сборке или чертежу | Подключает СБОРКУ или ЧЕРТЁЖ к документу-спецификации .spw и перечитывает связь. specification_path - абсолютный путь к существующему файлу .spw. link_type: only_objects (по умолчанию) - при сохранении модели правки объектов спецификации… |
| `kompas_specification_add_row` | run | Создать строку спецификации (модель или .spw) | Создаёт СТРОКУ спецификации - в модели (детали или сборки) либо в ДОКУМЕНТЕ-спецификации .spw - и подтверждает её обратным чтением. |
| `kompas_specification_edit_row` | run | Изменить строку спецификации (модель или .spw) | Правит УЖЕ СУЩЕСТВУЮЩУЮ строку спецификации - в модели (детали или сборки) либо в ДОКУМЕНТЕ-спецификации .spw - и подтверждает правку перечитыванием. |
| `kompas_specification_delete_row` | run | Удалить строку спецификации (модель или .spw) | Удаляет СУЩЕСТВУЮЩУЮ строку спецификации - в модели (детали или сборки) либо в ДОКУМЕНТЕ-спецификации .spw - и подтверждает удаление перечитыванием. |
| `kompas_list_components` | run | Компоненты сборки | Структура сборки: экземпляры компонентов с именами/марками, признаком «деталь/сборка», кратностью, состоянием фиксации/загрузки, числом тел и граней и ссылкой на экземпляр. |
| `kompas_insert_component` | run | Вставить компонент | Вставляет компонент из файла-источника в сборку документированным IPart7.Parts → IParts7.AddFromFile. |
| `kompas_set_component_placement` | run | Задать размещение компонента | Задаёт размещение компонента жёстким преобразованием (начало и две оси) и перечитывает его. |
| `kompas_replace_component` | run | Заменить компонент | Заменяет файл-источник компонента с сохранением размещения документированным ksPart.fileName + ksPart.Update; результат проверяется чтением обратно. |
| `kompas_check_component_links` | run | Проверить ссылки компонентов | Проверяет ссылки компонентов на файлы-источники: отсутствующий источник НАЗЫВАЕТСЯ, а не выдаётся за исправный. |
| `kompas_delete_component` | run | Удалить компонент сборки | Удаляет компонент ВЕРХНЕГО уровня из сборки документированным ksDocument3D.DeleteObject (страница «Удалить объект: деталь, операцию, сопряжение»). |
| `kompas_set_dismantle` | run | Включить разнесённый вид и записать шаги разнесения | Включает и выключает разнесённый вид сборки (IAssemblyDocument.DismantleMode) и записывает шаги разнесения документированным QI(IAssemblyDocument → IDismantleParameters) → AddDismantleStep/Parts/Distance/DirectionObject → Update. |
| `kompas_list_dismantle_steps` | run | Шаги разнесения сборки | Читает режим разнесённого вида и шаги разнесения документированным маршрутом DismantleStepsCount / DismantleStep[i] / Parts / Distance. |
| `kompas_create_section` | run | Создать динамическое сечение модели | Создаёт динамическое сечение детали или сборки документированным QI(IKompasDocument3D → IDynamicCrossSectionsManager) → AddDynamicCrossSection → AddStep(ksDCSTByOffsetPlane) → Parameters → QI(ByOffsetPlane) → OffsetPlane →… |
| `kompas_set_section_mode` | run | Включить или выключить режим сечения модели | Включает и выключает отображение динамического сечения документированным IDynamicCrossSectionsManager.DynamicCrossSectionModeOn и подтверждает запись чтением обратно: несовпадение - CAPABILITY_UNAVAILABLE, а не «записано». |
| `kompas_list_sections` | run | Сечения модели | Читает режим и динамические сечения документированным маршрутом DynamicCrossSectionsCount / DynamicCrossSection[i] / StepsCount / Step[j] / Parameters / OffsetPlane. |
| `kompas_check_interference` | run | Пересечения компонентов сборки | Проверяет тела компонентов сборки по парам документированным ksBody.CheckIntersectionWithBody и называет тип каждого пересечения по Intersection_Type (itBody - пересечение образует тело). |
| `kompas_measure_gap` | run | Минимальное расстояние между компонентами | Измеряет минимальное расстояние (и угол, где он определён) между двумя компонентами сборки или их гранями документированным IMeasurement3D: справка прямо называет комбинации «тело и компонент», «компонент и компонент». |
| `kompas_list_mates` | run | Сопряжения сборки | Перечень сопряжений: тип, выравнивание, фиксация, параметр, оба базовых объекта, подтверждение Valid и - для передачи - MotionType/Scale/Direction, для симметрии - плоскость симметрии, для зависимого положения - BySample и оба образца. |
| `kompas_create_mate` | run | Создать сопряжение | Создаёт сопряжение граней двух компонентов (Add → BaseObject1/2 → Update); подтверждение - Valid, а не Update()=true. |
| `kompas_set_mate_parameter` | run | Задать параметр сопряжения | Задаёт параметр сопряжения (расстояние или угол) либо, у механической передачи, коэффициент и направления, и сверяет перечитанное из модели с запрошенным. |
| `kompas_set_mate_fixed` | run | Задать фиксацию сопряжением | Задаёт признак фиксации компонентов сопряжением (ksMateFixedTypeEnum: none/first/second) и перечитывает его. |
| `kompas_delete_mate` | run | Удалить сопряжение | Удаляет сопряжение документированным вызовом по виду сопряжения: обычное - RemoveMateConstraint(constraintType, obj1, obj2), оба объекта берутся у самого сопряжения через GetBaseObj(1\|2); механическая передача - DeleteObject(объект… |
| `kompas_create_sheet_metal_body` | run | Создать листовое тело | Создаёт листовое тело из существующего эскиза детали. |
| `kompas_get_sheet_metal` | run | Листовое тело: чтение | Читает листовое состояние и НИЧЕГО не пишет: по body_ref - одно тело, без него - все тела документа плюс счётчики коллекций контейнера, которые называет страница isheetmetalcontainer.html. |
| `kompas_edit_sheet_metal_body` | run | Изменить листовое тело | Меняет толщину, радиус сгиба, способ развёртки и его поле у существующего тела. |
| `kompas_create_sheet_metal_bend` | run | Создать сгиб листового тела | Создаёт сгиб по ОДНОМУ ребру листового тела. |
| `kompas_create_sheet_metal_hole` | run | Создать отверстие листового тела | Создаёт круглое отверстие в листовом теле по опорной грани и координатам центра. |
| `kompas_create_sheet_metal_cut` | run | Создать вырез листового тела | Вырезает листовое тело по ЭСКИЗУ, опора которого - плоская грань этого тела. |
| `kompas_set_sheet_metal_unfold` | run | Развернуть листовое тело или согнуть обратно | Разворачивает листовое тело или сгибает его обратно через параметры развёртки (ISheetMetalBendUnfoldParameters контейнера). |
| `kompas_get_sheet_metal_unfold` | run | Прочитать развёртку листового тела | Читает состояние развёртки листового тела: Unfold, IsCreated, неподвижные грани (адресами) и число исключённых сгибов. |
| `kompas_export_sheet_metal_flat_dxf` | run | Выгрузить развёртку листовой детали в DXF | Строит развёртку листовой детали и выгружает её в файл DXF документированным маршрутом: временный чертёж -> IViews.AddStandartViews по СОХРАНЁННОМУ файлу детали -> IAssociationView.ProjectionName = имя проекции развёртки ->… |
| `kompas_export_flat_dxf` | run | Выгрузить контур плоской детали в DXF | Выгружает контур плоской детали постоянной толщины в DXF документированным маршрутом: проверка граней -> временный чертёж -> IViews.AddStandartViews по СОХРАНЁННОМУ файлу детали -> конвертер DXF -> перезапись файла в контур. |
| `kompas_measure` | run | Измерить | Габарит, объём, площадь, центр масс. |
| `kompas_create_sketch` | run | Создать эскиз | Эскиз на плоскости: base (стандартная xy/xz/yz, при необходимости со смещением offset_mm) ЛИБО reference (ссылка вида plane - смещённая или вспомогательная плоскость, например построенная от грани инструментом kompas_create_aux_geometry)… |
| `kompas_edit_sketch` | run | Изменить эскиз | Добавить (append), заменить целиком (replace) или очистить (delete_entities) примитивы эскиза. |
| `kompas_set_sketch_plane` | run | Сменить опорную плоскость эскиза | Меняет ОПОРНУЮ плоскость СУЩЕСТВУЮЩЕГО эскиза: зависимое тело перестраивается по новой опоре, профиль эскиза не меняется. |
| `kompas_finish_sketch` | run | Завершить эскиз | Закрывает редактирование. |
| `kompas_extrude` | run | Выдавить | Базовое выдавливание, приклеивание или вырезание. |
| `kompas_fillet` | run | Скругление | Скругление по явным edge_ref из kompas_read_topology (рёбра конечного тела, не EntityCollection(7)). |
| `kompas_chamfer` | run | Фаска | Фаска по явным edge_ref из kompas_read_topology (рёбра конечного тела, а не элементы построения). |
| `kompas_hole` | run | Родное отверстие | Родное отверстие на явной опорной грани face_ref из kompas_read_topology. |
| `kompas_rotated` | run | Вращение | Признак вращения: плоский замкнутый эскиз-профиль разворачивается вокруг явной оси. |
| `kompas_sweep` | run | Элемент по траектории | Кинематическая операция: новое тело по одному замкнутому профилю и непрерывной плоской траектории (SM-04, профиль mechanical-core-v1). |
| `kompas_loft` | run | Элемент по сечениям | Новое тело по двум и более сечениям; порядок массива - порядок соединения. |
| `kompas_shell` | run | Оболочка | Оболочка постоянной толщины с удалением выбранных граней (SM-13). |
| `kompas_rib` | run | Ребро жёсткости | Ребро жёсткости по РАЗОМКНУТОЙ цепочке эскиза, толщина односторонняя или симметричная (SM-14). |
| `kompas_draft` | run | Уклон от основания | Уклон плоских граней тела от основания (SM-12). |
| `kompas_draft_from_edges` | run | Уклон от базовой линии | Уклон граней от базовой линии (SM-12). |
| `kompas_create_thread` | run | Условное изображение резьбы | Родное условное обозначение резьбы КОМПАС на цилиндре (SM-08). |
| `kompas_pattern_grid` | run | Массив по сетке | Массив экземпляров в узлах параллелограммной сетки. |
| `kompas_pattern_circular` | run | Массив по концентрической сетке | Массив по концентрической сетке (SM-19). |
| `kompas_pattern_mirror` | run | Зеркальный массив | Зеркальное отражение операций либо тел относительно ПЛОСКОСТИ (SM-23). |
| `kompas_pattern_path` | run | Массив компонентов по кривой | Массив КОМПОНЕНТОВ сборки вдоль КРИВОЙ. |
| `kompas_pattern_points` | run | Массив операций по точкам | Массив ОПЕРАЦИЙ детали по управляющим точкам (SM-21, профиль part-ops-v1). |
| `kompas_pattern_table` | run | Массив операций по таблице | Массив ОПЕРАЦИЙ детали по координатам из текстового файла (SM-18, профиль part-ops-v1). |
| `kompas_pattern_derived` | run | Массив компонентов по образцу | Массив КОМПОНЕНТОВ сборки по образцу (SM-22, профиль part-ops-v1). |
| `kompas_get_pattern` | run | Параметры массива | Что сервер видит в существующем признаке массива либо зеркала: семейство (по ответу на QI, а не по памяти вызывающего), направления, шаги, количества, углы, способ построения, флаги границы, ось/плоскость, SaveInitialObjects, число… |
| `kompas_boolean` | run | Булева операция над телами | Объединение, разность или пересечение тел с ЯВНОЙ целью и ЯВНЫМ набором инструментов (docs/05 SM-15). |
| `kompas_split` | run | Разделить тело плоскостью | Разделение тела плоскостью на части (docs/05 SM-16). |
| `kompas_cut_by_plane` | run | Отсечь тело по одну сторону плоскости | Отсечение тела плоскостью с ЯВНЫМ выбором оставляемой стороны (docs/05 SM-16). |
| `kompas_reposition` | run | Перенести или повернуть тело | Перенос тела на вектор и поворот вокруг оси (docs/05 SM-17). |
| `kompas_move_faces` | run | Переместить грани тела | Прямое моделирование: грани тела сдвигаются вдоль своей нормали на заданное расстояние (SM-24, профиль direct-faces-v1). |
| `kompas_delete_faces` | run | Удалить грани тела | Прямое моделирование: грани тела удаляются без правки дерева построения (SM-24, профиль direct-faces-v1). |
| `kompas_restore_faces` | run | Восстановить поверхность по грани | Прямое моделирование: из названной грани создаётся поверхность (SM-24.restore_faces.by_face, профиль direct-faces-v1). |
| `kompas_get_feature` | run | Параметры признака | Что сервер видит в определении существующего признака: семейство, имя, стороны выдавливания с условием конца и глубиной, тонкая стенка, параметры фаски (катеты, transfer, а когда доступен маршрут чтения угла - угол и способ построения),… |
| `kompas_get_sketch_status` | run | Определённость эскиза | Отвечает на вопрос «этот эскиз сейчас полностью определён?» - читается тот же агрегированный статус системы ограничений, который КОМПАС показывает знаками «+», «−», «!». |
| `kompas_update_feature` | run | Изменить параметр признака | Правка существующего признака на месте, без удаления и пересоздания. |
| `kompas_set_feature_suppressed` | run | Подавить или восстановить признак | excluded=true отключает признак, false включает обратно. |
| `kompas_delete_feature` | run | Удалить признак, эскиз или объект вспомогательной геометрии | Удаляет объект модели детали по ссылке из перечня: ПРИЗНАК (kompas_list_features), ЭСКИЗ (kompas_list_sketches) или объект ВСПОМОГАТЕЛЬНОЙ ГЕОМЕТРИИ - плоскость, ось, точку (kompas_list_aux_geometry). |
| `kompas_rebuild` | run | Перестроить | Перестроение документа. |
| `kompas_export_step` | run | Экспорт STEP | Экспорт нативным конвертером. |
| `kompas_export_iges` | run | Экспорт IGES | Сохранение модели в файл IGES документированным маршрутом ksDocument3D.SaveAsToAdditionFormat с IAdditionFormatParam (format_IGES=4). |
| `kompas_export_stl` | run | Экспорт STL | Сохранение модели в файл STL маршрутом ksDocument3D.SaveAsToAdditionFormat с IAdditionFormatParam (format_STL=6). |
| `kompas_import_step` | run | Импорт STEP | Чтение STEP. |
| `kompas_export_image` | run | Снимок модели или чертежа | Растровый снимок документированным маршрутом API5: ksDocument3D.RasterFormatParam → ksRasterFormatParam → SaveAsToRasterFormat; ЧЕРТЁЖ снимается тем же маршрутом на своём указателе (ksDocument2D.RasterFormatParam → ksRasterFormatParam →… |
| `kompas_create_drawing_views` | run | Создать стандартные виды чертежа | Строит группу стандартных ассоциативных видов модели маршрутом API7: IKompasDocument2D.ViewsAndLayersManager → IViews.AddStandartViews(FileName, ProjectionName, ProjectionsTypes, X, Y, Scale, DX, DY). |
| `kompas_create_local_view` | run | Создать местный вид (вырыв) на виде | Создаёт замкнутый круглый контур в опорном ассоциативном виде и строит по нему местный вид (IAssociationView.CreateLocalView, iassociationview_createlocalview.html); переключает усечённое изображение свойства IAssociationView.Local… |
| `kompas_add_drawing_symbol` | run | Добавить обозначение шероховатости, базы или допуска | Создаёт обозначение на виде документированным маршрутом контейнера ISymbols2DContainer: Roughs.Add() → IRough/IRoughParams (SignType, RoughParamText, LeaderLength/Angle) (iroughs_add.html, irough_props.html, iroughparams_props.html);… |
| `kompas_create_section_view` | run | Создать разрез или сечение модели на чертеже | Строит ассоциативный РАЗРЕЗ или СЕЧЕНИЕ по существующему ассоциативному виду маршрутом API7: ISymbols2DContainer.CutLines → ICutLines.Add() → ICutLine.Points / ArrowPos → IDrawingObject.Update, затем IViews.Add(vt_Section) →… |
| `kompas_update_section_view` | run | Изменить разрез или сечение чертежа | Меняет трассу существующего разреза или сечения, сторону стрелок, масштаб и точку привязки: трасса пишется в опорную линию вида (ICutLine.Points, ICutLine.ArrowPos), геометрия - в вид (IView.Scale/X/Y), каждая запись завершается… |
| `kompas_get_section_view` | run | Прочитать разрез или сечение чертежа | Читает вид-разрез по ссылке: тип вида, вид изображения (kind: cut - разрез, section - сечение, по прочитанному Section), значение Section, масштаб, точку привязки, трассу линии разреза в мм вида, сторону стрелок, букву, обозначение… |
| `kompas_delete_section_view` | run | Удалить разрез или сечение чертежа | Удаляет вид-разрез документированным IDrawingObject.Delete() и, если не задан keep_cut_line, линию разреза - отдельным Delete(), потому что ядро вид удаляет, а линию оставляет (измерено). |
| `kompas_list_drawing_views` | run | Перечень видов чертежа | Читает виды чертежа через IKompasDocument2D.ViewsAndLayersManager.Views: номер, имя, тип, масштаб, координаты точки привязки и - для ассоциативных видов - файл-источник, имя проекции, видимость скрытых и осевых линий, число объектов. |
| `kompas_list_dimensions` | run | Перечень размеров вида чертежа | Читает размеры выбранного вида через ISymbols2DContainer, полученный из IView: LineDimensions, RadialDimensions, DiametralDimensions, AngleDimensions. |
| `kompas_check_text_overlap` | run | Проверить наложения надписей на листе | Перечисляет наложения НАДПИСЕЙ чертежа: текст размеров всех видов, обозначения видов и разрезов, технические требования и основную надпись. |
| `kompas_add_dimension` | run | Поставить размер на виде | Линейный, радиальный, диаметральный или угловой размер в выбранном виде через ISymbols2DContainer, полученный из IView: LineDimensions.Add(), RadialDimensions.Add(), DiametralDimensions.Add(), AngleDimensions.Add(ksDrADimension) - каждый… |
| `kompas_set_title_block` | run | Заполнить основную надпись | Записывает значения в ячейки основной надписи через ILayoutSheet.Stamp → IStamp: IStamp.Text(Id) ВОЗВРАЩАЕТ IText (чтение - не установщик), запись идёт через IText.Str, затем IStamp.Update(). |
| `kompas_set_sheet_format` | run | Сменить формат листа чертежа | Меняет формат листа СУЩЕСТВУЮЩЕГО чертежа документированным маршрутом: ILayoutSheet.Format → ISheetFormat (свойства Format, VerticalOrientation, FormatMultiplicity, FormatWidth, FormatHeight), затем ОБЯЗАТЕЛЬНЫЙ ILayoutSheet.Update -… |
| `kompas_export_drawing` | run | Выгрузить чертёж в DXF или DWG | Экспорт чертежа документированным маршрутом конвертера: IApplication.Converter → IConverter.GetFilter(docType, saveAs, out command) → IConverter.Convert(InputFile, Outfile, Command, ShowParam). |
| `kompas_edit_view` | run | Изменить вид чертежа | Изменяет СУЩЕСТВУЮЩИЙ вид документированными записываемыми свойствами: масштаб (IView.Scale), точку привязки (IView.X / IView.Y), поворот (IView.Angle) и проекционную связь с опорным видом (IAssociationView.ProjectionLink). |
| `kompas_rebuild_drawing_views` | run | Перестроить чертёж после изменения модели | Перестраивает чертёж документированным маршрутом API7, чтобы ассоциативный вид заново построил проекцию из изменённой модели: IDrawingDocument приводится к IKompasDocument2D1, вызывается RebuildDocument() (справка v24:… |
| `kompas_set_technical_demand` | run | Записать технические требования чертежа | Пишет блок технических требований документированным маршрутом API7: IDrawingDocument.TechnicalDemand → ITechnicalDemand.Text (read-only свойство, отдающее интерфейс IText) → IText.Str (запись) → ITechnicalDemand.Update() («применить… |
| `kompas_get_title_block` | run | Прочитать ячейки основной надписи | ЧИТАЕТ ячейки основной надписи и НИЧЕГО не записывает: IStamp.Text(Id) - свойство только для чтения, отдающее IText, а IText.Str читается без изменения. |
| `kompas_get_technical_demand` | run | Прочитать технические требования | ЧИТАЕТ блок технических требований и НИЧЕГО не записывает: IDrawingDocument.TechnicalDemand → ITechnicalDemand.Text (свойство только для чтения, отдающее IText) → IText.Str (чтение); IsCreated - «отображение технических требований в… |
| `kompas_list_variables` | run | Внешние переменные детали | ЧИТАЕТ внешние параметрические переменные ВЕРХНЕГО компонента детали и ничего не записывает: IPart.VariableCollection() отдаёт «указатель на интерфейс массива внешних переменных», перечисление - GetCount()/GetByIndex(), чтение -… |
| `kompas_set_variable` | run | Изменить внешнюю переменную | МЕНЯЕТ значение ИЛИ выражение одной внешней переменной детали, адресуя её ТОЧНЫМ именем. |
| `kompas_get_material` | run | Материал и плотность детали | ЧИТАЕТ обозначение материала верхнего компонента детали и его ФИЗИЧЕСКУЮ плотность. |
| `kompas_set_material` | run | Назначить материал и плотность | НАЗНАЧАЕТ материал и плотность верхнего компонента детали: ksPart.SetMaterial(name, density) и затем обязательный ksPart.Update («Изменение материала вступает в силу после вызова метода ksPart::Update»), после чего имя и плотность… |
| `kompas_create_variable` | run | Создать переменную детали | СОЗДАЁТ именованную переменную верхнего компонента детали документированным маршрутом API7: IPart7.AddVariable(Name, Value, Note) → IVariable7, затем .External и .Expression. |
| `kompas_list_feature_parameters` | run | Параметры операции | ЧИТАЕТ переменные-параметры ОДНОЙ операции и ничего не записывает: признак (ссылка из kompas_list_features) → ksEntity.GetFeature() → ksFeature.VariableCollection → перечисление GetCount/GetByIndex и чтение ksVariable.name, displayName,… |
| `kompas_bind_parameter` | run | Привязать параметр операции | ЗАПИСЫВАЕТ выражение параметра операции, адресуя параметр его ТОЧНЫМ именем (поле name из kompas_list_feature_parameters), а НЕ значением или позицией: два параметра с равным значением по значению неразличимы. |
| `kompas_run_scenario` | run | Сценарий из шагов | Ограниченный сценарий: план из зарегистрированных инструментов, выполняемый по порядку. |
| `kompas_probe_units` | run | Замер единиц | Строит известную геометрию и возвращает сырые показания всех измерительных вызовов. |
| `kompas_read_topology` | run | Топология тела | Грани и рёбра из конечного тела (GetMainBody→FaceCollection→EdgeCollection), а не из EntityCollection: коллекция рёбер модели содержит эскизные и служебные контуры. |
| `kompas_resolve_selection` | run | Однозначный выбор | Выбирает ОДИН элемент тела ПО СМЫСЛУ и выдаёт его ссылку: грань - структурным предикатом, ребро - словарём ЧТЕНИЯ ТОПОЛОГИИ (curve_types, radius_range_mm, region_mm, те же имена и смысл, что у kompas_read_topology). |
| `kompas_create_aux_geometry` | run | Создать плоскость, ось или точку детали | Создаёт объект вспомогательной геометрии КАК ОБЪЕКТ МОДЕЛИ, а не числа в аргументах чужого вызова: смещённую или наклонную плоскость, ось по двум точкам (либо по цилиндрической поверхности, либо по ребру), точку по координатам или… |
| `kompas_list_aux_geometry` | run | Вспомогательная геометрия детали | Перечисляет и читает плоскости, оси и точки детали как ОБЪЕКТЫ МОДЕЛИ с их параметрами: у плоскости - смещение или угол, опора, знак направления, точка и нормаль поверхности (IPlane3D.Surface → MathSurface3D.GetPoint/GetNormal); у оси -… |
| `kompas_update_plane` | run | Изменить плоскость детали | Меняет УЖЕ СОЗДАННУЮ плоскость детали как объект модели: смещение вдоль нормали, угол наклона, знак направления, опору. |
| `kompas_list_sketch_entities` | run | Сущности эскиза | Перечисляет сущности СУЩЕСТВУЮЩЕГО эскиза и читает ОДНУ из них по УСТОЙЧИВОМУ АДРЕСУ. |
| `kompas_edit_sketch_entity` | run | Изменить сущность эскиза по адресу | Правит РОВНО ОДНУ существующую сущность эскиза, названную УСТОЙЧИВЫМ АДРЕСОМ: назначает номер слоя (action=set_layer) либо удаляет её (action=delete). |
| `kompas_create_sketch_constraint` | run | Наложить ограничение на объект эскиза | Ставит РОВНО ОДНО параметрическое ограничение на РОВНО ОДИН объект эскиза, названный устойчивым адресом. |
| `kompas_create_sketch_dimension` | run | Управляющий размер эскиза: линейный, диаметральный, радиальный, угловой | Ставит УПРАВЛЯЮЩИЙ размер на объект эскиза и делает его движущим: измеряемая величина становится равной заданному значению. |
| `kompas_list_sketch_constraints` | run | Ограничения объектов эскиза | Перечисляет объекты эскиза и читает НАЛОЖЕННЫЕ на них параметрические ограничения: тип, индексы точки, партнёра и сегмента, признак действительности, значение, выражение и имя переменной, а также параметрическое состояние КАЖДОГО объекта… |
| `kompas_delete_sketch_constraint` | run | Снять ограничения объекта эскиза | Снимает ЛИБО ОДНО ограничение объекта по позиции в списке (all = false, constraint_index), ЛИБО ВСЕ ограничения этого объекта (all = true). |
| `kompas_list_copies_geometry` | run | Копии геометрии | Операции «Копия геометрии» документа: номер (его принимают мутации), путь источника, признак слежения за источником и режимы. |
| `kompas_copy_geometry` | run | Копия геометрии из файла | Создаёт операцию «Копия геометрии» из сохранённой детали .m3d: геометрия источника копируется в документ и остаётся связанной с ним. object_kind = body копирует первое тело источника, plane_xoy - плоскость XoY (оба адреса измерены; другие… |
| `kompas_synchronise_copy` | run | Синхронизировать копию | Обновляет копию по источнику (Synhronise) и перечитывает приёмник: тела и объём до и после. |
<!-- END TOOL LISTING -->
