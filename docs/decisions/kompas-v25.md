# КОМПАС-3D v25 рядом с v24 - исследование и проект поддержки (26.11.2026)

Наряд `KOMPAS_V25_RESEARCH_0_16`. Продукт должен работать и с v24, и с v25 (решение заказчика
25.11.2026 в живой сессии, поправка плана сто шестнадцатая). Здесь записано то, что измерено и
сверено по документации, и проект поддержки: что менять в продукте, в каком порядке и чем
принимать. Код продукта, каталог, схемы, матрица, установщик и `Directory.Build.props` нарядом не
менялись.

Установлено на машине: v24 `24.0.7.2919` (`KOMPAS.exe` SHA-256 `13E9913B...F7FCE6756`), v25
`25.0.5.2780` (SHA-256 `352E35B2...D28B52CA`). Обе - `C:\Program Files\ASCON\`.

## <a id="stand"></a>Стенд: две версии на одной машине

Это свойства МАШИНЫ, а не продукта, и в требования они не переносятся.

- **COM-регистрация одна на обе версии.** `KOMPAS.Application.5` и `.7` у v24 и v25 имеют одни CLSID
  (`{6B0B5194-...}`, `{8C3719B5-...}`), поэтому отвечает та версия, что зарегистрирована последней.
  Переключение - прибор стенда `.cycle/tools/kompas_switch.py v24|v25|status` из оболочки
  администратора; внутри - `KOMPAS.exe /regserver`, что справкой SDK не описано. Продукт
  регистрацию не меняет никогда.
- **Надстройки общие.** Ключ `HKLM\SOFTWARE\ASCON\KOMPAS-3D\AddIns` один на обе версии; «Полином:MDM»
  (`PolynomRPLClient`) должен иметь `AutoConnect=0`, иначе запуск через COM падает 0xc0000409.
- **OpenGL.** Машина - ВМ без видеокарты. v25, в отличие от v24, требует OpenGL 2.0: рядом с
  `KOMPAS.exe` v25 лежат `opengl32.dll` и `libgallium_wgl.dll` из Mesa 26.3.1, и нужна переменная
  пользователя `GALLIUM_DRIVER=llvmpipe` (без неё создание детали падает 0xc0000409). КОМПАС,
  запущенный через COM, наследует окружение ВЫЗЫВАЮЩЕГО процесса (измерено), поэтому приборы и
  оболочку запускают после задания переменной.

## <a id="help-mirror"></a>Зеркало справки v25

`reference/kompas-sdk-v25/sdk-docs/` - весь установочный архив справки
`C:\Program Files\ASCON\KOMPAS-3D v25\SDK\Help\KOMPAS_SDK_ru-RU.zip`, распакованный как есть
прибором `_unpack.py`: 54 348 записей (54 345 файлов, из них 27 113 HTML), 1 412 794 495 байт.
Рядом - `index.json` в том же виде, что у зеркала v24 (`url -> {title, heading, file, bytes}`).
Каталог не публикуется (`/reference/` в `.gitignore`). Подробности - `reference/kompas-sdk-v25/README.md`.

Отличие от зеркала v24: то снято выборочным обходом сайта (2255 страниц), это - полный архив, поэтому
сверка ниже идёт по двум УСТАНОВЛЕННЫМ архивам и не зависит от того, что успел снять обход.

## <a id="help-diff"></a>Сверка справки v24 и v25 по маршрутам продукта

**что сверялось.** Каждая страница, названная `docs/API_COMPLIANCE.json` (URL
`KOMPAS_SDK/24/ru-RU/<страница>.html`) и комментарием `DOC:` в `src/` - весь блок комментария, а не
только первая строка: иначе цитаты во вторых строках `remarks` терялись. Вышло 913 страниц.

**как.** По установленным архивам обеих версий (`KOMPAS_SDK_ru-RU.zip`), страница-в-страницу, без
провода. Страница режется на текстовые блоки; отбрасываются элементы сайта (заголовок навигации,
крошка «A > B > C», копирайт с годом), которые меняются от сборки к сборке и о маршруте не говорят
ничего. Полная таблица - `docs/acceptance/evidence/20261126-v25-d228d65/help-page-diff.md`.

**итог.** 890 страниц без изменений, 10 изменено, 1 отсутствует в v25, 12 отсутствуют в обеих
версиях.

| страница | что изменено |
|---|---|
| `obj3dtype.html` | добавлены типы 674-691 (`o3d_MeshPatternFacesCopy` … `o3d_ImportedDesignation`), прежние номера не менялись |
| `errortype3d.html` | таблица кодов 3D-ошибок опубликована полностью: было 137 пар «имя-число», стало 259; прежние значения не менялись |
| `ksconstrainttypeenum.html` | добавлены 23 `ksCLinearArray`, 24 `ksCCircularArray`, 25 `ksCProjectingConnection`, 26 `ksCObjectsSymmetry` |
| `ksspecificationobjecttypeenum.html` | добавлено `ksSpecificationMissing` = -2000 «Отметка об отсутствии переменных данных» |
| `ksrasterformatenum.html` | добавлено `sRasterFormatSVG` = 51 |
| `ksrequestfilestypeenum.html` | добавлены `koRFSelectImportFile` = 20, `koRFChangeLayoutGeometryFile` = 21 |
| `idimensiontext_props.html` | добавлено свойство `SignText` - «Произвольный текст, заменяющий знак в размерной надписи» |
| `ithreadsparameters_propers.html` | добавлены `Designation` («Обозначение резьбы») и `Standard` («Обозначение стандарта») |
| `ksapi_iplane3dbyoffset_setbaseplane.html` | сигнатура: `bool SetBasePlane(const IModelObject Ptr & basePlane)` стало `void SetBasePlane(...)` |
| `ksdocument3d_methods.html` | в перечне методов `Close` назван строчным `close` (список методов, не сигнатура) |

**перечисления, от значений которых зависит код.** Сверены не по прозе, а по самим таблицам: из
блоков «имя, число, описание» построена карта имя -> число для обеих версий. На 24 страницах с
такими таблицами 844 пары есть в обеих версиях; **ни одно значение не сдвинулось и ни одно имя не
пропало**. Отдельно: `documenttypeenum.html` (`ksDocumentTypeEnum`) - 8 пар, без изменений;
`obj3dtype.html` (`ksObj3dTypeEnum`) - 338 пар общих, и 18 новых номеров дописаны в конец, поэтому
все числа, на которые опирается адаптер (24 `o3d_baseExtrusion`, 52 `o3d_hole`, 58 `o3d_thread`,
583 у операции отверстия и прочие), остались теми же. Это и есть ответ на вопрос «можно ли
переносить один код на обе версии»: значения перечислений не переиспользованы под другие смыслы.

**переименование и отсутствие.** `errorcodes.html` («ErrorType - Коды ошибок графического
документа») в v25 нет; вместо неё `errortype.html` («ErrorType - Ошибки API, кроме 3D»). Это та же
таблица: коды и числа те же (`etSuccess` 0, `etError1`… ), добавлены заголовки «Фатальные ошибки -
работа прекращается» / «Нефатальные ошибки - выполнение продолжается», новый код
`etNoTXTDocument` = -8, и точки в конце описаний. Код продукта цитирует `errorcodes.html` в
`Api5Session.KompasError.cs` и в `docs/decisions/adapter-core.md` - цитата верна для v24 и требует
парной страницы v25. Ещё 12 страниц, названных в `DOC:`-блоках, отсутствуют в ОБОИХ архивах
(`1862_175_1_sozd_peremen.html`, `variables_in_tree.html`, `_distance.html`, `_vector.html`,
`itextline_getstr.html`, `ksedge_getvertex.html`, `ksface_edgecollection.html` и другие): это
цитаты на справку приложения или с опечаткой, к различию версий они отношения не имеют, но их
стоит переписать на страницы SDK отдельным нарядом (см. «Замечено вне наряда» в отчёте).

**что это значит для продукта.** Ни один маршрут API5/API7, который использует продукт, не изменил
ни сигнатуры, ни значения. Изменённая сигнатура `SetBasePlane` - это ksAPI-страница
(`IObject`s ksAPI, не Automation), и продукт её не вызывает: он цитирует её как обоснование того,
что в качестве базовой плоскости допустима плоская грань (`src/KompasMcp.Api5Adapter/Api7/Api7AuxGeometry.cs:228`).
Продукт вообще не вправе пользоваться API - только документированным для своей версии, поэтому
«сигнатура изменилась, но мы её не зовём» - факт документации, а не риск.

## <a id="new-api"></a>Что официально нового в API v25

Справка v25 содержит страницу `new_api.html` - «Новые возможности в API КОМПАС-3D v25 по сравнению с
предыдущими версиями КОМПАС-3D» - с подразделами: новые интерфейсы (`new_intrfs_v25.html`), новые
свойства (`new_properties_v25.html`), новые методы (`new_methods_v25.html`), новые структуры,
перечисления и константы (`new_strcts_const_v25.html`). Это ДОКУМЕНТИРОВАННЫЙ перечень отличий, и он
состоит только из добавлений: 25 новых перечислений, десятки новых свойств и методов, новые
интерфейсы (`ICheckGeometry`, `ICalcullateCollisionsResult`, `IFaceReplacer`, `IArrayConstraint`…).
Ни одной записи об удалении или переименовании члена API5/API7 в нём нет, и сверка страниц выше это
подтверждает: 890 из 913 страниц совпали текстом.

Пригодные для продукта добавления (кандидаты в отдельные наряды, не в этот):
`IDimensionText.SignText`, `IThreadsParameters.Designation/Standard`, `IStamp.TablesGabarits`,
`IStamp.IsCellPresent`, `IOrientedEdge7.IsPole/IsSeam/IsStraight/MathCurve`, `IThread.GetLimitPoints`,
`IDocuments.GetDocumentTypeByName`, `IPart7.SaveModifiedPartAs`, `ISurfaceContainer.FaceReplacers`,
`IMassInertiaParam7.CalculationMethod`, `ISpecificationColumn.WordWrap`. Все они задокументированы
ВПЕРВЫЕ в v25, поэтому продукт, работающий и на v24, может их применять только под проверкой версии
и только там, где v24-маршрут уже есть.

## <a id="interop"></a>Interop: одна поставка на обе версии

**измерено.** Сборки в каталоге `Libs\PolynomLib\Bin\Client` обеих установок:

| сборка | SHA-256 v24 = v25 | версия сборки |
|---|---|---|
| `Interop.Kompas6API5.dll` | совпадает (`285C0039...`) | 1.0.0.0 |
| `Interop.KompasAPI7.dll` | совпадает (`83BE1CC8...`) | 1.0.0.0 |
| `Interop.Kompas6Constants.dll` | совпадает (`705EBD63...`) | 1.0.0.0 |
| `Interop.Kompas6Constants3D.dll` | совпадает (`50DAE980...`) | 1.0.0.0 |
| `stdole.dll` | совпадает (`B6B80F33...`) | 7.00.9466 |
| `KAPITypes.dll` | отличается | 5.3.0.2767 (v24) / 6.0.0.3088 (v25) |

**что это значит.** Один и тот же файл interop лежит в обеих установках, поэтому продукт, собранный
против interop v24, при запуске получает из `KompasInteropResolver` ровно ту сборку, которая
относится к ЗАРЕГИСТРИРОВАННОЙ версии, и она побайтово та же. Пересборки под v25 не нужно и второй
поставки не нужно. `KAPITypes.dll` отличается, но продукт на неё не ссылается: сборка берёт только
`Kompas6API5`, `Kompas6Constants`, `Kompas6Constants3D`, `KompasAPI7`
(`build/KompasInterop.props`), а `KAPITypes` названа в `KompasInteropResolver.OwnedPrefixes` и в
комментарии `NativeMethods.cs` (единица измерения `KAPITypes.ldefin2d`). Если v25 когда-нибудь
попытается загрузить её по этому префиксу, загрузится сборка установки - это и есть желаемое
поведение.

**как устроено.** `KompasInteropResolver.TryInstall` перебирает каталоги-кандидаты, находит первый с
`Interop.Kompas6API5.dll` и подписывается на `AssemblyLoadContext.Default.Resolving`; ссылки в
проектах объявлены `Private=false`, поэтому в поставку ничего из установки ASCON не копируется.
Кандидаты: `KOMPAS_MCP_INTEROP_DIR`, затем пути, выведенные из `LocalServer32` ЗАРЕГИСТРИРОВАННОГО
ProgID (`Libs\PolynomLib\Bin\Client`, `Libs\Interop`, каталог `Bin`), затем исторический
`D:\Programs\KOMPAS-3Dv24`. То есть версия interop следует за версией, которую обслуживает COM, - без
единого изменения в продукте.

**граница.** Документированное основание важнее измерения: справка v25 не описывает ни одного
изменения сигнатур маршрутов продукта (сверка выше) и публикует отдельный перечень добавлений. Совпадение
файлов interop - измеренное подтверждение того же вывода, а не его источник.

## <a id="v24-coupling"></a>Где продукт привязан к v24

Перечень мест, каждое с тем, что нужно для двух версий.

| место | что именно сейчас | что нужно для v24 и v25 |
|---|---|---|
| `scripts/Install-KompasMcp.ps1:102-105` | `$ver.StartsWith("24.")` иначе `Bad` «выпуск проверен на v24» | принимать 24 и 25; в сообщении называть обе; проверить interop от найденного корня (уже так) |
| `scripts/Install-KompasMcp.ps1:94,97,116`, `scripts/kompas-install.ps1:26`, `scripts/publish.ps1:32`, `scripts/compare-api7-interop-tlb.ps1:37` | тексты и умолчания «КОМПАС-3D v24», путь `D:\Programs\KOMPAS-3Dv24` | умолчание остаётся историческим, но тексты называют «v24 или v25»; путь установки берётся из `Directory.Build.props.local`/`KOMPAS_MCP_INSTALL` (уже умеет `scripts/kompas_install.py`) |
| `Directory.Build.props:78-80` | `KompasRoot` по умолчанию `D:\Programs\KOMPAS-3Dv24`, из него `KompasInteropDir`, `KompasTlbDir` | менять не нужно: interop обеих версий один и тот же файл, сборка идёт от любой установки; `.local` на машине указывает на v24 |
| `build/KompasInterop.props` | требует `Interop.Kompas6API5.dll` по `KompasInteropDir` | без изменений |
| `src/KompasMcp.Api5Adapter/KompasInteropResolver.cs:210` | последний кандидат - `D:\Programs\KOMPAS-3Dv24\Libs\PolynomLib\Bin\Client` | оставить как исторический; версия приходит из COM-регистрации, а не из литерала |
| `src/KompasMcp.Worker/CommandDispatcher.cs:2197-2201` (`kompas_health`) | отдаёт `interopDirectory`, `localServer`, `runningInstances`, `rotKompasEntries`; версии КОМПАС нет | добавить в ответ версию и имя приложения, прочитанные у самого КОМПАС (см. ниже) |
| `src/KompasMcp.Host/Catalog/CompactCatalog.cs:274` | описание сервера: «управляет одним экземпляром КОМПАС-3D v24 через COM» | «КОМПАС-3D v24 или v25»; версия - в ответе инструмента, а не в описании |
| `src/KompasMcp.Contracts/ErrorCodes.cs:170` | `КОМПАС-3D v24 не найден по зарегистрированному пути установки` | без номера версии или «v24/v25» |
| `src/KompasMcp.Host/Diagnostics/DiagnosticPackage.cs:435-436` | `kompas_version: null`, причина «Хост версию КОМПАС не знает: её называет Worker» | поле должно заполняться тем же чтением, что и в `kompas_health` |
| `src/KompasMcp.Domain/Interference/InterferenceRules.cs:94` | порог `Measurement3DMinimumMajorVersion = 23` | работает и на v25; это готовый образец проверки версии по `ksGetSystemVersion` |
| `packaging/mcpb/manifest.json:4,6,7` | `display_name`/`description`/`long_description` - «KOMPAS-3D v24» | «v24 or v25»; требования - обе версии |
| `packaging/registry/server.json:4,5` | то же для каталога MCP | то же |
| `scripts/make-delivery-passport.py:512-531` (`requirements`, `scope`, профили) | «КОМПАС-3D v24 x64…», названия профилей «… v24» | требования «v24 или v25»; «v24» из названий профилей и `scope` убрать: это названия возможностей, а не версии |
| `coverage/solid-v24/` (`matrix.json`, `catalog.json`, `implementation-plan.md`) | каталог и матрица названы по версии | имя оставить (историческое), но в шапке матрицы назвать, на какой версии сняты доказательства; при появлении различий - колонка версии |
| `docs/operator-guide/install.md:19`, `build.md:4,54-56` | «КОМПАС-3D v24 x64» как требование | «v24 или v25 x64»; сборка - от любой из них |
| `README.md`, `docs/project-status.md`, `docs/TOOLS.md` (заголовки требований) | «v24» | «v24 и v25» (правится нарядом выпуска) |

Отдельно: **версия КОМПАС сегодня не называется клиенту ни в одном ответе.** `kompas_connect` не
отдаёт её, `kompas_health` отдаёт путь к interop и `LocalServer32` (из него версия выводится, но не
сказана), `kompas_diagnostic_package` отдаёт `null` с причиной. При двух установках это дефект
контракта: клиент не может сказать, на какой версии он работает, а «две установки» и означают, что
это неочевидно. Читать её уже умеет адаптер: `Api5Session.ReadVersion` вызывает
`ksGetSystemVersion(out major, out minor, out build, out revision)` и хранит строку в
`ApplicationEntry.Version`; её и надо опубликовать.

## <a id="measurement"></a>Измерение на v25: `--all`

Прогон на чистом дереве коммита `afd2eca` (код продукта `d228d65`), Release-сборка in-tree, COM
зарегистрирован на v25 (`ApplicationName` = «КОМПАС-3D v25», 25.0.5.2780), 85 минут.

**итог:** 2368 строк, PASS 2339, FAIL 15, NAMED 11, UNKNOWN 3. Базовая линия v24 (`5a5584d`): 2368
строк, PASS 2356, NAMED 9, UNKNOWN 3, FAIL 0. Набор UNKNOWN совпадает с v24.

**пятнадцать FAIL - четыре причины.** Подробности, строки и номера полей - сводка
`docs/acceptance/evidence/20261126-v25-d228d65/v25-all-summary.md`; здесь - что из этого следует.

1. **A. Ядро v25 не ставит признак ошибки** (`objectError` = 0/None) - 9 строк (`EX45`, `HO.26t`,
   `CB9.5`, `CB9.8`, `CB10.6`, `CB10.8`, `CB10.11`, `SR.mania20.suppressed_invalid`,
   `SR.mania20.control`). На v24 вырез в пустоту оставлял `objectError=32`, и продукт отказывал
   `GEOMETRY_FAILED`/`feature_error`. На v25 тот же вход даёт `NO_GEOMETRY_CHANGE` с
   `target_body_not_affected`, `object_error=None`, неизменным объёмом и НЕперезаписанным файлом.
   Ответ честный; проваливается ожидание «отказ несёт код ядра». Справка (`ksentity_excluded.html`,
   примечание 2) обещает `is_valid=false` у подавленного признака и в v25 не изменилась, а ядро даёт
   `is_valid=true` - это поведение ядра, которое продукт не волен переписать.
2. **B. Способ построения плоскости читается `angle` вместо `offset`** - 4 строки (`R40.07`,
   `CB.02.aux_roundtrip`, `DEP.DPL.02.create`, `DEP.DPL.05.save_reopen`). `sub_kind=o3d_planeOffset`
   при `mode=angle` и `offset=None`; правка смещения отвергается `INVALID_ARGUMENT`, правка угла
   проходит. Причина выведена из пары «верный `sub_kind`, неверный `mode`»: различение идёт
   QI-приведением в `Api7AuxGeometry.ReadPlane`, и на v25 смещённая плоскость отвечает обоим
   интерфейсам. Единственная семья, где продукт отвечает неверно по существу.
3. **C. Зависимое обновление после правки глубины** - 1 строка (`MANIA.12.edit`): V = 130220.046
   против ожидаемых 131332.501, расхождение 1112 мм³, ошибки нет. Геометрия ядра.
4. **D. Посылка прибора верна только для v24** - 1 строка (`IMG.23.negative_tests`): на v25 вид
   читается, поэтому отказа `VIEW_UNAVAILABLE` нет, а продукт снял снимок и вернул прежний вид.

**вывод.** Ни один FAIL не связан ни с interop (это тот же файл), ни с изменением справки (все
страницы провалившихся строк в v25 не изменились). До закрытия A-D v25 не объявляется поддержанной:
выпуск обязан пройти `--all` на v25 без FAIL, а FAIL в PASS не переписывается.

### <a id="plane-mode"></a>Причина B: механизм измерен (наряд `V25_PLANE_MODE`, 27.11.2026)

Вывод «различение идёт QI-приведением» выше был выведен из пары «верный `sub_kind`, неверный `mode`».
Проба `tools/KompasMcp.Api7Probe --plane-mode` (отчёт
`docs/acceptance/evidence/20261127-v25-plane-mode-*/plane-mode.md`) измерила сам механизм: деталь,
стандартная плоскость XOY, смещённая плоскость `Offset=20` и плоскость под углом `Angle=30` на оси по
двум точкам; у каждой прочитан нативный тип и спрошены оба интерфейса.

| плоскость | `ModelObjectType` | QI(`IPlane3DByOffset`) | QI(`IPlane3DByAngle`) | `ByOffset.Offset` | `ByAngle.Angle` |
|---|---|---|---|---|---|
| смещённая | 14 `o3d_planeOffset` | отвечает | отвечает | 20 | 0 |
| под углом | 15 `o3d_planeAngle` | отвечает | отвечает | 0 | 30 |

То есть на v25 обе плоскости отвечают ОБОИМ интерфейсам, и член чужого интерфейса читает 0, а не
отказывает: порядок приведений не имеет единственного ответа, и `ReadPlane` описывал смещённую
плоскость как наклонную. Контроли пробы (PM.4, PM.5) отделяют «интерфейс отвечает» от «член
применяется»: `Offset=45` через `IPlane3DByOffset` сдвинул поверхность z=20 → z=45, `Angle=15` через
`IPlane3DByAngle` прочитался обратно.

`IPlane3D1.PlaneType`, документированный в v25 (`iplane3d1_planetype.html`, `ksPlaneTypeEnum`:
`ksPlaneOffset` = 14, `ksPlaneAngle` = 15), продукту недостижим: в `Interop.KompasAPI7.dll`,
поставленной обеими версиями (один и тот же файл, см. `#interop`), этого члена нет - сверено
отражением. Поэтому правило построено на `ModelObjectType` (`obj3dtype.html`), который документирован
для обеих версий и возвращает `ksObj3dTypeEnum`.

