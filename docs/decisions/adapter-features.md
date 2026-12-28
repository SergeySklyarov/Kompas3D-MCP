# Признаки-операции - решения и измерения

Модуль: `src/KompasMcp.Api5Adapter/Api5Session.Rotated.cs` (вращение). Здесь - история правок,
вынесенная из кода. Действующие правила остались в коде под метками `INVARIANT:` / `DOC:` /
`MEASURED:` / `LIMIT:` и ссылкой `History: docs/decisions/adapter-features.md#<anchor>`.

## <a id="rotated-route"></a>Маршрут вращения - фабрика API7, а не оболочка API5

**Что было.** Вращение создавалось через API5-оболочку (`NewEntity` + `Create`) вокруг объекта
фабрики API7 - смешанный жизненный цикл: `Create()` возвращал `true`, объект появлялся в дереве, а
объём не менялся. Это не свойство вращения, а дефект маршрута.

**Что измерено.** 17.09.2026, прогон `95fa844107ce41609d6278f8f6c5759f`
(`docs/acceptance/api7/rotation.json`), шаги R.24/R.25/R.26: все три фабричные операции
(`o3d_baseRotated` 27, `o3d_bossRotated` 28, `o3d_cutRotated` 29) строят тело с аналитическим
объёмом 50265.4824574366 против π·r²·h = 50265.4824574367 при r=20, h=40. Результат
воспроизводится на чистом документе, форма подтверждена независимо от объёма (одна цилиндрическая
грань r=20 h=40, габарит 40×40×40), признак переживает save → close → reopen. Разрез снимает
25132.7412287183 с плиты 120×120×40, а boss, записывающий `OperationResult = ksOperationCut`,
меняет объём на 0.

**Измерено сверх того (приёмка через MCP, перенесено из описания инструмента 13.10.2026).** Прирост
boss равен ОБЪЁМУ ТЕЛА МИНУС ПЕРЕСЕЧЕНИЕ и зависит от постановки: плита 120×120×10 с осью ВДОЛЬ Z,
полный оборот, даёт V = 181699.1118430774 и прирост 37699.1118430774 = 16000π − 4000π при ОДНОМ теле
(строка RO.19); при оси, ЛЕЖАЩЕЙ в плоскости грани плиты, прирост 34959.6988175884 (строки RO.2,
RO.17). Числа верны каждое для СВОЕЙ постановки и между собой не сверяются. Cut на полном обороте
снимает ровно 50265.4824574366, но только с заготовки, вмещающей инструмент ЦЕЛИКОМ: плита
120×120×40, выдавленная СИММЕТРИЧНО (z ∈ [−20,20], V0 = 576000), после cut 360° даёт
V = 525734.5175425634 при одной цилиндрической грани r=20 h=40 (строки RO.18z, RO.18g); правка угла
на том же признаке 360° → 180° → 360° возвращает 525734.5175425634 → 550867.2587712816 →
525734.5175425634 (строка RO.18e). На односторонней заготовке пересечение исчерпывается на половине
тела, и 180°, 270° и 360° снимают одно и то же - отсюда прежнее «у cut развёртка ограничена
полуоборотом». Тот же разбор: `docs/acceptance/api7/full-turn-findings.md`.

**Что решено.** Вращение создаётся фабрикой `IModelContainer.Rotateds` напрямую. Оболочка API5
(`NewEntity + Create`) на этом объекте не работает - это измерено и было причиной прежней
блокировки.

**Дословно из кода (verbatim, EN).** Run `95fa844107ce41609d6278f8f6c5759f` of 17.09.2026 (`docs/acceptance/api7/rotation.json`), steps R.24/R.25/R.26, established the factory route and its shape. MEASURED: 17.09.2026 - (R.24) all three factory operations (`o3d_baseRotated` 27, `o3d_bossRotated` 28, `o3d_cutRotated` 29) build a body whose analytical volume is 50265.4824574366 against π·r²·h = 50265.4824574367 at r=20, h=40; (R.25) the same result reproduces from scratch on a fresh document, shape verified independently of volume (one cylindrical face r=20 h=40, bounds 40×40×40), and the feature survives save → close → reopen; (R.26) a cut removes 25132.7412287183 from a 120×120×40 plate, while a boss writing `OperationResult = ksOperationCut` changes the volume by 0.

MEASURED: 18.09.2026 (FullTurnProbe F.1…F.5, independently re-read from the saved `.m3d` by M3dVerificationProbe) - `Angle[true]` carries the requested angle directly (360→360°, 180→180°, 90→90°); the second slot of the pair, equal to the first, doubles the sweep. A full turn is built by a single call. This disproved the earlier "saturation at 180°" claim, which came from a step that changed `CutOffByPoint` instead of the angle (`docs/acceptance/api7/full-turn-findings.md`).

The old API5 shell around an API7 factory object was a MIXED lifecycle - `Create()` returned `true`, the object appeared in the tree and the volume did not change - not a property of rotation. LIMIT: carried as refusals, not as caveats.

* An angle beyond a full turn is not accepted: 360° is the sweep's own ceiling (measured 18.09.2026), and a value above it is cut off BEFORE the mutation.
* `dtReverse` builds nothing (measured R.26.sector: `Update()` = False, 0 bodies); rejected before the mutation.
* The axis is mandatory; rotation without an axis is not built at all.
* A thin wall is unmeasured: the route was measured on a SOLID body, so a requested thin wall is refused with CAPABILITY_UNAVAILABLE rather than written as an unmeasured number.
* Attachment to an existing body DOES happen (measured 18.09.2026, probe F.10: `Union` fuses, `NewBody` adds a second body). The operation kind is derived from the factory kind: base→`NewBody`, boss→`Union`, cut→`Cut`.
* The target body is chosen BY GEOMETRY (probe F.11): only the INTERSECTED body is touched, not the first in the collection (KOMPAS reorders bodies, so an index is not an address). The declared `target_body_ref` is therefore verified AFTER the operation.

## <a id="rotated-multi-body"></a>Многoтельное вращение - какое тело тронуто

**Что было.** Прежняя редакция отказывала при многoтельной детали.

**Что измерено.** 18.09.2026 (FullTurnProbe F.11) на детали из двух тел: boss/Union (тел 2→2,
объёмы `[144000; 16000] → [16000; 181699.111843077]`) и cut/Cut (тел 2→2, объёмы
`[144000; 16000] → [131433.629385641; 16000]`) тронули РОВНО ОДНО тело - ПЕРЕСЕКАЕМОЕ, а не первое
в коллекции (КОМПАС переставил тела: `[144000; 16000] → [16000; …]`).

**Что решено.** Операция НЕ выбирает тело за вызывающего молча. Счётчики тел до/после и поимённое
изменение читаются и возвращаются; расхождение с объявленным `target_body_ref` - отказ с
`partialEffects`, а не молчаливое «наверное, то». Тело выбирается ПО ГЕОМЕТРИИ: индекс адресом не
является, потому что КОМПАС переставляет тела.

**Дословно из кода (verbatim, EN).** MEASURED: 18.09.2026 (FullTurnProbe F.11) - in a two-body part, boss/Union (bodies 2→2, volumes `[144000; 16000] → [16000; 181699.111843077]`) and cut/Cut (bodies 2→2, volumes `[144000; 16000] → [131433.629385641; 16000]`) each touched EXACTLY ONE body - the INTERSECTED one, not the first in the collection (KOMPAS swapped the bodies, `[144000; 16000] → [16000; …]`).

Hence the rule: the operation does NOT silently pick a body for the caller. Body counts before/after and the named change are read and returned; a mismatch with the declared target_body_ref is a refusal with partialEffects, not a silent "probably that one".

## <a id="angle-saturation-refuted"></a>Предел угла - 360°, а не 180°

**Что было.** Здесь стояла запись `angle_saturates_at_180` («развёртка линейна до 180° и дальше не
растёт») и отказ на угол > 180 со ссылкой на R.26.angles: «развёртка насыщается на 180°, запись 360
даёт ту же половину цилиндра».

**Что измерено.** 18.09.2026, проба FullTurnProbe (F.1…F.5) и независимое чтение сохранённого
`.m3d` пробой M3dVerificationProbe: `Angle[true]` несёт запрошенный угол напрямую (360→360°,
180→180°, 90→90°), а вторая половина пары, равная первой, развёртку удваивает. Полный оборот одним
вызовом ВЫРАЖАЕТСЯ - измерен объёмом 50265.4824574366 (π·r²·h при r=20, h=40), одной цилиндрической
гранью r=20 h=40 и габаритом 40×40×40. Прежний вывод происходил из шага, менявшего `CutOffByPoint`
вместо угла, и ни в одной строке не записывал `Angle[true] = 360` с полным набором параметров.

**Что решено.** Запись `angle_saturates_at_180` СНЯТА; верхняя граница - 360° (потолок развёртки:
больше полного оборота сектор не занимает). Класс ошибки сохранён как число в `details`, но это
отказ по существу, а не по прежнему неверному пределу. Прежняя редакция возвращала здесь уровень
`call_returned`; строка RO.4 падала «уровень=call_returned» на вызове, у которого ВСЕ пять проверок
прошли, включая численное совпадение объёма.

## <a id="feature-ref-withheld"></a>Ссылка на признак не выдана - уровень не понижается

**Что было.** Первая редакция возвращала `CallReturned` всегда, когда признак не находился в дереве
API5.

**Что измерено.** Строка RO.4 падала «уровень=call_returned» на вызове, у которого ВСЕ пять проверок
прошли, включая численное совпадение объёма. Номер дерева у вращения не измерялся (в отличие от
пары 52→583 у отверстия).

**Что решено.** Уровень НЕ понижается до `call_returned`: отсутствие ссылки и подтверждённость
геометрии - два независимых утверждения, и первое не ослабляет второе. Неадресуемость здесь -
ожидаемое состояние, а не признак неудавшейся геометрии; вызывающий получает
`feature_ref_withheld` вместо ссылки, по которой правка всё равно не сработала бы.

**Дословно из кода (verbatim, EN).** A reference to a feature the API5 tree does not show must not be issued: an edit through it would fail anyway, and the caller would learn about it later. The missing reference and the confirmed geometry are two independent claims, and the first does not weaken the second: the volume matched the analytical one, the parameters were re-read, the surface of revolution was found - all of that is measured and stays measured regardless of whether the feature is visible in the API5 tree. The first revision always returned CallReturned here, and that was a genuine acceptance defect: line RO.4 failed with "level=call_returned" on a call where ALL five checks passed, including the numeric volume match. The tree number for a rotation was never measured (unlike the 52→583 pair for a hole), so non-addressability here is the expected state, not a sign of failed geometry.

## <a id="read-rotated-matching"></a>Сопоставление признака вращения - по углу, а не по углу и направлению

**Что было.** Документирующий комментарий `ReadRotatedFeature` утверждал, что сопоставление идёт «по
совпадению угла И направления».

**Что измерено.** Чтением кода 05.10.2026: цикл сопоставления сравнивает только
`candidate.AngleDeg` с прочитанным углом сущности; направление в сравнении не участвует.

**Что решено.** Комментарий приведён к фактическому поведению: сопоставление идёт по одному углу, а
при нескольких кандидатах возвращается `null` («не прочитано», а не «вот первый»). Слабость угла как
признака тождества (два полуоборота вокруг разных осей совпадут) сохранена в формулировке как
обоснование отказа от догадки.

**Дословно из кода (verbatim, EN).** The angle as an identity token is weak (two half-turns around different axes would match), so with several candidates `null` is returned - "not read", not "here is the first": passing a foreign parameter off as the addressed feature's parameter would be lying about the model. NOTE: the code compares the angle ONLY; the direction is not part of the match (the earlier wording said "angle AND direction", which the code does not do - corrected 05.10.2026). Reading is NOT mutation: `BeginEdit`/`EndEdit`/`Update` are not called, the revision is not bumped.

## <a id="foreign-field-list"></a>Перечень чужих полей - расширяется каждым новым полем

**Что было.** Правка вращения с `couplings` принималась, а цепочки не применялись: перечень полей
B5 (кинематика, сечения, оболочка) был неполон на одно поле.

**Что измерено.** 20.09.2026: поля B5 и семейства отверстия (наряд SM07 §3.2) выбирают ветку по
самому полю, поэтому поле, не попавшее в перечень чужих, уходит в чужую ветку, где просто не
читается, - то есть принимается и игнорируется.

**Что решено.** `couplings` дописан 20.09.2026 тем же порядком, что и в `SolidOps.cs`; поля
отверстия (`diameter_mm` и поля его режимов, `expected_volume_delta_mm3`) дописаны тем же порядком.
Перечень чужих полей обязан получать каждое новое поле контракта, иначе поле принимается и не
применяется.

## <a id="fillet-radius-api7"></a>Радиус скругления - маршрут API7, а не API5 (16.09.2026)

Модуль: `src/KompasMcp.Api5Adapter/Api5Session.FilletEdit.cs`.

**Что было.** Первая версия правила радиус через `ksFilletDefinition.radius`: у определения
`get_radius`/`set_radius` объявлены и читаются (проверено по метаданным P0.2), поэтому маршрут писал
именно в него - и не применялся.

**Что измерено.** 16.09.2026 (строка FL04r, пластина 100×80×10, R3 по четырём вертикальным рёбрам):
`definition.radius = 5` вернуло управление без ошибки, `entity.Update()` вернул true,
`RebuildDocument()` прошёл, определение перечитало радиус 5 - а объём остался прежним
79922.74333882307, то есть геометрия не изменилась. Сеттер принимает значение, геттер его читает,
модель его игнорирует.

**Что решено.** Радиус пишется в `IFillet.Radius1` на живой модели - как угол фаски. Запись, которую
модель игнорирует, объявляется отказом, а не успехом. Признак API5 сопоставляется с `IFillet` по
СВОИМ ВХОДАМ; радиус остаётся только запасным ключом.

## <a id="fillet-edge-set-route"></a>Правка набора рёбер - измеренный маршрут API7 (проба H-2)

**Что было.** Правка набора шла через `ksFilletDefinition.array()` (`Clear()`, затем `Add()`).

**Что измерено.** 16.09.2026 восемью пробами: маршрут API5 правку набора НЕ даёт. После скругления
«угловых вертикальных» рёбер в топологии 0 из 4 - исходные отзывает само создание скругления
(предъявление даёт `STALE_REFERENCE` до правки), а существующие вертикальные рёбра скруглённых углов
признак НЕ УДЕРЖИВАЕТ: любой набор из них схлопывает определение (`edges_read_back = 0`, объём
возвращается к пластине; проверено на 1, 2, 4 и 8 рёбрах). Ненулевой `edges_read_back` даёт только
ВТОРОЙ вызов подряд, и это destroy-and-rebuild, а не правка. Проба H-2
(`docs/acceptance/api7/fillet-base-objects.md`, 14 PASS / 0 FAIL / 0 UNKNOWN, четыре прогона подряд,
собственный `run_id`): рабочий маршрут - `IModelContainer.Fillets[i] → IFillet`; `IFillet.BaseObjects`
читается как `System.Object[]` из `IModelObject`, пишется полной заменой; `IFillet.Update()`
обязателен; все объекты берутся с ЖИВОЙ модели после `save → close → reopen`, а не захваченные при
создании (в этом была ошибка пробы H).

**Что решено.** Маршрут API5 из метода удалён, а не оставлен веткой. Признак API5 сопоставляется с
`IFillet` по СВОИМ ТЕКУЩИМ входам (перенос `ksAPI7Dual`, сравнение устойчивого
`IModelObject.Reference`), а не по имени, индексу или радиусу. Опознание и предъявление - разные
вопросы с разными ключами: опознание по собственным входам, предъявление - объектами переноса.

## <a id="fillet-edge-set-ban-lifted"></a>Запрет на предъявление перенесённых объектов снят (17.09.2026)

**Что было.** Набор разрешалось только ОТБИРАТЬ из собственных входов признака по совпадению
`Reference`, а несовпадающие рёбра отвергались. Обоснованием служило наблюдение H2.7, прочитанное как
«ссылки входов признака и рёбра тела лежат в РАЗНЫХ контекстах и несопоставимы».

**Что измерено.** 17.09.2026 на `FL10x` (1→1): полосы СОСЕДНИЕ - перенесённое ребро `1073742309`
против входа признака `1073742308`, тип у обоих `ksObjectEdge`, обе ссылки устойчивы при повторном
переносе и повторном чтении, а адресные привязки разные. Двойственность API5/API7 (два COM-объекта
про одно ребро) была принята за непроходимую границу. Решающий контроль H2.4: признаку было
предъявлено ребро тела, которого среди его собственных входов ЗАВЕДОМО не было (свободный угол), и
KOMPAS состав принял - состав переехал на другой угол при неизменном размере набора. Проба H-2 такой
сверки не делала никогда, поэтому запрет был не измерением, а догадкой.

**Что решено.** Запрет снят: несовпадающие рёбра предъявляются перенесёнными объектами (H2.4).
Подмножество собственных входов осталось ОТДЕЛЬНОЙ веткой - для него это строго измеренный путь
H2.3/H2.5. Опознание признака по-прежнему идёт по его собственным входам. Границы, не переносимые на
общий вывод: расширение на эталоне 100×80×10 не измерено (у пластины ровно четыре вертикальных угла);
измерены сокращение (4→3, 4→2) и замена при неизменном размере (1→1).

**Дословно из кода (verbatim, EN).** The probe wrote into IFillet.BaseObjects an array of ONE body edge transferred by ksAPI7Dual that was definitely not among the feature's own inputs (a free corner), and KOMPAS accepted it: the composition moved to another corner at an unchanged set size. So the product accepts transferred objects and does NOT require them to match what the feature already holds.

This used to be STRICTER: the set was selected only from the feature's own inputs by Reference match, and everything else was rejected. That rule came from a misunderstanding - it rested on observation H2.7 ("inputs 1073742065–67 against body edge 1073742080") read as "the contexts are incomparable". MEASURED 17.09.2026 on FL10x: the bands are ADJACENT (transferred edge 1073742309 against feature input 1073742308), both are ksObjectEdge, both references are stable across re-read, and the address bindings differ. So this is not "a foreign numbering space" but the ordinary API5/API7 duality: a body ksEntity and a feature IModelObject are two different COM objects for one edge. The probe never made such a check, so the ban was a guess, not a measurement.

What remains of the old rule and why: the feature must still be IDENTIFIED (see above, FindIndexByInputReferences), and that needs its own inputs. Matching references mean the client asks to keep part of what already exists - then the SAME feature objects are taken (not recreated), because for a subset that is the strictly measured H2.3/H2.5 path. NON-matching ones are presented transferred, as in H2.4.

## <a id="fillet-erasure-and-no-effect"></a>Схлопывание признака и запись без эффекта - отказ (17–18.09.2026)

**Что было.** Ответ на предъявление набора рёбер ТЕЛА, который признак не удержал, отдавался с
`err=None` и `level=call_returned`, то есть клиент, читающий только `err`/`level`/`status`, принимал
его за успешную правку.

**Что измерено.** 17.09.2026 (FL25, Г-образная пластина 100×80 с вырезом 40×30, шесть вертикальных
углов): набор [дуга скруглённого угла + вертикальное ребро свободного угла] СХЛОПНУЛ признак - объём
оказался равен 68000, то есть Г-ПЛАСТИНЕ БЕЗ СКРУГЛЕНИЙ, хотя запись и перестроение прошли.
18.09.2026 (та же деталь): набор [дуга + вертикальное ребро СВОБОДНОГО угла] дал `edges_read_back=1`
при предъявленных 2 и объём остался на ОДНОМ угле (67980.68583470576) - исход «не произошло ничего».

**Что решено.** Оба исхода объявлены отказом ДО возврата успеха. Критерий - перечитанный состав и
сохранность признака, а не арифметика по объёму (она зависела бы от числа и вида углов и повторила бы
ошибку подгонки). Мутация уже произошла, поэтому отказ несёт `partial_effects=true`, а ревизия
поднимается; клиент обязан перечитать контекст и документ.

**Дословно из кода (verbatim, EN).** FEATURE ERASURE IS A REFUSAL, NOT A "SUCCESS AT A LOWER LEVEL". MEASURED 17.09.2026 (FL25, an L-shaped plate 100×80 with a 40×30 cut-out, six vertical corners). A set [arc of a filleted corner + vertical edge of a free corner] was presented to the feature - both parts body edges. The write passed, the rebuild passed, the answer returned err=None and level=call_returned, and the volume came out 68000, i.e. the L-PLATE WITHOUT FILLETS: the set did not "fail to apply", it COLLAPSED the feature, erasing the fillet already made. A client reading only err and level would take this for a successful edit.

The cause is not the currency as such but its limit: BODY edges describe corners the feature does NOT hold right now, and presenting such a set means "build the fillet anew on these edges", not "keep the old one and add". For reduction and replacement this is immaterial (all presented edges already belong to the feature - FL10/FL10s/FL10b/FL10x), but on EXTENSION a corner the feature does not own is presented, and the previous composition is lost entirely.

So the case "the feature stopped reading as a fillet OR the feature did not survive" is declared a refusal BEFORE returning success. This is not a weakening of the expectation (the volume is still checked against analytics) and not a substitution of the outcome: the mutation already happened, so the refusal carries partial_effects=true - the client must learn the model changed.

The parent volume is taken as the volume BEFORE the edit plus what the edit removed: if the feature was erased, the geometry returns exactly to "before", not to "before minus the fillet". Hence the criterion is "after the edit the feature does not read as a fillet", not volume arithmetic: that would depend on the number of corners and repeat the fitting error.

A WRITE WITHOUT EFFECT IS ALSO A REFUSAL, NOT A "SUCCESS AT A LOWER LEVEL". MEASURED 18.09.2026 (FL25, an L-shaped plate 100×80 with a 40×30 cut-out). A set [arc of a filleted corner + vertical edge of a FREE corner] was presented to the feature - both parts body edges. The write passed, the rebuild passed, the answer returned err=None and level=call_returned, edges_read_back=1 against 2 presented, and the volume stayed on ONE corner (67980.68583470576). A client reading status and err would take this for a completed extension - exactly the defect row FL25 exists for.

