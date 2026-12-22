# Операции детали - маршруты, измерения и решения

Наряд `PART_OPS_RESEARCH` (22.12.2026). Исследование документированных программных маршрутов блока
«Операции детали»: массивы по точкам, по таблице и по образцу, полное скругление, переменный радиус,
трубчатый элемент и удаление тел. Код продукта, схемы, матрица и прибор приёмки этим нарядом не
меняются.

## <a id="pages"></a>Страницы справки

Зеркало SDK v24 пополнено каталогом `reference/kompas-sdk-v24/docs-wire-20261222-part-ops/`:
сценарий `_fetch_docs_wire_20261222_part_ops.py` снял **79 страниц** (все `ok`, отчёт -
`wire-report.json`): семейства `IFullFillet`/`IFullFillets`, `IFillet`/`IFillets`/
`IFilletCurve`/`IFilletCurves`, `IPipeElement`/`IPipeElements`. Пять страниц (`ifillet`,
`ifillet_propers`, `ifillet_methods`, `ipipeelement`, `ipipeelements`) уже были в `sdk-docs/` и не
переснимались. Строка зеркала - `reference/kompas-sdk-v24/README.md`.

Пользовательская справка v24 из установленного `KOMPAS_ru-RU.zip` подтверждает то, чего нет на
страницах API: `pipe_element.html`, `pipe_element_general_information.html`, `pipe_param.html`,
`pipe_path.html`, `pipe_thickness.html`, `cm_base_pipe_solid.html` (результаты `OperationResult`),
`glava_52_massiv_po_tockam.html`, `52_2_1_upravlenie_ploskosty_raspolozcheniy_ekzemplyrov_massiva.html`,
`glava_53_massiv_po_tablice.html`, `56_2_1_chtenie_koordinat_iz_fayla.html`,
`glava_56_massiv_po_obrazcu.html`, `115_1069_coordinates_file.html` (Приложение VI, файл данных),
`bk1216016.html` (запись в файл), `bk1216038.html` (чтение из файла). Формат файла таблицы описан
Приложением VI: `.txt`, `.csv`, `.xls`/`.xlsx`, `.ods`; в текстовом файле разделитель - пробел или
несколько пробелов, десятичный разделитель - точка, строка с `#` - комментарий. **Кодировка текста в
справке v24 не описана**; пробой использован ASCII.

`imodelcontainer_fullfillets.html`, `imodelcontainer_pipeelements.html`,
`imodelcontainer_fillets.html` уже были в зеркале. Страницы `ifullfillet.html` и страницы его
членов существуют на `https://help.ascon.ru/KOMPAS_SDK/24/ru-RU/` (проверено запросом и снято).
Страницы `ifillet_variableradius*` и `ifillet_addvariableradius` также сняты; ранее их в зеркале
не было.

## <a id="routes"></a>Таблица маршрутов