## <a id="plan"></a>Проект поддержки двух версий

**принцип.** Версию определяет COM-регистрация; продукт её не меняет и не выбирает. Продукт обязан
(а) НАЗВАТЬ клиенту версию, с которой работает, и (б) не мешать второй версии своими литералами.
Переключение версии - шаг прибора стенда `.cycle/tools/kompas_switch.py`, в поставку не входит.

**как это видно клиенту (после нарядов ниже).** `kompas_connect` и `kompas_health` отдают
`application` с `application_name` и `application_version` (например `25.0.5.2780`),
`interop_directory`, `install_root`; `kompas_capabilities` повторяет версию сервера продукта, а не
КОМПАС; `kompas_diagnostic_package` заполняет `kompas_version`. Ответы, которые версию ЗАВИСЯТ,
называют её в отказе (`CAPABILITY_UNAVAILABLE` с `application_version` - как уже сделано для
`IPart7.Measurement3D`).

**требования.** «КОМПАС-3D v24 или v25, x64, зарегистрированный для COM у текущего пользователя.
Приёмка - `python scripts/mcp-smoke.py --all` на обеих версиях». Паспорт выпуска и каталог MCP
называют обе версии. По `AGENTS.md` новая поддерживаемая версия КОМПАС - изменение MINOR.