The earlier revision below caught only feature ERASURE (collapse). Between "the feature was erased" and "the set was written" there is a third outcome - "nothing happened" - and it must be a refusal for the same reason: the edit was requested precisely because it changes something. An answer in which the edges_read_back=false check fired cannot be called a success.

The criterion is the RE-READ COMPOSITION, not the volume: the volume depends on the number and kind of corners (fillet of a concave corner ADDS material), and arithmetic on it would repeat the fitting error. partial_effects distinguishes "the model changed into something other than requested" from "the model was untouched": it compares the volume with the volume BEFORE the edit, not with the client's expectation.

## <a id="chamfer-route"></a>Фаска: маршрут и измерения (проба F, 12.09.2026)

**Что измерено** (проба F, `docs/acceptance/api7/chamfer.md`), а не взято из имён методов:
- F.2 - маршрут API5 работает: `NewEntity(o3d_chamfer=33)` →
  `ksChamferDefinition.SetChamferParam(transfer, d1, d2)` → `array()` как `ksEntityCollection` →
  `Add(ребро)` → `Create()` → `RebuildDocument()`. Четыре вертикальных ребра пластины 100×80×10 с
  катетами 2×2 сняли ровно 20·d₁·d₂ = 80 мм³;
- F.3/F.5 - правка катетов применяется на месте и до, и после save→close→reopen, значение
  перечитывается (`ok=True transfer=False d1=3 d2=3`);
- F.4/F.11 - `transfer` (он же `IChamfer.Direction`) меняет, какой катет ложится на какую грань;
  объём этого не различает, различают площади боковых граней;
- F.8 - фаска API5 видна из API7 как `IChamfer`, параметры читаются типизированно, но имя в API7
  читается другое («f-ch2» → «Фаска:1»), поэтому признак опознаётся по объекту реестра и типу, а не
  по имени.

**Что решено.** Правка параметров фаски - НЕ то же самое, что перепривязка опорного эскиза
выдавливания (Q-EDIT-SKETCH, `edit = blocked_api`): там отказ измерен на маршруте смены профиля, а
здесь измерена и работает смена числа. И наоборот: правка угла существующего признака этой пробой НЕ
измерена и потому отказана явно, а не «по наличию свойства».

## <a id="chamfer-method-substitution"></a>Фаска «расстояние и угол» (F.9/F.10)

**Что измерено.** Способом «расстояние и угол» фаска строится только через
`IChamfer.Angle = ksChamferSideAngle`, причём угол - в ГРАДУСАХ: 30 при катете 2 снял
46.188021535141 мм³, что есть 20·d·(d·tg 30°). Радианная гипотеза дала бы отрицательное число и была
отвергнута измерением.

**Что решено.** `SetChamferParam` умеет писать только способ «два катета» - второй катет производен
от угла, поэтому API5-маршрут записи теряет способ построения; для «расстояния и угла» используется
API7-интерфейс `IChamfer`.

**Дословно из кода (verbatim, EN).** A "distance and angle" chamfer lives as ksChamferSideAngle with a DERIVED second leg (d₂ = d₁·tg α). The API5 write route (SetChamferParam) only knows ksChamferTwoSides and does NOT preserve the build method: MEASURED on a 100×80×10 plate, d=2, α=30°, editing distance1_mm=3 without angle_deg changed the method, turned 30° into 45° and gave V=79820 instead of 79896.07695154587. That is a silent wrong result, so the write is refused BEFORE the mutation, naming "delete and recreate" instead. The method is read from API7 (API5 has none at all): on an ambiguous match ReadChamferAngle returns null and the write is NOT refused - "method not read" is not "method is angular".

## <a id="hole-route"></a>Отверстие: маршрут и измерения (проба M, 16.09.2026)

**Что измерено** (проба M, `docs/acceptance/api7/hole-modes.md`):
- M.2 - цековка: пилот Ø10 насквозь, выточка Ø18 глубиной 4. Снято 703.7167544041131 мм³ СВЕРХ
  сквозного отверстия, что есть π/4·(18²−10²)·4 = 703.7167544041137 - кольцо, а не второй полный
  цилиндр. Первый набросок формулы складывал пилот с целым цилиндром Ø18 и тем самым считал пилот
  дважды;
- M.3 - зенковка: правило `π·h/3·(rM² + rP·rM − 2·rP²)` прочитано с таблицы из 11 строк (3 угла ×
  3 входные глубины × 6 диаметров). `CountersinkDepth` ПРОИЗВОДНА: запись 2, 4 и 6 не меняет ничего,
  объект возвращает `(rM − rP)/tan(угол/2)`. Первая редакция называла закон `4/tan(угол/2)` -
  константа была подогнана под единственную строку таблицы, где `rM − rP = 4`; проба N.2 от
  17.09.2026 развела устье при неизменных пилоте и угле (Ø14/16/18/20/24 → h = 2/3/4/5/7) и тем
  самым показала, что «4» - разность радиусов той строки, а не постоянная;
- M.4 - глухое с плоским дном: снято 471.238898038471 против аналитических π·5²·6 =
  471.238898038469. Члена `ksDTBlind` в вендорском перечислении нет вовсе - глухое выражается
  `ksDTValue`.

**Почему маршрут API7, а не API5.** Отверстие в API5 есть (`NewEntity(o3d_hole=52)`), но параметров
режима в его определении нет физически: проба M трижды отвергла попытку записать режимные числа в сам
`IHole3D`, пока не выяснилось, что они живут на `HoleParameters`, приведённом к интерфейсу СВОЕГО
режима. Это структурная причина: «цековка» и «зенковка» отличаются не значением перечисления, а
интерфейсом параметров.

**Дословно из кода (verbatim, EN).** Basis - probe M of 16.09.2026 (`docs/acceptance/api7/hole-modes.md`), not method names.

TEST: M.2 - counterbore: a Ø10 pilot through, a Ø18 recess 4 deep. Removed 703.7167544041131 mm³ OVER the through hole, which is π/4·(18²−10²)·4 = 703.7167544041137 - a ring, not a second full cylinder. A first draft of the formula added the pilot to a full Ø18 cylinder and thereby counted the pilot twice.

TEST: M.3 - countersink: the rule `π·h/3·(rM² + rP·rM − 2·rP²)` was read from an 11-row table (3 angles × 3 entry depths × 6 diameters), and acceptance refuses to pass until the WHOLE table agrees. Key observation - `CountersinkDepth` is DERIVED: writing 2, 4 and 6 changes nothing, the object returns `(rM − rP)/tan(angle/2)`, and one must judge by the returned number. Probe N.2 of 17.09.2026 separated the mouth with the pilot and angle unchanged (Ø14/16/18/20/24 → h = 2/3/4/5/7), showing "4" was the radius difference of that row, not a constant.

TEST: M.4 - blind with a flat bottom: removed 471.238898038471 vs the analytic π·5²·6 = 471.238898038469. The member `ksDTBlind` does not exist in the vendor enum at all - blind is expressed by `ksDTValue`.

TEST: M.5 - position away from the origin: of five routes exactly one shifted it, `Point3DParamSurface` + `OffsetType=ksOffsetByCoords` + `Offset1`/`Offset2`. A Ø10 hole landed exactly at (25, 15). `AssociationVertex` and `DirectionObject` gave DISP_E_TYPEMISMATCH, a sketch with an offset circle did not reach API7, `DepthVertex` and `DepthFace` read as null, `Axis` as False.

ROUTE - API7, not API5: a hole exists in API5 (`NewEntity(o3d_hole=52)`), but its definition physically has no mode parameters - probe M three times rejected writing mode numbers into `IHole3D` itself until it turned out they live on `HoleParameters` cast to the interface of ITS OWN mode. This is a structural cause, not convenience: "counterbore" and "countersink" differ not by an enum value but by the parameter interface.

INVARIANT: volume is read only on the MAIN body - `ReadVolume`, as for fillet and chamfer. The delta expectation is set by the caller; without it only the parameter read-back is confirmed, and the result is honestly marked unproven geometry rather than presented as confirmed.

## <a id="hole-offset-common"></a>Отверстие вне начала координат (M.5)

**Что измерено.** Из пяти маршрутов сдвинуло ровно один: `Point3DParamSurface` +
`OffsetType=ksOffsetByCoords` + `Offset1`/`Offset2`. Отверстие Ø10 встало точно в (25, 15).
`AssociationVertex` и `DirectionObject` дали `DISP_E_TYPEMISMATCH`, эскиз со смещённой окружностью до
API7 не доехал, `DepthVertex` и `DepthFace` читаются как null, `Axis` как False.

## <a id="hole-tree-type"></a>Признак отверстия - 583, а не 52 (проба N.1, 17.09.2026)

**Что было.** Первая версия искала `52` - `o3d_holeOperation`, то есть номер, под которым признак
СОЗДАЁТСЯ через `NewEntity(52)`.

**Что измерено.** Проба N.1 от 17.09.2026 напечатала обе коллекции дерева до и после создания:
признак лежит под `583` (`o3d_Hole3D`).

**Что решено.** Поиск идёт по `KompasObjectTypes.Hole3D` (583), а не по `HoleOperation` (52). Это
исправление измеренного дефекта, а не переименование.

## <a id="hole-edit-route"></a>Правка отверстия: допуск и правила «поле ↔ режим»

**Что измерено.** Допуск сверки записанного числа с перечитанным - `1e-6`, тот же, которым
сверяется записанное с перечитанным при СОЗДАНИИ (`HoleParametersMatch`), и он не «на глаз»: зонд
`scratch/_hole_edit_probe.py` прочитал записанные 10, 12, 20, 24, 5, 4 и 90 БЕЗ расхождения вовсе,
а производная глубина зенковки вернулась как `7.000000000000001` - собственный шум ядра лежит далеко
за пределами этого допуска и не маскирует «не применилось».

**Что решено.** Правила «поле ↔ режим» отклоняются ДО COM: режимные числа разных режимов живут в
разных интерфейсах, и «применили, что смогли, остальное проигнорировали» было бы молча неверной
геометрией. Цена ошибки здесь несимметрична: лишний отказ виден сразу, а принятое и проигнорированное
число доживает до приёмки, выглядя как выполненная операция.

**Дословно из кода (verbatim, EN).** The feature is taken by the DOCUMENTED member `IHoles3D.Hole3D[index]` - the same route `kompas_get_feature` reads - the members of ITS OWN mode are written, `IModelObject.Update()` applied, then the rebuild. The volume changes exactly by the analytic value in all three modes, and controls (b) and (c) show that the change is caused by `Update()` itself: without it the volume does not move, and the parameter interface of a foreign mode is UNREACHABLE on the object.

INVARIANT: the feature address is the same as for the read and is NOT guessed - the "tree feature ↔ `Holes3D` entry" correspondence is proven by the hole being unique in the document: at `count != 1` the correspondence is unproven and the call is refused `CAPABILITY_UNAVAILABLE` before COM. Picking an address by a body list or tree order is forbidden by lesson F-11: the address is ensured by the setup, not by a guess.

LIMIT: the mode is NOT changed by the edit - the existing feature's mode is read from the model (`IHole3D.HoleType`) and frames it: foreign-mode fields are refused by name before COM, and its own members are written. Mode change (`blind_flat` → `through_counterbore` and back) was not measured and is not performed here - "accepted and built differently" is afterwards indistinguishable from "applied".

INVARIANT: the countersink depth is not asserted - at `ksCTDiameterAngle` it is derived (M.3/N.2), so the `countersink_depth_derived` check publishes the READ number and states plainly that the written one is not checked.

## <a id="loft-route"></a>Элемент по сечениям: почему API7 (шаги B5.4/B5.9)

**Почему API7.** Обязательная строка `SM-05.base.mode_couplings` требует цепочек соответствия
сечений, а в API5 их нет вовсе: ни `ksBaseLoftDefinition`, ни `ksBossLoftDefinition` не объявляют ни
`AddCoupling`, ни `Coupling`. В API7 они документированы - `iloft_propers.html` перечисляет
`Coupling` и `CouplingsCount`, `iloft_addcoupling.html` описывает `AddCoupling()` → `ICoupling`.
Измерено (шаг B5.9): `AddCoupling()` вернул `KompasAPI7.CouplingClass`, `CouplingsCount = 1`. Поэтому
семейство ведётся одним маршрутом, на котором выразимы ВСЕ его обязательные строки.

**Фабрика документирована для приклеенного типа.** `ilofts_add.html`: «Допустимыми значениями
`LoftType` являются `o3d_bossLoft`, `o3d_cutLoft` для коллекции операций `IModelContainer::Lofts`»;
«после получения нового интерфейса нужно задать параметры операции и вызвать метод
`IModelObject::Update`». Сечения задаются свойством `ILoft.Sketchs` типа `VARIANT` - «массив
`SAFEARRAY` объектов `LPDISPATCH`» (`iloft_sketchs.html`). Измерено: присваивание массива дало чтение
`System.Object[]` из 2 элементов, `Update() = True`, объём `28000` - тот же эталон, что у
API5-маршрута `NewEntity(30)` (шаг B5.4).

**Что здесь НЕ утверждается.** Порядок сечений объёмом не доказывается: концентрические параллельные
сечения дают `28000` в любом порядке, поэтому «порядок соблюдён» требует различающей постановки и
здесь не выдаётся за проверенное. Параллельность плоскостей сечений - обязанность проверяющей стороны
(§6.3 п. 7 наряда); в этой редакции она НЕ проверяется и названа открытым аспектом. Содержимое
цепочек соответствия не задаётся: измерено существование цепочки, а не её настройка.

## <a id="feature-reference-points-at-the-tree"></a>Ссылка на признак указывает на элемент дерева (27.10.2026)

**Что наблюдал клиент (MCP-01).** `kompas_loft` вернул ссылку, и сразу следующий `kompas_get_feature` с
ровно этой ссылкой ответил `STALE_REFERENCE` с текстом «указывает на `LoftClass` вместо признака».
Ревизия ссылки была на единицу меньше ревизии результата — на трёх операциях подряд.

**Причина — две ошибки в одном месте.** Ссылка регистрировалась на объект API7 (`ILoft`), а
`kompas_get_feature` разрешает ссылку в `ksEntity` (или `ksFeature`), потому что читает определение
признака из дерева API5; нагрузка «объект API7» обратно в признак не разрешается. Вторая ошибка —
порядок: `Register` стоял ДО `BumpRevision`, поэтому `ReferenceDto` публиковал ревизию до мутации,
хотя запись реестра перештамповывалась подъёмом.

**Правило.** Ссылка на признак указывает на элемент дерева (`EntityCollection(110)`) с именем и типом
созданного признака и регистрируется ПОСЛЕ поднятия ревизии. Имя обязано быть единственным: два
элемента с одним именем не разрешаются угадыванием — ссылка не выдаётся, признак остаётся в
документе. Тип берётся измеренный: у элемента по сечениям дерево показывает 31 (то же число, что у
фабрики `o3d_bossLoft`), у уклона — 42.

**Где ещё.** Тем же маршрутом шли `kompas_sweep` (нагрузка верная, порядок — нет) и массивы (нагрузка
— `IFeaturePattern`). Номер типа массива в дереве не измерен, поэтому поиск идёт по одному имени с
проверкой единственности, а при неудаче остаётся прежняя нагрузка — это названо `LIMIT` в коде:
ссылка на массив, полученная созданием, инструментами признаков не разрешается до измерения номера.

## <a id="pattern-route"></a>Массивы: маршрут и что считается доказательством

**Маршрут один и он опубликован.** `IModelContainer.FeaturePatterns.Add(ksObj3dTypeEnum)` →
`QI(ILinearPattern | ICircularPattern | IMirrorPattern)` → запись параметров → `Update()` →
`Rebuild`. Соответствие «тип → интерфейс» взято со страницы справки SDK `copytype.html`, а не
выведено по аналогии с вращением.

**Ось строится в ТОЙ ЖЕ детали по двум точкам модели.** Массивы принимают `IModelObject`, а не
ссылку, и ссылка из чужого документа сюда не протаскивается. Маршрут построения оси -
`IAuxiliaryGeomContainer.Axes3D.Add(o3d_axis2Points)` - уже измерен вращением (SM-03) и здесь
переиспользуется как ИЗМЕРЕННЫЙ, а не как предположенный.

**Что считается доказательством.** Возврат `Update() = true` - это «принято», а не «применено».
Поэтому после перестроения модель ЧИТАЕТСЯ обратно: параметры признака, число экземпляров
(`GetExemplarsCounts`), объём документа, число тел и - для массивов отверстий - ПОИМЁННЫЙ набор
цилиндрических граней с координатами их осей. Последнее и есть проверка «по каждому экземпляру»:
объём не отличает четыре отверстия от трёх плюс одно наложенное.

**Соотнесение направлений кругового массива взято со страницы справки.** `icircularpattern_props.html`
называет `Count1`/`Step1` РАДИАЛЬНЫМИ, а `Count2`/`Step2` - КОЛЬЦЕВЫМИ, причём `Step2` подписан как
«Угловой шаг (градусы)». Это закрывает OQ-B-02 и опровергает ожидание, записанное в наряде (§6.3,
§8), где кольцевым считалось первое направление. Под сомнение поставлено ОЖИДАНИЕ, а не измерение.

## <a id="pattern-edit"></a>Правка массива: отдельный файл и признак без номера

**Почему отдельный файл, а не ветка внутри `UpdateFeature`.** Ветка там выбирается по
`entity.type` - измеренному номеру признака в дереве. Для массива этот номер в сеансе B4 не
измерялся, и выдумывать его нельзя: ошибка здесь означала бы, что правка «не находит» признак ровно
так же, как это было у отверстия (искали по 52, а признак лежит под 583). Поэтому признак массива
опознаётся НЕ по номеру, а тем же прибором, что и чтение: сопоставлением с элементом
`IModelContainer.FeaturePatterns` по имени оболочки дерева и штампу обновления.

**Что считается доказательством.** `Update() = true` - «принято», а не «применено». Поэтому после
перестроения признак ЧИТАЕТСЯ ОБРАТНО, и каждому запрошенному члену соответствует отдельная проверка
`read_back_<член>`, сверяющая записанное число с тем, что модель отдаёт.

**Смена опоры не выполняется.** `Axis1/Axis2`, `Axis` и `Plane` принимают `IModelObject`, а не ссылку
сервера; ни один прогон B4 смену опоры существующего массива не измерял. Вызов, где такая смена
подразумевалась бы, отвергается до мутации, а не выполняется частично.

**Живой объект массива не кэшируется между вызовами.** Адрес COM-объекта не переживает перестроения,
и сохранённый объект правил бы уже не тот признак.

**Дословно из кода (verbatim, EN).** WHY A SEPARATE FILE, not a branch inside `UpdateFeature`: that branch is chosen by `entity.type` - the measured feature number in the tree. For a pattern this number was not measured in session B4 and must not be invented: an error here would mean the edit "does not find" the feature exactly as happened with the hole (searched by 52, the feature lies under 583). The pattern feature is therefore identified NOT by number but by the same instrument as the read (`Api5Session.PatternRead`): matching against an `IModelContainer.FeaturePatterns` element by the tree-wrapper name and update stamp.

INVARIANT: `Update()=true` is "accepted", not "applied" - after the rebuild the feature is READ BACK (`Api7Pattern.ReadPattern`), each requested member gets its own `read_back_<member>` check, and document volume and body count confirm application geometrically if the caller gave an analytic expectation.

LIMIT: support change is not performed - `Axis1/Axis2`, `Axis`, `Plane` take an `IModelObject`, not a server reference, and no B4 run measured a support change of an existing pattern; a call implying one is refused before the mutation.

## <a id="mirror-all-bodies"></a>Зеркальный массив: «зеркально отразить все»

**Числа типов опубликованы, а не подобраны.** `copytype.html`: `o3d_mirrorOperation=48` -
«зеркальный массив» (`IMirrorPattern`), `o3d_mirrorAllOperation=49` - «зеркально отразить все» (тот
же `IMirrorPattern`, дополнительно `IChooseBodies7`).

**Область действия `SaveInitialObjects` ограничена справкой, и это измерено.**
`imirrorpattern_saveinitialobjects.html` говорит прямо: «Свойство работает ТОЛЬКО для
`o3d_mirrorAllOperation`» и «у других операций зеркального копирования возможность скрыть экземпляры
отсутствует». Измерено прогоном на обеих операциях: у `o3d_mirrorAllOperation` (режим
`AllBodies`) запись `false` читается обратно как `false` и тела действительно заменяются отражёнными
(2 → 2 тела по 4 000), а у `o3d_mirrorOperation` (режим `SelectedOperations`) запись `false` читается
обратно как `true` и геометрия не меняется вовсе. Требовать различия половин на операции 48 значило
бы требовать того, что справка у неё отрицает; параметр принимается, а его непринятие называется
заметкой маршрута, а не выдаётся за сработавшее свойство.

## <a id="shell-empty-faces"></a>Оболочка: пустой список граней отвергается

**Что измерено.** Ожидание «пустой список даёт замкнутую оболочку `36224`» не подтвердилось ни на
одном из двух API: API5 (шаг B5.6) дал `80000`, API7 (шаг B5.10, четыре постановки) -
`79999.99999999999` при 6 гранях, ровно как у исходного короба, тогда как открытая оболочка даёт
`21632` при 11 гранях. То есть `Create()/Update()` возвращают `true` («принято»), а тело не меняется
(«не применено»).

**Что решено.** Выдавать такой исход за построенную оболочку запрещено, поэтому вызов с пустым
списком граней именованно отвергается ДО COM - это измеренный отказ, а не запрет по вкусу.