| Операция каталога | Интерфейс и члены | Страницы | Входы, режимы, ограничения | Interop v24/v25 | Вердикт |
|---|---|---|---|---|---|
| `SM-21.points` | `IPointDrivenPattern`; `IFeaturePatterns.Add(o3d_PointDrivenPattern=507)`; `DrivenObjects`, `OrientationType`, `OrientationObject`, `ProjectionPoints`, `SaveInitialOrientation`, `ClearDrivenObjects`, `IsSuitableDrivenObject` | `ipointdrivenpattern*.html` (10 страниц) | Управляющие объекты: эскизы, группы/массивы точек, точки. В API7 проверенный пригодный объект - `IModelContainer.Points3D`; пригодность эскиза с точками не измерена (см. `#probes`, поправка). `GetExemplarsCounts`: `Count2=1`, `Count1` равен числу управляющих точек; исходная операция остаётся отдельно. | Типы и члены есть (v24 и v25 - один и тот же файл) | **входит** |
| `SM-18.table` | `ITablePattern`; `IFeaturePatterns.Add(o3d_TablePattern=522)`; `FileName`, `PointsType`, `OrientationType`, `OrientationObject`, `SaveInitialOrientation` | `itablepattern*.html` (7 страниц) + Приложение VI | Файл-источник координат; КАЖДАЯ строка координат даёт экземпляр (измерено v24 и v25: при исходном вырезе вне первой строки четыре строки дали четыре копии и пять осей вместе с исходной; исходная операция остаётся в модели). Прежнее «первая строка — базовая точка» относится к таблице изменяемых переменных в диалоге и опровергнуто замером файла. Тип координат - `ksPoint3DTypeEnum` (проба - прямоугольные `ksPParamCoord`). Формат: см. выше; кодировка не описана, измерены ASCII и UTF-8 (с BOM и без), CRLF и LF, пустая последняя строка. | Типы и члены есть | **входит** |
| `SM-22.derived` | `IDerivedPattern`; `IFeaturePatterns.Add(o3d_derivPartArray=41)`; `MasterPattern`, `OrientBySample`, `SampleExemplar`, `AllowNesting`, `AllowDeleted` | `iderivedpattern*.html` (7 страниц), `glava_56_massiv_po_obrazcu.html` | Только массив КОМПОНЕНТОВ сборки по образцу; другого `o3d`-типа у интерфейса нет. Ассоциативен с мастер-массивом: правка шага мастер-массива перемещает копии. | Типы и члены есть | **входит** (только сборка) |
| `SM-10.full_fillet` | `IFullFillet`, `IFullFillets`; `IModelContainer.FullFillets.Add()`; `Side1Faces`, `Side2Faces`, `CenterFaces`, `Tangent` | `ifullfillet*.html`, `ifullfillets*.html`, `imodelcontainer_fullfillets.html`, `cm_3d_full_fillet.html` | Три группы граней; `Tangent` - по касательным граням; после `Update()` нужен `IModelObject::Update`/перестроение. Радиус в интерфейсе не задаётся - он следует из геометрии. | Типы и члены есть | **входит** |
| `SM-09.fillet.variable_radius` | `IFillet`; `IModelContainer.Fillets.Add()`; `VariableRadiusOn`, `VariableRadiusBuildingType`, `VariableRadiusCount`, `VariableRadius`, `VariableRadiusPosition`, `VariableRadiusPositionLenght`, `VariableRadiusEdge`, `VariableRadiusCurve`, `AddVariableRadius`, `VariableRadiusDelete`, `VariableRadiusClear` | `ifillet_variableradius*.html`, `ifillet_addvariableradius.html`, `ifillet_variableradiusclear/delete.html`, `ksvariableradiusbuildingtypeenum.html` | `AddVariableRadius(PointObject, Radius, Position, PositionType)`: `PositionType=true` - величина, `false` - проценты длины; фиксирующий объект - вершина ребра. Способы: по точкам (`ksVariableRadiusByPoints=1`), по кривой (`ByCurve=2`), выкл. (`Off=0`). | Типы и члены есть | **входит** |
| `SM-06.element` | `IPipeElement`, `IPipeElements`; `IModelContainer.PipeElements.Add()`; `Trajectory`, `Diameter`, `Diameter2`, `BuildingType`, `WallDirection`, `WallThickness`, `DiameterBaseObject`, `OperationResult`, `GetPathLength` | `ipipeelement*.html`, `ipipeelements*.html`, `imodelcontainer_pipeelements.html`, `pipe_*.html`, `cm_base_pipe_solid.html`, `kspipebuildingtypeenum.html`, `kspipewalldirectionenum.html`, `ksoperationresultenum.html` | Траектория - пространственная кривая, линия эскиза, ребро или цепочка; режимы `ksPipeWithTwoDiameters=0` и `ksPipeWithWallThickness=1`; `OperationResult`: объединение/новое тело/вычитание/пересечение. | **Типов и членов нет** в `Interop.KompasAPI7.dll` v24 и v25 (файлы совпали); установленный `kAPI7.tlb` v24 и v25 объявляет `IPipeElement`, `IPipeElements` и `IModelContainer.PipeElements` (slot 39) | **входит**; нужен типизированный двойник из TLB |
| `SM-25.remove_body_surface` | `IBodySurfaceRemovers`, `IBodySurfaceRemover`; `ISurfaceContainer.BodySurfaceRemovers` | `docs-wire-20261028-e5/ibodysurfaceremover*`, `ibodysurfaceremovers*`, `isurfacecontainer_bodysurfaceremovers.html`; также `dep0-docs/ksapi_ibodysurfaceremover*` | Удаляемые тела/поверхности через `DeletingObjects`. | **Типов и члена нет** в interop v24 и v25; установленный `kAPI7.tlb` v24 и v25 их объявляет (IID `852D67AA-...`, `7C51DD59-...`, член `ISurfaceContainer.BodySurfaceRemovers` slot 27) | **не входит в блок**: по критерию наряда типов в interop v24 нет; позднее связывание не исследовалось |

Отдельно по `SM-25.remove_body_surface`: найденное расхождение TLB и поставленной .NET-обёртки
названо в отчёте; решение наряда (нет типов в interop v24 - в блок не входит) не изменялось.

## <a id="probes"></a>Пробы на КОМПАС v24 и v25

Прибор - `scripts/probes/part-ops/` (один процесс на группу, `--only=<группа>`; в одном прогоне
без `--only` группы идут последовательно, каждая на свежем документе). Шесть групп: `points`,
`table`, `derived`, `full-fillet`, `variable-radius`, `pipe`. Полные результаты и логи -
`docs/acceptance/evidence/20261222-part-ops-b6d2fe23/`.

Постановки и посчитанные заранее ожидания:

- **points**: плита 100×60×10 с одним сквозным отверстием Ø10; массив операций
  `o3d_PointDrivenPattern=507` по 4 точкам `Points3D` в позициях (20,-10,0), (20,10,0),
  (40,-10,0), (40,10,0). Ожидание: `Count1=4`, `Count2=1`, объём `60000 - 5·(π·5²·10)` =
  56073.009 мм³ (исходный вырез плюс 4 копии). Измерено: то же; `dV=-3141.593`.
  - **v24**: `OrientationType=ksOrientationByNormal` принят, объём тот же; точки `Points3D`
    пригодны. **Поправка 22.12.2026:** `IsSuitableDrivenObject=false` получен для эскиза с
    ПРЯМОУГОЛЬНИКОМ из четырёх отрезков, а не с точками. Замер `PART_PATTERN_POINTS` это исправил:
    эскиз с четырьмя настоящими точками `ksPoint` (`ksdocument2d_kspoint.html`, стиль 0) пригоден
    (`IsSuitableDrivenObject=true`), даёт 4 копии, оси отверстий стоят в контрольных точках.
    Отдельная точка эскиза как `IModelObject` документированного доступа не имеет; управляющим
    объектом служит эскиз целиком (`ISketch`).
  - **v25**: `OrientationType=ksOrientationByNormal` с четырьмя свободными точками даёт
    `Update=false` (объём не изменился); это единственный FAIL повтора на v25. Причина названа:
    у свободной точки нет нормали; в v24 отказ не проявился, в v25 проявился. В профиль режим
    входит только с ограничением/после отдельного исследования.
  - Правка тем же `IPointDrivenPattern`: перемещение одной из существующих точек за плиту
    (X=200) дало `Count1=4`, объём `60000 - 4·(π·5²·10)` = 56858.407; запись нового списка
    `DrivenObjects` через `ClearDrivenObjects` + сеттер в пробе не применилась (наблюдение).
  - Негодный вход: исходный вырез в `DrivenObjects` - `IsSuitableDrivenObject=false`, объём не
    изменился.
- **table**: те же плита и вырез; файл `table-points-1.txt` (ASCII): `# x y z`, `0 0 0`,
  `20 0 0`, `30 0 0`, `40 0 0`. Ожидание: `Count1=4`, `Count2=1`, объём `60000 - 4·(π·5²·10)` =
  56858.407. Измерено: то же. **Поправка 22.12.2026 (замер `PART_PATTERN_TABLE`):** исходный вырез
  поставлен в (-30,5), вне первой строки файла `10 0 0`, `20 0 0`, `30 0 0`, `40 0 0`; измерено
  `Count1=4`, пять осей — исходная (-30,5) и все четыре строки, объём 56073.009. Значит, экземпляр
  даёт КАЖДАЯ строка файла, а не «первая строка — база»; исходная операция остаётся в модели и не
  сдвигается. Файл с дробными/отрицательными координатами и Z: оси совпали со строками
  `(12.5,-7.25,0)`, `(20.25,10.75,3.5)`, `(30.5,0,-2.5)`, объём 57329.646 (вырез, сдвинутый по Z,
  срезает часть толщины). Правка файлом с двумя строками (`0 0 0`, `20 0 0`): `Count1=2`, объём
  58429.204. Save/reopen сохранил `FileName`, `PointsType`, счётчики и объём. Негодный вход -
  отсутствующий файл: v24 `Update=true`, v25 `Update=false`, объём в обоих случаях не изменился
  (ядро не отвергло вход как ошибку, материал не появился).
- **table, файл и связь (замер `PART_PATTERN_TABLE`, v24 и v25)**: ASCII LF, ASCII CRLF, пустая
  последняя строка, UTF-8 без BOM и с BOM с русским комментарием, ASCII с BOM — ядро прочитало
  одинаково: `Count1=4`, оси (0,0,0), (20,0,0), (30,0,0), (40,0,0), V=56858.407. Строка из двух
  координат и строка с текстом вместо числа молча пропущены (`Count1=1`, остаётся только первая
  строка), строка из четырёх чисел прочитана по первым трём (`Count1=2`, оси (0,0,0) и (20,0,0));
  поэтому инструмент отвергает такие файлы до вызова. После сохранения детали изменённый файл
  перечитан при открытии и перестроении: `Count1=2`, оси (0,0,0), (20,0,0), V=58429.204. Удалённый
  или перенесённый файл: документ открылся, `Count1=4` сохранился, но осей одна (исходная), V=59214.602;
  перестроение результат не меняет. Значит, модель сохраняет связь с файлом и зависит от него.
- **derived**: сборка с одним компонентом 20×10×5; мастер-массив `o3d_meshPartArray=39`
  (Count1=3, шаг 20) дал начала (0,0,0), (20,0,0), (40,0,0). Производный
  `o3d_derivPartArray=41` с `MasterPattern` дал 5 компонентов: (0,0,0) один раз, (20,0,0) и
  (40,0,0) по два раза (исходный плюс мастер и производный). Правка шага мастер-массива 20→30
  дала (0,0,0) один раз и (30,0,0), (60,0,0) по два раза; копии переместились. Save/reopen
  сохранил оба признака и те же начала. Негодный вход - производный без `MasterPattern`:
  `Update=false`, число компонентов не изменилось.