**как делается полный прогон на двух версиях.** Один и тот же Release-коммит, две сессии:
`kompas_switch.py v24` → `--all` → `kompas_switch.py v25` → `--all` (через
`.cycle/tools/full_run.py`, не из сессии), затем возврат на v24 - машина приёмки. Доказательства
кладутся в разные каталоги `docs/acceptance/evidence/<ГГГГММДД>-v25-<коммит>/` и `…-v24-…`. Прогон на
v25 обязателен для наряда, который меняет код; наряд, меняющий только установщик или тексты,
принимается без `--all` по таблице `AGENTS.md`.

**наряды реализации (пишет техлид).**

Порядок - по правилу `AGENTS.md` «этап устранения до новых возможностей»: сначала то, без чего v25 не
может считаться поддержанной (четыре наряда из прогона, §измерение), затем называние версии клиенту и
тексты, затем необязательное.

| наряд | суть | файлы | приёмка | `--all` | цена |
|---|---|---|---|---|---|
| `V25_PLANE_MODE` | различать способ построения плоскости по нативному типу (`ModelObjectType`: `o3d_planeOffset` = 14, `o3d_planeAngle` = 15), а не по QI-приведению; в v25 доступен документированный `IPlane3D1.PlaneType` | `src/KompasMcp.Api5Adapter/Api7/Api7AuxGeometry.cs`, `docs/decisions/adapter-api7.md` | группы `vertical` (R40, CB.02, DEP.DPL) на v24 и на v25; модульные тесты | да, на обеих | малый |
| `V25_FEATURE_ERROR_FLAG` | правило отказа не должно зависеть от `objectError`, которого версия не ставит: отказ по отсутствию изменения остаётся, код ядра называется, когда он есть; строки приёмки A-семьи перевыводятся измерением | `src/KompasMcp.Api5Adapter` (Features/FeatureError), `scripts/mcp-smoke.py` (строки EX45, HO.26t, CB9.*, CB10.*, SR.mania20.*), `docs/decisions/adapter-features.md` | те же строки на v24 (не должны сломаться) и на v25 | да, на обеих | средний |
| `V25_DEPENDENT_UPDATE` | исследование: почему на v25 зависимое обновление после правки глубины даёт 130220.046 вместо 131332.501; маршрут документирован, менять нечего - решает заказчик по результату | `docs/research/`, `docs/decisions/kompas-v25.md` | измерение на обеих версиях, решение | нет | малый |
| `V25_SMOKE_PREMISES` | строки прибора, посылка которых верна только для v24 (`IMG.23`): выразить так, чтобы вердикт не зависел от того, читается ли вид в этом состоянии окна | `scripts/mcp-smoke.py`, `--self-test` | `--self-test`, группа `vertical` на обеих | нет | малый |
| `V25_REPORT_VERSION` | опубликовать версию и имя приложения в `kompas_connect`/`kompas_health`/`kompas_diagnostic_package` из уже прочитанного `ApplicationEntry.Version`; убрать номер версии из текста `КОМПАС не найден` | `Api5Adapter`, `Worker/CommandDispatcher.cs`, `Host/Diagnostics/DiagnosticPackage.cs`, `Contracts/ErrorCodes.cs`, схемы | группа `session` на v24 и на v25; модульные тесты | да, на обеих | малый |
| `V25_INSTALL_GATE` | установщик принимает 24 и 25, а также 25 Study без блокировки (решение заказчика 27.11.2026, `#customer-questions` п. 1: Study не проверяется, недоступные в ней функции отказывают честно); сообщения называют обе; interop ищется от найденного корня; инструкция называет требование v25 к OpenGL 2.0 и путь для машины без видеокарты (решение заказчика 27.11.2026, `#customer-questions` п. 2) | `scripts/Install-KompasMcp.ps1`, `docs/operator-guide/install.md` | `install` на v25, `-WhatIf`-прогон, `scripts/package-release.py --self-test` | нет | малый |
| `V25_CONTRACT_TEXTS` | требования, паспорт выпуска, `requirements`, названия профилей и `scope` без «v24», каталог MCP, описания инструментов | `packaging/*`, `scripts/make-delivery-passport.py`, `Catalog/*`, `README.md`, `docs/project-status.md` | `contract-diff.py` до/после, `update-tool-listing.py`, `--emit-schemas` | нет | малый |
| `V25_PROBES_AND_MATRIX` | приборы берут установку из `KOMPAS_MCP_INSTALL`/`Directory.Build.props.local` (уже умеют), матрица называет версию, на которой сняты доказательства | `scripts/*`, `coverage/solid-v24/*.md`, `docs/TOOLS.md` | `--self-test` приборов, `check-evidence-links.py` | нет | малый |
| `V25_NEW_MEMBERS` (по решению заказчика, не обязателен) | использовать документированные впервые в v25 члены (`IDimensionText.SignText`, `IThreadsParameters.Designation/Standard`, `IStamp.TablesGabarits`, `IThread.GetLimitPoints`) под проверкой версии | `Api5Adapter`, `Catalog`, схемы | группы `drawings`/`threads` на обеих версиях | да, на обеих | средний |