## <a id="sweep-route"></a>Кинематический элемент: маршрут (шаги B5.1/B5.2/B5.7/B5.8)

**Маршрут - документированный API5, и это проверено по справке.** `ksbaseevolutiondefinition.html`
(«Основание — кинематический элемент (Интерфейсы ksBaseEvolutionDefinition, IBaseEvolutionDefinition)»)
описывает интерфейс, который «можно получить, используя метод интерфейса элемента модели
`ksEntity::GetDefinition`», и перечисляет ровно те члены, что здесь используются: `sketchShiftType`,
`SetSketch`, `PathPartArray`, `GetPathLength(bitVector)`. Тип объекта - `o3d_baseEvolution = 45`
(`obj3dtype.html`). При этом `ievolutions_add.html` перечисляет допустимыми значениями
`IEvolutions::Add` только `o3d_bossEvolution` (46) и `o3d_cutEvolution` (47) - базового типа 45 в
списке нет. Измерено 20.09.2026 (шаг B5.7): `IEvolutions.Add(45)` возвращает
`KompasAPI7.EvolutionClass`, то есть объект ВЫДАЁТСЯ, - но валидность тела по этому пути не
измерялась, и «выдан объект» не то же самое, что «документированный маршрут». Поэтому создание идёт
`ksPart.NewEntity(45)` + `ksBaseEvolutionDefinition`, а не через фабрику API7.

**Справка объявляет этот интерфейс устаревшим - и это записано, а не спрятано.** «Данный интерфейс
устарел. Рекомендуется использовать вместо него интерфейс ksBossLoftDefinition» (в тексте страницы
именно так, хотя для кинематического элемента естественен `ksBossEvolutionDefinition` - расхождение
внутри самой справки). Приклеенный маршрут `NewEntity(46)` измерен отдельно (шаг B5.8) и строит ТО ЖЕ
тело: `31415.92653589775` против `31415.926535897932` на эталоне «окружность Ø20 по отрезку 100».
Обязательные строки этапа описаны как базовые, поэтому используется тип 45.

**Ссылка на признак - элемент дерева, а не заводской объект (26.12.2026).** Измерено: объект
`NewEntity(o3d_baseEvolution=45)` и элемент дерева `type=46` - разные COM-объекты, как и у
базового выдавливания (24 против 25). Поэтому `kompas_sweep` запоминает тождества элементов типа
46 до `Create()`, находит новый элемент через `TreeFeatureIdentities` + `FindNewTreeFeature` и
регистрирует его; отказ по-прежнему называет признак. По имени и номеру элемент не ищется.
Строка приёмки `R40.13.sweep` подтверждает равенство ссылки построения и
`kompas_list_features` на v24 и v25; до правки они различались. Подробности -
`docs/decisions/adapter-sketch.md#feature-reference-identity`.

**Режимы движения сечения документированы и совпали с измерением.**
`ksbaseevolutiondefinition_sketchshifttype.html`: 0 - «образующая переносится параллельно самой
себе», 1 - «сохраняет исходный угол с направляющей», 2 - «плоскость образующей выставляется и
сохраняется ортогональной направляющей». Измерено (шаг B5.2): на дуге R50/90° ортогональный режим дал
`S × L = 24674.011002723397`, параллельный отличается на `8966.04773477437` мм³.

**Траектория присоединяется к `ksEntityCollection`, и это измерено.** Шаг B5.1: `PathPartArray()`
возвращает `System.__ComObject`, который успешно приводится к `ksEntityCollection`, и `Add(эскиз)`
возвращает `True`. Рефлексия по `__ComObject` членов не даёт и как способ разведки непригодна.

## <a id="sweep-first-body"></a>Кинематический элемент: объём на первом теле

**Что измерено 20.09.2026.** На ПЕРВОМ теле объём до операции не читается вовсе - `ReadVolume()`
отдаёт `null`, потому что главного тела ещё нет. Это не ноль и не «не выросло»: величины до операции
не существует. Прежняя редакция (`volumeBefore is double before`) объявляла на этом ложный отказ
«не прочитано → 31415.9265358978 мм³» на КАЖДОЙ операции, создающей первое тело.

**Что решено.** Состояния различаются тем, ЧТО ИЗМЕРЕНО: тел 0 - материала до операции не было по
определению модели, и «вырос» означает «стало больше нуля»; тел больше нуля, а объём не прочитан -
величина НЕ ПРОЧИТАНА, и проверка называется непрочитанной, а не ложной. Признак «материал добавлен»
отделён от численного совпадения: кинематическая операция базового типа обязана УВЕЛИЧИТЬ объём, и
это проверяется без аналитического ожидания.

**Дефект прибора, названный отдельно.** Длина траектории читается ПОСЛЕ построения: первый прогон
пробы читал её до `Create()` и получал 0 - это был дефект прибора, а не факт о продукте (шаг B5.3).

## <a id="mint-input-references"></a>Порождение ссылок на собственные входы признака (05.10.2026)

**Дословно из кода (verbatim, EN).** Why here and not in the edge-set edit. A feature's own input is not a body edge: it has no `edge:` registry string and cannot have one, because the registry issues those to BODY edges. `IModelObject.Reference` numbers are not substituted into the edit contract by type. So the SERVER must mint the input string, and it does so at the only place where the input numbers become visible outside - when the feature is read. Same principle as `edge:` references: the client does not invent identifiers, it substitutes issued ones.

INVARIANT: the minting is bound to the document REVISION (not to the feature state), like other references: after a mutation, references of the previous revision are cut off by `Require`, and the client must re-read the context. Otherwise an edit could be presented against a stale composition.

References are not issued when: the API7 bridge is not built, several fillets share the radius (inputs not read - `null`), or there are no inputs at all (empty list). The reference order matches `BaseObjectReferences`, because both come from one walk of `BaseObjects`.

## <a id="fillet-identify-by-inputs"></a>Опознание скругления по собственным входам, радиус - запасной ключ (05.10.2026)

**Дословно из кода (verbatim, EN).** The acceptance addressing experiment (two R3, "change the selected one, keep the second") is built on exactly such a model. Identification by radius returned `null` there - the feature stayed without API7 parameters and without `base_object_input_refs`: the client got no reference to either of the two features and could address neither. That is a denial of a supported scenario, so the key source is the feature's OWN INPUTS - the same composition measure the write route uses (`FindIndexByInputReferences`). The radius remains a FALLBACK and is used exactly when the composition could not be read (MEASURED: on an existing fillet the API5 definition does not return its inputs). Then, and only then, the old rule applies: an unambiguous radius match or `null`.

## <a id="feature-edit-basis"></a>Основание правки признака - измерения P2.3 (05.10.2026)

**Дословно из кода (verbatim, EN).** The entity handed back by `NewEntity(24)` reports 24 while the same committed feature read out of the tree reports 25, so a type number captured at creation is not an identity.

The three extrusion definitions share no common interface for these getters, and `GetThinParam` is declared `out` on base/cut but `ref` on boss, so the families are branched explicitly instead of being unified by reflection.

## <a id="rotated-edit"></a>Правка угла вращения (05.10.2026)

**Дословно из кода (verbatim, EN).** With bounds `z[−20,20] → z[−0,20] → z[−20,20]` - a geometric change, not merely a written number. The order "write angle → `Update()` → rebuild" is part of the contract, as on creation: without `Update()` the setter returns success while the model stays as it was. ONLY the angle is written (and the direction, if given). The profile and axis of an existing rotation are not changed by this call: those routes were not measured on a rotation, and accepting `sketch_ref` would promise a re-binding that does not exist.

## <a id="rotated-find-entity"></a>Поиск признака вращения в дереве (05.10.2026)

**Дословно из кода (verbatim, EN).** The cut is visible as 29, the same number it was created with by the factory. So all three kinds (27/28/29) are checked, not one number: the client chooses the operation kind, and searching only for `cut` would miss `base`.

Selection runs not by name and not by index but by the entity having a profile and an axis (`IRotated` answers the cast). A name here is not an identifier - measured on a chamfer (F.8: `f-ch2` was replaced by the localised feature name) - and the "last element" index without such a check would point at anything if the operation failed. The absence of a meaningful candidate yields `null`, and the caller gets `feature_ref_withheld` instead of a reference an edit would not have worked through anyway.

## <a id="rotated-identify-entity"></a>Опознание признака вращения - по номеру, QI запасной (05.10.2026)

**Дословно из кода (verbatim, EN).** The first revision relied on QI alone and thus silently lost the feature: the branch name ("by QI") was passed off as the recognition result. The type number is the route for a FEATURE FROM THE TREE, not an identifier: it changes between creation time and the tree (for an extrusion 24 → 25, MEASURED P2.3), so recognition must use the SET of numbers of the three rotation kinds, not a single number remembered at creation.

The question "does a `ksEntity` from the tree answer to QI(IRotated)" was tested on 18.09.2026 in three ways: an `is` cast, a runtime-type cast to the interface, and a direct call of the `Angle` member with interception - all three REFUSED on a feature that demonstrably reads from the model (angle 360, type 29, live UpdateStamp). So the QI branch is kept here as a fallback for a payload from the reference registry, but the RELIANCE is on the tree number: otherwise recognition would fall back to a means the tree object does not answer.

## <a id="create-false-snapshot"></a>Отказ `Entity.Create()`: код ошибки, состояние и ревизия (наряды ENTITY_CREATE_FALSE и ENTITY_CREATE_FALSE_FOLLOWUP)

**Зачем.** Клиент (OBS-019) получил `GEOMETRY_FAILED: Entity.Create=false` на вырезе cut/blind/positive
по явному телу, тогда как through/symmetric тем же профилем у него прошли. В первом полном прогоне
доводки 09.10.2026 тем же сообщением упали строки F08.05/06/07 (каскад 30 FAIL), повторные прогоны и
`--f08-only` прошли. Отказ единичный и по требованию не воспроизводится — поэтому снимок пишется В
МОМЕНТ отказа, а не разбирается потом по уцелевшим журналам.

**Прежний вывод «документированного маршрута причины НЕТ» — ОШИБОЧЕН, и вот почему.** Он опирался на
поиск ТОЛЬКО по установленной справке пользователя (`D:\Programs\KOMPAS-3Dv24\Help\KOMPAS_ru-RU.zip`,
11 088 страниц). Справочник SDK лежит не там: `docs/API_COMPLIANCE.md` (строка 5) называет его адресом
<https://help.ascon.ru/KOMPAS_SDK/24/ru-RU/>, и в нём маршрут ЕСТЬ. Искали не там — это и есть причина
ошибки, а не отсутствие маршрута.

**Маршрут причины, дословно из справки SDK v24.**