- **full-fillet**: брусок 100×30×10 (V=30000, 6 граней). Боковые грани 100×30, центральная 30×10.
  Ожидание: радиус 5, `V = 30000 - (4-π)·10²·30/8` = 29678.097 мм³, центральная грань исчезает,
  появляется цилиндрическая площадью π·5·30 = 471.239. Измерено: `V=29678.097`, плоских торцов
  1, цилиндрических граней 1, площадь цилиндра 471.2389. Правка тем же `IFullFillet` - перенос
  центральной грани на противоположный торец: объём тот же, координата плоского торца 100→0.
  Save/reopen сохранил объём и перенос. Негодный вход - пустой `CenterFaces`: `Update=false`,
  объём не изменился.
- **variable-radius**: брусок 40×30×20, прямое ребро 20. Два `AddVariableRadius` на концах:
  радиусы 2 и 6, `PositionType=false`, позиции 0 и 100%; оба радиуса, смещения, рёбра и
  `BuildingType=ByPoints` читаются назад. Объём 23927.2 мм³ (интегральная оценка
  `(1-π/4)·L·(r1²+r1·r2+r2²)/3` дала 23925.6; расхождение 1.65 названо, формула не заявляется
  подтверждённой). Прямая запись `set_VariableRadius(1,4)` на том же признаке не применяется
  (read_back остаётся 6); `Radius1` 2→3 читается назад. Save/reopen сохранил оба радиуса.
  Негодный вход - пустой `BaseObjects`: `Update=true`, объём не изменился.
- **pipe**: траектория - ребро эскиза (`ISketch.get_Edges(ksSketchEdgesFromCurves2D)`,
  одна линия или дуга).
  - Прямая 100 мм, `Diameter=10`, `Diameter2=6`, `OperationResult=1` (новое тело): ожидание
    `π/4·(10²-6²)·100` = 5026.548 мм³; измерено 5026.548, 4 грани. Правка тем же
    `IPipeElement` на `Diameter=12`: 8482.300. Save/reopen сохранил `Count=1`, диаметры 12/6 и
    объём 8482.300.
  - Дуга R50, 90° (длина 25π), те же диаметры: ожидание `π/4·(10²-6²)·25π` = 3947.842 мм³;
    измерено 3947.842.
  - Вырез: брусок 100×60×40 (V=240000), сплошная труба Ø10, `OperationResult=2`; ожидание
    `240000 - π/4·10²·100` = 232146.018 мм³; измерено 232146.018.
  - Негодный вход - отрицательный диаметр: `Update=true`, тела 1, объём 0 (материала нет;
    ядро не вернуло отказ).
  - `GetPathLength(1)` через `IDispatch` вернул `Boolean=True`, а не число (при TLB-сигнатуре
    `double`); это ограничение позднего связывания, для типизированного двойника не проверялось.

**Итог повторов.** v24 (финальный прогон): PASS 64 / MEASURED 4 / FAIL 0. v25 (финальный прогон):
PASS 63 / MEASURED 4 / FAIL 1 - `points.orientation_normal` (`Update=false` с свободными точками).
Все группы, кроме отмеченного режима, на v25 подтверждены. Стенд возвращён на v24.

## <a id="profile"></a>Проект профиля `part-ops-v1`

Объём - шесть веток; профиль только добавляющий (MINOR). Инструментов существующих и новых:

| Что | Инструмент | Маршрут | Строки матрицы профиля | Статус режима |
|---|---|---|---|---|
| Массив операций по точкам | новый `kompas_pattern_points` | `FeaturePatterns.Add(507)` → `IPointDrivenPattern`; `DrivenObjects` - `Points3D` по `points_mm`; `GetExemplarsCounts`, `Update`, `Rebuild` | `SM-21.points.source.sketch_points` | create/read/rebuild/save_reopen/negative/geometry_validation; правка - только существующих точек/пересоздание; orientation_by_normal НЕ входит |
| Массив операций по таблице | новый `kompas_pattern_table` | `FeaturePatterns.Add(522)` → `ITablePattern`; `FileName` (`.txt`, ASCII, пробел, точка, `#`), `PointsType=ksPParamCoord`, `Update` | `SM-18.table` | create/read/rebuild/save_reopen/negative/geometry_validation; только прямоугольные координаты, только `.txt`/ASCII; остальные форматы и кодировки не заявлены |
| Массив компонентов по образцу | новый `kompas_pattern_derived` | `FeaturePatterns.Add(41)` → `IDerivedPattern`; `MasterPattern` - ссылка на признак-массив; `AddInitialObjects` компонентов; `Update` | `SM-22.derived.orient_by_sample` | create/read/rebuild/save_reopen/negative/geometry_validation; только сборка; правка мастер-массива идёт существующей правкой массива |
| Полное скругление | новый `kompas_full_fillet` | `FullFillets.Add()` → `IFullFillet`; три группы ссылок на грани, `Tangent`; `Update` | `SM-10.full_fillet.mode_recheck_after_edit` | create/read/rebuild/save_reopen/negative/geometry_validation; режимы с наборами граней и касательной цепочкой не входят до отдельной пробы |
| Переменный радиус | расширение `kompas_fillet` (`variable_radius`), API7-ветка | `Fillets.Add()` → `IFillet`; `BaseObjects` - рёбра, `AddVariableRadius` на концах, `VariableRadiusOn`, `BuildingType=ByPoints`; `Update` | `SM-09.fillet.variable_radius` | create/read/rebuild/save_reopen/negative/geometry_validation; прямая правка `VariableRadius(i)` не подтверждена, правка радиуса в профиль не входит |
| Трубчатый элемент | новый `kompas_pipe_element` | `IModelContainer.PipeElements.Add()` через типизированный двойник из TLB → `IPipeElement`; `Trajectory` (рёбра эскиза/тела), `Diameter`, `Diameter2`, `OperationResult`; `Update` | `SM-06.element.mode_two_diameters`, `SM-06.element.mode_cut` | create/read/rebuild/save_reopen/negative/geometry_validation; прямая/дуговая траектория; `Diameter2=0` - сплошная; режимы стенки, `DiameterBaseObject`, пересечение и замкнутая траектория в профиль не входят |

Обоснование новых имён - по `docs/decisions/contracts.md`: у point/table/derived разные источники
входа и разные интерфейсы (`IPointDrivenPattern`, `ITablePattern`, `IDerivedPattern`), у полного
скругления нет радиуса и вход - группы граней, у трубчатого элемента нет ни одного из существующих
семейств. `kompas_pattern_grid`/`circular`/`path` не расширяются: они уже несут свою семантику
источников (сетка, кольцо, кривая), а `path` - только компоненты сборки (SM-20 не доказывает
массив операций детали). `kompas_get_pattern` расширяется чтением семейств `points`, `table`,
`derived`; `kompas_update_feature` для правки мастер-массива уже есть (семейство `linear`).

Не входит в профиль: `SM-25.*` (в том числе `remove_body_surface`), `SM-20.path`, непроверенные
режимы перечисленных интерфейсов (`orientation_by_normal` на свободных точках до отдельного
решения, цилиндрические/сферические координаты таблицы, файлы не `.txt`, tangent-цепочка и
многогранные группы полного скругления, `WallThickness`/`DiameterBaseObject`/пересечение трубы).

## <a id="orders"></a>Порядок нарядов реализации

| № | Наряд | Состав | Строки матрицы | Приёмка | Оценка |
|---|---|---|---|---|---|
| 1 | `PART_PATTERN_POINTS` | `kompas_pattern_points`, чтение семейства в `kompas_get_pattern`, описание; типизированный двойник не нужен | `SM-21.points.source.sketch_points` | группа `--part-pattern-points-only` + модульные тесты | малый: один интерфейс и один инструмент |
| 2 | `PART_PATTERN_TABLE` | `kompas_pattern_table`, чтение семейства, проверка файла/ASCII и отказ до вызова; `kompas_get_pattern` | `SM-18.table` | `--part-pattern-table-only` + модульные | малый-средний: файловая политика и формат |
| 3 | `PART_PATTERN_DERIVED` | `kompas_pattern_derived`, чтение семейства, зависимость от существующей правки мастер-массива | `SM-22.derived.orient_by_sample` | `--part-pattern-derived-only` + модульные | средний: компонентные ссылки и ассоциативность |
| 4 | `PART_FILLET_EXT` | API7-ветка `kompas_fillet` (`variable_radius`), новый `kompas_full_fillet`, чтение/правка признаков | `SM-09.fillet.variable_radius`, `SM-10.full_fillet.mode_recheck_after_edit` | `--part-fillet-only` + модульные | средний: два интерфейса, разные входы |
| 5 | `PART_PIPE_ELEMENT` | типизированный двойник `IPipeElement`/`IPipeElements`/`IModelContainer.PipeElements` из TLB, `kompas_pipe_element`, чтение признака | `SM-06.element.mode_two_diameters`, `SM-06.element.mode_cut` | `--part-pipe-only` + модульные и проверка раскладки двойника по TLB | средний-большой: двойник и режимы результата |

Порядок выбран от меньшего риска к большему: сначала массивы с уже имеющимся API7-мостом и
готовым `kompas_get_pattern`, затем скругления, затем трубчатый элемент с двойником. Наряды не
пишутся этим исследованием; состав и оценка - предложение техлиду.