**что взять из PR #3** (`SergeySklyarov/Kompas3D-MCP#3`, ветка `feature/antigravity-support`; не
сливать и не комментировать):

- **взять идею:** снятие проверки `major >= 24` в установщике. Это ровно то, что делает
  `V25_INSTALL_GATE`; реализация своя, потому что у нас есть `kompas_install.py` и сообщения на
  русском.
- **взять идею:** поиск корня КОМПАС в `Directory.Build.props`. У нас это уже есть
  (`KompasRoot`/`KompasInteropDir` + `.local`), а для рантайма - `KompasInteropResolver`; брать
  нечего, кроме напоминания, что автопоиск не должен угадывать версию (обе версии дают один и тот же
  interop).
- **не брать:** поддержку Study-редакции и подключение Google Antigravity. Это разные вопросы:
  Study - лицензионный режим (вопрос заказчику ниже), Antigravity - клиент, а не версия КОМПАС.

## <a id="customer-questions"></a>Вопросы заказчику

1. Поддерживать ли бесплатную Study-редакцию v25 (из PR #3)? Она ставится в другой каталог и может
   не иметь части библиотек (экспорт DXF/STEP); поддержка расширяет матрицу приёмки.
   **Решение заказчика 27.11.2026:** полноценная поддержка Study с проверками - позже, не в 0.16.0. Но
   установку MCP на v25 Study НЕ блокировать: установщик находит и принимает Study-редакцию v25 (свой
   каталог), функции, которых в ней нет, просто не работают. Условие техлида: такая функция отказывает
   честно и названным кодом, без ложного успеха; инструкция называет Study «не проверена, часть функций
   может быть недоступна». Делается в наряде `V25_INSTALL_GATE`; приёмка на Study в 0.16.0 не проводится.
2. Менять ли требования к OpenGL в документах оператора: на v25 без OpenGL 2.0 создание детали
   падает, но это свойство ВМ без видеокарты, а не продукта.
   **Решение заказчика 27.11.2026: да.** `docs/operator-guide/install.md` называет, что КОМПАС v25 требует
   OpenGL 2.0 (v24 - нет), и как поступить на машине без видеокарты: признак отказа (падение при создании
   детали), программный OpenGL рядом с `KOMPAS.exe` v25 и переменная `GALLIUM_DRIVER=llvmpipe`, перезапуск
   клиента после её задания. Делается в наряде `V25_INSTALL_GATE`.
3. Нужен ли наряд `V25_NEW_MEMBERS` (использовать новые члены v25) или достаточно работы на обеих
   версиях без новых возможностей.