- `KompasObject::ksReturnResult` (<https://help.ascon.ru/KOMPAS_SDK/24/ru-RU/kompasobject_ksreturnresult.html>),
  раздел «API интерфейсов. Версия 5» → «KompasObject — Интерфейс API КОМПАС» → методы. Синтаксис
  Automation: `long ksReturnResult();`. Возвращаемое значение: «Код ошибки в зависимости от типа
  документа: графического или документа-модели при выполнении библиотечной программы». Примечания:
  «Ошибка с номером >0 не является фатальной. Отрицательный номер ошибки приводит к завершению
  программы»; текст ошибки — `KompasObject::ksStrResult`; сброс нефатальной ошибки —
  `KompasObject::ksResultNULL`.
- `KompasObject::ksStrResult` (<https://help.ascon.ru/KOMPAS_SDK/24/ru-RU/kompasobject_ksstrresult.html>),
  «Получить строку сообщения, соответствующую результату работы библиотеки (с кодом ошибки)»,
  синтаксис Automation `BSTR ksStrResult();`; примечание: «Функция сбрасывает флаг ошибки в случае,
  если эта ошибка не является фатальной».
- `KompasObject::ksResultNULL` (<https://help.ascon.ru/KOMPAS_SDK/24/ru-RU/kompasobject_ksresultnull.html>),
  «Обнулить результат работы библиотеки, если ошибка не фатальная», синтаксис Automation
  `long ksResultNULL();`, возвращает 1, если ошибка была обнулена.
- Таблица кодов документа-модели: `ErrorType3d`
  (<https://help.ascon.ru/KOMPAS_SDK/24/ru-RU/errortype3d.html>) — «Фатальные ошибки — работа
  прекращается»: `et3dNo3dDocument` = −7, `et3dAbort` = −1; «Нефатальные ошибки — выполнение
  продолжается»: 123…627 (например `et3dError126` = 126 «Контур не разбивает ни одну из граней или
  совпадает с кромкой грани», `et3dError130` = 130 «Ошибочная топология»).

**Относится ли это к Automation API5, а не только к «библиотечной программе»?** Да, по самой странице:
раздел — «API интерфейсов. Версия 5», интерфейс — `KompasObject`, синтаксис указан как «Синтаксис
Automation», а «Аналог данного метода при использовании API экспортных функций — `ReturnResult`»
отделён отдельно. Формулировка «при выполнении библиотечной программы» описывает контекст (внешняя
программа, ведущая КОМПАС через API5), а не исключает Automation: страница прямо даёт Automation-синтаксис.
Ветвь остановки §5 наряда (справка исключает Automation) НЕ наступила.

**Что теперь делается** (`Api5Session.ClearKompasResult` / `ReadKompasResult`):
перед `feature.Create()` вызывается `ksResultNULL()` (сброс чужой нефатальной ошибки — иначе код
предыдущего вызова был бы прочитан как причина этого), после `Create() = false` читаются
`ksReturnResult()` и `ksStrResult()`. Код и текст идут в снимок (`kompas_result_code`,
`kompas_result_text`) и в текст отказа. INVARIANT: нулевой код — это ФАКТ «КОМПАС кода ошибки не
вернул», он так и назван, и выдумывать причину вместо него запрещено; «ПРИЧИНА НЕ УСТАНОВЛЕНА» в
сообщении клиенту остаётся ТОЛЬКО когда кода нет (нулевой или непрочитанный), а при ненулевом коде
называются код и его текст.

**Измерено на живом отказе (`EC9.07`/`EC9.08`/`EC9.15`).** Детерминированный отказ (профиль-отрезок)
дал `kompas_result_code = 54`, `kompas_result_text = «Невозможно выполнить операцию»`; снимок — 17
ключей из 17, ни одного пустого. Сообщение клиенту несёт код и текст, «ПРИЧИНА НЕ УСТАНОВЛЕНА» при
этом не пишется — и это проверяется строкой (`без_отговорки`), а не только декларируется.
**Названное расхождение:** пара (54, «Невозможно выполнить операцию») НЕ соответствует ни одной из
двух документированных таблиц — в таблице документа-модели (`errortype3d.html`, коды −7, −1, 123…627)
числа 54 нет вовсе, а в таблице графического документа (`errorcodes.html`) `etError54` означает
«Режим работы документа задан неверно». Код и текст ЧИТАЮТСЯ и НАЗЫВАЮТСЯ, но их ДЕКОДИРОВАНИЕ по
документированным таблицам НЕ подтверждено; страница `ksreturnresult` сама предупреждает, что коды
двух документов «частично совпадают, поэтому их нужно обрабатывать в зависимости от выполняемых
операций». Документированный способ выбрать таблицу — `IKompasError.IsError3D` (отдельный наряд).

**Код 54 НЕ различает «плохой вход» и «нерегулярный отказ» — измерено (наряд NEST_CREATE_FALSE).**
Один и тот же код приходит и там, где вход заведомо негоден, и там, где он годен. Сторона «негоден»:
профиль, цепочка которого ВЕТВИТСЯ (три примитива в одной точке), и профиль с РАЗОМКНУТОЙ цепочкой —
оба дали `Create()=false`, `kompas_result_code = 54`. Сторона «годен»: кольцо R10/r5 (площадь
235.61944901923448 мм²) базовым выдавливанием в свежем документе — профиль замкнут, площадь посчитана
сервером и совпадает с аналитикой, эскиз прочитан, — и тот же код 54. При этом та же постановка
проходит и в соседних строках той же группы, и в одиннадцати других прогонах тех же бинарей. Вывод
для клиента и для диагностики: по коду 54 различить эти два случая НЕЛЬЗЯ; различает их только разбор
входа, который сервер делает сам и публикует (`profile_area_unavailable`, `profile_input_check`), и
снимок отказа. Декодирование самой пары (54, «Невозможно выполнить операцию») остаётся неподтверждённым
— см. абзац выше.

**Гипотеза «отказ приходит в окне сразу после закрытия второго экземпляра» — НЕ ПОДТВЕРЖДЕНА (наряд
NEST_SECOND_INSTANCE).** Наблюдение, из которого она выросла: перед отказами `NEST.01/02` в основном
приложении был поднят и закрыт ВТОРОЙ экземпляр КОМПАС (`IMG.23`), и через 1,3 с отказало
выдавливание. Проверено опытом, где выдавливания идут СРАЗУ после отключения второго экземпляра, без
пауз прибора: **378 попыток за 126 циклов, ноль отказов**, и контроль паузой ТОЙ ЖЕ длительности —
**60 попыток, ноль отказов**. Различие долей ровно нулевое. Задержка от `disconnect` до первого
выдавливания — 0,076…1,044 с (у наблюдённого случая 1,32 с), возраст сеанса в опыте дошёл до 582 с
(у наблюдённого случая 450 с), то есть окно НАКРЫТО, а не пропущено. Ноль при 378 попытках исключает
частоту ≥0,8 % на попытку (95 %). **Следствие для диагностики: по этому признаку отказ не объясняется.**
Что опыт НЕ исключает и называет прямо: частоту ниже 0,8 % в самом окне; «событие раз за сеанс» (это
свойство ПРОГОНОВ, а не попыток внутри прогона); рабочую ветвь «рабочий документ основного приложения
свежий против отработанного» и предшествующую нагрузку групп — обе опытом не проверялись.

**Отказ задевает РАЗНЫЕ группы, а не только NEST.** Полные прогоны того же дня дали `GEOMETRY_FAILED` на
законных операциях в `MANIA.09`, `EX43`, `B3.07`, `NEST.02/03`. Это тот же класс нерегулярных
`Entity.Create()=false` (код 54), что и в исходном наблюдении, поэтому «свойство группы NEST» им
объяснить нельзя. Причина по-прежнему НЕ УСТАНОВЛЕНА; связь кластеров с измеренным снижением машины
(см. ниже) не установлена и не опровергнута.

**Снимок отказа пойман и несёт 17 ключей из 17.** `NEST.02.create` в полном прогоне №2:
`kompas_result_code` 54, `operation_ordinal` 610, `session_seconds` 498,14, `create_false_count` 3,
площадь профиля 7685,84073464102 (совпадает с аналитикой до последней цифры), документ свежий, эскиз
прочитан. У `NEST.02` порядковый номер 610 и счётчик 3 — те же, что в упавшем прогоне прошлого наряда;
совпадение названо, а не объяснено.

**Отдельно измерено: отказ «занятый файл» может не дойти до клиента за бюджет синхронного ответа.**
Строка `CB9.7` держит файл открытым и ждёт `FILE_LOCKED`. Латентность этого отказа (журнал Хоста,
`kompas_open_document`) в один и тот же день: **368/379 мс** утром, **558 мс** в двух полных прогонах,
**15 012/7 246 мс** сразу после опыта со вторым экземпляром, **1108…1696 мс** через пять минут,
**15 002…15 005 мс** внутри полных прогонов. Задержку даёт запрос владельца файла через Restart Manager
(`Com/FileLockOwner.TryFind`) — он и есть почти вся латентность отказа. Когда Worker не укладывается в
`sync_budget_ms = 15000`, Хост отвечает `OperationStatus.Running` с предупреждением «повторите тот же
вызов с тем же `operation_id`» (`ToolInvoker.cs:530–548`), и `IsError` при этом `false`. **INVARIANT для
клиента: `status = running` — это НЕ успех; исход читается повтором того же вызова с тем же
`operation_id`.** Прибор такого повтора не делает, поэтому строка `CB9.7` падает на длинном ответе —
дефект ПРИБОРА, названный, а не превращённый в факт о продукте. Связь роста латентности с 126 запусками
второго экземпляра по времени совпадает, но НЕ УСТАНОВЛЕНА.

**Где ещё стоило бы это применить** (вне этого наряда, названо, а не сделано): все прочие точки
`Create()`/`Update()`/`RebuildDocument()`, отказ которых сейчас объясняется только отсутствием
геометрии — скругление, фаска, отверстие, оболочка, кинематический, по сечениям, массивы, булевы
операции. Снимок отказа внедрён только у выдавливания, и код ошибки — там же.

**Что читается вместо причины, когда её нет** (`FeatureCreateFailure.Snapshot`,
`Api5Session.ObserveRefusedCreate`): параметры, переданные в определение (`direction_type`,
`end_condition`, `depth_mm`, `draft_mm`, `target_body_ref`, плоскость эскиза в той же формулировке,
что несёт ответ `kompas_create_sketch`); состояние документа (`feature_count`, `body_count`); состояние
эскиза (`ISketch.ConstraintsState` тем же маршрутом, что `kompas_get_sketch_status`); профиль,
нарисованный этим сеансом (число примитивов и аналитическая площадь с причиной её отсутствия); код и
текст ошибки КОМПАС; возраст сеанса и порядковый номер выдавливания.

**INVARIANT.** Набор ключей ОДИН И ТОТ ЖЕ на каждом отказе; непрочитанное значение — строка с
причиной, а не `null` и не пропущенный ключ. Различие «не задано» (тело не выбиралось) и «не
прочитано» (маршрут не ответил) сохранено: это разные утверждения о разных вещах. Ключей 17.

**`ksFeature.objectError` и `IsValid()` документированы — вопрос закрыт.** Обе страницы есть в том же
справочнике SDK: `objectError` (<https://help.ascon.ru/KOMPAS_SDK/24/ru-RU/ksfeature_objecterror.html>) —
«Признак ошибки объекта», тип `long`, синтаксис Automation `objectError = object.objectError` (или
`object.GetObjectError()`), только чтение; `IsValid`
(<https://help.ascon.ru/KOMPAS_SDK/24/ru-RU/ksfeature_isvalid.html>) — «IsVIalid — Получить индикатор
доступности объекта», `BOOL IsValid();`, «Метод позволяет получить информацию о том, что элемент
дерева построения доступен для редактирования». Поэтому чтение `object_error`/`is_valid` в
`kompas_get_feature` из контракта НЕ удаляется: оно опирается на документированные страницы.

**Порядковый номер считает ВЫДАВЛИВАНИЯ, а не команды** (`_extrudeOrdinal`), а возраст сеанса — от
создания `Api5Session`, то есть от старта процесса Worker. Обе величины сравнимы только между
прогонами этого прибора, и это названо в самом ответе.

**Отказ упавшей мутации обязан нести ревизию.** Было: `kompas_extrude`, отказавший
`NO_GEOMETRY_CHANGE`, вернул `revision_after = null`, и следующий вызов с прежней ревизией получил
`REVISION_CONFLICT` («ожидалась 6, фактически 7»), потому что признак СОЗДАН и остался в дереве, а
модель изменилась. Прежняя запись называла это «клиент обязан перечитать контекст» — то есть
перекладывала работу на клиента, тогда как продукт знал ревизию и не сообщал её. Теперь: `TaggedAfter`
(единственная точка, через которую проходят мутации) кладёт `document.Revision` в `details.revision_after`
при отказе, а конверт читает ревизию из результата, затем из `details` ошибки
(`EnvelopeRevisions.After`). Правило: если отказ оставил изменения (`partial_effects = true`) — ответ
несёт ФАКТИЧЕСКУЮ ревизию после операции; если откат прошёл — ревизию после отката (модель в памяти
КОМПАСа не откатывается, поэтому это та же текущая ревизия). `null` остаётся только там, где ревизия
не названа вовсе (отказ до COM, обрыв связи).

## <a id="body-ref-lifetime"></a>Срок жизни ссылки на тело (наряд ENTITY_CREATE_FALSE_FOLLOWUP)

**Дефект: ссылка на тело менялась без изменения модели.** Измерено на сырых ответах клиента: два
`kompas_list_bodies` подряд на ОДНОЙ ревизии 12 вернули РАЗНЫЕ `body_ref` для тех же тел. Причина —
`ListBodies` (и `ReadSolidBodies`) порождали ссылку через `References.Register("body", …)`, то есть
`body:<uuid>` заново на каждый вызов, тогда как эскизы уже шли через `ReferenceForObject`
(одна живая ссылка на объект на ревизию, `adapter-sketch.md#one-live-reference`). Ссылка, меняющаяся
без изменения модели, — нарушение контракта ссылок: клиент держит два разных имени одного тела.

**Исправлено:** оба чтения тел идут через `ReferenceForObject("body", …)`, то есть на одной ревизии
одно тело даёт одну и ту же строку. Живые строки — `EC9.11`.

**Это КОНТРАКТ, и вот правило версий.** Формат строки не меняется (`body:<uuid>`), но меняется её
СМЫСЛ: строка перестаёт быть «новой на каждый вызов» и становится адресом тела, устойчивым на
ревизии. По разделу «Версии и выпуски» `AGENTS.md` смена смысла поля ответа — это MAJOR, а до
`1.0.0` — MINOR; **номер этим нарядом НЕ поднимается** (прямое указание §2.6 наряда, `<Version>` =
0.6.0). Накопленное изменение войдёт в очередной выпуск, и его заметки обязаны назвать это правило:
ссылка на тело живёт до перечитывания модели, а на одной ревизии она одна и та же. Обратная
совместимость для клиента — положительная: адрес, работавший до правки, работает и после неё.

**Срок жизни.** Ссылка на тело живёт, пока документ не перечитан: `kompas_rebuild` (и открытие,
перезагрузка, восстановление) отзывают её (`RevisionForward(invalidateAll: true)`), и попытка
воспользоваться ею даёт `STALE_REFERENCE`, а не молча другую цель — измерено `EC9.12`, `B3.16`.
Обычная мутация ссылку перештамповывает (её держат, потому что клиент может адресовать ею следующую
операцию).

**Защита от неверной адресации — проверена и НЕ внедрена (измеренная цена).** Сопоставление ссылки с
телом идёт по `IUnknown` (`ResolveBodyTarget` → `MatchBodyIndexByPointer`). Этого достаточно против
«объекта больше нет», но НЕ против переиспользованного указателя: тот же адрес может достаться другому
телу, и тогда ссылка молча ушла бы в него. Наряд предлагал закрыть это сверкой ГАБАРИТА, записанного
при выдаче ссылки. Проверка была написана и ИЗМЕРЕНА на полном прогоне — она отвергает ЗАКОННУЮ
работу: клиент, который сдвинул тело и затем адресует ТО ЖЕ тело той же ссылкой, получает
`STALE_REFERENCE` (`target_body_gabarit_changed`), потому что габарит тела законно изменился. Так
упали строки `B3.56` (`translate` → `rotate` того же тела), `B3.59` (`translate_then_rotate`) и — тем
же отказом в предыдущем шаге — `FL05`/`FL06`, `BG20`, `MANIA.07`: **6 FAIL из 1179 строк** против
0 в трёх прежних полных прогонах. Отличить «тело изменилось» от «указатель переиспользован» без
документированного устойчивого идентификатора тела нельзя, поэтому проверка СНЯТА, а не оставлена
отвергающей верные вызовы. Решение о ней — за заказчиком; числа и тексты отказов — в отчёте наряда.
**Остаётся:** устаревшая ссылка после `kompas_rebuild` отвергается (`RevisionForward(invalidateAll:
true)` отзывает её) — измерено `EC9.12`; ссылка, пережившая мутацию, продолжает адресовать ТО ЖЕ тело
по `IUnknown` — измерено `EC9.14`.

**Документированный маршрут для устойчивого идентификатора тела НЕ найден, но найден маршрут
ИНТЕРПРЕТАЦИИ кода ошибки.** `IKompasError` (`GetCode`, `GetDescription`, `IsError3D` —
<https://help.ascon.ru/KOMPAS_SDK/24/ru-RU/ksapi_ikompaserror_methods.html>) есть в
`Interop.KompasAPI7.dll` и документирован; `IsError3D` отвечает, к какой из двух таблиц относится
сохранённая ошибка. Это отдельный наряд: код, прочитанный `ksReturnResult`, сам по себе не декодируется
(см. `create-false-snapshot`).

**Гипотеза OBS-019.** «Устаревшая ссылка указала на другое тело и вызвала `Entity.Create=false`» —
НЕ ПОДТВЕРЖДЕНА: отказ не воспроизвёлся ни по конфигурации клиента, ни полным прогоном (см. отчёт
`ENTITY_CREATE_FALSE_REPORT_20261009.md`, раздел «Доводка», §1). Различие двух чтений было измерено
как разница СТРОК ссылок, а не как другое тело; тело в том прогоне опознавалось прибором по позиции в
коллекции, и это дефект прибора, а не факт о продукте.

**Опознание по габариту в строках `EC9` оставлено контролем**, а не заменой адресации: строка
`EC9.13` адресует тело ССЫЛКОЙ, как клиент, и проверяет, что материал снят именно с заявленного тела,
а постороннее тело не изменилось.

## <a id="fillet-no-geometry-change"></a>Скругление, которого нет в теле, - отказ, а не успех низкого уровня (наряд FL25_FALSE_SUCCESS, 13.10.2026)

**Что было.** `kompas_fillet` на одном выпуклом вертикальном ребре Г-образной пластины возвращал
`status = succeeded`, `error = null`, уровень `call_returned`, ревизию `5 → 6`, - а объём тела
оставался на пластине. Строка `FL25` полного прогона падала на этом исходе; ответ инструмента прибор
не сохранял, и разбор начинался с повторного прогона.

**Что измерено** (снимок полного ответа, наряд §1.1; три независимых отказа). Проверки самого
инструмента на этом вызове: `edges_applied` true, `radius_read_back` true, `face_count_grew` **false**
(`8→8`), `body_count_unchanged` true, `volume_delta` **false** (`0` против заявленных `19.314165`).
В `unverified_aspects` при этом стоит не только `declared_expectation_not_confirmed`, но и отметка
сверки перестроения: `rebuild_repeated - ... (было 67980.6858, стало 68000, перестроений 2)`.
Читается это однозначно: `Create()` скругление ПРИМЕНИЛ (объём сразу после создания `67980.6858`),
а КОНТРОЛЬНОЕ перестроение сверки (`SettleAfterMutation`, наряд `REBUILD_SETTLE`) его сняло
(`68000`), после чего модель на `68000` и остановилась. Признак остаётся в дереве, тело его не
удерживает.

**Второй вид того же корня.** В одном из повторов то же перестроение не сняло скругление, а
перенесло его на ВХОДЯЩИЙ угол: объём `67980.6858 → 68019.3142` (ровно `+2·(1−π/4)·r²·h`), граней
`8 → 9`. То есть перестроение меняет не только «есть/нет», но и КАКОЕ ребро признак удерживает.
Этот вид снимком пойман и назван, но правилом ниже НЕ закрыт (см. «Что осталось»).

**Что решено.** Измеренный НОЛЬ-РЕЗУЛЬТАТ - отказ, а не успех: если объём И топология прочитаны и ни
один из них не сдвинулся, вызов отказывает `NO_GEOMETRY_CHANGE` с `details.code =
fillet_not_applied`, `partialEffects = true` и `feature_ref` признака, который надо удалить
(`kompas_delete_feature`) - та же форма, что у отказа `kompas_extrude`, чей признак создан и ничего не
сделал. Отказ стоит ДО сравнения с заявленным ожиданием: сравнение - геометрическая проверка
СОСТОЯВШЕЙСЯ операции, и объявленное расхождение не должно маскировать «маршрут не сработал»
(порядок, уже действующий на пути правки набора). Правило заявленного ожидания не менялось.

**Правило живёт в чистой функции** `BodyChangePolicy.Unchanged(volumeDelta, volume, topologyChanged)`:
она отвечает «сравнение СОСТОЯЛОСЬ и не нашло изменений». Непрочитанная сторона передаётся как `null`
и нулём не считается - «не с чем сравнить» и «сравнили, совпало» разные факты, и отказом становится
только второй.

**Что осталось (названо, не закрыто).** Перенос скругления на другое ребро правилом `Unchanged` не
ловится: тело изменилось. Критерий, который его поймал бы, у скругления уже измерен и другой -
СОСТАВ набора рёбер, а не объём (на входящем углу скругление материал добавляет, и по объёму
«ничего не произошло» не отличить от «сделано не то», `docs/04` §4.5.1). Перенести этот критерий на
СОЗДАНИЕ признака - отдельная работа: она требует измерения, какой ссылкой `IFillet.BaseObjects`
отвечает сразу после создания, и решения заказчика.

**Чем подтверждено.** Снимки отказов - `docs/acceptance/evidence/20261013-fl25-391f673/`
(`iter002` - снятие, `iter003` - перенос); полные ответы сохранены прибором (наряд §1.1). Тест
правила - `BodyChangePolicyTests.Unchanged_RequiresEveryObservableToHaveBeenRead` и
`Unchanged_IsFalseWhenAnythingMoved`.

**ДОПОЛНЕНО 13.10.2026 (наряд `FILLET_REBUILD_STABILITY`).** Пункт «что осталось» закрыт разделом
`#fillet-on-other-edge` ниже: перенос ловится ПРИЛЕГАНИЕМ поверхности к запрошенному ребру, а не
составом набора и не объёмом. Там же - измерение 60 холодных опытов прямым прибором (сдвиг не
воспроизвёлся ни разу) и причина, которую оно называет: дело в МОМЕНТЕ и ПОРЯДКЕ контрольного
перестроения, а не в маршруте создания. Знак объёма перестал утверждаться у обеих операций по
ребру - см. `#chamfer-not-applied`.

## <a id="fillet-on-other-edge"></a>Прилегание поверхности к запрошенному ребру - критерий вместо объёма (наряд FILLET_REBUILD_STABILITY, 13.10.2026)

**Что закрывает.** Пункт «что осталось» выше. Перенос скругления (и фаски) на другое ребро тело МЕНЯЕТ,
поэтому правилом `Unchanged` он не ловится, а объёмом не ловится тем более: на эталонной пластине
100×80×10 все четыре вертикальных угла равнозначны, и перенос между ними не меняет объём вообще; на
Г-пластине перенос выпуклого скругления на другой ВЫПУКЛЫЙ угол тоже неотличим по объёму.

**Что измерено прямым прибором** (`--fillet-rebuild`, свой экземпляр КОМПАС на опыт, 60 холодных
опытов). Скругление R3 на выпуклом угле (50,−40) Г-пластины: `Create()` применил его в 60 из 60
(объём сразу после создания `67980.6858347058`); первое, второе и третье перестроения, `save → close →
reopen` и следующая операция над телом оставили его на месте в 60 из 60. **Сдвиг не воспроизвёлся ни
разу.** Отсюда: маршрут создания (API5 `NewEntity(o3d_fillet)` → `ksFilletDefinition` → `array().Add` →
`Create()`) устойчив, и причину даёт МОМЕНТ и ПОРЯДОК контрольного перестроения, а не способ подачи
ребра. `IFillet.BaseObjects` сразу после `Create()` и после трёх перестроений отдаёт ту же ссылку, что
была предъявлена (`1073741853`), то есть признак по-прежнему называет данное ему ребро.

**Геометрия поверхности.** Цилиндр: `r = 3`, начало оси `(47, −37, −12)`, ось `(0, 0, 1)`; ось отстоит
на радиус от КАЖДОЙ из двух граней, сходящихся на ребре, и на `√2·r` от самого ребра. Поэтому критерий
сформулирован через ПЛОСКОСТИ, а не через ребро.

**Что решено.** `kompas_fillet` и `kompas_chamfer` после операции и сверки перестроения проверяют
ПРИЛЕГАНИЕ поверхности к запрошенному ребру и отказывают `GEOMETRY_FAILED` с `details.code =
fillet_on_other_edge` / `chamfer_on_other_edge`, `partial_effects = true` и `feature_ref` признака
(удаляется `kompas_delete_feature`), если не сошлось. Отказ стоит ПОСЛЕ отказа на измеренный
ноль-результат и ДО сравнения с заявленным ожиданием объёма. Правило заявленного ожидания не менялось.

**Где живёт.** Чистая функция `KompasMcp.Domain.Geometry.EdgeSurfaceMatch` (все входы - числа, поэтому
подставленное чтение упражняет каждую ветвь); чтение поверхностей и плоскостей, смежных ребру, -
`Api5Session.EdgePlacement`, маршрут `face.GetSurface()` → `GetSurfaceParam()` → `GetPlacement()`
(тот же, что публикует `kompas_read_topology`). Тесты - `EdgeSurfaceMatchTests` (13 проверок: верное
скругление на выпуклом и на входящем угле, перенос на другой угол, непараллельная ось, безразличие
знака нормали, непрочитанное направление, кривое ребро, верная и перенесённая фаска, обмен катетов).

**Границы.** Только ПРЯМОЕ ребро: для кривого «ось параллельна ребру» не определено, и случай
называется в `unverified_aspects` (`fillet_placement_not_checked_on_curve`), а не отвергается.
Смежных плоскостей должно найтись ровно две; иначе - тоже именованный пробел. Измерено на угле 90°.

**ДОПОЛНЕНО 15.10.2026 (наряд `DEBT_FILLET_PROBE`).** Прямой опыт причины сдвига доведён до конца
обеими постановками сразу: прибор `--fillet-rebuild` гоняет их в ОДНОЙ холодной серии, чередуя (60
опытов на постановку, свой экземпляр КОМПАС и свой документ на опыт), и у каждого опыта читает ещё и
ПРИЛЕГАНИЕ поверхности к запрошенному ребру. Порядок продукта (`SettleAfterMutation`) в прежней
редакции прибора не дал ни одного результата - опыт падал на отсутствующей ступени цепочки; это
исправлено. Итог: **сдвига нет ни в одной из двух постановок**, 60 из 60 в каждой, и поверхность
каждый раз ложится ровно по запрошенному ребру (цилиндр `r = 3`, начало оси `(47, −37, −12)`).
Причина сдвига прямым опытом НЕ воспроизведена, поэтому «раннее перестроение» остаётся
формулировкой, согласующейся с измерениями, а не доказанной; критерий прилегания и вытекающий из
него отказ `fillet_on_other_edge` остаются защитой продукта независимо от причины. Подробности и
порядок вызовов продукта от `Create()` до первого чтения объёма -
`docs/decisions/probes.md#fillet-rebuild`; доказательства -
`docs/acceptance/evidence/20261015-fillet-probe-f212740/`.

## <a id="chamfer-not-applied"></a>Фаска на входящем ребре: молчаливый ноль - отказ (наряд FILLET_REBUILD_STABILITY, 13.10.2026)

**Что измерено.** Фаска 2×2 на ВХОДЯЩЕМ угле Г-пластины при одном и том же входе дала два разных
исхода: один раз тело не изменилось вовсе (`V = 68000`, `Create() = true`, признак в дереве), другой
раз фаска построилась и материал ДОБАВИЛА (`V = 68020`). На выпуклом угле та же фаска снимает
`d₁·d₂/2·h = 20` мм³ (`V = 67980`) устойчиво.

**Что решено.** У фаски нет отдельного правила на ноль-результат, и до этого наряда такой вызов
возвращал `succeeded` с уровнем `call_returned`. Теперь `kompas_chamfer` отвергает измеренный
ноль-результат так же, как скругление: `NO_GEOMETRY_CHANGE` с `details.code = chamfer_not_applied`.
Отказ идёт ДО проверки прилегания, чтобы клиент получил точную причину: «признак в дереве, тело его не
удерживает» и «поверхность на другом ребре» - разные находки и не должны делить один код.

**Знак объёма больше не утверждается** ни у скругления, ни у фаски: на выпуклом ребре материал
снимается, на входящем добавляется, поэтому проверка «объём обязан уменьшиться» верна только для
половины случаев. Утверждается ИЗМЕНЕНИЕ объёма (в любую сторону), а ГДЕ оказалась поверхность,
говорит проверка прилегания. Заявленное ожидание `expected_volume_delta_mm3` осталось знаковым
(«до − после») и в схеме допускает отрицательное значение.

**Чем подтверждено.** Строки `CH29` (выпуклый угол) и `CH30` (входящий) группы `--chamfer-only`;
`FL28` (скругление входящего угла) группы `--fillet-only`.

## <a id="face-count-growth-rule"></a>Число граней у скругления и фаски: РОСТ, а не «ровно +N» (наряд FILLET_FACE_COUNT_FIX, 15.10.2026)

**Что измерено.** Куб 100×100×100 мм со скруглением ВСЕХ 12 рёбер R3 отвечает **26 гранями**, а не 18:
к шести плоским и двенадцати цилиндрическим добавляются ВОСЕМЬ угловых переходных поверхностей - по
одной на вершину, где сходятся три ребра (восьмая часть сферы радиуса 3, площадь каждой
14.137166941154069 мм²). Объём при этом верен аналитически: `V = a³ + 6a²r + 3πar² + 4πr³/3` при
`a = L − 2r = 94` даёт 997718.4594903396 мм³ (снято 2281.5405096604), и это совпало с измерением.
Фаска на тех же 12 рёбрах (катеты 3×3) даёт те же 26 граней, но угловая грань ПЛОСКАЯ:
равносторонний треугольник со стороной 3√2 (площадь 7.794228634059948) в плоскости `x+y+z = 3L/2 − 2d`
системы центра куба; боковая грань фаски - прямоугольник 94 × 3√2 (площадь 398.8082245892128).

**Что решено.** Проверка `face_count_grew` у скругления и у обеих ветвей фаски отвечает на вопрос «число
граней ВЫРОСЛО» (`after > before`), а не «выросло ровно на число выбранных рёбер». Имена проверки и
полей ответа не менялись - изменился смысл `expected`: там теперь неравенство (`> 6`), а наблюдённая
дельта переехала в `observed` (`6→26 (+20)`). Решение об уровне при заявленном
`expected_volume_delta_mm3` опирается на ЧИСЛЕННУЮ сверку объёма, а не на счёт граней.

**Чего рост граней не доказывает.** Что поверхность встала на ЗАПРОШЕННОЕ ребро (это решает проверка
прилегания, `fillet_on_other_edge`/`chamfer_on_other_edge`), и что грани не слились и не исчезли при
большом радиусе: рост - необходимое, но не достаточное условие. Численная сверка объёма остаётся
проверкой геометрии, счёт граней - сигналом, что тело вообще изменилось.

**Причина понижения уровня.** Вторая половина дефекта: при `volume_delta` PASS в `unverified_aspects`
публиковалась отметка `volume_delta_not_confirmed` - причина противоречила проверкам в том же ответе.
Теперь при `geometryConfirmed = false` причина НАЗЫВАЕТ проваленную проверку по её имени из `checks`
(`face_count_grew_not_confirmed — … наблюдалось 6→6 (+0), ожидалось > 6`), а прошедшая проверка
причиной не становится. Отбор - `UnconfirmedChecks.Of` по списку проверок, от которых зависит
подтверждение (`radius_read_back`/`parameters_read_back`, `face_count_grew`, `volume_delta`); если ни
одна из них не провалена, публикуется одна общая отметка, чтобы понижение уровня не осталось без причины.

**Объём куба с фаской на всех 12 рёбрах** выведен аналитически и сверен с измерением (при малом `d`,
`h = L/2`): `ΔV = L³ − 8(h−d)[h² + h·d − d²/2] − (4/3)d³`; при `L = 100`, `d = 3` это 5256.0 мм³,
`V = 994744.0`. Три слагаемых - три области: `(h−d)²·h` (середина), `(h−d)d²/2 + d³/6` (угол у
вершины), `2(h−d)(h·d − d²/2)` (полоса вдоль ребра). **Ограничение:** правило угловой плоскости и
формула измерены на ОДНОЙ паре `(L, d)`; переносить их на большие катеты, где угловая грань может
дойти до середины ребра, нельзя без отдельного измерения.

**Чем подтверждено.** Строки `FL29`/`FL29v` (куб, 12 рёбер, R3) группы `--fillet-only` и
`CH31`/`CH31v` (куб, 12 рёбер, катеты 3×3) группы `--chamfer-only`; модульные тесты
`FaceCountGrowthTests` и `UnconfirmedChecksTests`. `kompas_hole` и `kompas_shell` не затронуты: у них
правило уже было `>`, а не `= +N`.

## <a id="hole-false-success"></a>Отверстие, которое КОМПАС не применил: ошибка признака и ноль-результат — отказ (наряд HOLE_FALSE_SUCCESS_FIX, 15.10.2026)

**Что было.** `kompas_hole` на боковой грани отвечал `status = succeeded`, `error = null`, уровень
`call_returned`, — а материал не снимался. Проверки того вызова: `hole_created` PASS (проверка
утверждала построение по одному факту `IHole3D.Update() = true`, не читая состояние признака),
`parameters_read_back` PASS, `face_count_grew` FAIL, `volume_delta` FAIL (`0` вместо заявленных
`226.1946710584651`). В дереве оставался признак с `object_error = 32`, и это переживало
`kompas_rebuild` и `save → close → reopen`. Вторая половина дефекта: отметка
`position_check_frame_unavailable` утверждала «Центр оси прочитан и опубликован в `center_mm`», тогда
как `center_mm` был `null`.

**Что измерено** (плита 120×80×32, боковая грань с нормалью `[1,0,0]` и площадью 2560 мм²; вызов
`mode=blind_flat`, `diameter_mm=6`, `depth_mm=8`, `offset_x_mm=40`, `offset_y_mm=16`). Вызов вернул
`succeeded` при НУЛЕВОМ эффекте: объём `307200 → 307200`, граней `6 → 6`, цилиндрических граней
радиуса 3 мм нет; `kompas_get_feature` по выданной ссылке — `object_error = 32`, `is_valid = true`;
после `save → close → reopen` тот же код 32, тот же объём и то же число граней. Отставание модели
исключено перестроением и переоткрытием. Число 32 не расшифровывается: справка v24 называет СВОЙСТВО
`objectError` («Признак ошибки объекта», страница `ksfeature_props.html`), но страницы описания его
значений в зеркале справки нет — «значение не описано». Доказательства —
`docs/acceptance/evidence/20261015-hole-false-success-ca9d444/`.

**Что решено.** Два отказа, и оба стоят ДО сравнения с заявленным ожиданием: то сравнение — проверка
геометрии СОСТОЯВШЕЙСЯ операции, и объявленное расхождение не должно маскировать «признак не применён».

1. ненулевой `objectError` созданного признака (найденного `FindHoleEntity`) — `GEOMETRY_FAILED` с
   `details.code = hole_feature_error`;
2. `objectError = 0`, но объём не уменьшился И число граней не выросло — `NO_GEOMETRY_CHANGE` с
   `details.code = hole_not_applied`.

Оба несут `partial_effects = true`, `details.object_error`, `details.feature_ref` оставшегося признака
(ссылка регистрируется ДО отказа — тот же порядок, что у `kompas_fillet`/`kompas_chamfer`) и
`details.revision_after`. Проверка `hole_created` теперь ЧИТАЕТ состояние признака: имя проверки и поля
ответа не менялись, изменился смысл `expected` — «признак найден в дереве, object_error = 0».

**Почему это не противоречит правилу заявленного ожидания.** Там — ЧИСЛО, не совпавшее с ожиданием,
при НАЛИЧИИ изменения: вызов состоялся, и расхождение публикуется проваленной проверкой с понижением
уровня. Здесь — ОТСУТСТВИЕ изменения после перестроения и повторного чтения, независимо от того,
задана ли дельта. Отверстие всегда снимает материал, поэтому неизменный объём означает, что признак не
дошёл до тела. Несовпадение дельты при наличии изменения остаётся пониженным уровнем, как и было.

**Правило живёт в чистой функции** `HoleEffectPolicy.Evaluate(objectError, volumeBefore, volumeAfter,
facesBefore, facesAfter, declaredMismatch)`: она отвечает «отказ / пониженный уровень / подтверждено».
Непрочитанная сторона передаётся как `null` и нулём не считается — отказ на ноль-результат требует
ОБЕИХ пар (объёма и числа граней), иначе это названный пробел, а не отказ. Непрочитанное СОСТОЯНИЕ
признака измеренный ноль-результат не спасает: измерение тела здесь решает само. Тесты —
`HoleEffectPolicyTests` (8 проверок).

**Правка отверстия** (`kompas_update_feature`) проверена тем же правилом: `objectError` после
перестроения не читался вовсе — изъян тот же, и он закрыт отказом `GEOMETRY_FAILED` с
`details.code = hole_feature_error`. Правило на ноль-результат к правке НЕ применяется: запись тех же
чисел — законный холостой вызов, и отказ на нём отвергал бы верную работу.

**`center_mm`.** Отметка `position_check_frame_unavailable` больше не утверждает прочитанный центр,
когда его нет: при отсутствии оси диаметра она говорит, что ось не найдена и `center_mm` пуст.
Описание `offset_x_mm` в каталоге исправлено тем же правилом (было «прочитанный центр оси всегда
публикуется в `center_mm`»).

**Чем подтверждено.** Строки `HO.26`/`HO.26t` группы `--hole-only` (тот же вход, что и воспроизведение);
живое воспроизведение до и после правки — `probe-before.txt` и `probe-after.txt` в каталоге
доказательств наряда; модульные тесты `HoleEffectPolicyTests`.

## <a id="feature-error-refusal"></a>Ошибка признака после перестроения — отказ у КАЖДОЙ мутации, создающей или правящей признак (наряд DEBT_ERROR_CODES, 15.10.2026)

**Что было (долг 7, вторая половина).** Наряд `HOLE_FALSE_SUCCESS_FIX` показал, что `Create()`/`Update()`
может вернуть успех, а признак остаться в дереве с ненулевым `objectError` и телом без изменений.
Отверстие это правило получило (`HoleEffectPolicy`); остальные мутации читали состояние признака
ТОЛЬКО ради сверки имени/отпечатка, а `objectError` для решения об отказе не использовали.

**Что решено.** Правило обобщено в чистую функцию `KompasMcp.Domain.Geometry.FeatureErrorRule`
(`IsRefusal(objectError)`, `DetailCode = "feature_error"`); `HoleEffectPolicy` теперь спрашивает её же,
поэтому отверстие и остальные семейства не могут разойтись в решении. В адаптере одна точка отказа —
`Api5Session.FeatureError.cs` (`RequireNoFeatureError` для ручки API5, `RequireNoApi7FeatureError` для
семейств, у которых есть только объект API7, `ReadApi7FeatureError` через `IModelObject.Owner`).
Ненулевой `objectError` признака после перестроения — `GEOMETRY_FAILED`, `details.code = feature_error`,
`partial_effects = true`, `object_error`, `feature_ref` признака, оставшегося в дереве, `revision_after`;
текст называет, как признак убрать. Порядок тот же, что у отверстия: ссылка регистрируется ДО отказа.

**Правило нулевого эффекта НЕ распространено.** У отверстия неизменный объём — отказ, потому что
отверстие всегда снимает материал. У правки признака холостой вызов законен (запись тех же чисел), и
`fillet_not_applied`/`chamfer_not_applied` остаются СВОИМИ правилами тех семейств.

**Где правило неприменимо** (перечень §0 наряда, проверен чтением методов, а не только поиском вызовов
перестроения): удаление признака и нефичевого объекта (`DeleteFeature`, `DeleteNonFeatureObject`),
удаление компонента сборки (`DeleteComponent`), переменные и привязка параметра (`CreateVariable`,
`SetVariable`, `BindParameter`), правка примитива эскиза (`EditSketchEntity`), вспомогательная геометрия
и её плоскость (`CreateAuxGeometry`, `UpdatePlane`) — у них либо нет признака дерева с
документированным `objectError`, либо признак удаляется самим вызовом, либо решением об отказе служит
перечитанное значение (у правки примитива — номер слоя, а не возврат `Update()`).

**Что даёт измерение.** Детерминированный вход найден у СКРУГЛЕНИЯ: на Г-пластине 100×80 минус вырез
40×30 (толщина 10) расширение набора входов 1→2 оставляет признак в дереве с `object_error = 145`
(«Операция потеряла опорные объекты» — номер ЕСТЬ в `errortype3d`). Это ровно та строка `FL25`, что и
раньше отказывала: смысл строки не изменился, изменился код отказа — с общего на точный `feature_error`.
Второго семейства с детерминированным входом наряд не нашёл: перебраны скругление (r = 0.5 и 60 на
одном и на всех четырёх рёбрах), фаска (катеты 5 и 60, угол 89°, на одном и на всех рёбрах), оболочка
(толщина 20 при габарите 32), выдавливание и вращение — все эти вызовы ПРИМЕНЯЮТ признак, `objectError`
остаётся нулевым. Отказы оболочки с толщиной 100 — это `Create() = false` (код 49), а не ошибка
признака, и они закрыты правилом чтения кода (`#kompas-error-route`).

**Порядок против прежнего нуль-результата.** У скругления и фаски проверка ошибки признака стоит ПЕРЕД
измеренным нуль-результатом: ошибка признака — более точная находка, и признак с ошибкой не
обязательно не изменил тело. На измеренном входе `FL25` это и происходит.

**Чем подтверждено.** Модульные тесты `FeatureErrorRuleTests` (в том числе согласие с `HoleEffectPolicy`
на одном входе); строки `FL25` группы `--fillet-only` (живой отказ `feature_error`, `object_error = 145`);
живой отказ оболочки с кодом 49 — в `docs/acceptance/evidence/20261015-error-codes-<коммит>/`.

**Второй обход того же правила: версия, которая НЕ ставит код ядра** (наряд `V25_FEATURE_ERROR_FLAG`,
27.11.2026). Измерено на двух зачётных `--all` одного кода: на вырезе в пустоту одна версия оставляет
`objectError = 32` и получает `GEOMETRY_FAILED`/`feature_error`, другая ставит `0`, не меняет ни одного
тела и получает `NO_GEOMETRY_CHANGE` с `target_body_not_affected`. Оба ответа честные, поэтому правило
перестало быть «два места, где одно решается по коду ядра, другое по измерению»: вторая форма
`FeatureErrorRule.IsRefusal(objectError, changed)` отказывает при коде ядра ИЛИ при измеренном отсутствии
изменения, а `null` вместо измерения остаётся названным пробелом. Отказ по отсутствию изменения НАЗЫВАЕТ
`object_error` всегда: `0` — утверждение «ядро кода не ставило», пропуск поля — нет. Та же ветка
добавлена выдавливанию БЕЗ заявленного тела (`details.code = no_body_changed`), где раньше пустой
результат ловил только код ядра: живой вход для неё не построен, покрыта модульным тестом. На версии,
которая код ставит, порядок прежний — код ядра отказывает первым, поведение не изменилось.

**Что из этого следует для приёмки.** Требование «отказ несёт ненулевой `object_error`» верно только для
версии, которая код ставит, и строкой приёмки быть не может. Строки A-семьи (`EX45`, `HO.26t`, `CB9.5`,
`CB9.8`, `CB10.6`, `CB10.8`, `CB10.11`, `SR.mania20.suppressed_invalid`) перевыведены: вердикт выражает
честный отказ с названной причиной и названным состоянием признака, а не наличие флага. Разбор строк -
`docs/decisions/kompas-v25.md#feature-error`. Тесты — `FeatureErrorRuleTests`, восемь фактов о втором
наблюдаемом.


## <a id="edge-placement-other-ops"></a>Размещение у оболочки, отверстия и наклонной плоскости: чем проверяется и что отвергается (наряд DEBT_EDGE_PLACEMENT, 16.10.2026)

**Что закрывает.** Долг 23. Скругление и фаска адресуют рёбра по ССЫЛКЕ, и перенос поверхности на другое
ребро закрыт прилеганием (`#fillet-on-other-edge`). Тот же класс применим по устройству ещё к трём
операциям, где ссылкой адресуется ГРАНЬ или ПРЯМАЯ: `kompas_shell` снимает запрошенные грани,
`kompas_hole` сверлит по опорной грани, `kompas_create_aux_geometry` `plane/angle` наклоняет плоскость
вокруг базовой прямой. Геометрия переноса у каждой своя, поэтому правило `EdgeSurfaceMatch` на них не
сводится и заведено отдельно.

**Чем читается размещение.** Только маршрутами, которыми продукт уже читает модель, — новых маршрутов
наряд не вводил:
- грани тела и их плоскости — `ksBody.FaceCollection()` → `ksFaceDefinition.GetSurface()` →
  `GetSurfaceParam()` → `ksPlaneParam.GetPlacement()` (`GetOrigin`, `GetVector(2)`), тот же маршрут, что
  публикует `kompas_read_topology`; площадь — `ksFaceDefinition.GetArea(LengthMm)`;
- цилиндр отверстия — тот же `GetSurfaceParam()` как `ksCylinderParam` (`radius`, `height`,
  `GetPlacement()`);
- наклонная плоскость API7 — `IPlane3DByAngle.Angle` и `BaseLine.Name` (`Api7AuxGeometry.ReadPlane`).

**Что решено.**
1. **Оболочка.** Запрошенные грани снимаются в ПЛОСКОСТЬ до операции; после перестроения читаются все
   плоские грани тела. Отказ `GEOMETRY_FAILED`, `details.code = shell_face_not_removed`, если в плоскости
   запрошенной грани тело по-прежнему несёт грани суммарной площадью не меньше запрошенной: снята не та
   грань. Порог по площади не украшение, а измерение: оболочка оставляет в ТОЙ ЖЕ плоскости кольцо
   стенки — у пластины 100×80×10 с удалённой верхней гранью это 704 мм² из 8000, — поэтому «в плоскости
   граней нет» верным признаком не является, а верным является «грани её площади там нет».
2. **Отверстие.** Отказ `GEOMETRY_FAILED`, `details.code = hole_on_other_face`, если ось найденной
   цилиндрической грани запрошенного диаметра НЕ перпендикулярна нормали запрошенной грани (перенос на
   непараллельную грань), либо — у ГЛУХОГО режима — если запрошенная плоскость не пересекает цилиндр
   отверстия (сверление с противоположной, параллельной грани). Предел цилиндра спрашивается только у
   глухого режима, и это тоже измерение: у сквозного пилот РАССЕЧЁН выточкой или зенковкой, поэтому его
   цилиндр занимает лишь часть толщины (на пластине 100×80×10 расстояния от плоскости запрошенной грани
   до концов оси −10 и −4 мм), и по пределу верный вызов был бы отвергнут. Сверяется ЛЮБОЙ цилиндр
   запрошенного диаметра: при нескольких отверстиях одного диаметра «первый» — соседнее. Проверка
   положения `position_applied`/`center_mm` не дублируется: она про точку, эта — про грань.
3. **Наклонная плоскость.** Отказ `GEOMETRY_FAILED`, `details.code = plane_on_other_angle` /
   `plane_on_other_base_line`, если прочитанный угол не равен запрошенному или прочитанное имя базовой
   прямой не совпадает с именем запрошенной. Если базовая прямая не задавалась, имя не сверяется: угол
   отсчитывается от базовой плоскости.

**Порядок отказа.** У всех трёх операций отказ стоит ПОСЛЕ ошибки признака и измеренного ноль-результата
(где они есть) и ДО сравнения с заявленным ожиданием: ожидание — проверка геометрии СОСТОЯВШЕЙСЯ операции,
и «снята не та грань» не должно выглядеть как «объём не сошёлся». Ссылка на признак регистрируется до
отказа, поэтому клиент получает `feature_ref` оставшегося в дереве признака и снимает его
`kompas_delete_feature`. Уровень ответа при этом не понижается — расхождение отвергается.

**Что НЕ отвергается.** Непрочитанное значение — именованный пробел, а не отказ: нормаль или площадь
запрошенной грани, длина цилиндра отверстия, имя базовой прямой. Так же ведёт себя прилегание скругления.

**Где живёт.** Чистая функция `KompasMcp.Domain.Geometry.FacePlacementMatch` (все входы — числа, поэтому
подставленное чтение упражняет каждую ветвь); чтение плоскостей и цилиндров тела —
`Api5Session.EdgePlacement.cs`; решения — в `Shell`, `Hole` и `CreateAuxGeometry`. Тесты —
`FacePlacementMatchTests`.

**Границы.** Оболочка сверяется по ПЛОСКИМ запрошенным граням: цилиндрическая запрошенная грань
называется пробелом. Отверстие сверяется по опорной грани, если она плоская. Причина сдвига
(`IFillets::Add`, долг 25 закрыт без объяснения) нарядом не исследовалась.

## <a id="draft-route-and-direction"></a>Уклон: маршрут создания - API5 по образцу оболочки, сторона считается от тела (наряд SM12_DRAFTS, 19.10.2026)

**Выбор маршрута.** «Уклон» от основания создаётся маршрутом API5 `NewEntity(o3d_incline = 42)` →
`GetDefinition` → `ksInclineDefinition` (`FaceArray` → `SetPlane` → `angle` → `direction`) →
`ksEntity.Create()` → `RebuildDocument()`, как оболочка SM-13 и фаска SM-11. Причина: оба маршрута
документированы и измерены как ОДИН признак с двумя входами (одинаковый объём при одинаковом флаге),
а API5 - тот маршрут, которым адаптер уже создаёт формообразующие признаки; второй вход дал бы два
пути к одному объекту без выигрыша. «Уклон от базовой линии» - только API7 (`IDraftsFromEdges.Add`),
у API5 определения для типа 644 нет.

**Сторона - от тела, а не флагом.** `direction`/`Direction` отсчитывается от нормали ОБЪЕКТА
ОСНОВАНИЯ: на плоскости XOY (нормаль в тело) `TRUE` убирает материал, на нижней грани (нормаль из
тела) - добавляет. Поэтому контракт объявляет `outward`/`inward` относительно ТЕЛА (наружу - материал
прибывает), а адаптер вычисляет `BOOL` из нормали основания. Передача флага «как есть» сделала бы один
и тот же `outward` разным результатом на разных основаниях.

**Единица угла.** Градусы, измерено: `382367.30` и `417632.70` мм³ на эталоне наряда совпали с
градусными значениями до 1e-9, радианное `335163.92` - ни разу.

**Жизненный цикл.** Признак виден в дереве API5 как элемент `type = 42` (сосед выдавливания `25`),
после save → close → reopen читаются те же объём, `angle` и `direction`. `ksEntity.excluded` даёт
подавление (объём `V0`) и восстановление (прежний объём), `ksDocument3D.DeleteObject` удаляет признак
(`V0`, в дереве нет `type = 42`). Значит существующие `get_feature`, `update_feature`,
`set_feature_suppressed`, `delete_feature`, `list_features` применимы без нового адреса.

**Основание-плоскость.** Для основания-плоскости принимается объект API5 `ksEntity`; API7 `IPlane3D`
ядро в `SetPlane` отвергает, поэтому адаптер создаёт смещённую плоскость своим API5-маршрутом
(`docs/decisions/adapter-sketch.md#sketch-plane-reference`). Основание посередине тела (`z = 25`) даёт
объём `V0` - клинья компенсируются, это и есть исключение DR-04, где подтверждением служит габарит.

## <a id="draft-edit-and-plane-base"></a>Уклон: правка признака и основание-плоскость из ссылки (наряд SM12_DRAFTS, 19.10.2026)

**Правка выбирается определением, а не полями.** `angle_deg`, `direction` и `face_refs` в
`kompas_update_feature` общие с фаской и оболочкой, поэтому семейство определяется по
`ksInclineDefinition`, а не по тому, какое поле пришло; у семейства `draft` эти три поля означают
угол уклона, флаг продукта и набор уклоняемых граней. Смена основания без `direction` отвергается
`CAPABILITY_UNAVAILABLE`: `GetPlane()` построенного признака не даёт объекта, ориентацию которого этот
маршрут читает, а подставленная догадка наклонила бы грань в другую сторону. Измерено: угол 10 → 5
(`inward`) даёт `391251.1336` мм³, смена стороны при 5° - `408748.8664`.

**Основание-плоскость по ссылке.** Ссылка вида `plane` несёт либо API5 `ksEntity`, либо API7
`IPlane3D` (вспомогательная геометрия), и ядро отвергает API7-объект в `SetPlane`. Адаптер берёт
плоскость из перечисления детали по имени и типу - тот же приём, что у опоры эскиза
(`adapter-sketch.md#sketch-plane-reference`). Нормаль основания читается с `IPlane3D.Surface`
(`GetNormal`), потому что от неё зависит сторона.

**Стандартная плоскость основания берётся из формы, без чтения модели (20.10.2026).** Смещённую
плоскость правка создаёт сама, и в том же вызове её ещё нет в модели API7: `TransferTo7` не даёт
`IPlane3D`, нормаль не читается, и сторона уклона оставалась неизвестной. Поэтому для формы
`base` + `offset_mm` размещение считается по самой форме: нормаль - ось, которой принадлежит
плоскость (XY - Z, XZ - Y, YZ - X), точка - смещение вдоль неё. Ось взята из правой системы
координат КОМПАС; `MEASURED` для смещения: `direction` смещает вдоль собственной нормали плоскости
для XY, XZ и YZ одинаково (`adapter-core.md#plane-offset-sign`). Ошибка оси переворачивает сторону, и
её ловит проверка объёма - отказом, а не молчаливым успехом. Правило - `DraftRules.StandardPlanePlacement`,
держится `DraftRulesTests`.

**Смена основания ПОСТРОЕННОГО признака: API5 молчит, API7 применяет (20.10.2026).**
`ksInclineDefinition.SetPlane` на построенном признаке возвращает TRUE, а модель не меняется: флаг
продукта читается прежним, объём и габарит те же, `ksEntity.Update()` тоже TRUE; порядок записей и
повторное взятие определения результата не меняют. Тот же маршрут на СОЗДАНИИ применяется (DR-04:
основание `z = 25` даёт `400000` и X max `104.408`). `MEASURED`: `IIncline.Plane` на построенном
признаке меняет основание - грань заменена плоскостью `z = 25`, объём `400000`, X max `104.408`.
Поэтому всё семейство «Уклон» от основания идёт ОДНИМ маршрутом API7: создание - `IModelContainer.Inclines`
→ `IInclines.Add` → `Faces`/`Plane`/`Angle`/`Direction` → `IModelObject.Update`, чтение и правка - тот
же объект, найденный по имени в коллекции. Смешивать API5 и API7 на одном признаке запрещено, поэтому
`ksInclineDefinition` в коде семейства не вызывается; семейство опознаётся по определению ИЛИ по
номеру 42 в дереве. Ссылка на признак выдаётся на элемент ДЕРЕВА: объект API7 в ссылке не разрешается
в признак. Чем подтверждено: `tools/KompasMcp.Api7Probe --draft-base-edit` (шаг DR.12).

**Чем подтверждено.** Живая проверка `scratch/drafts-live-check.py` на Release-поставке: одна грань
`382367.3019`/`417632.6981`, четыре грани `325834.7260`, основание-плоскость `z = 25` (`400000`,
X max +`4.408`), от базовой линии `382367.3019`/`417632.6981`, правка `391251.1336` и `408748.8664`.

**Чем подтверждено.** `tools/KompasMcp.Api7Probe --drafts` (шаги DR.3-DR.11), отчёт
`docs/acceptance/api7/drafts.{json,md}`; разбор - `docs/04_KOMPAS_API_NOTES.md` §4.92,
`docs/decisions/probes.md#drafts`.

### Уклон от базовой линии: чтение и правка {#draft-from-edges-read-and-edit}

**Что решено.** Признак «уклон от базовой линии» читается и правится через объект API7
`IDraftFromEdges`, сопоставленный элементу дерева **по имени**: у семейства нет определения API5, и
`feature_ref` - только ручка дерева. Семейство распознаётся по номеру в дереве **644**
(`o3d_DraftFromEdges`), а не по полям: `angle_deg` и `reverse` - не его монополия.

**Почему по имени, а не по составу.** Состав (базовая линия, направляющий объект, сторона) обратно в
объекты не читается, поэтому «сопоставить по входным объектам» здесь нечем - в отличие от скругления,
где набор рёбер читается с модели. Совпадений ноль или несколько - отказ
`CAPABILITY_UNAVAILABLE` с кодом в `details`, а не выбор первого: имя не является идентификатором.

**Что правится.** Только угол и `Reverse` - оба документированы на `IDraftFromEdges`, оба прочитаны
обратно после записи. Базовая линия, направляющий объект и сторона-грань не правятся: обратное
чтение этих объектов не подтверждено, и догадка о стороне перевернула бы материал. Запрос такой
правки отвергается по имени поля (`INVALID_ARGUMENT` со списком чужих полей), а не игнорируется.

**Что публикуется в ответе.** `family = draft_from_edges`, `draft.angle_deg`, `draft.reverse`,
`draft.base_line_edge_count`; вид основания и сторона относительно тела остаются `null` - их этот
маршрут не читает, и пустое поле здесь значит «не прочитано», а не ноль.

**Чем подтверждено.** `tools/KompasMcp.Api7Probe --drafts`, шаги DR.7/DR.8: дерево `25, 644`, имя
объекта API7 совпадает с элементом дерева, `Angle = 10`, `Reverse = False` / `True` при создании с
тем же флагом; разбор - `docs/04_KOMPAS_API_NOTES.md` §4.93.

## <a id="draft-base-edit-refused"></a>Уклон: основание построенного признака не меняется (наряд SM12_DRAFTS, 20.10.2026)

**Правка основания отвергается, а не выполняется молча.** `base_face_ref` и `base_plane` у семейства
`draft` отвечают `CAPABILITY_UNAVAILABLE` с кодом `draft_base_edit_unsupported` и текстом «признак
придётся пересоздать» до любой записи в модель. Требование наряда (основание грань ↔ плоскость) снято
не по решению, а по измерению: маршрута, который меняет основание построенного уклона, доступного по
ссылке, нет.

**Что измерено.** API5 `ksInclineDefinition.SetPlane` на построенном признаке отвечает `TRUE` и не
меняет ни геометрию, ни флаг. API7 `IIncline.Plane` новое основание применяет, но только на объекте,
который вернул `IInclines.Add` (`tools/KompasMcp.Api7Probe --draft-base-edit`: основание грань →
плоскость `z = 25` даёт объём `400000` и X max `104.408`, ровно DR-04). По ссылке признак находится в
коллекции по имени, и на таком объекте: пакет `Plane`+`Direction`(+`Angle`) не применяет ничего
(объём остаётся `382367.30`, X max `100`); `Plane` один с последующим `Update` применяется, но
следующая запись стороны возвращает ПРЕЖНЕЕ основание (`417632.70`, X max `108.816` - это основание
грань, сторона наружу); повторный поиск объекта по имени между записями ничего не меняет. То есть
сторона и новое основание несовместимы на этом маршруте, а без стороны правка даёт не тот уклон.

**Почему не оставлено молча.** Вызов, который отвечает успехом и не меняет модель, - ложный успех;
проверка объёма его ловит, значит это FAIL, а не норма.

**Что делать клиенту.** Удалить признак (`kompas_delete_feature`) и создать уклон с нужным основанием
заново - это документированный путь, и он работает (DR-04).

**Чем подтверждено.** `docs/04_KOMPAS_API_NOTES.md` §4.95; строка `DR-06` подслучая основания в
`scripts/mcp-smoke.py` проверяет отказ и неизменность модели; долг 54 в `docs/status/TECH_DEBT.md`.

## <a id="thread-route"></a>Резьба: обозначение, а не геометрия; маршрут API7 и тип из модели (наряд G10_THREAD, 20.10.2026)

**Решение.** Условное изображение резьбы создаётся, читается и правится ТОЛЬКО через API7:
`Symbols3DContainer.Threads` → `IThreads.Add` → `IThread` (`BaseObject`, `InitialBorder`, `FinalBorder`,
`Lenght`, `AutoLenght`, `AutoDiameter`, `LeftThread`) → `Update`. Диаметр и шаг пишутся в ДОПОЛНИТЕЛЬНЫЙ
интерфейс `IThreadsParameters`, который `IThread` отдаёт приведением. API5 `ksThreadDefinition` в коде
семейства не вызывается: в одном признаке маршруты не смешиваются.

**Почему не API5.** Диаметр, шаг и авто-флаги у `ksThreadDefinition` есть, но тип резьбы (`outside`) там
только читается, а левой резьбы нет вовсе (`ksthreaddefinition.html`, `ithread_leftthread.html`). Профиль
`threads-minimal-v1` требует левую резьбу и правку параметров на месте, поэтому семейство ведётся тем
маршрутом, который покрывает все четыре режима целиком.

**Подтверждение - прочитанное, а не возвращённое.** `Update() = true` ничего не доказывает: обозначение не
меняет тело, поэтому объём и число граней здесь ОЖИДАЕМО совпадают до и после, а успех подтверждают
наличие объекта в дереве (коллекция `o3d_thread = 58`) и параметры, прочитанные из модели. Обратное
правилу уклонов (SM-12), где неизменный объём - признак отказа.

**Тип резьбы - из модели.** `IThreadsParameters.Internal` доступен только на чтение, поэтому контракт не
принимает внешняя/внутренняя входом: продукт выводит тип из базового объекта. Ответ отдаёт прочитанное
значение.

**Что не входит.** Коническая базовая поверхность, подгонка диаметра базового объекта
(`BaseObjectAdjustment*`), таблицы стандартов и подбор шага (`IThreadsParameters.ThreadStandardFileName`,
`IThreadDialogParam`), резьба отверстия SM-07 (`IHole3D.Thread`), `HideAllThreads` и показ на чертеже,
винтовая геометрия любого вида.

**LIMIT.** `IThreads.FindThread` и `IThread.ThreadFaces` документированы как новое v24, но отсутствуют в
интеропе установленной сборки 24.0.7.2919: обозначение ищется перебором `IThreads.Thread` по имени, грани
обозначения не читаются.

**Чем подтверждено.** `docs/04_KOMPAS_API_NOTES.md` §4.96; живая проверка на цилиндре r = 10, h = 40:
`d = 20`, `p = 2.5`, `L = 25` читаются обратно, объём 12566.3706 до и после, граней 3 → 3, автодиаметр
даёт 20, левая резьба читается `true`.

## <a id="thread-base-kind"></a>Резьба: вид базового объекта при чтении - `unknown`, а не определённая грань (наряд G10_THREAD, 20.10.2026)

**Вопрос.** Каким документированным маршрутом прочитать вид базового объекта обозначения - ребро или
грань - с объекта из коллекции `IThreads`.

**Документированный маршрут есть, но он отвечает не на тот вопрос.** `ithread_baseobject.html` объявляет
`BaseObject` указателем на `IModelObject`; вид модельного объекта даёт `IModelObject.ModelObjectType`
(`imodelobject_modelobjecttype.html`, тип `Obj3dType`, значения `o3d_edge`/`o3d_face` из
`obj3dtype.html`; `iedge.html` и `iface.html` подтверждают, что оба интерфейса наследуют `IModelObject`).
Приведения `is IEdge`/`is IFace` для этого негодны: грань-основание отвечает обоим.

**Измерено.** У обозначения, созданного на круговом ребре, `ModelObjectType` базового объекта отвечает
`o3d_face`. Продукт сам определяет базовую грань по ребру (`ksthreaddefinition.html`: «если базовый
объект - ребро, базовая грань определяется автоматически»), поэтому `BaseObject` хранит ГРАНЬ, а форма,
заданная при создании, в модели не сохраняется.

**Решение.** Чтение отдаёт `base_kind = unknown` и называет причину в `unverified_aspects`
(`thread_base_kind_unknown`); описание `kompas_create_thread` это говорит клиенту. Ответ СОЗДАНИЯ
по-прежнему отдаёт форму из запроса - она достоверна, потому что её задал вызывающий. Отдавать
определённую грань вместо ребра нельзя: клиент принял бы её за ту форму, которую создал.

**LIMIT.** Различить обозначение, созданное по ребру, от созданного по грани, чтением нельзя:
`IThreads.FindThread` («найти обозначение резьбы, созданной на грани», `ithreads_findthread.html`) в
интеропе установленной сборки отсутствует. Если он появится, `base_kind` при чтении можно будет
восстановить.

**Чем подтверждено.** `reference/kompas-sdk-v24/docs-wire-20261020-threads-kind/` (проводная выгрузка 7
страниц, `wire-report.json`), живая проверка 20.10.2026: создание по ребру - `base_kind = edge` в ответе
создания, чтение - `unknown`; то же для создания по грани.

## <a id="hole-extended-modes"></a>Отверстия: расширенные режимы SM-07 - что документировано, что измерено (наряд E4_RESEARCH, 29.10.2026)

**Вопрос.** Какие режимы отверстия сверх трёх, уже работающих в продукте (`blind_flat`,
`through_counterbore`, `through_countersink`), имеют документированный ПРОГРАММНЫЙ маршрут и что
именно они снимают с тела.

**Документированные маршруты (все - API7, один объект).** Отверстие создаётся `IHoles3D.Add()`
(`iholes3d_add.html`), режим задаётся тремя свойствами `IHole3D`: `HoleType` (`ihole3d_holetype.html`,
перечисление `ksHoleTypeEnum` - 0 простое, 1 с цековкой, 2 с зенковкой, 3 с цековкой и зенковкой,
4 коническое, 5 из библиотеки), `EndFaceType` (`ksEndFaceTypeEnum` - 0 плоский, 1 конический,
2 сферический) и `DepthType` (`ksDepthTypeEnum` - 0 на расстояние, 1 через все, 2 до объекта).
Параметры режима отдаёт `IHole3D.HoleParameters` (`ihole3d_holeparameters.html`): само свойство
ТОЛЬКО ДЛЯ ЧТЕНИЯ, но возвращаемый интерфейс пишущий - «в зависимости от типа отверстия возвращаются
интерфейсы `ISpotfacingHoleParameters`, `ICountersinkHoleParameters`,
`ICountersinkSpotfacingHoleParameters`, `IConicHoleParameters`, `ILibraryHoleParameters`», у каждого
свои `Set*`. Размещение - `IHoleDisposal` (`iholedisposal*.html`): `BaseSurface`, `Perpendicular`,
`Direction`, `DirectionObject`, `Vector`, `OffsetType`, `ProcessCanopy`, `AssociationVertex`,
`Point3DParamSurface`.

**Измерено** (плита 40×30×20 = 24 000 мм³, верхняя грань z = 20; 33 строки,
`docs/acceptance/evidence/20261029-e4-probe-2c35444/probe-e4.json`):

- **Сферическое дно (`ksEFSphere`) - маршрут есть, число точное.** Глухое Ø10×10 со сферическим дном
  снимает 1047.198 мм³, что равно цилиндру (785.398) плюс полусфера радиуса 5 (261.799) с точностью
  1e-6. `EndFaceType` пишется до `Update()` и читается обратно.
- **Коническое по углу (`ksHTConic` + `ksCNAngle`) - маршрут есть, число точное.** Угол 30° читается
  обратно как 30, диаметр ПРОИЗВОДНЫЙ (прочитан 31.436), снято 10 824.558 мм³ против усечённого конуса
  по прочитанному диаметру и половине угла - совпадение в пределах 0.1 %. Значит записанное число -
  ПОЛНЫЙ угол при вершине, а в формулу усечённого конуса он входит половиной (`tan(угол/2)`); первая
  редакция этой строки называла записанное значение полууглом, что противоречит формуле самого замера.
- **Коническое по диаметру (`ksCNDiameter`) - маршрут есть, но угол не пишется.** Записанные 30°
  читаются как 0, и режим вырождается в цилиндр: снято 1570.791 мм³ = ровно π/4·10²·20. Вывод: для
  конуса годен только режим по углу; «диаметр + угол» на этом маршруте не выражается.
- **Цековка с зенковкой (`ksHTCounterdrill`) - маршрут есть, модель по трём числам не подбирается.**
  Пилот Ø10 сквозной, выточка Ø18×4, устье Ø22 при 90°: снято 3568.849 мм³. При устье, равном выточке
  (Ø18), снято 2592.861 мм³; при выточке, равной пилоту, - те же 3568.849. То есть выточка перестаёт
  влиять, как только устье шире неё, а разница 975.988 мм³ приходится на конус. Простая формула
  «кольцо выточки + усечённый конус» даёт 2643 мм³ и с замером не сходится, поэтому приёмочная
  проверка этого режима сравнивает прочитанные параметры и ОПОРНЫЙ замер на своей фикстуре, а не
  замкнутую формулу.
- **Глубина до объекта (`ksDTObject`) - молчаливый приём.** Без `DepthVertex`/`DepthFace` ядро
  отвечает `Update() = true` и не снимает ничего (0 мм³). Это тот же класс дефекта, что «нулевой объём
  после перемещения» в E5: отказ обязателен, иначе клиент получает успех без геометрии.
- **Отверстие из библиотеки (`ksHTLfrLibrary`) - маршрут есть, результата без файла нет.**
  `ILibraryHoleParameters.FileName` принимается, `Update() = true`, снято 0 мм³, `VariablesCount = 0`:
  без годного фрагмента библиотеки режим - пустая операция. Нужен документ библиотеки как вход.
- **Направление.** По умолчанию и при `Direction = true` материал СНИМАЕТСЯ; при `Direction = false`
  не снимается ничего (0 мм³) при `Update() = true`. Направление - вход, а не украшение: проверять
  надо объём, а не код возврата.
- **Прочие члены `IHoleDisposal`.** `ProcessCanopy` и `Direction` принимаются и читаются обратно,
  `DirectionObject` без объекта - `null`. `Perpendicular` используется продуктом и раньше.

**Резьба у отверстия - только чтение.** `IHole3D.Thread` (`ihole3d_thread.html`) объявлен «доступно
только для чтения», сеттера в справке нет вовсе (отрицательный контроль: `ihole3d_setthread` - 404).
`ShowThread` пишется. У обычного отверстия `Thread` уже отдаёт объект `IThread`, поэтому «есть
объект» не значит «резьба задана». Обозначение задаётся отдельным признаком резьбы
(`docs/decisions/adapter-features.md#thread-route`), а не отверстием.

**Что не входит и почему.** Массив отверстий - в снятом наборе страниц маршрута нет (коллекция
`Holes3D` даёт только `Add()` по одному); массив - отдельное семейство признаков, в съёмку E4 не
входил. Несколько отверстий из одного эскиза - `IHole3D` не принимает эскиз ни одним членом из
снятого набора. Произвольное положение через `AssociationVertex` - маршрут документирован, но
требует точечного объекта в модели; в E4 не измерялся, кандидат отдельного наряда.

**LIMIT.** Числа выше сняты на одной фикстуре (плита 40×30×20, верхняя грань +z). Для цековки с
зенковкой зависимость от толщины не измерялась: на плите 20 мм конус упирается в сквозной пилот.

**Чем подтверждено.** `reference/kompas-sdk-v24/docs-wire-20261029-e4/` (195 страниц набора, 24 по
ссылкам, 6 отрицательных 404, `wire-report.json`), проба `scripts/probes/e4/`, живой прогон 29.10.2026
на коммите `2c35444`: 33 строки - 19 PASS, 13 MEASURED, 1 FAIL (молчаливый приём `ksDTObject`).

### Реализация двух режимов в `kompas_hole`: `blind_sphere` и `through_conic` {#hole-sphere-conic-impl}

**Решение.** Оба режима - ВЕТКИ существующего `kompas_hole`, а не новый инструмент: контракт тот же
(`mode` + поля режима), изменения только добавляющие (MINOR), прежние три режима не меняются ни
входами, ни ответами.

- `blind_sphere` - тот же маршрут, что `blind_flat`, отличающийся ОДНИМ членом: `EndFaceType =
  ksEFSphere` вместо `ksEFFlat` (`TryCreateBlindFlat(..., sphericalBottom: true)`). Дно - часть
  режима, а не параметр вызывающего: запись `ksEFFlat` на сферическом отверстии молча сделала бы его
  плоским.
- `through_conic` - `ksHTConic` + `DepthType = ksDTReachThrough` + `IConicHoleParameters`
  (`ConicType = ksCNAngle`, `ConicAngle`). Записанное число - ПОЛНЫЙ угол при вершине; верхний
  диаметр производен и отдаётся только для чтения (`conic_diameter_mm`). `ksCNDiameter` не
  выставляется никогда: он читает угол обратно как 0 и снимает цилиндр.
- **Режим читается по дну.** `ksHTBase` общий у плоского и сферического глухого, поэтому режим
  существующего признака определяется по `HoleType` И `EndFaceType`; иначе правка сферического
  отверстия шла бы маршрутом плоского. В ответ чтения добавлено `end_face` (`flat`/`cone`/`sphere`)
  рядом с вендорским `end_face_type`.
- **Правка** - своим маршрутом каждого режима (`TryWriteConic`, `TryWriteBlindFlat` с дном). У
  выбора записи больше НЕТ ветки `default`, пишущей зенковку: режим без своей ветки отвергается
  `CAPABILITY_UNAVAILABLE`, а не пишется методом соседа.
- **Страж нулевого съёма** не заводился заново: он общий и стоит на пути создания ДО режимных
  веток (`HoleEffectPolicy`), поэтому покрывает оба новых режима по построению. Откат операции при
  срабатывании не выполняется - ответ несёт `feature_ref` оставшегося признака для
  `kompas_delete_feature`; это прежнее поведение всех пяти режимов, а не новое сужение.
- **Поле контракта** `conic_angle_deg` заведено и в правке (`kompas_update_feature`): оно внесено в
  общую таблицу семейственных полей, в перечни чужих полей B5/вращения/массива и в схему, иначе
  вызов на чужом признаке был бы принят и проглочен.

**Чем подтверждено.** Приёмка группы `HO` (`scripts/mcp-smoke.py`): `HO.27…HO.29` - сферическое дно
против `π·r²·h + ⅔·π·r³`, чтение `end_face = sphere`, правка глубины, `save→close→reopen`;
`HO.30…HO.33` - конус на 30° и 60° против усечённого конуса по ПРОЧИТАННОМУ диаметру и полууглу
(допуск 0.5 %), правка угла, `save→close→reopen`; `HO.34` - угол вне (0; 180) и чужие поля режима
отвергнуты до мутации при неизменном объёме; `HO.35` - массив 2×1 над признаком `blind_sphere` даёт
ровно вдвое больший съём.

### Режим `through_counterdrill`: модель съёма вместо опорного замера {#hole-counterdrill}

**Вопрос.** Техлид отклонил приёмку `E4_RESEARCH` по В1: строка, сравнивающая съём с числом,
которое сама же и сняла, ничего не доказывает. Режим `ksHTCounterdrill` выставляется в контракт
только если съём сведён к модели по геометрии, сходящейся на НЕСКОЛЬКИХ наборах входов.

**Документировано.** `ICountersinkSpotfacingHoleParameters` (`icountersinkspotfacingholeparameters_*`)
имеет РОВНО три члена: `SpotfacingDepth` («Глубина цековки»), `SpotfacingCountersinkDiameter`
(«Диаметр цековки/зенковки») и `CountersinkAngle` («Угол конуса зенковки»). Отдельного диаметра
зенковки в интерфейсе НЕТ - диаметр один на выточку и зенковку. Тип - `ksHTCounterdrill = 3`
(«С цековкой и зенковкой», `ksholetypeenum`). Где по справке стоит зенковка - на опорной грани или на
дне цековки - страницы не говорят: это решено замером.

**Модель найдена.** Съём равен сумме трёх тел: сквозной пилот `π·r²·T` (T - толщина плиты), кольцо
выточки `π·(R²−r²)·h`, и усечённый конус от радиуса выточки R до радиуса пилота r с высотой
`h_k = (R − r)/tan(угол/2)`, из которого вычтен цилиндр пилота на той же высоте. Конус начинается на
ДНЕ выточки, а записанный угол - ПОЛНЫЙ угол при вершине.

- **Отвергнутая гипотеза:** тот же конус, отсчитанный от ОПОРНОЙ ГРАНИ (интеграл по толщине). Она
  завышает съём на 10-28 % на всех наборах - именно она в первой редакции пробы дала вывод «одной
  формулой по трём числам не описывается».
- **Измерено** (`scripts/probes/e4/`, 14 наборов: две толщины плиты 20 и 30 мм, пилоты Ø8/Ø10/Ø12,
  выточки Ø18…Ø26, глубины 2…6, углы 60/90/120): модель совпала с замером во ВСЕХ 14 наборах,
  отклонение ниже точности печати (0.000 %), параметры читаются обратно как записаны. Число граней
  после построения - 9 во всех наборах.
- **Вырождения.** Выточка не шире пилота снимает ноль, а конус вырождается: отказ по имени
  `counterbore_diameter_mm`. Глубина выточки ≤ 0 - отказ по `counterbore_depth_mm`. Угол вне (0; 180)
  - отказ по `countersink_angle_deg`. Второй диаметр (`countersink_diameter_mm`) НЕ принимается: ядро
  его не читает, и приём означал бы выдать за применённый параметр, которого нет.

**Решение.** Режим `through_counterdrill` - шестая ветка существующего `kompas_hole`, изменения
контракта только добавляющие (значение перечня `mode`). Поля переиспользованы: `counterbore_diameter_mm`
(диаметр выточки, он же диаметр зенковки), `counterbore_depth_mm`, `countersink_angle_deg`. Новых
полей нет. Маршрут - `Api7Hole.TryCreateCounterdrill` / `TryWriteCounterdrill`; чтение заполняет
`counterbore_diameter_mm`/`counterbore_depth_mm`/`countersink_angle_deg` из того же интерфейса;
правка идёт своим методом, ветки `default` у выбора записи нет. Страж нулевого съёма - общий
`HoleEffectPolicy`.

**Чем подтверждено.** Проба `scripts/probes/e4/` (14 наборов) и приёмка группы `HO`:
`HO.36`/`HO.37` - съём против модели на наборах, НЕ участвовавших в подборе (допуск 0.5 %);
`HO.38` - правка глубины выточки с пересчётом против модели; `HO.39` - `save→close→reopen` с теми же
параметрами и съёмом; `HO.40` - отказы по именам полей при неизменном объёме; `HO.41` - удаление
признака возвращает объём плиты.

**LIMIT.** Модель проверена на сквозном пилоте и на плоской опорной грани. Глухое отверстие с
выточкой и зенковкой, наклонная опорная грань и конус, доходящий до противоположной грани, не
измерялись; при таком входе модель завысит съём, и ожидание вызывающего не сойдётся.

## <a id="hole-conic-position"></a>Положение конического отверстия читается с конической грани (CLIENT_FINDINGS_0_13_0, 06.11.2026)

**Что было.** Проверка положения оси отыскивала ЦИЛИНДРИЧЕСКУЮ грань запрошенного диаметра
(`ksCylinderParam`). У `through_conic` такой грани нет: вход режима - сам конус. Поэтому на ВЕРНОЙ
геометрии ответ давал `position_applied.passed = false` («осей Ø12 на теле нет»), `center_mm` оставался
пустым, а в `unverified_aspects` стояли `hole_placement_not_checked` и `geometry_not_confirmed` -
ложный отрицательный в проверке. Геометрия при этом была верна: боковая поверхность и снятый объём
совпадали с формулой усечённого конуса до 1e-12 (измерение клиента).

**Что решено.** Ось читается с грани ВХОДА, и для конического режима это коническая грань: DOC
`kssurface_iscone.html` (тип поверхности), `kssurface_getsurfaceparam.html` (для конуса -
`ksConeParam`), `ksplacement.html` (перечисляет `ksConeParam::GetPlacement`),
`ksplacement_getorigin.html` и `ksplacement_getvector.html` (`type > 1` - ось OZ локального кадра).
Измеренный `ksConeParam.radius` с диаметром входа НЕ сверяется: он не равен радиусу устья, поэтому
конус выбирается не по радиусу, а сверяется ТОЧКА оси - `details` отказа называет вид грани
(`axis_face`). Сравнение вынесено в чистую функцию `FacePlacementMatch.AxisOriginAt` (допуск 0.5 мм),
чтобы отрицательная ветка проверялась тестом, а не только положительной клеткой прибора.
Модификации без цилиндра входа ровно один: `through_conic`. У выточки, зенковки
(выточка-зенковка) и глухого со сферическим дном цилиндр запрошенного диаметра читается, и эти
режимы проверяются прежним маршрутом (строки `HO.1`-`HO.3`).

**Чем подтверждено.** Строка `HO.42` группы `--hole-only` (плита 60x40x10, `through_conic` Ø12 30°,
смещение на плоскости опорной грани: `position_applied.passed = true`, `center_mm` совпал с заданной
точкой, `hole_placement_not_checked` в непроверенном не осталось) и модульные тесты
`HoleAxisPositionTests` (положительная клетка, сдвинутая ось, граница полосы, непрочитанная ось).
Прежние клетки `HO.30`-`HO.33` (угол, диаметр, объём, переоткрытие) не менялись и остались зелёными.

**Уровень - исправление без изменения контракта** (схемы инструмента не менялись; поменялись ответ и
описание). `details` отказа при чужой грани назвал вид грани (`axis_face`) и переименовал
`cylinders_of_diameter`/`cylinder_extent_mm` в `axes_of_entrance`/`axis_extent_mm`.

## <a id="conic-side"></a>Сторона конуса `through_conic` документированным параметром не задаётся (06.11.2026, наряд `CLIENT_FINDINGS_0_13_0_DSH`)

**Что измерено.** Плита 60x40x10, опорная грань z=10, `diameter_mm=12`, полный угол 30°: круговое
ребро на ПРОТИВОПОЛОЖНОЙ грани (z=0) имеет радиус 6 (D=12), на опорной - 8,679491924311227
(D=17,358983848622454 = 12 + 2·10·tan15°). Конус расширяется К опорной грани, то есть `diameter_mm`
лежит на грани, противоположной опорной. Площади граней и снятый объём совпали с аналитикой; по
объёму ориентацию установить нельзя - усечённый конус с теми же радиусами снимает его одинаково в
обе стороны, поэтому читались рёбра.

**Почему не приведено к прежнему описанию.** У `IHole3D` нет члена направления конуса
(`ihole3d_propers.html`: ось, диаметр, глубина, тип дна, угол дна, параметры, резьба).
`IConicholeParameters` даёт ровно два режима: `ksCNDiameter` - «по диаметру верхнего основания», и
`ksCNAngle` - «по углу» (`ksconictypeenum.html`). В режиме диаметра угол не записывается (измерено
раньше и записано в описании режима: «читает угол как 0 и снимает цилиндр»), поэтому задать ОБА
числа - диаметр на опорной грани и угол - документированным способом нельзя: у сквозного конуса
свободны два числа, а конец, к которому привязан диаметр, задаёт ядро.

**Решение.** Описание поля и режима приведено к измеренному: `diameter_mm` - диаметр на грани,
противоположной опорной, диаметр опорной грани ПРОИЗВОДЕН (D + 2·h·tan(угол/2)) и читается у
признака (`kompas_get_feature`, `conic_diameter_mm`). Строка прибора - `HO.42` (по круговым рёбрам,
не по объёму).

## <a id="chamfer-on-other-edge-snapshot"></a>Фаска на другом ребре: отказ называет состояние до вызова, появившиеся грани и числа (наряд CH30_EDGE_SOAK_0_14, 08.11.2026)

**Что было.** Отказ `chamfer_on_other_edge` называл запрошенное ребро, число плоских граней и признак,
оставшийся в дереве. Отличить по нему три разные причины было нельзя: разрешение ссылки ушло не в то
ребро, топология изменилась между чтением и вызовом, или ядро само поставило фаску на другое ребро (в
том числе во время контрольного перестроения). Разбор требовал ПОВТОРА отказа, а он редок: три отказа
за месяц (`c62bd18` 13.10.2026, `b4f62bb` 07.11.2026, `8d9e74e` 08.11.2026) при неизменном коде этой
области.

**Что решено.** `details` отказа дополнены снимком, который читается из ОДНОГО ответа:
- `requested_edges` - вершины запрошенного ребра, прочитанные с модели ДО `Entity.Create()`; это
  называет поле `requested_vertices_source` («не из запроса клиента»);
- `new_faces` - плоские грани, которых на теле НЕ БЫЛО до вызова: точка и нормаль плоскости, площадь,
  вершины рёбер каждой такой грани;
- `revision_before` / `revision_after` и `edge_count_before` / `edge_count_after` - замеры до мутации
  (запись `FeatureCallSnapshot`), после мутации они невозвратимы;
- `feature_name` рядом с `feature_ref`: признак назван и именем, и ссылкой для удаления.

**Почему грани, а не ребро.** Ребро, на которое легла фаска, СЪЕДЕНО фаской и как ребро больше не
существует: искать «ребро, чьи смежные грани отсечены», после мутации нечего. Место называют плоскость
появившейся грани (катеты известны, поэтому плоскость однозначно задаёт угол) и вершины линий стыка
этой грани с соседями: у Г-пластины `(48,-40)` и `(50,-38)` вместо запрошенного `(50,-40)`. Признак
«грани не было до вызова» - чистое правило `EdgeSurfaceMatch.SamePlane` (нормали параллельны, смещение
совпало, знак нормали не важен), тест `SamePlane_IgnoresTheNormalSign_ButNotAnOffset`.

**Чем проверено без ожидания отказа** (принудительный отказ локальной правкой условия, НЕ коммитилась):
на `CH29` и `CH30` снимок заполняется - `requested_edges` даёт вершины запрошенного ребра, `new_faces` -
одну грань с четырьмя рёбрами и площадью 28,284271247461902 (катеты 2x2, длина 10), `revision_before` 5
-> `revision_after` 6, рёбер 18 -> 21 (фаска добавляет три). Там же проверена §1.4 наряда: отказ
называет признак, и `kompas_delete_feature` по нему возвращает объём пластины 68000. Для этого в
приборе заведена строка `CH30d`: она появляется ТОЛЬКО когда отказ случился (постановка отказа без
КОМПАСа не воспроизводится) и судит отдельно от `CH30`, который судит прилегание.

**Что серия повторов дала и чего не дала.** 100 повторов `--chamfer-only` на Release-сборке чистого
коммита `c8f9fa7` (7100 строк приёмки, каждый повтор - свой свежий сеанс): отказ
`chamfer_on_other_edge` не поймался НИ РАЗУ, то есть частота ниже ~3 %. Поймался один отказ того же
класса в другом обличье - `CH29` на 29-м повторе: `GEOMETRY_FAILED`/`feature_error`,
`object_error = 54`, а сверка перестроения назвала объём 67980 -> 68000. То есть фаска, ПРИМЕНЁННАЯ при
создании, после контрольных перестроений с тела ушла, и признак остался с ошибкой ядра. Это то же
место, где исторические отказы `CH30` теряли ребро: контрольное перестроение
(`ksDocument3D.RebuildDocument`, `SettleAfterMutation`) пересчитывает признак, и результат пересчёта
уже не тот, что был применён.

**Где живёт.** `Api5Session.EdgePlacement`: `FeatureCallSnapshot` (ревизия, плоскости и число рёбер до
вызова), `PlanarFaces` / `NewPlanarFaces` / `FaceEdgeVertices` (появившиеся грани), `EdgeLineOf` (общие
вершины ребра для запрошенного ребра и для рёбер грани), `BodyEdges` / `BodyEdgeCount` (число рёбер,
дедупликация по COM-тождеству - тот же маршрут, что у `kompas_read_topology`). Снимок берётся в обеих
ветвях `kompas_chamfer`; во второй ветви («расстояние и угол») строки рёбер читались ПОСЛЕ создания
признака - перенесены до, как в первой.

## <a id="hole-settle"></a>Отверстие: «изменения нет» утверждается только на остановившейся модели (наряд HOLE_SETTLE_0_14, 09.11.2026)

**Что было.** В зачётном `--all` на `209cb67` третье отверстие `MANIA.06.create` (Ø14 `blind_flat`, 30)
вернуло `NO_GEOMETRY_CHANGE`: `Update() = true`, `object_error = 0`, объём `109274.271691286` →
`109274.271704766` (+1.3e-5), граней 26 → 26, признак остался в дереве. Четвёртый вызов снял
`2·769.6902`, то есть материал третьего отверстия ушёл НЕ на его вызове, а на следующем перестроении.

**Что измерено по ответу.** Отказ нёс `rebuild_settlement` = `rebuild_repeated (было 108504.5815, стало
109274.2717, перестроений 2)`, и это числа не того движения, которое предполагалось. `108504.5815` =
`109274.2717 − 769.6902`, то есть СОСТОЯНИЕ С ПРИМЕНЁННЫМ ОТВЕРСТИЕМ: собственное перестроение операции
сняло материал (объём до вызова `109274.2717`). Затем ПЕРВОЕ контрольное перестроение вернуло объём
обратно на `109274.2717` - отверстие с тела ушло, - а второе дало то же число, и «два чтения подряд
совпали» приняло это за устойчивое состояние. Контрольное перестроение доводило объём ВВЕРХ, чего
применение признака сделать не может: оно не применяло отверстие, а отменяло его.

**Что решено.** Три правки, все на одном маршруте сверки:

1. **Сверка повторяет ТОТ ЖЕ маршрут, что и мутация.** `RebuildApi7AndSettle` раньше повторял только
   `ksDocument3D.RebuildDocument()`, а модель API7 строит `IPart7.RebuildModel(true)`; теперь оба вызова
   повторяются вместе (`Api7Bridge.RebuildModel` + `RebuildDocument`) - маршрут тот же, что применяла
   сама операция. `DOC: ipart7_rebuildmodel.html` («RebuildModel - Перестроить модель»),
   `DOC: ksdocument3d_rebuilddocument.html` («RebuildDocument - Перестроить документ-модель»). Новых
   вызовов не введено.
2. **Направление мутации - часть правила остановки.** У мутации, которая только СНИМАЕТ материал,
   построенное состояние - то, где снято всё, что сверка когда-либо видела. Чистое правило
   `RebuildSettlement.Acceptable(direction, lowest, observed)` (с `SettleDirection.RemovesMaterial`)
   запрещает принимать чтение ВЫШЕ самого низкого из наблюдённых: такое чтение потеряло эффект операции,
   как бы неподвижно оно ни было. `RebuildSettlement.Lowest` ведёт минимум по всем чтениям сверки.
3. **Вердикт «изменения нет» - только на остановившейся модели.** `HoleEffectPolicy.Evaluate` получает
   признак устойчивости от сверки (`LastRebuildSettlement`). Те же два числа на неустойчивом состоянии -
   новый вердикт `EffectUnsettled`: отказ `VERIFICATION_FAILED` с `details.code =
   hole_effect_unsettled`, где `NO_GEOMETRY_CHANGE` утверждал бы неподвижную модель, а она не
   остановилась. Снятый материал на неустойчивом состоянии отказом не становится: уровень и так ниже, а
   признак неустойчивости назван своими пометками.

**Снимок в ответе.** Отказ несут объём и грани до вызова и после, `api7_update_returned`,
`object_error`, `feature_in_tree` и `feature_ref`, плюс объём сразу после собственного перестроения
операции (`rebuild_baseline_volume_mm3`) и объёмы после КАЖДОГО контрольного (`rebuild_readings_mm3`).
Тот же снимок сверки (базовое чтение, чтения, устойчивость) добавляет общий путь отказа мутаций -
`CommandDispatcher.WithRebuildSettlement`, поэтому отказ любой операции, где сверка сработала, разбирается
по ответу, без повтора.

**Чем подтверждено.** Модульные тесты на подменённых числах:
`HoleSettle_TwoAgreeingReadingsOnTheReturnedState_AreNotAccepted` (измеренная траектория - сверка не
останавливается), `HoleSettle_RebuildThatAppliesThePendingRemoval_IsAccepted` (случай `REBUILD_SETTLE`:
`110813.6521 → 110043.9619` остаётся принятым), `Acceptable_RefusesAReadingAboveTheLowestTheSettleSaw`,
`Lowest_KeepsTheSmallestReading_AndToleratesAnUnreadOne`, `UnchangedOnAnUnsettledState_IsAnUnsettledRefusal`,
`RemovalOnAnUnsettledState_IsStillNotARefusal`. Строка прибора для самой постановки отставания не
заводилась: она - состояние ядра, а не вход, и постановка не воспроизводится по заказу; ту же четвёрку
отверстий прогоняет `MANIA.06.create`, и она проходит.

**Чего это не закрывает.** Направление известно только у отверстия (`SettleDirection.RemovesMaterial`):
у остальных мутаций оно не передаётся, и там действует прежнее правило остановки (`SettleDirection.Any`) -
`LIMIT`. Причина, по которой ядро снимает уже применённое отверстие на контрольном перестроении, этими
измерениями не установлена; продукт называет состояние и траекторию, а не объясняет ядро.

**Что снимок исторического отказа говорит о причине.** В снимке `8d9e74e` сверка перестроения несла
`rebuild_repeated ... было 68020, стало 67980, перестроений 2`: фаска встала на входящее ребро (материал
ДОБАВЛЕН, 68020), а к устойчивому состоянию модель пришла с 67980 - со снятым материалом, то есть на
выпуклом угле. Значит в том отказе ссылка на ребро была верна перед вызовом, а перенос произошёл на
перестроении. ПРИЧИНА пересчёта (почему ядро разрешает ребро иначе после `RebuildDocument`) этим не
установлена: прямой опыт `--fillet-rebuild` (120 холодных опытов, `docs/decisions/probes.md#fillet-rebuild`)
сдвига не воспроизвёл ни в одной постановке. Продукт в обоих исходах отвечает честно:
`chamfer_on_other_edge` либо `feature_error` с названным признаком и советом удалить.

## <a id="rotated-new-body-bounds"></a>Габарит НОВОГО тела вращения назван отдельно (29.11.2026)

**Измерено заказчиком** (карточка 05 отчёта «Aurender CM5», `#4330`/`#4337`): `kompas_rotated`
`operation=base`, `angle_deg=90`, одни и те же точки оси в прямом и обратном порядке дали один объём и
одну сторону сектора, а `bounds_mm` был габаритом ВСЕЙ детали из 12 тел и различия показать не мог.

**Что было неверно.** `Rotated()` читал `SafeBounds(part)` - габарит ГЛАВНОГО тела
(`ksPart.GetMainBody`), а не того тела, которое создал признак. В многомтельной детали это разные
величины, и по `bounds_mm` сторону сектора сравнивать нельзя.

**Решение.** В ответе два габарита и у каждого названа область: `bounds_mm` - главное тело,
`new_body_bounds_mm` - тело, которое создал вызов (`base`) или единственное тронутое (`boss`, `cut`),
взятое из поимённых снимков тел (не по индексу: коллекция переупорядочивается). Если тела не
сопоставлены однозначно, поле `null` - «не прочитано», а не «нулевой габарит»; это названо проверкой
`new_body_bounds_read` и в `unverified_aspects`.

**Порядок точек оси сторону не задаёт.** ИЗМЕРЕНО на v24 и v25 (проба `scratch/probe-axis-order.py`):
при `angle_deg=90` те же точки оси в обратном порядке дают тот же объём (1178.0972450961724 мм³) и тот
же габарит нового тела; `direction=middle_plane` сектор двигает. Обещание «порядок точек задаёт
направление оси» снято из описания, сторону задаёт `direction`.

**Доказательство.** Строка `AUR.05.axis_order` группы `--aurender-bugs-only`: профиль на XOZ, клин
90°, две детали с переставленными точками оси; `new_body_bounds_mm` совпадает с габаритом тела из
`kompas_list_bodies` и НЕ меняется при перестановке.

## <a id="body-set-outcome"></a>Исход по телам у приклеивающего признака классифицируется (29.11.2026)

**Измерено заказчиком** (карточка 13, `#3168`): `kompas_loft` приклеил участок к телу 58-тельной
детали; тел стало 57, объём вырос на 60 960 мм³, статус `succeeded`, а проверка `body_count_kept` -
`passed=false`. Слияние тела при приклейке - допустимый результат ядра, а не ошибка вызова, и клиент
читал успех рядом с непройденной проверкой как противоречие.

**Причина.** Критерий был `bodiesAfter >= bodiesBefore && (bodiesAfter > bodiesBefore || volumeGrew)`:
уменьшение числа тел при выросшем объёме он считал провалом.

**Решение.** Чистое правило `KompasMcp.Domain.Geometry.BodySetRule` классифицирует набор тел по
МАТЕРИАЛУ, а не по счётчику: `Glued` (тела сохранены, материал добавлен), `Merged` (тел стало меньше,
объём вырос - слияние), `Split` (появилось новое тело), `Stalled` (объём не вырос: признак до тела не
дошёл), `Unread` (объём не прочитан). Первые три - успех; `Stalled` оставляет проверку непройденной и
добавляет `warnings` с причиной, потому что признак ядро всё-таки построило и отказ «не создано» был
бы неправдой. Имя проверки `body_count_kept` сохранено (его знает приёмка `CB27.3`), но `observed`
теперь называет класс исхода: без этого успех снова соседствовал бы с проверкой, из которой не видно,
что произошло.

**Доказательство.** Модульные `BodySetRuleTests` (слияние 58→57 с приростом - `Merged` и `passed`;
потеря тела без прироста - `Stalled`; рост внутри шума измерения - не материал; нечитаемый объём -
`Unread`), строка `CB27.3` требует названный класс в `observed`.

**Распространено на `rib` и `sweep` (наряд `AURENDER_MEASURE_FIXES`, 29.11.2026).** Отчёт
`CLIENT_BUGS_AURENDER_B` §7 назвал ту же формулировку у двух других приклеивающих признаков:
`Api5Session.Rib.cs` требовал `bodiesAfter == bodiesBefore`, `Api5Session.Sweep.cs` -
`bodiesAfter >= bodiesBefore`. Оба признака приклеивают материал к существующему телу, поэтому слияние
понижает счётчик при выросшем объёме - ровно карточка 13, только другим инструментом. Нужность
`BodySetRule` решена по смыслу правила, а не по новой постановке: измерять слияние специально не
потребовалось, потому что класс исхода уже держится измерением loft и модульными `BodySetRuleTests`.
Имя проверки `body_count_kept` сохранено (его знает строка `R1-07`), `observed` теперь называет класс и
объём до/после. Тексты описаний инструментов приведены к тому же смыслу: прежнее «число тел обязано
вырасти» у `sweep` противоречило приклейке.

**Ожидание называет ОБА класса (наряд `DEBT_ANSWER_TRUTH_0_19`, 07.12.2026).** У `loft` и `rib` ожидание
`body_set_outcome` говорило только о приклеивании, а на пустой детали наблюдение верно называло «появилось
новое тело» (F8.1 приёмки 0.18.0, строка `R1.loft_empty_part`): два текста одного ответа противоречили друг
другу. Ожидание вынесено в ОДНУ константу `BodySetRule.Expected` для `loft`, `rib` и `sweep` и называет все
классы, которые проверка фактически допускает: тела сохранены или слились (приклеивание) либо появилось новое
тело, в том числе на пустой детали. Смысл проверки не менялся - она и раньше пропускала `Split`; исправлен
только текст. Доказательство: модульный `BodySetRuleTests.ExpectationNamesBothAcceptedClasses`, строки `B5.*`
и `R1.*` - ожидание и наблюдение называют один класс.

## <a id="sweep-position-check"></a>Кинематическая операция: успех требует, чтобы тело начиналось в плоскости профиля (01.12.2026, наряд `CLIENT_BUGS_KMCP_A` п. 1)

**Что было.** Ответ `succeeded` при теле, построенном не на траектории: проверялись длина пути, число
тел и объём, положение тела не проверялось.

**Что измерено** (проба `scripts/probe-kmcp-a.py --item sweep`, КОМПАС v24.0.7.0, модель заказчика
`01-sweep-baseline`):

- сценарий 8° (траектория (42; 18,3595)→(47,35; 19,1114) на XY, сечение — круг R0,4 в (0; 18,3595) на
  YZ со смещением −42): тело X 47,0546…52,5160, Y −18,3982…−16,8541; ожидание по траектории
  X 41,9443…47,4057, Y 17,9634…19,5075; расхождение 36,36 мм. Объём (2,7156 мм³) и длина (5,4026 мм)
  при этом совпали.
- сценарий 20°: расхождение 22,81 мм.
- где стоит САМО сечение: выдавливание того же эскиза даёт X 37…42 и 42…47, Y −18,759…−17,959,
  Z ±0,4 — плоскость эскиза стоит на world `x=+42` (не −42), а локальная +Y эскиза смотрит в world
  **−Y**. Центр сечения в мировых координатах (42; −18,3595), траектория — (42; +18,3595)… : они НЕ
  пересекаются.

**Вывод.** Ядро строит тело, уводя сечение с плоскости профиля, когда профиль не стоит на траектории;
описание инструмента обещает движение сечения по траектории, поэтому ответ обязан это проверять.

**Что решено.** После построения габарит НОВОГО тела сверяется с плоскостью профиля: ось и |offset|
читаются с опоры эскиза (`ksSketchDefinition.GetPlane`, `ksPlaneOffsetDefinition`). Сторона плоскости
не утверждается — знак «своей нормали» базовой плоскости справка не документирует, а измерение дало
`x=+42` на запрос −42. Допуск — диагональ габарита профиля: сечение, повёрнутое ортогонально
траектории, выходит из своей плоскости не дальше собственного габарита. Расхождение — отказ
`GEOMETRY_FAILED` с числами, `partial_effects=true` и названным признаком для удаления.

**LIMIT.** Мировое положение траектории не читается: в плоскости эскиза действует система координат
ядра, и её соглашение справка не описывает. Поэтому проверяется плоскость профиля, а не сама
траектория; при слиянии с существующим телом нового тела не видно, и проверка названа непроведённой,
а не пройденной.

**Проверка числа тел.** Проверка `body_count_kept` переименована в `body_set_outcome`, а ожидание в ней
берётся из классификации `BodySetRule` («сохранены / слились / появилось новое тело»): при 1 → 2 она
больше не описывает приклеивание.

## <a id="hole-failure-snapshot"></a>Отказ отверстия несёт снимок вызова (наряд `DEBT_HOLE_FAILURE_SNAPSHOT_0_18`, 05.12.2026)

**Что было.** `kompas_hole` отказывал `GEOMETRY_FAILED` с `details.api7_failure` и текстом, но без
`details.failure_snapshot`. Отказ ядра на годном входе (`SR.mania20.control` на v25; серия и частота -
`DEBT_REVIEW_0_24_0`, `docs/decisions/kompas-v25.md#mania20-hole`) по
`AGENTS.md`, раздел «Отказ ядра КОМПАС», классифицировать было нечем: признак 1 (снимок) не выполнялся, а
сеанс к моменту разбора уже уничтожен, и параметры вызова (режим, диаметр, глубина, опорная грань,
смещения) в ответ не попадали.

**Ветки, которые теперь несут снимок** (все - `details.failure_snapshot`, ключ
`FeatureCreateFailure.DetailKey`): перенос опорной грани в API7; `IHole3D.Update()=false` при создании;
ошибка признака после создания (`object_error`); измеренный нулевой эффект (`NO_GEOMETRY_CHANGE` /
`EFFECT_SETTLED`-ветка); отказ записи параметров при правке; ошибка признака после правки; ось не на
запрошенной грани (`Api5Session.EdgePlacement.cs`). Прежние поля отказа не тронуты: `api7_failure`,
`code`, `object_error`, `feature_ref`, `revision_after`, `hole_mode`, объёмы и грани остаются на месте.

**Форма - своя, а не форма выдавливания.** `FeatureCreateFailure` получил `HoleObservation` и
`HoleSnapshot` рядом с `Observation`/`Snapshot`: у отверстия шесть режимов и свои поля (цековка,
зенковка, конус, смещения, опорная грань), а эскиза нет, поэтому форма выдавливания сообщала бы про
`sketch_state` и `direction_type` то, чего вызов не спрашивал. Инвариант тот же: один и тот же НАБОР
ключей на каждом отказе (21 ключ), а непрочитанное значение едет ПРИЧИНОЙ СТРОКОЙ, а не пропуском и не
нулём. Создание и правка собираются одной парой сборщиков адаптера, поэтому набор ключей у них не
расходится; «не задано» (у правки нет опорной грани и смещений, у сквозного режима нет глубины) и «не
прочитано» (маршрут не ответил) - разные формулировки.

**Что читается и в каком порядке.** `ClearKompasResult` вызывается ДО операции, `ReadKompasFailure` -
сразу после отказа и до любого другого чтения COM: три документированных маршрута (`ksReturnResult`,
`ksStrResult`, `IApplication.KompasError`) читают одно хранилище и каждый текст его очищает. Где отказ
не является отказом вызова (ошибка уже созданного признака, измеренный нулевой эффект, отказ до COM),
маршруты НЕ читаются, и каждый из пяти ключей несёт причину строкой: привязать последнюю ошибку сеанса к
такому отказу значило бы выдать чужое за своё.

**Порядковый номер операции** - счётчик сеанса `_holeOrdinal`, растёт на каждое создание и каждую правку;
вместе с `session_seconds` он отделяет «этот вход отвергнут» от «сеанс состарился» - то же различение,
что у снимка выдавливания.

**Приёмка.** Строка `HO.26s` группы SM-07 на том же входе, что `HO.26` (плита 120×80×32, глухое Ø6×8 на
боковой грани): отказ обязан нести снимок с параметрами вызова и номером операции; на v24 это ветка
ошибки признака (`object_error=32`), на v25 - измеренного нулевого эффекта, поэтому строка проверяет
обе. Строка `SR.<постановка>.control` теперь называет ОТКАЗ постановки: снимок есть - исход `NAMED`
(измерение «подавить → снять» не состоялось), снимка нет - `FAIL`; раньше отказ постановки был FAIL без
разбора, хотя по классу «отказ ядра» он приёмку не блокирует.

**Тесты.** `HoleFailureSnapshotTests` (9 проверок без КОМПАС): одинаковый набор ключей на создании,
правке и «ничего не прочитано»; точный список ключей; параметры создания и правки переживают сборку;
оба маршрута ошибки переживают; нулевой код - факт «кода нет», а не пропуск; непрочитанные маршруты
названы причиной отказа; страж формы считает проводку снимка по исходникам.

**Предел.** Снимок несёт параметры вызова, маршруты ошибки и номера сеанса, но не тело и не объёмы: то,
что прочитано о модели, публикуют соседние поля отказа, и дублировать их значило бы завести второй
источник правды. Набор ключей отличается от снимка выдавливания - построчно сравнивать снимки двух
инструментов нельзя (`LIMIT:`), общим остаётся инвариант формы и ключ `failure_snapshot`.

## <a id="hole-mode-word"></a>Слово режима отверстия - то же, что на входе (наряд `DEBT_ANSWER_TRUTH_0_19`, 07.12.2026)

**Что было.** Поле ответа `mode` и `details.failure_snapshot.mode` писали
`command.Mode.ToString().ToLowerInvariant()`: `blindflat`, `throughcounterbore`. Вход, контракт и описание
называют `blind_flat`, `through_counterbore`, поэтому клиент не мог сопоставить ответ со своим запросом без
собственной таблицы (находка F9.1 приёмки 0.18.0; строка долга 121).

**Решение.** Слово берётся из ТОЙ ЖЕ политики имён, которой контракт читает и пишет перечисления:
`KompJson.EnumName` = `JsonNamingPolicy.SnakeCaseLower.ConvertName(...)` - она же у
`JsonStringEnumConverter` в `KompJson.Options`. Второй таблицы имён нет. Смена ЗНАЧЕНИЯ поля ответа - MINOR до
1.0, названа в записи для заметок выпуска 0.19.

**Доказательство.** `EnumWireNameTests` сверяет МНОЖЕСТВО слов ответа с множеством значений `enum` свойства
`mode` опубликованной схемы `kompas_hole`: пропавший или лишний режим ломает тест. Строка приёмки `hole()`
сравнивает `result.mode` с `mode` запроса (`HO.1`-`HO.3`, `HO.5`, `HO.7p`), а `HO.26s` - `failure_snapshot.mode`
с тем же запросом.

## <a id="ordinary-ops-rebuild-stage"></a>Ступень отказа обычного скругления, фаски и отверстия (наряд `DEBT_REVIEW_0_25_0`, 27.12.2026)

**Что измерено.** Release `HEAD` `0c0a7490`; по 100 построений каждого вида на версию (`FL25`, `FL28`, `CH29`, `CH30`)
без следа и отдельные серии с временным следом; отверстие - `--suppress-repeat 40` (40 постановок `mania20`, в каждой
4 глухих Ø14×60 и цековка, плюс `b4m09`) на обеих версиях. След (не закоммичен; копия -
`docs/acceptance/evidence/20261227-debt-review-0-25-0c0a749/trace-code/`) писал результат после `Create()`/`Update()` и
после первого `RebuildDocument()`.

**Результат.** v24 без следа: FL25 7/100 (5 `feature_error`, 2 `fillet_on_other_edge`), FL28 2/100, CH29 5/100, CH30
1/100, всего 15/400; v25: CH29 8/100 (6 `chamfer_on_other_edge`, 2 `feature_error`), CH30 2/100, скругление 0/200,
всего 10/400. После `Create()` объём и прилегание верны; портит первый `ksDocument3D.RebuildDocument()` (у 14 из 15
отказов v24 опубликован верный `rebuild_baseline_volume_mm3`; серия со следом 16/400 дала `placement_code=null` после
`Create()` и неверное прилегание после перестроения). На v25 четыре `feature_error` с верным baseline; шесть
`chamfer_on_other_edge` - той же ступени, но чтение прилегания до перестроения подавляет отказы на v25 (0/400 против
10/400), поэтому прямой ступени нет. Отверстие: 40/40 постановок на обеих версиях, отказов нет; исторический отказ v25 -
`IHole3D.Update()=false` (код 130), до перестроения.

**Наблюдение (исправлено 28.12.2026).** Запись в файл между `Create()` и первым перестроением подавляет отказы на
v24: серия с записью 0/400 против 15/400 без следа; буферизованный след (пишется после перестроения) сохраняет частоту
21/400 без чтений. Чтение прилегания на v24 НЕ подавляет: с ним 16/400. На v25 то же чтение прилегания подавляет:
0/400 против 10/400 без следа. Поэтому частоту на v24 меряют серией без следа, на v25 - без следящих чтений;
ступень на v24 - буферизованным следом.

**Решение.** Обычное скругление и фаска: ступень та же, что у `FF.*`/`VR.*`; одна повторная попытка с доказанным
возвратом модели (удалить свой признак, доказать объём, грани, тела, состав дерева, заново найти ребро) назначается
строкой долга 178 и этапом `ORDINARY_FILLET_CHAMFER_RETRY_0_26`. Отверстие: остаётся классом «Отказ ядра КОМПАС» без
действия: в серии 40/40 отказов нет, а исторический отказ происходит на `Update()`, не на перестроении; условие возврата
- повторный отказ со снимком, показывающий другую ступень или заметную частоту.

**Итог наряда `ORDINARY_FILLET_CHAMFER_RETRY_0_26` (28.12.2026, код `6acb24c`, база `8497b2b5`).** Одна повторная попытка внутри вызова для обычного скругления (`Fillet`), фаски по двум катетам (`Chamfer`) и фаски по углу (`ChamferByAngle`); общий код - `EdgeOperationWithRetry` в `Api5Session.FilletRetry.cs`. Повторяются только `GEOMETRY_FAILED` с кодом `feature_error`, `fillet_on_other_edge` или `chamfer_on_other_edge`, когда признак создан и назван `feature_ref`; отказы до создания, `Create()=false`, `NO_GEOMETRY_CHANGE` и расхождение объявленного объёма не повторяются. Снимок до `Create()` (объём, число граней, тел, концы каждого запрошенного ребра) кладётся в `details.failure_snapshot` этих отказов и в `fillet_not_applied`/`chamfer_not_applied`, прежние поля сохранены; чтений/записей между `Create()` и первым `RebuildDocument()` не добавлено, число граней взято из уже прочитанного `CountFaces`. До удаления признака проверяется, что все запрошенные рёбра прямые и их концы прочитаны; иначе первый отказ остаётся, модель не трогается. Возврат доказывает существующий `TryDeleteAndProveRestored` (один свой признак, объём, грани, тела, дерево), затем каждое ребро находится заново по геометрии однозначно и в прежнем порядке (совпадающие рёбра двух тел - неоднозначность). Успех несёт предупреждение `fillet_retry`/`chamfer_retry` с кодом первой попытки; отказ второй называет обе и несёт снимок второй; ссылка и ревизия - от второй попытки, ссылка первой не выдаётся. У `ChamferByAngle` отказ `feature_error` теперь называет `feature_ref`. Пределы: только эти три кода и только прямые рёбра с прочитанными концами, одна повторная попытка; `NO_GEOMETRY_CHANGE` не повторяется; неподтверждённый возврат - отказ `*_retry_not_restored` с `partial_effects=true` и названным деревом после удаления.

**Числа.** Серии без следа, 100 построений на вид, Release `6acb24c`; «до» для первых четырёх видов - 27.12.2026 (`0c0a7490`), для фаски по углу - та же старая сборка 28.12.2026. v24 до: FL25 7 (5 `feature_error`, 2 `fillet_on_other_edge`), FL28 2, CH29 5, CH30 1, фаска по углу 6 (3/3), всего 21/500; после: 0/0/0/0/1 (повтор исправил), итоговых 0/500. v25 до: FL25 0, FL28 0, CH29 8 (6 `chamfer_on_other_edge`, 2 `feature_error`), CH30 2, фаска по углу 3 (`feature_error`), всего 13/500; после: 0/500, итоговых 0/500. Дополнительные серии того же кода поймали 10 отказов первой попытки на 480 построений (v25, фаска по углу 4 серии по 100: 1, 5 - 4 исправлено и 1 отказ второй с `feature_error` и снимком, 0, 1; два ребра 40+40: 3 - 2 исправлено, 1 `fillet_not_applied` с `NO_GEOMETRY_CHANGE`, по правилу не повторялся). Всего после: 11 отказов первой попытки, 9 успешных повторов, 2 итоговых отказа на 1640 построений; оба честные, со снимком, вход годный (≤2/1000). На 9 пойманных повторах после ответа выполнены перестроение, сохранение, закрытие, открытие: объём и прилегание прежние, в дереве один признак этого вида. Серия по 40 построений на двух рёбрах на v24 и v25: итоговых отказов 0; дополнительная серия v25 поймала 2 повтора (оба пережили reopen). Частота первой попытки в серии 100 на вид упала с 34/1000 до 1/1000: названо по правилу наряда; контроль старой сборки в тот же день дал 0/500 на v24 и 5/500 на v25, а тот же новый код в дополнительных сериях - 10/480, то есть падение относится к эпизоду стенда и не доказано как следствие кода.

**Исправление попытки 2 (28.12.2026, коммиты `015490f4` и `a0b791ee`, база `ff9563b0`).** Снимок отказа и возврат модели теперь явно охватывают несколько тел. Для одного тела `EdgeFailureSnapshot` берёт число граней и объём с обеих сторон одной функцией (`CountFaces`/`ReadVolume`, по результирующему телу) - раньше «после» числа граней читались обходом всех тел; порядок и состав чтений до `Create()` у одного тела не изменены. Для нескольких тел `ReadEdgeBodyStates` до `Create()` читает объём и число граней КАЖДОГО тела; чтений и записей между `Create()` и первым `RebuildDocument()` по-прежнему нет. Снимок кладёт строки `bodies` (`body_index`, `volume_before_mm3`, `volume_after_mm3`, `face_count_before`, `face_count_after`), верхние поля остаются по результирующему телу. Повтор при нескольких телах разрешён только при полном наборе значений каждого тела: если хоть одно значение не прочитано, повтора и удаления признака нет, остаётся первый отказ. `TryDeleteAndProveRestored` для нескольких тел сравнивает объём и число граней каждого тела, а не только результирующего; рёбра после возврата ищутся по всем телам (`AllBodyEdges`), совпадающие рёбра двух тел остаются неоднозначностью. Успешное предупреждение `fillet_retry`/`chamfer_retry` при снимке с `bodies` дополняется строкой `снимок первой попытки: ...` с объёмом и гранями каждого тела (схема и описание инструментов не менялись; новое только в открытом тексте `warnings`). Маршруты `kompas_update_*`, отверстие, `FF.*`, `VR.*` и поведение `*_not_applied` не менялись.

**Живые серии попытки 2 (Release `015490f4` и `a0b791ee`, без следа; доказательства - `docs/acceptance/evidence/20261228-ordinary-retry-015490f4/`).** Пластина 68000 + добавленное второе тело, ребро на втором (не базовом) теле. v24 и v25: по 100 `CH29` и 100 фаски по углу - 0 отказов первой попытки, 0 итоговых. Дополнительно 200 фаски по углу v25 на том же составе - 0. Серия с вторым телом-пластиной v25, фаска по углу 100 построений, `015490f4` - 4 отказа первой попытки (`feature_error`, `object_error=54`), все 4 исправил повтор, итоговых 0; до вызова у обоих тел 68000/8 граней, после успешного повтора у второго 67988.4529946/9, у первого без изменений. На `a0b791ee` та же серия (100+200) отказов не дала - частота меняется эпизодом стенда, как и в попытке 1. Контроль одного тела v25, фаска по углу 100: 3 отказа первой попытки, все исправил повтор, итоговых 0.

**Проверка мнимого дефекта `*_not_applied` на неглавном теле (измерено).** На обеих двухтельных деталях `ReadVolume` через `ksPart.GetMainBody()` вернул объём ОБОИХ тел: 72000 до `CH29` на добавленном теле и 71980 после, при этом тело 0 осталось 68000, тело 1 изменилось 4000→3980; `CountFaces` вернул 14→15. Вызов при этом успешен (`error=null`, `result.volume_mm3=71980`), то есть `*_not_applied` и сверка объёма ложного ответа здесь не дали: «главное» тело - результирующее по обоим сплошным телам, а не одно из них. Строка долга по этому наблюдению не предлагается. Отдельный возврат по каждому телу всё равно нужен: сумма может скрыть равные и противоположные изменения тел. Временный драйвер сохранял знаковое соглашение попытки 1 для `expected_volume_delta_mm3`, поэтому проверка `volume_delta` в этих сериях показывает расхождение знаков (все вызовы при этом `error=null`); это ожидание драйвера, не отказ продукта.