## <a id="points-implemented"></a>Реализация `kompas_pattern_points` (SM-21, `PART_PATTERN_POINTS`)

Наряд `PART_PATTERN_POINTS` (22.12.2026). Инструмент идёт через `kompas_run`, число прямых инструментов
не изменилось. Маршрут: `FeaturePatterns.Add(o3d_PointDrivenPattern=507)` → `QI(IPointDrivenPattern)` →
`AddInitialObjects` → `DrivenObjects` → `OrientationType=ksOrientationSave` и `SaveInitialOrientation=true`
→ `Update()`; подтверждение — чтение семейства `points`, типа 507, `GetExemplarsCounts`, числа
`DrivenObjects`, координат точек, объёма и осей цилиндрических граней. Копируются только операции;
тела, компоненты, вспомогательная геометрия и ориентация `by_normal`/`by_object` не входят. Ориентация
копий сохраняется.

Источник точек — ровно один: `points_mm` (модельные точки `IModelContainer.Points3D`, создаются
инструментом и остаются в дереве; ответ называет их число и ссылки `driven_point_refs`) или `sketch_ref`
(эскиз с точками). Проба на v24 и v25 подтвердила: эскиз с четырьмя настоящими точками `ksPoint`
пригоден, отдельная точка эскиза документированного доступа как `IModelObject` не имеет, управляющим
объектом служит эскиз целиком. Базовая точка копии — базовая точка исходной операции; по справке
(`16_3_bazovay_tochka_obekta.html`) это центр масс кривых эскиза, поэтому у круглого выреза центр
отверстия копии совпадает с контрольной точкой. Измерено: вырез в (-30,5) даёт копии в контрольных
точках; при Z точек 5 копии сдвигаются на 5 по Z (объём 57643.806); точка в центре исходного выреза
даёт 4 экземпляра и объём 56858.407. Экземпляр, не изменивший модель (точка вне детали), назван
проверкой `driven_points_changed_geometry` с координатой точки — измерено на (200,0,0).

Отказы до изменения модели: пустой список, повторяющиеся точки, нечисловые/нефинитные координаты, оба
источника или ни одного, ссылка не на операцию. Повторяющиеся точки проверяются и для `points_mm`, и для
прочитанных координат `sketch_ref` до создания признака. Предел 1000 точек: каждая точка — отдельный вызов COM,
больший набор не измерялся. При отказе после создания точек инструмент удаляет созданные точки и
непостроенный признак; что удалить не удалось, названо в `details.failure_snapshot`, а `partial_effects`
это называет. Если отказ случается после успешного построения (например, ошибка ядра признака), созданные
точки называются числом и ссылками `created_point_refs` в `details` и в тексте отказа. Правка набора
точек не входит: `kompas_update_feature` отвечает `CAPABILITY_UNAVAILABLE` с названием признака.

Поштучная проверка осей отверстий (`driven_points_changed_geometry`) выполняется, только когда заданы и
`expected_hole_radius_mm`, и `expected_hole_height_mm` и координаты управляющих точек прочитаны. Если
проверка не выполнена, `unverified_aspects` содержит `driven_points_geometry_not_checked`: действие
каждого экземпляра на модель не проверено, названы поля, которые нужно передать. Так точка вне детали без
ожиданий отверстий не проходит молча.

`kompas_get_pattern` читает семейство `points`: `point_source`, `driven_point_count`,
`driven_object_count`, `driven_points_mm`, `orientation_type`, `projection_points` и
`save_initial_orientation`. Для `points_mm` координаты читаются у `IPoint3D`; для `sketch_ref` — по
документированному маршруту эскиза и `ISketch.GetPoint3D` (`isketch_getpoint3d.html`). В каталоге
подтверждён режим `SM-21.points.source.sketch_points` (`level=mcp_verified`,
`mcp_support=kompas_pattern_points`), в профиле `part-ops-v1` он один из семи режимов, остальные не
начаты. В `kompas_edit_sketch` добавлен вид `point` (`ksdocument2d_kspoint.html`, `pstyles.html`): без
него эскиз с точками нельзя создать через MCP и проверить `sketch_ref`.

Приёмка: группа `part_pattern_points`, флаг `--part-pattern-points-only`, входит в `--all`; строки
`PP.00`–`PP.09`. На v24 группа — PASS 43 / FAIL 0; полные прогоны v24 и v25 и их каталоги названы в
`PART_PATTERN_POINTS_REPORT_20261222.md`. Проба на v25 дала те же новые замеры; единственный FAIL
`points.orientation_normal` — известный отказ v25 на свободных точках, в инструмент не входит.
History: `PART_PATTERN_POINTS_REPORT_20261222.md`; `scripts/mcp-smoke.py`; `scripts/probes/part-ops/`.

## <a id="table-implemented"></a>Реализация `kompas_pattern_table` (SM-18, `PART_PATTERN_TABLE`)

Наряд `PART_PATTERN_TABLE` (22.12.2026). Инструмент идёт через `kompas_run`, число прямых инструментов
не изменилось. Маршрут: `FeaturePatterns.Add(o3d_TablePattern=522)` → `QI(ITablePattern)` →
`AddInitialObjects` → `FileName` → `PointsType=ksPParamCoord`, `OrientationType=ksOrientationSave` и
`SaveInitialOrientation=true` → `Update()`; подтверждение — чтение семейства `table`, типа 522,
`FileName`, `PointsType`, ориентации, `GetExemplarsCounts`, объёма и осей цилиндрических граней.
Копируются только операции; исходная операция остаётся в модели. **КАЖДАЯ строка файла даёт экземпляр**
(измерено v24 и v25: при исходном вырезе в (-30,5) четыре строки дали четыре копии и пять осей вместе
с исходной). Первая строка не является базовой точкой вопреки формулировке справки о таблице
изменяемых переменных; правило исправлено в таблице маршрутов и `#probes`.

Файл таблицы читается и разбирается до обращения к КОМПАС: только `.txt`, ASCII или UTF-8 (BOM
допускается), LF/CRLF, пустая последняя строка, строки `x y z` через пробел, десятичная точка,
отрицательные/дробные значения, Z не обязан быть нулём, строка с `#` — комментарий. Отвергаются до
вызова: нет файла, не `.txt`, пустой или только комментарии, неполная/лишняя строка (две координаты,
четыре числа), текст вместо числа, пустая строка внутри файла, совпадающие точки, кодировка вне
измеренной, больше 1000 строк — отказ называет номер строки. Причина: ядро молча пропускает неполные
и текстовые строки, у четырёх чисел берёт первые три, а отсутствующий файл принимает с `Update()=true`
без изменения модели. Предел и правило дубликатов общие с `kompas_pattern_points`
(`PatternPointLimits`, `ValidateDistinctPatternPoints`).

Успех доказывается чтением: семейство `table` и тип 522, `FileName`, `PointsType=ksPParamCoord`,
ориентация `save`, `Count1=число строк файла`, `Count2=1`, объём, а при заданных
`expected_hole_radius_mm`/`expected_hole_height_mm` — оси отверстий в каждой строке файла
(`table_points_changed_geometry`). Без ожиданий отверстий пробел назван в `unverified_aspects`
(`driven_points_geometry_not_checked`), как у точек. Содержимое файла сравнивается до и после вызова;
изменение — отказ `VERIFICATION_FAILED` с `partial_effects` и `feature_ref` оставшегося признака.
Отказ после создания признака (непостроенный массив) называет признак, его `feature_ref` и
`partial_effects` (если признак удалось назвать); откат не скрывает остаток.

Связь с файлом измерена: после сохранения детали изменённый файл перечитан при открытии и
перестроении (число копий и оси изменились); удалённый или перенесённый файл оставляет документ
открываемым, `Count1` может сохраниться, но копии исчезают — ось остаётся только у исходной
операции. Описание инструмента поэтому прямо говорит, что модель зависит от файла.

`kompas_get_pattern` читает семейство `table`: `table_file_name`, `points_type`, `orientation_type`,
`save_initial_orientation`, `table_file_exists` (файл существует сейчас), `table_file_points_mm` и
`table_file_read_failure`. Координаты в `table_file_points_mm` прочитаны из файла, а не из модели.
`kompas_update_feature` на такой признак отвечает `CAPABILITY_UNAVAILABLE` с названием семейства.
Реализация — `Api5Session.PatternTable.cs`, `PatternTableFile.cs`, `Api7Pattern.cs`; описание и схема —
`ToolCatalog.cs`, `schemas/kompas_pattern_table.json`; строка матрицы `SM-18.table`; профиль
`part-ops-v1.json`; группа приёмки `part_pattern_table` (`PT.00`–`PT.08`, флаг
`--part-pattern-table-only`). Попутно исправлен текст отказа `PointPatternLeftInTree`: сначала
признак массива (со ссылкой `feature:`), затем созданные точки, — потому что массив построен на них.
History: `PART_PATTERN_TABLE_REPORT_20261222.md`; `scripts/probes/part-ops/PartOpsProbe.Table.cs`.

## <a id="catalog"></a>Сверка каталога и страж

По п. 6 наряда исправлено подтверждённое матрицей: 12 семейств с `mcp_support=none` получили
названные инструменты (`SM-04`, `SM-05`, `SM-11`, `SM-13`-`SM-19`, `SM-23`, `SM-24`), `SM-26`
получило `kompas_copy_geometry` и родственные инструменты; уровни операций и подтверждённых
режимов подняты до `mcp_verified` там, где строка матрицы содержит `verified`; неподтверждённые
режимы названы в `next_step`. `SM-20.path` оставлен без поддержки: `kompas_pattern_path` -
компоненты сборки (ASM-13), а не операции детали. `SM-26.copy_geometry` подтверждён строками
`G8.copy_geometry.mode_body_from_file`/`mode_associativity`, его пять вариантов названы
неподтверждёнными. `matrix.json` не менялся; расхождения его поля `catalog_level` с действиями
строк - в отчёте. Метрика 2 по каталогу: до и после правок строк 412, операций 179,
режимов/вариантов 245 (правки уровней и `mcp_support` знаменатель не меняют).

В `scripts/emit-coverage-matrix.py` добавлен `next_step_matrix_problems`: идентификатор строки,
названный в `next_step` перед `(matrix.json)`, обязан существовать в `matrix.json`, шаблон
`X.*` требует хотя бы одной строки с префиксом; `--self-test` дополнен случаями «плохо» и
«хорошо».

## <a id="no-route"></a>Операции без документированного программного маршрута

Список ведётся отдельно от знаменателя цели P6 (решение заказчика 21.12.2026, поправка 188).
В него включены только операции, для которых отсутствие доказано поиском в справке v24 и
именованными запросами; непроверенное отдельной строкой ниже.

| Идентификатор строки | Причина | Чем доказано |
|---|---|---|
| `SM-24.change_face_position` | Документированного программного маршрута нет | `docs/decisions/direct-faces.md#no-route`; отрицательный контроль v24 - 404 на `ifacepositionchanger`, `ifaceresizer`, `ifacereplacer`, `ifilletchanger`, `ifaceoffsetter`; номер `o3d_FaceResizer=660` маршрутом не является |
| `SM-24.change_fillet` | То же; правка радиуса существующего скругления без истории не документирована | тот же отрицательный контроль; `IFillet`/`IFullFillet` создают скругление, а не меняют существующее |
| `SM-24.replace_faces.offset` | Документированного маршрута нет | тот же отрицательный контроль; `IFaceReplacer` в справке v24 не найден |
| `SM-24.resize_face` | Документированного маршрута нет | тот же отрицательный контроль; `IFaceResizer` в справке v24 не найден |

Проверено по обязательным группам: операции блока в списке не значатся - для `SM-21`, `SM-18`,
`SM-22`, `SM-10`, `SM-09.fillet.variable_radius`, `SM-06` найдены страницы и члены (таблица выше);
для `SM-25.decompose_array` найден `ifeaturepattern_destroy.html` («Destroy - Разрушить массив»),
для `SM-25.delete_object_generic` - `IFeature7.Delete`, для `SM-25.retarget_links` -
`IPart7.ChangeObjectLinks`, для `SM-26.billet_obsolete` - `IBilletsObsoletes`, для
`SM-26.save_body_as_detail` - `IParts7.SaveAsDetail` и `ISaveAsDetailParam`; маршрут есть.
`SM-25.remove_body_surface` имеет документированные страницы и типы в TLB, поэтому в список
«нет маршрута» не входит; в блок он не входит по отдельному критерию interop v24 из п. 2.3.

Не проверено этим нарядом: остальные операции каталога не переисследовались; для них
использованы только уже имеющиеся записи репозитория. Строк «не проверено» в самом списке нет:
перечень доказанных отсутствий - четыре строки выше.

**Знаменатель метрики 2.** Нормализованная строка каталога - режим/вариант, а у операции без
режимов - сама операция. В каталоге 412 строк (179 операций, 245 режимов/вариантов). Список
исключает 4 строки (`SM-24.change_face_position`, `SM-24.change_fillet`, `SM-24.replace_faces.offset`,
`SM-24.resize_face`): новый знаменатель - **408 строк** (175 операций, 244 режима/варианта).
`emit-coverage-matrix.py` читает этот список из таблицы раздела `#no-route` (один источник данных) и
печатает полный счёт **412** и счёт без безмаршрутных **408**; `--self-test` проверяет вычитание и
называет строку, которой нет в каталоге.

## <a id="matrix-errors"></a>Замечено в matrix.json

`catalog_level` части строк не совпадает с действиями строки: `SM-24.delete_faces.*`,
`SM-24.move_faces.tangent_group`, `SM-24.restore_faces.by_face` объявляют `metadata_found` при всех
подтверждённых/неприменимых действиях, а `SM-14.rib.mode_symmetric_thickness`/`mode_face_draft` -
`mcp_implemented` при всех `verified`. `matrix.json` не исправлялся (запрет наряда); уровни
каталога подняты только там, где строка содержит `verified` и инструмент. `SM-24.move_faces`
оставлен с замечанием `geometry_validation=implemented` в `next_step`.

History: `PART_OPS_RESEARCH_REPORT_20261222.md` - отчёт наряда; `scripts/probes/part-ops/` -
измерения; `docs/acceptance/evidence/20261222-part-ops-b6d2fe23/` - прогоны v24 и v25.
