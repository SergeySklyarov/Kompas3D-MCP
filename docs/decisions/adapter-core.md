# Ядро адаптера API5 - решения и измерения

Модуль: `src/KompasMcp.Api5Adapter/` (`Api5Session*.cs`, `NativeMethods.cs`, `Com/`, `Sta/`). Здесь -
история правок, вынесенная из кода. Действующие правила остались в коде под метками `INVARIANT:` /
`DOC:` / `MEASURED:` / `ASSUMPTION:` / `LIMIT:` / `TEST:`.

## <a id="visibility"></a>Видимость - наблюдение, а не факт вызова

**Что было.** Видимость экземпляра КОМПАС выводилась из одного признака: либо из факта, что сеттер
`Visible` вызван, либо из наличия окна. Наличие HWND (и определяемого по нему PID) выдавалось за
видимость. Документы наследовали **запрошенную** видимость сеанса, а не наблюдённую.

**Что измерено.** Скрытое окно КОМПАС даёт и HWND, и PID - на этом псевдониме и держался пропущенный
дефект: «окно существует» ≠ «окно видимо». При первом запуске наблюдение сразу после показа возвращало
`visible=false` для корректного действия - это гонка перерисовки, а не дефект.

**Что решено.** Показ докладывается ТОЛЬКО наблюдением, двумя независимыми способами - COM-свойством
(`KompasObject.Visible`) и Windows (`IsWindowVisible` на главном окне, `ksGetHWindow`), - а режим
документа перечитывается из самого документа (`ksDocument3D.invisibleMode`), не выводится из запроса.
Поля ответа разделены и не подменяют друг друга; `visible` истинно, только когда оба наблюдения
согласны. После показа наблюдение берётся с коротким ожиданием (гонка перерисовки). Документы
наследуют **наблюдённую** видимость экземпляра. Обновление вида после мутации - `ksRefreshActiveWindow()`
и только в видимом режиме; сброс камеры (`ZoomPrevNextOrAll`, `ksZoom*`) запрещён и контролируется
статическим тестом.

## <a id="arc-sign"></a>Знак и диапазон углов дуги (20.09.2026)

**Что было.** Конечный угол дуги строился как `start_deg + |sweep_deg|` - знак размаха терялся.
Схема объявляет `start_deg` и `sweep_deg` в `[−720, 720]`, и код передавал углы как есть.

**Что измерено.** 20.09.2026 сценарием «Model Mania 2021 bracket» (задание §3.3/§3.5) и зондом
`scratch/_mania_contour_probe.py` на поставленных бинарях:

* четверть диска R30 (дуга старт 0°, размах +90° + два отрезка) даёт объём
  `14137.166941154068 = 20·π·30²/4`;
* ТА ЖЕ четверть, записанная дугой `(90°, −90°)`, даёт `GEOMETRY_FAILED` - концы дуги не там, где
  ожидает контур;
* различающий случай T6 (дуга `(90°, −90°)` с отрезками `(−30,0)→(0,0)→(0,30)`) дал
  `14137.166941154068 = 20·225π`, то есть ВТОРУЮ четверть `[90°,180°]` вместо первой `[0°,90°]`, -
  доказательство, что конечный угол брался как `start+|sweep|`;
* контур Model Mania из восьми касательных дуг СО знаками → `GEOMETRY_FAILED`, тогда как та же
  геометрия с ПОЛОЖИТЕЛЬНЫМ размахом → объём `174799.7403608485` против аналитического
  `174799.740134` (расхождение `1.3·10⁻¹²`).

Второй дефект найден тем же сценарием (задание §3.5). Ядро принимает ДВА УГЛА и отказывает, когда
конечный угол покидает `[−360°, 360°]`. Зонд `scratch/_arc_angle_range_probe.py` на поставке
`publish-mania-20260920`: один и тот же сектор R30, записанный двумя способами, - отказ против успеха:

* R2 (старт 360°, размах +90°, конец 450°) → `GEOMETRY_FAILED` против R1 (0°, +90°) → `14137.166941`;
* R5 (315°, +90°, 405°) → `GEOMETRY_FAILED` против R6 (−45°, +90°) → `14137.166941`;
* R7 (−350°, −90°, −440°) → `GEOMETRY_FAILED` против R8 (10°, −90°) → `14137.166941`.

Различающие случаи R3 (старт ровно 360°, конец 270°) и R4 (конец ровно 360°) ОБА проходят, значит
спусковой крючок - не «старт 360» и не «конец 360», а ВЫХОД за `±360°`. Нормализация углов не
переистолковывает большие дуги: вариант G - дуга `(0°, +270°)` даёт `42411.500823 = 20·(270/360)·π·30²`,
то есть ядро чтит размах больше 180°, а не берёт меньшую дугу.

**Что решено.** Конечный угол - `start_deg + sweep_deg` СО знаком: отрицательный размах уходит на
другую сторону от старта. Углы сдвигаются на целое число оборотов ровно настолько, чтобы конец вошёл в
`[−360°, 360°]`; размах при сдвиге НЕ меняется. Порядок двух углов несущий: при отрицательном размахе
ядро ожидает меньший угол первым, поэтому вызывающий обязан передать `Min`/`Max`. Первая редакция
правки передавала `(start, end)` и изменила результат на входах, которых правка не касалась (R8 дал
`42411.500823` вместо `14137.166941`); аддитивность доказана контролем на НЕтронутых входах, а не
рассуждением о ветвях.

НЕ ИЗМЕРЕНО и потому НЕ трогается: случай `|sweep_deg| > 360` с конечным углом ВНУТРИ диапазона
(например старт −180°, размах +400°). Такой размах одной дугой не выражается (два угла задают не более
оборота), но что делает ядро сегодня - не измерялось, поэтому поведение оставлено прежним, а не
заменено догадкой.

## <a id="feature-suppression"></a>Подавление признака и счётчик коллекции 110 (12–19.09.2026)

**Что было.** Подавление считалось корректным, если число признаков не изменилось: принималось, что
подавленный признак остаётся в модели, а меняется только его состояние.

**Что измерено.** L04/L05, 12.09.2026: подавленный признак ИСЧЕЗАЕТ из
`EntityCollection(o3d_operationElement=110)` - `kompas_list_features` его не показывает, счётчик
уменьшается на единицу. Прежнее допущение «число признаков должно остаться» измеряло не смерть
признака, а его исключение из этой коллекции.

19.09.2026, зонд I, шаги E1–E6, прогон `c90961c6a3ba478697da5bc243040719`, отчёт
`docs/acceptance/api7/feature-identity.json`: признаки семейства B3 не имеют определения API5 вовсе
(§4.10.6: 69/633/50/79 - это номера дерева, а `GetDefinition()` для них null); подавление КАСКАДИРУЕТ -
подавление первого из двух последовательных признаков «изменение положения» убрало из коллекции 110
два элемента (4→2), а восстановление вернуло один (2→3).

**Что решено.** Счётчик ИЗМЕРЯЕТСЯ, а не «объясняется единицей»; отклонение больше единицы называется
отдельным неподтверждённым аспектом, а не замалчивается. Состояние перечитывается свежим объектом
признака: удержанный при записи объект может быть кэшированным представлением, и «мы записали» - не
доказательство, что модель приняла. Направление изменения объёма не утверждается: наблюдаемый факт -
что объём ИЗМЕНИЛСЯ, а каким он должен быть, объявляет вызывающий через `expected_volume_mm3`.

## <a id="delete-position"></a>Удаление признака: позиция в дереве и три отдельные претензии (19.09.2026)

**Что было.** Наличие и позиция признака брались по имени (`IndexOf(name)`), а «удалено» проверялось
строгим «ровно на один меньше».

**Что измерено.** 19.09.2026, зонд I: два последовательных признака одного вида несут ОДНО имя
(«Change of position : Body 1»), поэтому `IndexOf(name)` вернул бы позицию ЧУЖОГО одноимённого признака
и объявил бы не тех зависимых; проверка по имени ложно-отрицательна, если одноимённый сосед остался.
COM-тождество НЕ переживает перестроение: подавление и восстановление базового выдавливания (BG19/BG20)
пересоздаёт элемент дерева, и `FindIt` на старом объекте отвечает `−1`, хотя объект жив и `IsCreated`.
Строгое «ровно на один меньше» сделало КАСКАД ложно-отрицательным: дерево 5→3 дало
`feature_removed=false`, хотя цель исчезла.

**Что решено.** Наличие и позиция берутся ПО ТОЖДЕСТВУ (`FindIt`), имя - только когда оно однозначно;
при неоднозначности позиция НЕИЗВЕСТНА и в качестве кандидатов предлагается всё дерево, так что
удаление без явного согласия невозможно, а не бесплатно («неизвестно, что после него» - не то же
самое, что «после него ничего нет»). Три претензии ведутся РАЗДЕЛЬНО: `feature_removed` (снята ли
ЦЕЛЕВАЯ признак - по тождеству объекта), `cascade_within_candidates` (ушли ли ТОЛЬКО она и объявленные
кандидаты) и `independent_objects_preserved` (целы ли объекты, стоявшие ДО неё). «Цель удалена» и
«каскад прошёл как ожидалось» - РАЗНЫЕ претензии, и ни одна не выводится из изменения общего числа
признаков. Сбой во время мутации - исход неизвестен, а не «чисто не сработало»: повтор той же операции
запрещён.

## <a id="geometry-signatures"></a>Geometry signatures and measurement routes (P0.2/P0.7/P0.8)

Signatures here are taken from `docs/compatibility/kompas-api5-metadata.json` (dumped from the installed
interop by P0.2), not from memory. Three consequences worth stating:

* `GetLength`/`GetArea`/`CalcMassInertiaProperties` take a **UInt32 unit selector**. Leaving it at 0 asks
  for centimetres - that is the whole 10× discrepancy of spec 4.5, reproduced in P0.7 as `GetLength(0)=10`
  on a 100 mm edge. Only `KompasUnits.LengthMm` is passed in this file.
* Volume and area come from `CalcMassInertiaProperties` (`.v()`, `.F()`): `ksBody` has no
  `GetVolume`/`GetArea` at all, contrary to spec 4.5's wording.
* Edges are reached through `GetMainBody() → FaceCollection → EdgeCollection`, never through
  `EntityCollection(o3d_edge)`, which also contains sketch and construction contours (P0.8: 23 objects
  against 14 real body edges).

## <a id="sketch-profiles-contour-list"></a>Sketch profiles: contours, not a running sum (24.09.2026)

The contour list is kept rather than the area, because the area of a profile is not the sum of its
primitives: a contour inside another one is a hole in it. Measured 24.09.2026 - while the entry was a
running sum, a sketch built by appending a circle inside another gave π·125 = 392.699081699 against the
annulus' π·75 = 235.619449019, and the extrusion of a correct ring was reported as an unconfirmed geometry
change. One number cannot carry nesting, so the number is derived from the contours instead of accumulated
next to them.

## <a id="resolve-sketch-plane-base"></a>Resolving a sketch's base plane

The memory entry only exists for a sketch this server created. A sketch that arrived with a reopened
document has none, and without a plane the derivation cannot be allowed at all - which is correct but would
make the new route useless exactly in the case it was built for. `PlaneNormalAxis` already resolves a plane
entity (including an offset plane, through its base) to the model axis it is normal to, measured for the
through-extent calculation; the same resolution answers the question here. An axis has no sign, so this
establishes "the sketch is parallel to XY", not "it faces +Z" - the sign is what probe G left unmeasured,
and `SketchPointDerivation.AxisIsNormalToXyPlane` tolerates either.

## <a id="guard-dependent-body-survived"></a>Refusing a sketch edit that destroyed a dependent body (probe G.9)

Closes the question probe G opened (Q-SKETCH-EDIT-ZERO). Measured in G.9: replacing a Ø20 hole with R90 on
a 100×80 plate makes the profile larger than the material, and KOMPAS answers success to every individual
call while the body disappears - V = 0, 0 faces, 0 bodies. The vendor's return codes are therefore not a
verification of anything, and the only honest evidence is the body measurement. The refusal is reported as
`ErrorCodes.GeometryFailed` with `partialEffects: true`: the model really did change, and saying otherwise
would be its own lie. A general rollback is not claimed - nothing in this adapter can restore a body KOMPAS
consumed.

## <a id="derive-probe-points-from-model"></a>Deriving probe points from the model (probe G)

Route measured by probe G (`docs/acceptance/api7/sketch-geometry-reopen.md`, 11 steps PASS) on a reopened
document: the through cut is found in the tree by type, its sketch via `GetSketch()`, and the coordinate
comes from the cylindrical face the cut left behind - `GetSurfaceParam() → ksCylinderParam` gives centre and
radius, and the point `(cx + r; cy)` lies on the sketch circle. Two control points that find nothing were
part of the measurement, so the point is known to select this primitive rather than a neighbour. Guarded by
`SketchPointDerivation.Verdict`: only a base-XY sketch with a circular profile qualifies. An inclined plane
needs a 3D→2D transport that was never measured, and a segment/arc/rectangle profile has no primitive a
cylinder-derived point provably lies on. Both cases refuse here with the reason stated, instead of
extrapolating from one measurement.

## <a id="extrude-direction-semantics"></a>Extrusion direction semantics (measured, plate 100x80x10)

`SetSideParam(side1, type, depth, draftValue, draftOutward)`: the second argument is the end-condition type,
and depth is the third - as the historical scripts used it. `directionType` selects along/against/both,
separately from `SetSideParam`.

MEASURED SEMANTICS (plate 100x80x10 spanning z=[0,10], sketch on the XY plane at offset o):

```
  directionType 0 dtNormal  -> material goes to the +z side of the sketch plane
  directionType 1 dtReverse -> material goes to the -z side of the sketch plane
  directionType 2 dtBoth    -> material goes to both sides (depth each way)
```

Consequences, each measured with an exact volume rather than inferred:

```
  base  positive          -> bbox z=[0,10]   V=80000
  base  negative          -> bbox z=[-10,0]  V=80000
  base  symmetric         -> bbox z=[-10,10] V=160000
  cut   o=10 positive     -> -392.699082 (= pi*5^2*5, into the plate)
  cut   o=0  negative     -> -392.699082 (the mirrored pair; into the plate from below)
  cut   o=10 negative     -> NO_GEOMETRY_CHANGE (asks for material at z>10, where none is)
  boss  o=10 positive     -> +9000 (30x30x10)
  boss  o=0  negative     -> +9000
```

A direction pointing away from the body is NOT an error: KOMPAS creates the feature and changes nothing,
which the Host surfaces as NO_GEOMETRY_CHANGE. That is why the choice of sketch plane is part of the
caller's contract, not a detail this adapter may paper over.

## <a id="extrude-three-quantities"></a>Three different volume quantities (B3, EXTRUDE-VOLUME-DELTA-ON-MULTIBODY)

THREE DIFFERENT QUANTITIES that used to be one number - that conflation produced 13 false doubts in client
acceptance B3 (defect EXTRUDE-VOLUME-DELTA-ON-MULTIBODY):

* `documentVolume*` - the SUM of all document bodies' volumes (`volume_mm3` is the "after");
* the volume of the body the operation concerns: the declared target (boss/cut) or the NEW body (base);
* the MATERIAL ADDED by this feature - the only quantity comparable with `profile_area × depth`.

On a multi-body document the first and third differ by the volume of everything already present (49 000
versus 1 000), and comparing them declares a discrepancy that is not in the geometry. The sum of individual
volumes is also not the volume of the spatial union: two overlapping bodies give 36 000 + 24 000 = 60 000
against 36 000 for the union.

## <a id="read-body-snapshots"></a>Reading per-body snapshots

Per-body volumes and boxes, read exactly the way every other measurement in this project reads them -
`CalcMassInertiaProperties(ST_MIX_MM|ST_MIX_KG).v()` and `ksBody.GetGabarit` - so the numbers compare with
probes P0.7, P2.1 and P2.6. `refresh()` before counting is not decoration: without it a collection read
right after a rebuild can report the previous membership (the `ListBodies` defect). What is deliberately not
used here is `GetMainBody()` - in a multi-body part it answers one body only, which is precisely why an
operation aimed at another body looked like a no-op.

## <a id="resolve-body-target-identity"></a>Resolving a body target by identity (P2.6)

Resolves `target_body_ref` into the body the selector call needs. The reference holds a `ksBody`;
`ksBodyCollection.Add` wants the raw element of the part's body collection (measured in P2.6: the cast to
`ksEntity` and the unpacked `GetDefinition()` are both refused), and nothing in API5 states which position
the referenced body currently occupies. The only identity available on both sides is the object's IUnknown -
the same comparison `ReadTopology` performs to deduplicate edges - so the index is found by pointer and the
element is taken from that same walk.

## <a id="box-change-floor"></a>Box change floor (B3.25, 19.09.2026)

The threshold exists because "the body changed" is NOT the same as "the body's volume changed". MEASURED on
order §4.1 (B3.25 of the 19.09.2026 delivery): on the boolean-edit reference the DIFFERENCE volume and the
INTERSECTION volume are equal (12 000 mm³), and only the box position tells them apart ((0,0,0)…(20,30,20)
versus (20,0,0)…(40,30,20)). While volume was the only change signal, a correctly applied `intersect` edit
looked like "no body changed" and was rejected by the instrument itself - the verdict rested on a field that
does not support it (defect CHECK-FIELDS-DO-NOT-SUPPORT-THE-VERDICT, order §4.1). The threshold is 1 nm: the
box is read as exact B-Rep coordinates, so an untouched body's six numbers match bit-for-bit while any real
shift is orders of magnitude larger. The threshold catches solver noise, not geometry.

## <a id="extrude-forward-side"></a>Side must agree with direction (v24 measurement)

`forward=true` means "extrude to the side the sketch normal points at". `dtReverse=1` already says "the
other side", so passing `forward=true` unconditionally asks for a contradiction: the direction says reverse,
the side says forward. Measured on v24 before this fix: a base extrusion asked for direction=negative
answered `Create()=false` and the feature never appeared (GEOMETRY_FAILED). After the fix: bbox z=[-10,0],
V=80000 - the exact mirror of direction=positive (bbox z=[0,10], V=80000). The side must agree with the
direction. The same guard was needed on ConfigureBoss (before it, boss with direction=negative failed with
GEOMETRY_FAILED) and is harmless-but-not-required on ConfigureCut (see there).

## <a id="apply-body-choice"></a>Applying the body choice (probe P2.6)

Tells the kernel which body the operation must act on, by the route measured in probe P2.6 and nowhere else
in this repository: `def.chooseType = ksChBodies(3)`; `cb = def.ChooseBodies()` (answers `ksChooseBodies`,
whose only members are `BodyCollection()` and `ChooseBodiesType` - there is no `Add` on it);
`cb.ChooseBodiesType = ksManualEditing(2)`;
`((ksBodyCollection)cb.BodyCollection()).Add(<raw element of part.BodyCollection()>)`.

Three things this call is not, all of them measured:

* Not optional. With no declaration KOMPAS cuts whatever body the contour happens to lie over, which for a
  single-body part is indistinguishable from success.
* Not decorative. `chooseType = 2` (parts only, and the part has none) produced `Create = true` and no
  volume change at all.
* Not to be left at `ChooseBodiesType = 0`: on a boss that creates an additional body even where the
  profile overlaps an existing one (2 bodies became 3).

If `Add` does not accept the body, the operation is refused before `Create`: a feature created without an
honoured target is exactly the unaimed mutation the contract exists to prevent.

## <a id="through-extent-mm"></a>Through extent and the main-body fallback

`material` is the body the caller declared. Falling back to `GetMainBody()` is kept for the operations that
name no target, and it is the reason a through cut aimed at a second body used to be unverifiable: in a
multi-body part `GetMainBody()` answers one body, so the expected delta was computed from a body the
operation never touched.

## <a id="fillet-route-and-unwrap-edge"></a>Fillet route and edge unwrapping (probe P2.2)

Fillet over explicitly referenced body edges (docs/03 G04, docs/05 SM-09). Route measured by probe P2.2:
`NewEntity(o3d_fillet=34)` → `ksFilletDefinition` → radius/tangent → `array()` as `ksEntityCollection` →
`Add(edgeEntity)` → `Create()`. Edges come from `kompas_read_topology` (final body), never from
`part.EntityCollection(o3d_edge)`: that collection also holds sketch and construction contours, which is the
error docs/04 §4.5 records and the historical fillet helper used. Success is not the HRESULT: the radius is
read back from a fresh definition object and the face count is required to grow by the number of filleted
edges.

Unwraps an edge from the reference registry into a `ksEntity` - what the fillet collection accepts. Which of
the three routes works is MEASURED (probe P2.2), not assumed; the route is returned with the entity so the
answer names how the edge was obtained. Extracted as a shared helper because both creating a fillet and
editing its edge set take this path: two copies of one unwrapping diverge on the first edit of either.

## <a id="chamfer-route"></a>Chamfer route (probe F, 12.09.2026)

Route MEASURED by probe F on 12.09.2026 on v24 and repeated here call for call:
`NewEntity(o3d_chamfer=33)` → `GetDefinition()` as `ksChamferDefinition` → `SetChamferParam(transfer, d1,
d2)` → `array()` as `ksEntityCollection` → `Add(edge)` → `Create()` → `RebuildDocument()`. On a 100×80×10
plate four vertical corner edges with 2×2 legs removed exactly 20·d₁·d₂ = 80 mm³ (F.2), an edit to 3×3
removed 180 (F.3), and after save→close→reopen the feature was found in the tree and edited again (F.5).
Edges come from `kompas_read_topology` (final body), not from `EntityCollection(o3d_edge)`: that collection
also holds sketch contours - the very defect docs/04 §4.5 records for the historical fillet helper. Success
is not `Create()`: the parameter is re-read from a fresh definition object, the face count must grow by
exactly the number of edges, and the volume must change per the analytic expectation if the caller supplied
one. A zero leg is refused before COM because KOMPAS accepts it and creates a feature with four zero faces
at unchanged volume (F.12) - passing that off as success would lie about the geometry.

## <a id="cylinder-geometry"></a>Cylindrical face geometry (probe P2.5)

Radius, extent, axis origin and direction of a cylindrical face. Route measured by probe P2.5:
`face.GetSurface()` → `ksSurface.GetSurfaceParam()` → `ksCylinderParam { radius, height, GetPlacement() }`,
with the direction taken from `ksPlacement.GetVector(2)`. Two traps that make this route worth pinning down
in code: `GetAxis` returns a POINT (origin + vector), not a direction - reading it as an axis gives a vector
of length ≈64.8 for this part - and the numbers are millimetres, cross-checked there against
`GetArea(LengthMm) = 2πrh` to the last digit. Radius and height do not distinguish position; only the
placement does, which is why all four are published.

## <a id="surface-normal-at-middle"></a>Planar face normal at parameter middle (probe P2.6)

Normal of a planar face through the typed `ksSurface` path: `GetNormal(u, v)` at the middle of the parameter
range, with the sign taken from `normalOrientation`. The control pair in probe P2.6 measured that flag: on
two flat caps the surface normal was the same `(0,0,1)` while `normalOrientation` differed (false at z=0,
true at z=10), so true means "coincides" and false means "reversed". Returns null when the normal cannot be
read. There is deliberately no second, reflected route: the documented signature is `GetNormal(paramU,
paramV, out x, out y, out z)` (https://help.ascon.ru/KOMPAS_SDK/24/ru-RU/kssurface_getnormal.html), this
call is it, and a fallback that searched for other arities could only ever have returned null while reading
like a working route.

## <a id="circle-edge-params"></a>Circular edge radius and centre (probe P2.6)

Radius and centre of a circular edge, read as `ksCurve3D.GetCurveParam()` → `ksCircle3dParam` (probe P2.6:
`get_radius()`, the curve bbox and the length divided by 2π agree to the last digit on R10). Deliberately
never computed as L/2π: on a straight 100 mm edge that formula yields a plausible-looking 15.915 mm, which
is precisely the kind of number a caller would then believe. A non-circular curve therefore reports no
radius at all.

An arc edge uses the documented `ksCurve3D.IsArc()` route (`kscurve3d_isarc.html`) and the
`GetCurveParam()` result (`kscurve3d_getcurveparam.html`) as `ksArc3dParam`, reading its documented
`radius` property (API5 page `ksarc3dparam_radius.html`; the v24 mirror lacks the `ksArc3dParam` pages
although `kscurve3d.html` links them, the v25 mirror has them). `ksArc3DParameterEnum` is an API7
constant set and is not the source of this read. A failed read leaves the radius
unread, so the existing counter and note still say "radius not read and therefore not checked"; the
filter never guesses from the curve length. LIMIT: an arc's `center_mm` stays absent; the v25 page set
also describes `ksArc3dParam.GetPlacement`, which a later order may use for the centre. The circle's centre is unchanged.

## <a id="arc-endpoints-range"></a>Arc end-angle range (probe, 20.09.2026)

MEASURED 20.09.2026 on the `publish-mania-20260920` delivery by probe `scratch/_arc_angle_range_probe.py`:
the call fails if and only if `start_deg + sweep_deg` leaves [−360°, 360°]. A start of exactly 360° and an
end of exactly 360° are accepted (R3, R4 of the probe). The angles are therefore shifted by a whole number
of turns - exactly enough for the end to enter the range; the sweep does NOT change under the shift, i.e.
the arc stays the same. If the end angle is already inside the range, the values are returned AS IS: the
call stays as before. But ADDITIVITY HOLDS ONLY TOGETHER WITH THE CALLER'S `Min`/`Max` ORDER - see the
comment in the `SketchEntityKind.Arc` branch: passing "start, end" instead of "smaller, larger" changed the
result on inputs the edit did not touch (measured by control R8).

LIMIT: NOT MEASURED and therefore NOT touched - the case `|sweep_deg| > 360` with the end angle INSIDE the
range (e.g. start −180°, sweep +400°). Such a sweep cannot be expressed by one arc (two angles define at
most one turn), but what the kernel does today was not measured, so the behaviour is left as before rather
than replaced by a guess.

## <a id="edit-sketch-result"></a>Sketch edit result fields

Result of a sketch edit. `DeletedEntities` counts what was actually deleted (by the vendor convention 1 =
success, and deletion goes by the object found at the stored coordinate), while `ExpectedDeleted` is how
many were expected. The difference is not smoothed away: a partial cleanup means a dirty profile, not a
deleted edit.

`ProbePointsFromModel`: True when the coordinates for finding the objects to delete are derived from the
geometry of the dependent body rather than taken from session memory. The caller needs to know: the route
works for a sketch the server did not draw, but is limited to the measured configuration (base XY, a circle
in the profile, through-cut) - see `SketchPointDerivation`.

## <a id="lifecycle-suppress-delete"></a>Suppress, restore and delete a feature (probe L, 12.09.2026)

Suppress, restore and delete a feature (docs/05 §4.4, §7; SM-30 in the catalog). MEASURED by probe L on
12.09.2026 on live v24 (docs/acceptance/api7/sketch-lifecycle.md), not inferred from names: L.7 -
`ksFeature.excluded = true` removes the extrusion body (V becomes the plate's volume), `false` restores it,
and the feature count does not change. One `RebuildDocument()` suffices: unlike a parameter edit (P2.3),
`ksEntity.Update()` is not required here. L.8 - `ksDocument3D.DeleteObject(entity)` deletes the feature:
returns true, feature count minus one. INVARIANT: there is no "dependent features" member in API5 or API7 -
verified by reflection over both assemblies (0 matches for Dependent*/Preceding*/UsedBy*), not assumed. So
the API does not answer "what will fall away with this feature", and the server does not pretend it does: it
returns candidates - features standing after the deleted one in the tree - and their presence blocks deletion
until the caller explicitly agrees.

## <a id="session-identity-rules"></a>Session identity rules (P0.5, spec 1.6)

One KOMPAS instance the Worker owns or is attached to, plus the documents registered against it. Every
method here must be called on the Worker's single STA thread; nothing in this class is thread-safe by
design, because the COM objects behind it are not. Identity rules that the contract depends on:

* A document is addressed by server UUID, never by "the active tab". `Document3D()` is a factory (proved in
  P0.5: two calls give different IUnknowns), so there is no ambient document to misuse.
* Revisions are server-side counters bumped on mutation, rebuild, reload and restore. An edit made outside
  this server is learned from the model's own `Rebuild` event for a part or an assembly whose subscription
  succeeded (`external_change_detection=reliable`, `#document-events`); a drawing, a specification and a
  document whose subscription failed stay on the fingerprint check and answer `conservative` - the
  limitation is reported, not hidden.
* COM references are held only in this object and released exactly when the document is closed or the
  session ends (spec 1.6).

## <a id="component-count-structure"></a>Component count from structure, not the API5 collection (04.10.2026)

Assembly component count - from the STRUCTURE (`IPart7.PartsEx`), not the API5 collection. MEASURED
04.10.2026 by a live run, refuting the former route: the API5 collection `EntityCollection(o3d_part = 104)`
on an assembly with ONE inserted component returned 7 - not a component count. The count comes from the API7
structure: `IAssemblyDocument.TopPart` → `IPart7.PartsEx(ksAllParts)`, recursively over subassemblies. The
error was visible only on a live assembly: before it there were no assembly tools. LIMIT: the walk is
bounded by depth - a subassembly cycle (if possible) must not loop the server. The limit is named as a
number, not "reasonable": 64 levels.

## <a id="part-now-reacquire"></a>Re-acquiring the root part per operation (v24)

Current root part of the document. The handle captured at creation goes stale once a feature is created:
measured on v24, a cached `ksPart` started returning an empty `BodyCollection` and a null `GetMainBody()`
for a document that demonstrably had a solid body and saved it to disk. Re-acquiring from the document per
operation is therefore not a micro-optimisation to skip - it is what makes reads agree with what KOMPAS
actually holds. `Part` is kept for identity checks and release bookkeeping only.

## <a id="rotated3d-numbering"></a>Rotation tree number vs factory number (SM-03, 17.09.2026)

`o3d_Rotated3D` - the number under which a finished rotation feature lies in the API5 tree. MEASURED
17.09.2026 by acceptance SM-03 (row RO.10t), and the measurement refuted the expectation: the tree was
expected to lag the factory by 531 as with a hole (52→583), showing the rotation under 584. Row RO.10t
printed the tree types after a cut by rotation: `features=2 types=['25', '29']` - the base plate under 25
(`o3d_bossExtrusion`) and the cut by rotation under 29. So for a rotation the FACTORY number and the tree
number COINCIDE (29 = `o3d_cutRotated`), unlike a hole. The conclusion is not "the number is the same" but
"the two numbering systems behave differently across families, and analogy must not be assumed" - which is
why the value here is measured, not derived. Factory side, MEASURED by probe R.24:
`(int)ksObj3dTypeEnum.o3d_baseRotated = 27`.

## <a id="hole3d-numbering"></a>Hole tree number vs factory number (probe N.1, 17.09.2026)

`o3d_Hole3D` - the number under which a finished hole feature lies in the API5 tree. MEASURED by probe N.1
on 17.09.2026, fixing a real defect: the adapter searched for the feature by `HoleOperation` = 52 and so
NEVER found it when the hole was created by the API7 route - no `feature_ref` was issued and editing was
unreachable. The probe printed both tree collections before and after creation: `NewEntity(52).type = 52
(o3d_holeOperation)` while `IHoles3D[0].ModelObjectType = 583 (o3d_Hole3D)`, and exactly one entry appeared
in the tree - `OperationElement(110)[1] type=583 ("Hole:1")`. 52 never appeared in the tree. Two different
numbering systems, and they must not be confused.

## <a id="body-reposition-numbering"></a>Reposition tree number 79 vs creation number 569 (measured)

The reposition feature type in the API5 tree: MEASURED 79. After `kompas_reposition` exactly one new entry
appears in the tree - `type=79 "Change of position : Body 1"`. 79 is NOT 569. The number 569
(`o3d_BodyReposition`) belongs to creating the object, while in the tree the feature lies under 79. Exactly
the same lesson as with a hole (`HoleOperation` = 52 versus `Hole3D` = 583): the creation side and the tree
side are numbered differently, and one must not be taken for the other. The same number 79 is also carried
by the auxiliary feature "Body copy", which implements `keep_tools=true`. The collision is harmless only
because the filter is applied WITHIN one operation: for a boolean operation the expected type is 69 and the
copy (79) never becomes a candidate; for a reposition the expected type is 79 and there is exactly one new
entry of that type. One must not rely on "79 means reposition" outside the operation's context.

## <a id="kompas-units"></a>Unit selectors (spec 4.5, P0.7)

Unit selectors for the measurement calls, and the one conversion the server performs. In API5 the unit is an
argument, not a property of the model: `GetLength(bitVector)`, `GetArea(bitVector)`,
`CalcMassInertiaProperties(lengthBits | massBits)`. The selector values are `ST_MIX_SM=0, ST_MIX_MM=1,
ST_MIX_DM=2, ST_MIX_M=3` for length and `ST_MIX_GR=0, ST_MIX_KG=16` for mass (from `KAPITypes.ldefin2d`).
Two consequences that the whole adapter follows:

* Coordinates have no unit argument: they are model millimetres, so `GetPoint`, `GetGabarit`, sketch input
  and transform output need no conversion at all.
* `0` is the centimetre selector and is outside the documented interval `[ST_MIX_MM..ST_MIX_M]`. Leaving the
  argument at its default silently returns cm - which is the 10× discrepancy the historical scripts recorded
  (spec 4.5) and what P0.7 reproduced on a real edge (100 mm reported as 10). This class exists so no call
  site can repeat that mistake.

## <a id="kompas-choose"></a>Body-selection enumerations (probe P2.6)

Selectors that tell an extrusion which body it must act on. The two enumerations are the vendor's own
(`ksChooseType` and `ksChooseBodiesType`, both from `Interop.Kompas6Constants3D.dll`) and their values were
copied from that assembly by probe P2.6, not guessed: the members are bare `Int32` on the interop
interfaces, so a wrong number compiles and silently means something else. Measured behaviour, all of it from
`docs/acceptance/p2/p2-probe-report.md` step P2.6:

* `Bodies` is the value the kernel consults the body list with; requested 3 reads back 3 after `Create`.
  Requesting 0 is clamped to 1 - 0 is not a valid `ksChooseType` - and the default when nothing is set is
  also 1.
* `Parts` is not decorative: with a parts-only selector and no parts in the document, `Create` returned true
  and no body lost any volume.
* `NewBody` on a boss made the feature create an additional body even where its profile overlapped an
  existing one (2 bodies became 3). Nothing in this server wants that, so the only value ever written here
  is `ManualEditing`.

## <a id="interop-resolver"></a>Runtime interop resolution (P0 finding)

Loads the vendor KOMPAS interop assemblies from the user's installation at run time. Why this exists (a P0
finding, not a hypothetical): the interop references are declared with `Private=false`, so nothing from the
ASCON installation is copied into our build output or our package - the delivery does not redistribute
licensed binaries. The consequence is that a plain reference is enough to compile but not to run: the first
use of a `Kompas6API5` type throws `FileNotFoundException` unless the assembly is resolved from the install
directory. This class is that resolution step, and it must run before any interop type is touched. Search
order is explicit and reported, because "we silently found some copy of the API" is exactly the kind of
ambiguity that produces a version mismatch nobody can diagnose later.

## <a id="com-message-filter"></a>COM message filter (spec 1.6)

Message filter installed on the Worker's STA thread so a busy KOMPAS is handled by COM's own retry mechanism
– and every retry is counted. Unbounded silent retry would turn a wedged KOMPAS into an unresponsive Worker,
which spec 1.6 forbids. Return values follow the documented convention: `RetryRejectedCall` returns a delay
in milliseconds to retry, 0 to cancel the call, or -1 to let the default (fail) apply. `MessagePending` sets
`ulReject` to `SERVERCALL_RETRYLATER` (retry) or `SERVERCALL_REJECTED` (fail).

## <a id="image-export"></a>Raster image export route (probe P2b, 21.09.2026)

Raster snapshot of the model via the documented API5 route (order `KOMPAS_EXPORT_IMAGE_DEVELOPER_PROMPT.md`
§4). Route: `ksDocument3D.RasterFormatParam()` (`ksdocument3d_rasterformatparam.html`) → `ksRasterFormatParam`
(`ksrasterformatparam_props.html`) → `Init()` → set `format`, `colorBPP`, optionally
`extResolution`/`extScale` and `returnResultAsArrayBytes` → `ksDocument3D.SaveAsToRasterFormat(fileName,
rasterPar)` (`ksdocument3d_saveastorasterformat.html`). MEASURED (probe P2b, delivery
`publish-deproutes-r2-20260921`, build 24.0.0.2799): the two modes are mutually exclusive, not assumed. A
NON-EMPTY file name writes the file (PNG 8639 bytes, 328×448) while `resultArrayBytes` stays `null` - six
call shapes (a pre-filled empty array, another raster write method, re-reading the property, a fresh
parameter object after writing) all gave `null`. An EMPTY file name gives `resultArrayBytes` =
`System.Byte[]`, 8639 bytes, PNG magic `89504e47…`, and NO file appears on disk (directory snapshot
before/after). Hence the method's design: "return an image" and "write a file" are DIFFERENT route calls.
When both are wanted, the render is done ONCE in byte mode and the file is written from those same bytes - a
second render could give a different frame, and "the file and the response are the same" would then be
unverifiable. LIMIT: this method does not control the projection (`IViewProjection7` is documented but left
to a separate order and named as a remainder), does not silently downscale, and does not report "success"
without bytes. The snapshot is the server window's current view; camera state is not captured and is named
unverified in the response.

DRAWING (order `SECTION_VIEWS_DEVELOPER_PROMPT.md` §3.7, 17.10.2026). The same pair exists on the 2D
document: `ksDocument2D.RasterFormatParam()` (`ksdocument2d_rasterformatparam.html`) →
`ksRasterFormatParam` → `ksDocument2D.SaveAsToRasterFormat(fileName, rasterPar)`
(`ksdocument2d_saveastorasterformat.html`). MEASURED on a drawing with a stepped section: a PNG at scale
1 is 2035×1798 px (53675 bytes), at scale 0.5 - 1018×900 px (22657 bytes), so the sheet raster scales with
`extScale` like the model one. The window projection (`ksViewProjectionCollection`) is a 3D route and is
refused by name for a drawing instead of being ignored. The snapshot does NOT break the view collection of
the drawing it took: `IKompasDocument2D.ViewsAndLayersManager.Views` still reads the section right after it
(unlike `kompas_export_drawing`, which leaves that collection empty until the file is reopened).

DRAWING WITHOUT AN API5 HANDLE (order `DRAWING_SNAPSHOT_FIX` §1, 17.10.2026). A drawing created through the
documented API7 route `IDocuments.Add` holds a native `IDrawingDocument` and NO `ksDocument2D`, so a branch
chosen by "is `DocumentEntry.Drawing` non-null" sent the snapshot into `Document3D` and refused it as
`WRONG_DOCUMENT_KIND` about a 3D route; the same drawing worked after `save → close → open`, because the
reopen route holds the API5 handle. The branch is now chosen by `DocumentKind`
(`KompasMcp.Domain.Imaging.RasterDocumentRouting`, pure and unit-tested), and the missing 2D handle is
obtained by the documented API7 → API5 transfer `KompasObject.TransferInterface(obj, ksAPI5Auto, 0)`
(`kompasobject_transferinterface.html`; note 6: `objNewType = 0` returns the base object of the required
type) - the same route the session already uses for API7 → API5. MEASURED on a fresh empty drawing through
`scripts/probe-drawing-snapshot.py`: 725×1024 px, 18713 bytes, before any save. LIMIT: a drawing that yields
neither handle is refused as a DRAWING (`CAPABILITY_UNAVAILABLE` naming the missing 2D descriptor), never
as a 3D document; the transferred handle is not cached, so each call transfers again.

## <a id="readonly-save-guard"></a>Запись в файл документа, открытого read-only (review 05.10.2026)

ACCESS IS REMEMBERED BECAUSE IT DECIDES THE OUTCOME OF A LATER WRITE. A document opened `read_only` must
not be saved "in place": the save call carries no path field and the Host has nothing to check - its policy
judges the CALL's fields, not the document's path. So `kompas_open_document(path under read_only_roots)` +
`kompas_save_document` without target_path wrote straight into a root declared "read-only" (defect H4,
review 05.10.2026). The access flag is what closes that write.

## <a id="session-compaction"></a>Ядро сеанса - история, вынесенная из кода

Identity rules the contract depends on: (1) a document is addressed by server UUID, never by "the active
tab" - <c>Document3D()</c> is a factory (P0.5: two calls give different IUnknowns); (2) revisions are
server-side counters bumped on mutation, rebuild, reload and restore - external UI edits cannot be trusted
to raise events, so a fingerprint is compared before every mutation and the document is marked
<c>conservative</c>; (3) COM references are held only here and released when the document is closed or the
session ends (spec 1.6).

Visibility semantics: <c>launch</c> - make_visible=true shows, false explicitly hides, as P0.4b did;
<c>attach</c> - false is a request for "invisible" that is not applied to another's window. Opening a file
in an invisible window of the user's KOMPAS would hide the result of their work.

Component count: MEASURED 04.10.2026 by a live run (the error was visible only on a live assembly). LIMIT:
the walk is bounded by depth, named as a number not "reasonable": 64 levels, so a subassembly cycle (if
possible) cannot loop the server.

Rotation numbering: MEASURED 17.09.2026 by acceptance SM-03 (row RO.10t). The two numbering systems behave
differently across families, and analogy must not be assumed - the value is measured, not derived.

Hole numbering: MEASURED by probe N.1 on 17.09.2026, fixing a real defect. Two numbering systems that must
not be confused.

Boolean operation type: MEASURED 18.09.2026 with the instrument <c>scratch/b3-measure-feature-types.py</c>
via <c>kompas_list_features</c> (which also printed <c>entity.type</c>).

Reposition numbering: the filter is applied WITHIN one operation (boolean expects 69, the copy 79 never
becomes a candidate; reposition expects 79, exactly one new entry).


## <a id="lifecycle-compaction"></a>Жизненный цикл признака - история, вынесенная из кода

MEASURED by probe L on 12.09.2026 on live v24 (docs/acceptance/api7/sketch-lifecycle.md), not from names.
Suppressing an already-deleted feature gave CAPABILITY_UNAVAILABLE, plausible but wrong in substance
(row L10). MEASURED 19.09.2026 (probe I) that two consecutive features of one kind carry the SAME name.
Row L09, run 12.09.2026: DeleteObject on a dead object answers true, the tree is unchanged.

Counter: MEASURED (L04/L05 12.09.2026; probe I 19.09.2026, run
<c>c90961c6a3ba478697da5bc243040719</c>, report docs/acceptance/api7/feature-identity.json): restoring
returned one (2→3).

Position: MEASURED 19.09.2026: suppressing and restoring a base extrusion (BG19/BG20) recreates the tree
element and FindIt on the old object answers −1 though it is alive and IsCreated. Two consecutive features
of one kind share a name (probe I). MEASURED 19.09.2026, probe I: a name check would be FALSELY negative
if a same-named neighbour remains. "The target was removed" and "the cascade went as expected" are
DIFFERENT claims. MEASURED 19.09.2026: after suppressing and restoring a base extrusion, <c>FindIt</c> on
the old object answers −1.

Tree position: MEASURED 19.09.2026 (probe I, run <c>c90961c6a3ba478697da5bc243040719</c>); both outcomes
were measured in one run. MEASURED by probe L.7: excluded=true on a 40×20 through hole gave the plate back
its 80000 mm³. MEASURED: suppressing the first of two consecutive reposition features took collection 110
from 4 to 2 while restoring returned one. Row L09: DeleteObject on a dead object answers true, the tree is
unchanged. A strict "exactly one fewer" made a CASCADE falsely negative (a 5→3 tree gave
feature_removed=false though the target was gone). Two consecutive reposition features carry ONE name
("Change of position : Body 1").

## <a id="pattern-route"></a>Маршрут массивов: обоснование и ожидание (SM-18/SM-19/SM-23)

The "type → interface" correspondence is taken from the SDK help page <c>copytype.html</c>, opened on
the wire in this work, not inferred by analogy with rotation. The axis route
<c>IAuxiliaryGeomContainer.Axes3D.Add(o3d_axis2Points)</c> was already MEASURED by rotation (SM-03)
and is reused here as MEASURED, not assumed. DOC: <c>icircularpattern_props.html</c> calls
<c>Count1</c>/<c>Step1</c> RADIAL and <c>Count2</c>/<c>Step2</c> ANNULAR, with <c>Step2</c> labelled
«Угловой шаг (градусы)». This closes OQ-B-02 and refutes the expectation recorded in the work order
(§6.3, §8), where the first direction was considered annular. It is the EXPECTATION that is called
into question, not the measurement. Ранее эта ссылка вела на
docs/decisions/adapter-features.md#pattern-route.

## <a id="chamfer-compaction"></a>Фаска - пояснения, вынесенные из кода

Ранее эта ссылка вела на docs/decisions/adapter-features.md#chamfer-route и
docs/decisions/adapter-features.md#chamfer-method-substitution.

Basis - probe F (<c>docs/acceptance/api7/chamfer.md</c>), not method names. TEST: F.3/F.5 - editing the
legs applies in place both before and after save→close→reopen, and the value is read back. TEST:
F.9/F.10 - with the "distance and angle" method the chamfer is built only via
<c>IChamfer.Angle = ksChamferSideAngle</c>, the angle in DEGREES; the radian hypothesis would have
given a negative number and was refuted by measurement. The names are what
<c>IChamfer.BuildingType.ToString()</c> returns from API7 (API5 has no method at all); needed to
recognise the feature for which the API5 write route loses the build method. Without RebuildModel the
IChamfer write stays a representation: MEASURED by probe E on IExtrusion.Sketch, and the same call
order is mandatory for the chamfer. Search by type and order, not by name: F.8 MEASURED that a name
given in API5 reads differently in API7 - the name is not a feature identifier. If an API7 bridge is
also built to the same document and there is one chamfer in it, angle and method are added. An empty
field means "not read", not "zero". Measuring the angle of "the first chamfer in a row" with several
chamfers would attribute a foreign number to the feature, so on ambiguity the server returns null and
explains the cause in <c>unverified</c>. Differences from the API5 route (UpdateChamfer): the feature
is addressed by INDEX in <c>IModelContainer.Chamfers</c> and matched to the API5 feature by the first
leg (the name is not an identifier - F.8); the second leg is DERIVED from the angle, so it is written
only if the client set it explicitly; success is not "Update() returned true" but that the model gives
the new angle and the leg <c>d₁·tg α</c>. An angle is not physically expressible in API5
(ksChamferDefinition declares no "angle" member), so with angle_deg present IChamfer writes. MEASURED:
writing Angle followed by Update() applies to the model, the build method stays ksChamferSideAngle, and
the kernel recomputes the second leg as d₂ = d₁·tg α. Only calls without angle_deg land here. If the
feature's method is "distance and angle", the API5 write would lose the angle, so such a call is
refused BEFORE the mutation with an explanation of what to do instead. The API5 write route
(SetChamferParam) only knows ksChamferTwoSides and does NOT preserve a "distance and angle" chamfer
(ksChamferSideAngle, d₂ = d₁·tg α), so the write is refused BEFORE the mutation. The method is read
from API7; on an ambiguous match ReadChamferAngle returns null and the write is NOT refused - "method
not read" is not "method is angular". The second leg changes only together with the first or
explicitly: otherwise editing "one leg" would silently become editing both. The order "write →
Update() → RebuildDocument()" is part of the contract: without Update() the model stays as it was
although every setter returned true (P2.3 for extrusions, F.3 for the chamfer). The value is read back
from the new definition object, the feature must stay the same, and geometry is confirmed by volume
measurement.

## <a id="loft-compaction"></a>Элемент по сечениям - пояснения, вынесенные из кода

The mandatory row <c>SM-05.base.mode_couplings</c> requires section correspondence CHAINS, and API5 has
none at all: neither <c>ksBaseLoftDefinition</c> nor <c>ksBossLoftDefinition</c> declares
<c>AddCoupling</c> or <c>Coupling</c>. MEASURED: assigning the <c>ILoft.Sketchs</c> array gave a
read-back of <c>System.Object[]</c> of 2 elements and <c>Update() = True</c>. Parallelism of section
planes is the CALLER's duty, and work order B5 §9.2 requires a NAMED refusal on non-parallel planes.
ILoft itself neither requires nor forbids it: MEASURED (step B5.11) that on non-parallel planes it
either refuses facelessly or builds a body describing something other than requested. A silent
"probably parallel" would be a claim without measurement. The same transfer technique was MEASURED on
IChamfer.BaseObjects (transfer + assignment of object[]). The chain order is documented by the factory
(«задать параметры операции и вызвать <c>IModelObject::Update</c>», <c>ilofts_add.html</c>) and
MEASURED at step B5.18: a chain set before the first Update() is applied in one build (CouplingsCount
= 1, volume 20000 at a 20 mm offset out of 80 - the same value as a chain added after the build). The
content of correspondence chains is not set: the chain's existence was measured, not its
configuration. The build method at the end sections is expressed by
ILoft.BuildingType(BeginSection); on a freshly created feature both the start and the end read 0
(ksLoftAuto). Values 1/2/3 (by normal, by object, dome) were NOT measured on this route, so they are
not accepted silently - otherwise "accepted and ignored" would survive to acceptance looking like a
performed mode. This is not pedantry: a chain shorter than the section set defines a correspondence
not for all sections - i.e. a different body than requested. A chain count without content would prove
only the object's existence, whereas the mandatory row requires a DEFINITE section correspondence.
This checks that the set arrived in full, not that the order was honoured. Ранее эта ссылка вела на
docs/decisions/adapter-features.md#loft-route.

## <a id="pattern-compaction"></a>Массивы - пояснения, вынесенные из кода

The tail is factored out because the three families differ ONLY in the setup while the proof is
common: <c>Update()=true</c> is "accepted", and without reading the model back the response would not
tell "built" from "written". A name match without the stamp does not tell two same-named features
apart. This is the "per instance" measurement: <c>ksCylinderParam.GetPlacement()</c> gives the surface
placement and <c>ksPlacement.GetOrigin</c> the axis point. Without coordinates the check would reduce
to volume, and volume does not tell N holes from N−1 holes and one overlapping. Radius and height are
FILTERED, not "all cylinders" taken: otherwise foreign cylindrical geometry would enter the instance
count and the check would become non-discriminating. Geometric copy is documented by SDK page
<c>ifeaturepattern_geometrypattern.html</c> and user help <c>48_3_3_geometricheskiy_massiv</c>, but has
its own constraints (surface closure, non-intersection of instances, same operation kind) and its own
mode - <c>SM-18.grid.operations.geometry</c>, which is NOT in the mandatory B4 scope. The factory's
numeric type is chosen once, and a "body pattern from operations" does not assemble. Three numbers are
returned: how many matched, what is missing and what is extra - "matched" without "extra" does not tell
a correct grid from one with an added instance. The tolerance is not tuned after a failure.
<c>Num(double?)</c> is already declared in the rotation part and is reused here: two same-named members
in one partial part is a compile error, caught by the build rather than by eye. The user help
<c>glava_48_obzhie_svedeniy</c> states directly that excluding instances is unavailable for a mirror
pattern and a pattern-by-sample. This is a domain inapplicability with a source, not an unclosed
action. The order "write → Update() → Rebuild()" was MEASURED on rotation and is the same here. The
feature name is read from the tree WRAPPER: ksFeature.Name does not exist (a compile error caught by
the build), while the name lives at ksEntity.name.

## <a id="mirror-all-bodies"></a>Зеркальный массив: источник зависит от режима (B4M.10)

WHAT IS THE SOURCE DEPENDS ON THE MODE, and this is MEASURED by running row B4M.10:
selected_operations reflects OPERATIONS, all_bodies reflects BODIES. While the kind was the same
(Operations), the "all bodies" mode was unexecutable in TWO ways: an empty list created the feature but
reflected no body (bodies stay 2, volume 8000), and explicit body: references were rejected
STALE_REFERENCE with "points to __ComObject instead of a feature" - because body references were parsed
as feature references. The tool contract, however, promised body: references for all_bodies from the
start. Ранее эта ссылка вела на docs/decisions/adapter-features.md#mirror-all-bodies.

## <a id="features-compaction"></a>Чтение и правка признака - пояснения, вынесенные из кода

Ранее эта ссылка вела на docs/decisions/adapter-features.md#feature-edit-basis.

The vendor wrapper has no ksHoleDefinition at all (MEASURED - of 67 declared definitions there are
ksChamferDefinition and ksFilletDefinition, but no hole), so the mode parameters live only in API7. The
type is 583 (o3d_Hole3D), not 52 (o3d_holeOperation, the creation factory number, which never appears
in the tree - see FindHoleEntity). A tree entity arrives as a raw __ComObject and refuses QI
(MEASURED). B3 features are recognised by the TREE NUMBER (69 / 633 / 50 / 79) for the same reason as
rotation: they have no API5 definition at all, GetDefinition() returns null, and the API7 object is not
an API5 feature, so neither the definition nor QI will do (MEASURED). MEASURED: a feature created by
NewEntity(45) (o3d_baseEvolution) shows in the tree as 46 (o3d_bossEvolution) and its definition
answers ksBossEvolutionDefinition - NOT ksBaseEvolutionDefinition. Recognition by the creation-response
number would never find it: the same defect was measured at the hole (52 → 583) and at rotation (27 →
584). The parameter set lives on IRotated, and it has no API5 definition at all (entity.GetDefinition()
returns null, MEASURED at the SM-03 acceptance). The feature index is taken by matching on composition,
not by angle: an angle is not an identifier, and FindIndexesByAngle remains a fallback. B3 features are
read from the LIVE model by routes measured in probes BO.2–BO.11, SP.10 and RP.8–RP.12. Some
reposition-family parameters do not read at all, and the reason is named in solid.unreadable_parameters
rather than substituted with a zero. A failure reason is NAMED rather than left as an empty field:
"not read" and "zero" must be distinguishable - silence is a claim too, and an empty field is
indistinguishable from "forgot to fill it in". OperationResult lives only in API7, and its absence is a
route boundary, not a zero. The names and MEASURED reasons already sit in solid.unreadable_parameters,
and duplicating them here would make the summary unreadable. A pattern edit is chosen by the pattern
FIELD itself, not by the tree type number: for the other families the number is measured, for a
pattern it is not, and it must not be guessed. The pattern branch stands BEFORE the API5 definition
read: a pattern feature has no API5 definition at all (the object is created by the API7 factory), so
below it would fall into "this feature is null" and the edit would be unreachable. Couplings were once
accepted and swallowed (MEASURED: a "distance1_mm + couplings" call on a chamfer returned success while
sibling shift_mode and section_refs were rejected INVALID_ARGUMENT). Found by unit test
SolidFeatureClassificationTests. The hole branch stands HERE, not among the branches by API5
definition: a native hole has NO definition - ksHoleDefinition does not exist among the 67 declared
definitions of the vendor interop (recorded in docs/04) - and `kompas_get_feature` reads a hole the
same way (definition_interface = null). Rotation has no API5 definition at all, GetDefinition() returns
null, and QI(IRotated) on a tree entity refuses (MEASURED); a rotation edit changes only angle and
direction, and profile and axis retargeting was not measured. Reposition has no API5 definition at all
(GetDefinition() returns null), and the API7 object is not an API5 feature - so neither the definition
nor QI will do (MEASURED); 569 (o3d_BodyReposition) is the CREATION side, the feature lies under 79 in
the tree. Split and cut have no API5 definition, and the API7 object (ISplitSolid, ICut) is not an API5
feature (MEASURED); 633 is o3d_SplitSolid, 50 is o3d_cutByPlane, and both numbers are read from the
TREE, not from the creation factory (for a split the factory and tree diverge just like the hole
52/583). Boolean is recognised by number 69 (o3d_aggregate) in the tree, not by the API5 definition:
the route through ksAggregateDefinition measurably does not work (it has a writable BooleanType and NO
way to set bodies - OQ-A16). The operation-kind edit by the API7 route was MEASURED: rewriting
IBoolean.BooleanType on an existing feature changes the geometry, and the "write + Update()" pair was
confirmed by control E-E. The B5 branch stands HERE, not earlier: above, families with API5 definitions
have already rejected foreign fields by name, and "shift_mode to a chamfer" reads clearer to the caller
than "the feature does not answer the sweep interface". Recognition is by the FIELD itself, not by the
tree type number: for a sweep the creation number and the tree number diverge (45 → 46, step B5.12),
and addressing by number would edit the wrong feature. Radius and edge set are different routes and
different edit subjects; they must not be mixed in one call: "changed both" would be indistinguishable
from "one of the two applied". Draft and its orientation carry over from what the feature reports: a
parameter the caller never mentioned must not silently reset to zero. SetSketch returns true, but
GetSketch() reads back the PREVIOUS sketch and the volume does not change - the support change is not
applied by this route. The cached-RCW hypothesis was not confirmed: writing to a fresh object gives the
same outcome; the mode stays blocked. MEASURED by row L12: when the refusal came after BumpRevision,
the document got a new revision with an unchanged model, and all issued references went stale because
of an operation that did nothing. The one written through may be a cached view, and "we called
SetSketch" is not evidence that the model accepted it. KOMPAS accepted SetSketch and did not change the
model. Reporting this as "success" would lie to the caller about the support edit, so the route refuses
honestly and after the read-back: the feature is intact, the volume unchanged, nothing happened.

## <a id="save-state-fingerprint"></a>Состояние сохранности и отпечаток модели - история из кода

Отпечаток отвечает ровно на один вопрос - менял ли модель кто-то, кроме нас: правка в UI не проходит
через BumpRevision, и заметить её больше нечем. Нечитаемый отпечаток НЕ доказывает неизменность и даёт
"unknown", а не "clean": ранее отражённый `IsSaved` и сравнение отпечатков вместе сообщали `dirty=false`
сразу после мутации, обесточивая обе защиты закрытия.

## <a id="document-events"></a>События документа-модели: маршрут есть, ловят только перестроение

DOC: `eventscommon.html` - для Automation события идут стандартным механизмом ConnectionPoint
(`IConnectionPoint::Advise`/`Unadvise`), отписка - обязанность подписчика;
`ksdocument3d_getdocument3dnotify.html` - источник подписки даёт `ksDocument3D::GetDocument3DNotify`;
`ksdocument3dnotify_events.html` - у `IDocument3DNotify` ровно 21 событие, и ни одно из них не
называется «документ изменился»; `ksdocumentfilenotify_closedocument.html` - «При обработке данного
события необходимо отписаться от всех событий, связанных с закрываемым документом.». Перечень снят в
`reference/kompas-sdk-v24/docs-wire-20261031-events/` (130 страниц, отрицательный контроль: имена
`ksdocument3dnotify_modelchanged`/`_changed`/`_documentchanged`/`_onchange` дают 404).

MEASURED (проба `scripts/probes/events`, подписка из процесса вне КОМПАС, тот же экземпляр):
`FindConnectionPoint` по IID `b6c1bcfd-68da-4a0a-a95c-296084c6a01a` находит точку, `Advise` отдаёт
cookie, `Unadvise` проходит. События доходят до внешнего процесса:

| Действие | Событие | Задержка |
|---|---|---|
| своя мутация (глубина +5, `Update` + `RebuildDocument`) | `Rebuild` | в пределах 3 с ожидания |
| мутация из другого процесса с `RebuildDocument` | `Rebuild` | 1,1 с с запуском процесса |
| мутация из другого процесса без `RebuildDocument` (только `Update`) | нет | - |
| переименование детали (`ksPart.name`) | нет | - |
| `SaveAs` | нет | - |
| `close` | нет | - |

INVARIANT: единственный пригодный сигнал - `Rebuild`, и он приходит только когда модель
перестроена. Изменение, которое не приводит к перестроению, события не даёт вовсе, поэтому подписка
не заменяет проверку отпечатка, а дополняет её. Своё перестроение тоже даёт `Rebuild`, значит
«своё/чужое» нельзя решить по имени события - нужен признак, выставленный до вызова, либо сверка
отпечатка в момент отметки.

MEASURED (доставка): в пробе, где очередь сливается сразу, событие приходит в первые 400 мс. В
продукте доставка идёт насосом STA, а он работает ТОЛЬКО между командами: замер по журналу отметки
дал задержки 1,39 и 1,42 с после своего перестроения, то есть окно в миллисекундах «своё/чужое» не
разделяет - любая граница по часам либо режет своё событие (лишняя ревизия под командой), либо
пропускает чужое. На одно своё действие приходится одно или два события (замер: 98 действий без
событий, 46 с одним, 29 с двумя, трёх не было ни разу). Поэтому признак «своё» - СЧЁТЧИК на burst
(`DocumentEventMark.ExpectOwnBurst`), а не время: он открывается перед своей мутацией и при
регистрации документа (открытие само перестраивает модель и даёт то же событие через 30 мс), а
`TryTake` его закрывает. Прогон на одном экземпляре КОМПАС: при втором экземпляре в ROT второй
клиент получает пустой `ActiveDocument3D`, и половина таблицы не измеряется - это условие
воспроизведения, а не свойство событий.

LIMIT: чужое перестроение, попавшее в тот же burst между своими событиями, считается своим - его
видит проверка отпечатка перед следующей мутацией, но не отметка. Чертёж и спецификация в этом
наряде не подписываются и остаются `conservative`; события `ksDocumentFileNotify` (сохранение,
закрытие) не подписывались - по таблице выше `SaveAs` и `close` на `IDocument3DNotify` не
отзываются.

MEASURED (границы «своё/чужое» по времени и по насосу НЕТ): проверено два устройства, оба не дают
границы. (1) Насос очереди в конце своей команды: неблокирующий `PeekMessage` сразу после мутации
забирает только уже поставленное, а `Rebuild` ставится позже - доставка идёт, когда насос STA
прокрутится между командами, поэтому в конце команды очередь пуста. (2) Закрытие пачки по факту
доставки: закрывать нечего, своего события в команде ещё нет. Остаётся счётчик `OwnBurst`, и он
переживает ответ команды. Замер (строка `EV.external.after_own`): своё перестроение 9 → 10, затем
чужое переименование с перестроением через 3 с - ревизия осталась 10, отметка чужое не увидела;
документ при этом изменён (`dirty`), а отпечаток `1:1:40;30;30;0;0` не изменился ни от того, ни от
другого.

| Порядок | Что приходит | Итог |
|---|---|---|
| своя мутация с перестроением | 1-2 `Rebuild` между командами | пачка поглощает их, ревизия +1 от мутации |
| своя мутация, затем чужое перестроение до следующей команды | `Rebuild` в той же открытой пачке | поглощается как своё: ревизия НЕ растёт (`EV.external.after_own` = NAMED) |
| чужое перестроение после `TryTake` (следующая команда уже была) | `Rebuild` | +1 отметкой, документ изменён (`EV.external.revision`) |
| своя мутация без перестроения (создание эскиза) | ничего | пачка ждёт `TryTake` |

LIMIT (точная формулировка): чужое перестроение, пришедшее между своей мутацией и следующей командой,
считается своим и ревизию не двигает. Изменение не видно до следующей мутации, где его ловит сверка
отпечатка, - но при `fingerprint_blind` (правка без смены `тела:признаки:габарит`) не видит и она.
Устройства, которое разделило бы эти два события, в документированном маршруте нет: имя события одно,
задержка доставки (1,39-1,42 с) больше промежутка, а насос в команде очередь пустой. Обходы (опрос по
таймеру, отдельный поток, ожидание события внутри команды) запрещены нарядом §5 и не делались.

MEASURED (burst нужен не только мутации): модель перестраивает не только мутация. Отказ
`kompas_update_feature` по смене опорного эскиза (пробная запись `SetSketch` + `Update` +
`RebuildDocument`) перестраивает модель ДО проверки и уходит отказом, ревизию не поднимая: без burst
следующая команда читала это событие как чужое, поднимала ревизию и гасила все ссылки (строки
L11-L13 приёмки: ревизия 12 → 13, `kompas_measure` отказывал `STALE_REFERENCE`). Выгрузка развёртки
строит вид по ФАЙЛУ детали (`AddStandartViews`) и перестраивает саму деталь: без burst сохранённая
деталь к следующей команде выглядела изменённой снаружи, и повторная выгрузка отказывала
`DOCUMENT_DIRTY` (строка SMB.41). Правило: burst открывается перед ЛЮБЫМ вызовом, который
перестраивает модель, - в том числе перед пробной записью, которая закончится отказом, и перед
построением вида. Замер после починки: последовательность L11 даёт ревизию 12 → 12 и читаемый объём
72000; группа SMB - 72 PASS / 0 FAIL и ни одной отметки за всю группу.

TEST: группа `--events-only`, строки `EV.*` (`scripts/mcp-smoke.py`, `events_checks`). Чужое изменение
делает проба `scripts/probes/events` из ДРУГОГО процесса и привязывается к активному документу того
же экземпляра, поэтому деталь создаётся последней - иначе активен чертёж и проба отвечает «нет
активного документа-модели». Положительный контроль `EV.external.fingerprint_blind` -
переименование с `RebuildDocument`: отпечаток `тела:признаки:габарит` не меняется, событие приходит.
Проверено снятием отметки: без `ApplyExternalChangeMark` падают ровно `EV.external.revision`,
`EV.external.fingerprint_blind` (ревизия 6 → 6 при том же отпечатке) и `EV.close.unsubscribed`, то
есть строки держатся событием, а не отпечатком. Порядок «своё, затем чужое без команд между ними»
фиксирует строка `EV.external.after_own` и модульный тест `DocumentEventMarkTests`
(`ForeignEventInsideTheOwnWindow_IsAbsorbed`): она названа NAMED со ссылкой на `LIMIT` выше, потому
что измеренное поведение - поглощение, а не поимка. Если граница когда-нибудь появится, та же строка
даст PASS без правки. Правила подписки проверяются без COM в `DocumentEventSubscriptionTests`: отказ
подписки (`notify_source_null`, `connection_point_container_absent`) оставляет документ на
`conservative`, второй `Dispose` не даёт второго `Unadvise`, а отказ `Unadvise` пишется в журнал
Worker (`unadvise refused`), потому что сам `Dispose` его глотает.

MEASURED (`EV.worker_restart`): после убитого Worker старые объекты мертвы
(`DOCUMENT_NOT_FOUND` - подписка на них не переходит), а `kompas_connect mode=attach` отвечает
`APPLICATION_DISCONNECTED`: сеанс принадлежал убитому Worker, и прикрепляться к нему не к чему.
Штатный путь назад - новый сеанс (`mode=launch`) и переоткрытие файла тем же прибором; после него
чужое изменение ловится ровно +1. Строка идёт этим путём и заканчивается PASS или FAIL, промежуточного
NAMED у неё больше нет.

## <a id="external-change-marker"></a>Маркер чужого изменения: событие несёт его так же, как отпечаток (07.11.2026, наряд `CLIENT_FINDINGS_0_13_0_EXT`)

**Что измерено (клиентская приёмка 0.13.0, попытка 7, `part2` F2).** Чужое изменение названо
ЗАЩИТОЙ, но не маркером: правка в окне КОМПАС (глубина 10 -> 30) и правка чужим процессом через COM
(`EVProbe --mutate`: `Update`, `RebuildDocument`, без сохранения) давали `revision` +1, новый
`fingerprint`, `STALE_REFERENCE` на прежнюю ссылку и `REVISION_CONFLICT` на мутацию с прежней
ревизией, а в `unverified_aspects` маркера `external_change_detected` не было ни в одном из двух.

**Причина.** Оба замера прошли ПУТЁМ СОБЫТИЯ (`Rebuild` приходит на правку с `RebuildDocument` -
таблица выше), а `ApplyExternalChangeMark` поднимает ревизию через `BumpRevision`. Тот сам снимает
новый отпечаток, ставит `OwnChangesSinceObservation++` и `ExpectOwnBurst()`, и следующая сверка в
`ApplyObservedFingerprint` читает изменение как СВОЁ - расхождения не видит и заметки не отдаёт.
Маркер оставался недостижимым при любом маршруте с событием.

**Решение.** `BumpRevision` не меняется: счётчик своих изменений и есть то, что не даёт одному burst
поднять ревизию дважды. Событийный путь выставляет `DocumentEntry.ExternalChangePending`, а
`Api5Session.Context` публикует `external_change_detected` ОДИН раз - в первом чтении контекста после
burst - и снимает признак: повторное чтение маркер не повторяет и ревизию не двигает. Своя мутация
маркера не даёт: её `Rebuild` поглощается окном `ExpectOwnBurst`, `TryTake` возвращает `false`.
Ветка отпечатка сохранена и предпочтительна: если отпечаток разошёлся, заметка приходит от неё, а не
от события, и маркер всё равно один.

**Уточнение неверного утверждения.** «Событие перестроения от чужого процесса не приходит» -
неверно для маршрута с `RebuildDocument` (и это измерено обеими правками приёмки). `conservative`
обоснован другим: доставка события не гарантирована для всех маршрутов правки - правка одним
`Update` без `RebuildDocument` не поднимает события вовсе (таблица выше), а переименование и
`SaveAs` не поднимают его никогда. Комментарий `DetectionFor`, описание `external_change_detection`
и описание `kompas_get_context` приведены к этому.

**Чем подтверждено.** Строки `EV.external.marker` (чужая правка чужим процессом: ревизия +1, в
`unverified_aspects` есть `external_change_detected`, повторное чтение маркер не повторяет и ревизию
не двигает) и `EV.own.no_marker` (своя мутация маркера не даёт). ИЗМЕРЕНО на сборке ДО правки:
`EV.external.marker` падает - ревизия растёт, маркера нет; `EV.own.no_marker` проходит и до правки.

**Порядок «чужая правка, затем мутация клиента, затем чтение» (08.11.2026, наряд
`DEBT_EXTERNAL_MARKER_ORDER_0_14`, строка долга 86).** Строку держит `EV.external.marker_after_conflict`:
`--mutate --height 50` из чужого процесса, затем `kompas_create_sketch` с ПРЕЖНЕЙ ревизией отвечает
`REVISION_CONFLICT` до COM и ревизию не двигает, первое чтение после отказа называет маркер ОДИН раз и
даёт ровно `r0 + 1`, повтор маркер не повторяет, а мутация с новой ревизией проходит `+1` без маркера.
Причина, по которой маркер не теряется: отказ приходит ПОСЛЕ `RequireDocument`, который уже применил
событийную отметку (`ApplyExternalChangeMark`), поэтому отметка ждёт первого чтения.


## <a id="object-type-numbers"></a>Номера признаков в дереве API5 - история из кода

Ранее эти ссылки вели на комментарии к константам KompasObjectTypes в Api5Session.cs.

Булева операция: после kompas_boolean в дереве появляется ровно одна запись -
`type=69 "Boolean operation:1"`. Разделение: после kompas_split появляется ровно одна новая запись -
`type=633 "Cut:1"`. Сечение плоскостью: после kompas_cut_by_plane появляется ровно одна новая запись -
`type=50 "Section:1"`. Инструмент измерения - `scratch/b3-measure-feature-types.py` через
`kompas_list_features`.

## <a id="plane-offset-sign"></a>Смещение плоскости: знак и направление

DOC: `ksplaneoffsetdefinition_props.html`, «смещение вдоль нормали базовой плоскости». MEASURED:
`direction=true` means offset along the plane's own normal for XY, XZ and YZ alike.

**Поправка 07.11.2026 (дефект пользователя на 0.13.0): отказ вида называет причину и итог возврата.**
MEASURED у пользователя: первый `kompas_export_image view=isometric keep_view=true` сразу после
сохранения сборки ответил `VIEW_UNAVAILABLE` с `type_after=null` (SetCurrent вернул true) и «прежний
вид не удалось восстановить»; повтор с новым `operation_id` дал PNG. Воспроизвести не удалось: 20
новых сборок (две детали, сохранение, немедленный снимок) дали 20 снимков и 0 отказов. Поэтому правка -
ДИАГНОСТИКА, а не задержка и не повтор: `ViewSwap.ReadCurrent` считает прочитанные проекции и отказы
чтения, `ViewCauses` называет причину (`current_projection_named`, `no_current_projection`,
`read_failed`, `unpublished_current_projection`), и те же сведения вместе с итогом восстановления
прежнего вида публикуются и в ответе (`view_read_attempts`, `view_read_failures`, `view_cause`), и в
`details` отказа (`view_cause`, `read_attempts`, `read_failures`, `view_switch_attempted`,
`previous_view_restored`). Ожидание готовности окна и повторное обратное чтение НЕ добавлены: без
документированной опоры это был бы подбор задержки (наряд §1.3). Строки `CB13.7`-`CB13.8`, отчёт
`CLIENT_BUGS_0_13_0_CODEX_REPORT_20261107.md`.

## <a id="view-swap"></a>Applying and restoring a view projection (probe VIEW, 05.10.2026)

Projection control for a snapshot uses the documented API5 route: `ksDocument3D.GetViewProjectionCollection()`
(`ksdocument3d_getviewprojectioncollection.html`) → `ksViewProjectionCollection`
(`ksviewprojectioncollection.html`: `GetCount`, `GetByIndex`, `refresh`, `viewProjectionScheme`) →
`ksViewProjection` (`ksviewprojection.html`: `GetViewProjectonType`, `IsCurrent`, `SetCurrent`). The type
applied is `ksViewProjectionType` (`ksviewprojectiontype.html`) - isometric is 7 - NOT the API5
`ProjectionType`; the two enums do NOT share their numbers and the help page says the correspondence is
not implied. The published names are ASCII (front/rear/up/down/left/right/isometric) because the kernel's
own names ("#Спереди") are localized.

MEASURED (probe VIEW, invisible and visible document): a projection change does NOT raise
`IKompasDocument.Changed` - false before, false after, false after the restore. The document revision is a
server-side counter and is untouched, so restoring the previous view after the snapshot is honest, not a
courtesy. MEASURED: `SetCurrent()` returning TRUE is NOT the result - the type read back from
`GetViewProjectonType()` is, and a mismatch refuses `VIEW_UNAVAILABLE` rather than snapping under a label
the kernel never confirmed. MEASURED: the raster extent is fitted to the model's extent in the CURRENT
projection, so different projections legitimately differ in size (front 399×320, up 399×202, isometric
423×503), and two consecutive snapshots of one projection are byte-identical. MEASURED: the CURRENT
projection of a freshly created part is dimetry (type 8); it reads back through <c>GetViewProjectonType</c>
and, once <c>dimetric</c> is published, is restorable, so a first <c>view</c> without <c>keep_view</c>
succeeds and restores it. LIMIT: a projection type the collection does not carry, or one with no published
name, cannot be restored; a call asking to switch without <c>keep_view</c> then refuses BEFORE the first
<c>SetCurrent</c> rather than move the window. MEASURED: that condition is reachable through documented
calls - a VISIBLE window (`connect(launch, make_visible=true)`, documents inheriting the app's visibility)
answers no `IsCurrent=true` before the first `SetCurrent`, so the refusal is measured live, not only coded.
INVARIANT: an UNCONFIRMED switch (`SetCurrent` invoked, the read-back disagreeing) restores the previous
type EVEN UNDER `keep_view` - the consent covered a CONFIRMED projection, and the window may already have
moved; the outcome is named in the refusal, whose text never ends in an empty tail. The restore itself
never throws - an exception out of the caller's <c>finally</c> would replace a finished snapshot's result
with a refusal.

## <a id="selection-predicate-fields"></a>Предикат выбора граней: применяется ровно то, что объявлено (07.10.2026)

**Что было.** `ResolveSelection` начинался с ветки `UnsupportedPredicateFields`: она собирала имена
полей, которых реализация не применяет (`coordinate_space`, `extremum_axis`/`extremum_mode`,
`bbox_range_mm`), и отказывала `INVALID_ARGUMENT`, если такие поля пришли.

**Что измерено.** Ни одно из этих имён не достижимо: объект `selection_predicate` в опубликованной
схеме закрыт (`additionalProperties=false`), а Хост валидирует аргументы против схемы инструмента
(`ToolInvoker.Validate`) ДО отправки команды в Worker. Ветка отказа не могла сработать ни разу —
мёртвый код, обещавший проверку, которой нет.

**Что решено.** Ветка и метод удалены; поля `coordinate_space`/`extremum_*`/`bbox_range_mm` убраны из
контракта (см. `docs/decisions/contracts.md#selection-predicate-coordinate-space`). `ResolveSelection`
применяет ровно те поля, что объявлены: `surface_type`, `area_range_mm2`, `normal_direction`,
`normal_angle_tolerance_deg`. Нормаль читается в системе координат детали, которой принадлежит тело, —
инструмент работает от ссылки на тело и другой системы координат не имеет.

## <a id="attach-candidates"></a>Кандидаты attach - записи ROT, а не процессы ОС (07.10.2026)

**Что было.** `running_instances` считает процессы `KOMPAS` в ОС, а `attach` выбирает из записей
Running Object Table по ProgID КОМПАС. Числа отвечают на разные вопросы, но в ответе было только одно
из них.

**Что измерено.** Клиентский агент (отчёт `mcp-bugs.md`, замечание к MCP-001): `running_instances = 2`,
а `attach` без `process_id` подключился к PID 14672 без `AMBIGUOUS_APPLICATION`. Код ведёт себя по
своему правилу — кандидатов была одна запись ROT, — но клиент, видя два экземпляра, не может понять,
почему выбор однозначен. Дефект в контракте, а не в выборе.

**Что решено.** В ответ `kompas_capabilities` добавлено `rot_kompas_entries` — число записей ROT,
посчитанное ТЕМ ЖЕ перечислителем (`RunningObjectTable.EnumerateKompasEntries(KompasProgId)`), которым
пользуется `Api5Session.Attach`. Сбой перечисления даёт `null` и названную причину в
`rot_kompas_entries_failure`, а не ноль: «перечислитель бросил» и «КОМПАС не зарегистрирован» —
разные диагнозы, и ноль молча утверждал бы второй. Описания `kompas_connect` и `kompas_capabilities`
называют разницу прямо. Второй процесс при одной записи ROT на живом прогоне 07.10.2026 не наблюдался;
специально этот случай не исследовался (наряд §B4.4).

## <a id="extrude-self-check"></a>Невычислимое ожидание выдавливания - невыданная проверка (08.10.2026)

**Что было.** Когда ожидаемый объём посчитать было не из чего (профиль записан под другой ссылкой,
дуги без аналитики, переоткрытый документ), `kompas_extrude` всё равно выдавал проверки
`expected_basis` и `volume_delta` с `passed=false` и `observed=not_computable`.

**Что измерено.** 08.10.2026 клиентской приёмкой 0.3.0 (два случая: окружность R52 и плита 40×40×10)
и воспроизведено на бинарях дерева (группа R40, строка `R40.02` до правки): при ВЕРНОЙ геометрии
(расхождение 8·10⁻¹¹ мм³) проверки шли с `passed=false`, а в том же ответе лежал
`volume_delta_mm3` с основанием `new_body_volume`.

**Что решено.** Ожидание, которое посчитать нельзя, НЕ выдаёт проверку с `passed=false`: причина
уходит в `unverified_aspects` первой строкой (`expected_volume_not_computable - …` с названием
причины), `geometry_confirmed` остаётся `false`, уровень — `call_returned`. «Не подтверждено» и
«проверено и не совпало» — разные состояния, и клиент должен их различать.

**Тот же приём в соседних местах.** Проверены `Api5Session.Chamfer.cs` (фаска по углу),
`Api5Session.Geometry.cs` (скругление и фаска по рёбрам), `Api5Session.Hole.cs` (создание отверстия и
правка отверстия). Везде проверка `volume_delta` выдаётся только тогда, когда ОБА объёма прочитаны;
непрочитанная пара даёт названную причину в `unverified_aspects` (`volume_delta_not_computable - …`),
а не провал. В правке отверстия тем же правилом закрыта и проверка `volume_expected`.

## <a id="pattern-read-back-mark"></a>Провал сверки параметра при создании массива - помечается (08.10.2026)

**Что было.** `FinishPattern` добавлял проверку `read_back_save_initial_orientation`, но при её
провале не ставил пометку, тогда как правка массива в том же случае ставит
`parameter_not_read_back` в `unverified_aspects` первой строкой.

**Что решено.** Правило вынесено в `PatternReadBackMarks` (`Domain/Geometry`): при провале любой
проверки `read_back_*` пометка идёт первой. Создание и правка берут одну и ту же строку константой,
поэтому разойтись не могут. Правило — чистая функция проверок, поэтому проверяется подменённым
чтением (`PatternReadBackMarkTests`), а не живым КОМПАС. Отказ не вводится: у правки его тоже нет.

## <a id="arc-direction-documented"></a>Направление дуги: документированное значение вместо 0 (карточка DOC-009, 08.10.2026)

**Что было.** `DrawSketchEntity` передавал в `ksArcByAngle` два угла, отсортированные как `Min`/`Max`,
и `direction = sweep >= 0 ? 1 : 0`. Справка страницы `ksdocument2d_ksarcbyangle.html` называет ровно
два значения: `1` — против часовой стрелки, `-1` — по часовой. Значение `0` в справке отсутствует,
то есть в ядро уходило недокументированное число.

**Что измерено.** 08.10.2026 зондом `scratch/_e08_arc_probe.py` четырьмя различающими случаями
(`start = 30°`, `sweep` = +60, −60, +270, −270). Различает их ОБЪЁМ выдавленного сегмента, а не
чтение ответа адаптера: при `|sweep| < 180°` обе дуги идут по одним и тем же точкам. Измеренные
объёмы: `815.274663354716`, `815.2746633547155`, `25705.750411731082`, `25705.75041173108` — все
четыре совпадают с сегментом нужного размаха, ни один не дал дополняющую дугу. Те же четыре числа
получены ДО правки, на бинарях поставки 0.4.0, — то есть прежнее поведение было верным, а
недокументированным было только ЗНАЧЕНИЕ параметра.

**Что решено.** Углы передаются в порядке «начальный, конечный» (как называет их справка), а
направление — документированными `1`/`-1` по знаку размаха. Сдвиг углов на целое число оборотов
(`ArcEndpoints`) сохранён. Аддитивность доказана контролем на тех же четырёх случаях: числа до и
после правки совпадают до последнего знака, включая ветви, которых правка не касалась.

**Дуга по концам.** Страница `ksdocument2d_ksarcbypoint.html` документирует второй маршрут —
центр, радиус, начальная точка, конечная точка, направление. Он и опубликован: `start_point_mm`,
`end_point_mm` и обязательный `clockwise`. Две формы взаимоисключающие, и смешение отвергается
`INVALID_ARGUMENT` до COM (`SketchValidation`), потому что по одним и тем же двум точкам проходят
ДВЕ разные дуги, и умолчание нарисовало бы дополняющую.

## <a id="pattern-initial-objects"></a>Исходные объекты массива: один объект — не массив (карточка OBS-014, 08.10.2026)

**Что было.** `Api7Pattern.InitialObjectCount` принимал только форму массива:
`pattern.InitialObjects is Array array ? array.Length : null`. Проверка `initial_objects_bound`
(«исходные объекты привязаны») при этом проваливалась на верном признаке, а клиент видел
`initial_objects_bound=false` при живых исходных операциях.

**Что измерено.** Справка `ifeaturepattern_initialobjects.html`: `InitialObjects` — VARIANT, и
возвращается `VT_DISPATCH`, **если копируется ОДИН объект**, и `VT_ARRAY | VT_DISPATCH`, если
объектов больше одного. То есть у массива с одним источником форма не массив, и прежнее чтение
объявляло «исходных объектов нет» там, где он один. Живой прогон 08.10.2026
(`scratch/_e08_before_after.py`): после правки чтение даёт `исходных объектов 1`, проверка
`initial_objects_bound` — `passed=true`; на бинарях 0.4.0 тот же сценарий даёт `false`.

**Что решено.** Одиночный `VT_DISPATCH` считается ОДНИМ исходным объектом, массив — своей длиной,
`null`/`DBNull` — «не прочитано». Правка сделана в одном месте (`Api7Pattern.InitialObjectCount`),
поэтому её видят и создание, и `kompas_get_pattern`, и правка массива.

## <a id="pattern-declared-volume"></a>Провал заявленного объёма массива назван (карточка OBS-014, 08.10.2026)

> **ЗАМЕНЕНО 09.10.2026.** Правило ниже — «несбывшееся заявленное ожидание ПОМЕЧАЕТ результат, а не
> отклоняет вызов» — отменено решением заказчика от 09.10.2026 и заменено единым правилом
> `docs/decisions/adapter-core.md#declared-expectation-rule`: у ВСЕХ инструментов, включая массив,
> несбывшееся заявленное ожидание объёма — ОТКАЗ. Запись не стирается: она остаётся историей
> прежнего решения. Живая строка `E08.04` (заведомо неверное `expected_volume_mm3`, ожидавшая
> «пометку») переведена на «отказ» тем же решением.

**Что было.** Провал проверки `document_volume` (клиент передал `expected_volume_mm3`, он не сошёлся)
оставался только строкой в массиве `checks`: в `unverified_aspects` ничего не добавлялось, и ответ
выглядел успехом без пометки.

**Правило, которому приведено.** Выдавливание (`Api5Session.Geometry.cs`, проверка `volume_delta` и
пометка `volume_delta_not_confirmed`) отвечает так: заявленное ожидание, которое не подтвердилось,
НАЗЫВАЕТСЯ в `unverified_aspects`, уровень не поднимается до `geometry_checked`, отказ после уже
применённой мутации НЕ вводится. Это же правило применяют другие мутации профиля.

**Что решено.** Решение вынесено в `DeclaredVolumeMarks` (`Domain/Geometry`) — чистая функция двух
чисел, поэтому проверяется подменённым чтением объёма (`DeclaredVolumeMarksTests`), а не живым
КОМПАС. Массив добавляет `document_volume_not_confirmed` в свои `unverified_aspects`. Живая строка
`E08.04` гоняет заведомо неверное `expected_volume_mm3`: проверка `document_volume` — `passed=false`,
пометка на месте, ответ остаётся `succeeded` без отказа.

## <a id="feature-read-sketch-ref"></a>Ссылка на опорный эскиз в kompas_get_feature (карточка ревьюера, 08.10.2026)

**Что было.** `Api5Session.Features.cs` ВСЕГДА клал в `unverified_aspects` строку
`sketch_reference_not_resolved` — «GetSketch() отдаёт объект, но обратно в ссылку сервера он пока не
отображается», — хотя `kompas_list_features` ссылку уже отдаёт тем же помощником `SketchRefOfFeature`.

**Что решено.** `kompas_get_feature` публикует необязательное поле `sketch_ref` тем же помощником
`ReferenceForObject`/`SketchRefOfFeature`, поэтому один эскиз получает ОДИН живой адрес от обоих
инструментов. Пометка ставится только тогда, когда ссылка действительно не получена, и несёт причину.
Живая строка `E08.05`: `create_sketch` → `extrude` → `get_feature` даёт ту же ссылку, что
`create_sketch` и `list_sketches`, и пометки в ответе нет.

## <a id="material-direction-toward"></a>Направление выреза: `positive` не одно и то же для cut и для boss (наряд CLIENT_BUGS_20261009, 09.10.2026)

**Что видел клиент (Omega, CP05b, OBS-021/OBS-019).** Эскиз окон на XY (z=0), тело колеса над
плоскостью. `kompas_extrude {operation: cut, extent: blind, direction: positive}` вернул
`NO_GEOMETRY_CHANGE` — материал в +z не снят; тот же профиль с `direction: negative` снял ровно
75,1865080803 мм³. У base и boss `positive` материал в +Z добавляет, поэтому подсказка «positive — по
нормали эскиза» описывала поведение cut неверно.

**Что измерено на v24 (живой прогон `--extrusion-only`, 39 PASS, 09.10.2026).** Пластина z=[0,10]:
`cut` при эскизе на верхней грани и `positive` снимает 392,69908169872417 мм³ (π·5²·5) — материал
уходит ПРОТИВ нормали; `cut` при эскизе на нижней грани и `negative` снимает столько же — ПО нормали;
`cut negative` от верхней грани даёт `NO_GEOMETRY_CHANGE` (материала выше нет). `base positive` даёт
габарит z=[0,10], `base negative` — z=[−10,0].

**Справка (источник, а не догадка).** `kscutextrusiondefinition_directiontype.html` /
`ksbossextrusiondefinition_directiontype.html` / `ksbaseextrusiondefinition_directiontype.html`,
примечание 3: «Для вырезаемого элемента выдавливания направление противоположно нормали». Примечание 2:
«Прямое направление совпадает с нормалью, проведенной к плоскости эскиза». `ksDirectionTypeEnum`:
`dtNormal=0` — прямое, `dtReverse=1` — обратное, `dtBoth=2` — в обе стороны.

**Что решено (решение заказчика, 09.10.2026 — вариант B).** Поведение КОМПАС НЕ меняется: адаптер
по-прежнему сводит `positive` → `dtNormal`, как и в UI КОМПАС. Вместо смены поведения:
1. описание поля `direction` в каталоге говорит об инверсии ПРЯМО и называет источник;
2. ответ выдавливания публикует ФАКТИЧЕСКУЮ сторону материала в координатах детали —
   `material_removed_toward` (для cut) или `material_added_toward` (для base/boss), а когда по
   габариту сторону назвать нельзя, причина идёт в `material_toward_unavailable`.

**Почему сторона ВЫВОДИТСЯ, а не берётся из запроса.** Сторона считается по ИЗМЕРЕННОМУ сдвигу
габарита целевого тела вдоль оси плоскости эскиза: у выреза сторона — та, чей предел ушёл внутрь, у
boss/base — та, что выросла. Запрос `direction` её не задаёт (для cut он инвертирован), а знак
нормали базовой плоскости в проекте не измерен, поэтому вывод из запроса был бы догадкой. Отсюда же
граница: вырез, снявший материал ВНУТРИ тела, габарит не двигает, и сторона честно не называется —
живые строки `CB9.2`/`CB9.3` это держат, `CB9.9` держит положительный случай (`+z`).

**Альтернатива, отвергнутая заказчиком.** Единый смысл `positive` для всех операций (для cut:
`positive`→`dtReverse`) означал бы смену поведения: строки `EX39`/`EX40`/`EX41` прибора и уже
подстроенные вырезы клиента (Omega использует `negative`) инвертировались бы. Названо, решение
заказчика — оставить.

### Доводка F1: сторона из нормали эскиза, когда габарит молчит (наряд CLIENT_BUGS_20261009_FOLLOWUP, 09.10.2026)

**Зачем.** Сторона выводилась ТОЛЬКО из сдвига габарита целевого тела. Отверстие или карман ВНУТРИ
тела — самый частый вырез — габарит не двигает, и поле молчало (`CB9.2`/`CB9.3` до доводки несли
причину вместо стороны). Нормаль плоскости эскиза доступна для ЛЮБОЙ плоской опоры, поэтому сторона
теперь берётся из неё.

**Документированный маршрут чтения нормали (справка SDK 24).** `ksSketchDefinition::GetSurface` →
`ksSurface` (<https://help.ascon.ru/KOMPAS_SDK/24/ru-RU/kssketchdefinition_getsurface.html>) → `IsPlane`
(`kssurface_isplane.html`) → `GetSurfaceParam` → `ksPlaneParam` (`kssurface_getsurfaceparam.html`) →
`GetPlacement` → `ksPlacement` (`ksplaneparam_getplacement.html`; «Плоскость определяется системой
координат. Оси X и Y системы координат лежат в плоскости» — значит ось OZ системы координат плоскости
и есть её нормаль) → `GetVector(type, X, Y, Z)` с `type`: 0=OX, 1=OY, >1=OZ
(`ksplacement_getvector.html`; справка: «X, Y, Z — компоненты вектора направления оси»). Маршрут читает
ПОВЕРХНОСТЬ опоры, а не тип объекта, поэтому покрывает базовую плоскость, смещённую и плоскую грань
одинаково.

**Поправка от 09.10.2026 (наряд `CLIENT_BUGS_20261009_FOLLOWUP2`): прежний вывод о «неединичном
векторе» ОШИБОЧЕН, маршрут заменён на `GetVector`.** Прежняя редакция читала нормаль через
`GetAxis(x,y,z,type)` и объясняла неединичность вектора свойством метода. Настоящая причина: `GetAxis`
возвращает НЕ направление, а ТОЧКУ (начало размещения + вектор), и модуль «1,5 при смещении 0,5» — это
точка (0, 0, 0,5) + (0, 0, 1). Факт уже был измерен и записан в адаптере для размещения цилиндра
(`CylinderGeometry`: «`GetAxis` returns a POINT (origin + vector), not a direction») — то есть две
записи одного проекта противоречили друг другу, и маршрут нормали был взят из неверной.

**Какие опоры скрыли дефект.** Нормирование точки совпадает с нормалью ровно тогда, когда начало
размещения лежит на линии нормали через начало координат и смещение положительно. Именно такими были
ВСЕ семь опор строки `CB9.14`: базовые плоскости без смещения (начало в 0), `XY + 5` (точка (0,0,5) +
(0,0,1) = (0,0,6) → нормирование даёт +z — знак верный), верхняя и нижняя грани пластины с центром в
начале координат и её боковая грань — у всех начало размещения лежало на линии нормали через 0. Знак
ломался только при СМЕЩЕНИИ В ОТРИЦАТЕЛЬНУЮ СТОРОНУ: у плоскости `XY` со смещением −5 точка (0, 0, −5)
+ (0, 0, 1) = (0, 0, −4) нормируется в −z при истинной +z.

**Измерено после исправления (живой прогон `--client-bugs-20261009`, строки `CB9.15`–`CB9.17`).**
`GetVector(OZ)` отдаёт ЕДИНИЧНЫЙ вектор на всех опорах (базовые плоскости со смещениями 0 и ±5,
верхняя/нижняя/боковая грани), поэтому нормирование — операция без последствий; оно оставлено, потому
что справка единичности НЕ обещает, и это записано в коде как `LIMIT`, а не как «свойство метода».
До исправления те же строки дали обратный знак: `CB9.15` — `xy−5` → (0,0,−1) и `xz−5` → (0,−1,0) при
измеренных +z и +y; `CB9.17` — вырез с плоскости `XY` со смещением −5 внутри тела назвал сторону `+z`
вместо `−z` (и тот же неверный знак повторил `kompas_get_feature`). Грани пластины, СМЕЩЁННОЙ от начала
координат (пластина с центром (30, 20, 0), строка `CB9.16`), дефект НЕ показали — измерено, и это
названо: у вспомогательной плоскости от грани начало размещения таково, что нормирование точки снова
даёт нормаль, поэтому опора-грань этим дефектом не проверяется.

**Таблица измеренных знаков (живой прогон `--client-bugs-20261009`, строка `CB9.14`, 09.10.2026).**
Прочитанная нормаль сверена с ИЗМЕРЕННОЙ (base/positive: новое тело ложится вдоль нормали, знак берётся
из габарита) — совпадение на КАЖДОМ виде:

| Опора эскиза | Прочитанная нормаль | Измеренный знак | Совпало |
|---|---|---|---|
| XY (z=0) | (0, 0, +1) | +z | да |
| XZ (y=0) | (0, +1, 0) | +y | да |
| YZ (x=0) | (−1, 0, 0) | −x | да |
| XY + смещение 5 | (0, 0, +1) | +z | да |
| верхняя грань пластины | (0, 0, +1) | +z (нормаль грани) | да |
| нижняя грань пластины | (0, 0, −1) | −z (нормаль грани) | да |
| боковая грань пластины | (+1, 0, 0) | +x (нормаль грани) | да |

Таблица выше ДЕФЕКТА НЕ РАЗЛИЧАЛА (см. поправку выше): все семь опор имели начало размещения на линии
нормали через начало координат. Различающая пара — знак при смещении В ОБЕ стороны (`CB9.15`, тот же
живой прогон, ПОСЛЕ исправления):

| Опора эскиза | Прочитанная нормаль | Измеренный знак | Совпало |
|---|---|---|---|
| XY + смещение 5 | (0, 0, +1) | +z | да |
| XZ + смещение 5 | (0, +1, 0) | +y | да |
| YZ + смещение 5 | (−1, 0, 0) | −x | да |
| XY + смещение −5 | (0, 0, +1) | +z | да (до исправления — (0, 0, −1), FAIL) |
| XZ + смещение −5 | (0, +1, 0) | +y | да (до исправления — (0, −1, 0), FAIL) |
| YZ + смещение −5 | (−1, 0, 0) | −x | да (до исправления — (−1, 0, 0), совпало случайно) |

**Важное следствие про грани.** Нормаль эскиза на ГРАНИ совпадает с ВНЕШНЕЙ нормалью этой грани
(нижняя грань → −z, боковая → ±x/±y), тогда как у базовой плоскости XY нормаль всегда +z. Поэтому
тот же `direction` от верхней и от нижней ГРАНИ снимает материал в ПРОТИВОПОЛОЖНЫЕ абсолютные стороны.
Строки `CB9.10`/`CB9.11` держат знак на ПЛОСКОСТЯХ, совпадающих с торцами (как `EX41`), а `CB9.12` —
на настоящей боковой грани (вспомогательная плоскость от грани): там измеренный сдвиг габарита и
правило нормали совпали, расхождения нет.

**Правило стороны (единый смысл поля «куда ушёл материал»).** Сторона = нормаль эскиза для base/boss и
МИНУС нормаль для cut (справка: «Для вырезаемого элемента выдавливания направление противоположно
нормали»), `negative` меняет знак, `symmetric` — обе стороны (это ЗНАЧЕНИЕ «±ось (в обе стороны)», а не
`null`). В координатах детали: `+x/−x/+y/−y/+z/−z`, для наклонной плоскости — вектор.
**Унификация знака.** Прежняя редакция именовала СДВИНУВШУЮСЯ границу габарита, а не направление снятия;
для cut это давало знак, ПРОТИВОПОЛОЖНЫЙ смыслу «куда ушёл материал». Теперь оба источника используют
один смысл: `sign(Δ)` сдвинувшейся границы. Следствие названо прямо — строка `CB9.9` (cut/positive от
торца, габарит сдвинулся) сменила ожидание с `+z` на `−z`; это исправление знака, а не ослабление
утверждения, и оно опирается на измерение `--extrusion-only` (материал уходит ПРОТИВ нормали).

**Источник поля — назван.** Новое необязательное поле `material_toward_source`:
`measured_box_shift` (по измеренному сдвигу габарита; предпочитается, когда доступен) или
`sketch_normal_rule` (по правилу нормали; единственный источник, когда габарит не двигается). Оба
источника считаются независимо; если ОБА доступны и РАСХОДЯТСЯ, ответ называет это в `warnings` и в
`unverified_aspects` (строка прибора на таком случае — FAIL), а не выбирает один молча. Прочитанная
нормаль публикуется в `material_toward_sketch_normal`. `material_toward_unavailable` остаётся только
там, где нет НИ сдвига габарита, НИ чтения нормали, и называет, чего именно нет.

**Подсказка в `NO_GEOMETRY_CHANGE`.** Для одностороннего выдавливания, не изменившего тело, `details`
несут `requested_direction`, `attempted_material_toward` (сторона по правилу), `opposite_direction`, а
когда проверено по габариту тела и началу плоскости — `body_side` и `body_lies_opposite`; сообщение
по-русски говорит, куда ушла операция и что задать вместо `direction`. Автоматического повтора с другим
направлением и отката признака НЕТ (решение заказчика не принималось), `feature_ref` остаётся в `details`.

**То же чтение — в `kompas_get_feature`.** Для признаков выдавливания сторона выводится из записанного
`directionType` и прочитанной нормали эскиза (`material_toward`, `material_toward_source =
sketch_normal_rule`); когда направление или нормаль не читаются — причина в `unverified_aspects`.

**Живые строки (группа CB9, `--client-bugs-20261009`, все PASS).** `CB9.2` (внутренний вырез, сторона
`+z`, источник `sketch_normal_rule`), `CB9.3` (смещённая плоскость внутри тела, `−z`), `CB9.1`
(подсказка: `attempted_material_toward='−z'`, `opposite_direction='negative'`, `body_side='+z'`),
`CB9.10` (отверстие с верхней плоскости, `−z`), `CB9.11` (с нижней, `+z`), `CB9.12` (boss на боковой
грани: измеренный сдвиг = правило, расхождения нет), `CB9.13` (`cut/symmetric` → «±z (в обе стороны)»),
`CB9.14` (прочитанное = измеренному по всем видам опоры).

### <a id="material-toward-input"></a>Обратный перевод: сторона задаётся в координатах детали (наряд EXTRUDE_MATERIAL_TOWARD, 12.10.2026)

**Зачем обратное правило.** Предыдущие доводки научили сервер НАЗЫВАТЬ сторону в ответе
(`material_removed_toward`/`material_added_toward`), но клиент всё равно входит словом `direction`, и
слово у выреза и у base/boss означает ПРОТИВОПОЛОЖНЫЕ стороны. Клиент, не знающий правила справки,
заказывает не ту сторону, а ядро не жалуется: признак создаётся и не меняет ни одного тела
(`NO_GEOMETRY_CHANGE`). Новый необязательный вход `material_toward` (`+x`, `-x`, `+y`, `-y`, `+z`, `-z`)
называет сторону в координатах детали, а сервер переводит её тем же документированным правилом, которым
публикует сторону в ответе.

**Правило — чистая функция `ExtrusionSide.DirectionFor` в `Domain`.** По нормали плоскости эскиза (тот
же маршрут чтения: `ksSketchDefinition::GetSurface` → … → `ksPlacement::GetVector(OZ)`, см. раздел
выше) и виду операции: base/boss добавляют материал ВДОЛЬ нормали, вырез снимает ПРОТИВ неё, а
`negative` обращает просьбу. Отсюда: у base/boss `positive` ⟺ запрошенная сторона совпала с нормалью;
у cut `positive` ⟺ запрошенная сторона ПРОТИВОположна нормали. Обратная функция обязана быть ТОЧНО
обратной к `MaterialDirectionRule.Toward`, и это проверяется МОДУЛЬНЫМ тестом кругового хода на всех
шести сторонах × трёх операциях × шести осевых нормалях, а не таблицей, которую можно править под код.

**Ось обязана быть нормалью.** Запрошенная сторона не «округляется» до ближайшей оси: на наклонной
опоре сторона — вектор, и любое слово КОМПАС назвало бы другое направление. Поэтому неосевая нормаль
(угол с запрошенной осью не 0 и не 180° в допуске) — `INVALID_ARGUMENT` ДО создания признака, с
нормалью, измеренным углом и допуском в `details`; клиенту — `direction`. Допуск тот же
(`MaterialDirectionRule.AxisTolerance`, отклонение |cos| от 1), что и у именования осей: иначе «нормаль
есть +z» и «material_toward=+z лежит вдоль нормали» разошлись бы на одном векторе. Непрочитанная
нормаль — отказ с причиной, а не догадка.

**Ровно одно из двух полей.** `direction` перестал быть обязательным, `material_toward` добавлен
необязательным; оба или ни одного — `INVALID_ARGUMENT` до COM (правило режима Хоста, повторено в
адаптере для кадра, собранного руками). `symmetric` и режим `end_condition=through` выражаются ТОЛЬКО
через `direction`: `material_toward` называет одну сторону. Снятие обязательности — не ломающее
изменение: прежние вызовы работают как раньше, и это отдельная строка приёмки (`MT.08`), сверяющая,
что в ответе на вызов с `direction` новых полей НЕТ.

**Ответ.** При `material_toward`: `material_toward_requested` (сведённый к дефису), `direction_resolved`
(`positive`/`negative`) и `material_toward_requested_axis_mm` — рядом с уже публикуемыми
`material_removed_toward`/`material_added_toward` и `material_toward_sketch_normal`, так что перевод
проверяем, а не принимается на веру. Фактическая сторона СВЕРЯЕТСЯ с запрошенной; расхождение после
успешной операции не выбирается молча — оно идёт и в `warnings`, и в `unverified_aspects`. Отказ
`NO_GEOMETRY_CHANGE` при вызове с `material_toward` называет `direction_resolved` и
`material_toward_requested` в `details` — иначе клиент не отличил бы неверную сторону от неверной
плоскости; для вызова с `direction` состав `details` не меняется.

**Знак минус.** Ответ пишет сторону знаком U+2212 («−z»), а опубликованный набор слов — дефисом. Хост
сводит U+2212 к дефису ДО проверки схемой: это ОДНА просьба, и клиент, скопировавший сторону из
ответа, не должен получать отказ от собственного словаря. Сведённая форма — то, что записывает журнал,
поэтому повтор с любой записью возвращает записанный исход, а не конфликт аргументов.

**Живые строки (группа MT, `--material-toward-only`, все PASS).** `MT.01` (вырез с верхней грани,
`−z` → `positive`, снято π·5²·5), `MT.02` (`+z` в пустоту → `NO_GEOMETRY_CHANGE` с названным
`direction_resolved=negative`), `MT.03` (плоскость z=0, `+z` → `negative`), `MT.03f` (НИЖНЯЯ грань,
нормаль −z: та же просьба → `positive`), `MT.04` (`base` `+z`/`−z`: z=[0,10] и z=[−10,0]), `MT.05`
(карман моста), `MT.06` (плоскость YZ, измеренная нормаль (−1,0,0)), `MT.07…MT.07d` (отказы до COM),
`MT.08` (прежний вызов с `direction`), `MT.09` (U+2212), `MT.10.save_reopen`, `MT.11.rebuild`.

## <a id="volume-change-floor"></a>Порог «изменилось/нет»: шум измерения, а не «значимость» (наряд CLIENT_BUGS_20261009, 09.10.2026)

**Что видел клиент (OBS-022).** `boss Ø0,1172 × 0,0842` на торце тела: ответ
`failed / NO_GEOMETRY_CHANGE`, но в нём же объём 309,96216732 → 309,96307568 (Δ = +0,000908358315 мм³
= π·0,0586²·0,0842 точно) и верхний Z 10,6898 → 10,774.

**Причина.** Классификатор «тело изменилось» сравнивал ΔV с порогом 0,01 мм³ — допуском СРАВНЕНИЯ с
аналитическим ожиданием, — а габарит в решение о no-op не входил вовсе. Настоящий признак оказался
ниже порога и был объявлен отсутствием изменения.

**Что решено.** Порог вынесен в чистую функцию `BodyChangePolicy` (`Domain/Geometry`) и равен
ИЗМЕРЕННОМУ шуму чтения: абсолютные 1e-6 мм³ плюс 1e-9 от объёма самого тела. Повторное измерение
того же тела сходится к ~1e-13 мм³, а нетронутое тело, перечитанное через постороннее перестроение,
не двигается сильнее; порог стоит на порядки выше шума и на порядки ниже любого настоящего признака.
Тело считается изменившимся, если сдвинулся объём ИЛИ габарит ИЛИ число граней: булева `intersect`
объём не меняет, а признак может изменить топологию при неизменных объёме и габарите (измерено на
клиентском венце: число рёбер изменилось при неизменных объёме и габарите). Проверка
`target_body_affected` и отказ `NO_GEOMETRY_CHANGE` используют одну и ту же функцию.

**Поля ответа.** Знак дельт приведён к одному смыслу «после − до» во всём отчёте о телах
(`ΔV(после−до)` в строках `per_body`): положительное — материал добавлен. В отказе
`NO_GEOMETRY_CHANGE` добавлены `target_delta_meaning`, `volume_noise_mm3`, `target_box_changed`,
`target_face_count`, `touched_body_indexes` и `feature_ref` — ссылка на созданный признак, чтобы
клиент удалил его одним вызовом. Воздушная проба описана в схеме как честный no-op, при котором
признак ОСТАЁТСЯ в дереве; автоматический откат без решения заказчика не вводится.
Живые строки `CB9.4` (малый boss проходит с измеренным приращением) и `CB9.5` (`feature_ref` в
`details`).

## <a id="gabarit-scope"></a>Габарит контекста: две области, названные по имени (наряд CLIENT_BUGS_20261009, 09.10.2026)

**Что видел клиент (OBS-024).** `get_context/full` после удаления признаков давал габарит
X = [−57,6954; 23,4869], Y = [−69,2891; 19,7576], тогда как тела по `list_bodies` и ответам
выдавливания лежат в X ≈ ±10,62, Y ≈ ±10,63.

**Источник — измерен по сырым ответам клиента.** «Габарит» читался из поля `fingerprint`
(`{bodies}:{features}:{dx};{dy};{dz};{x1};{y1};{z1};{x2};{y2};{z2}`), а тот строится на
`ksPart.GetGabarit(full=true, …)`. Числа совпали с ЭСКИЗОМ клиента: дуга с центром (57,6954; −69,2891)
и радиусом 89,1829 растягивает полный габарит до 81,18 × 89,05. Тело при этом не менялось.

**Справка.** `kspart_getgabarit.html`: «full — TRUE — полный, FALSE — только тела; customizable —
TRUE — с учетом настроек видимости, FALSE — без учета; при full == false игнорируется».

**Поправка 07.11.2026 (дефект пользователя на 0.13.0): «габарит не определён» - одно правило.**
MEASURED: `kompas_create_document kind=part` давала `body_count=0`, `feature_count=0`,
`gabarit=null`, а `fingerprint` - `0:0:` и восемь чисел по ~400 знаков: служебные значения пустого
габарита (~2e300), напечатанные форматом `0.######` целиком. Два места по-разному отвечали на вопрос
«есть ли габарит». Правило вынесено в `Domain/Geometry/ModelBox.TryNormalise`: коробка не является
измерением, если координата не конечна или не меньше 1e9 мм (тысяча километров - предел, недостижимый
моделью в миллиметрах); `TryReadGabaritCorners` тогда отвечает «не прочитано», поэтому `gabarit`
остаётся null И отпечаток пустой детали равен `0:0:n/a`. Область отпечатка НЕ изменилась (полный
габарит, эскиз в него входит), поэтому первое тело по-прежнему меняет отпечаток и маркер чужого
изменения не ослаблен. Строки `CB13.1`-`CB13.2`, тест `ModelBoxTests`; отчёт
`CLIENT_BUGS_0_13_0_CODEX_REPORT_20261107.md`.

**Что решено.** `detail=full` публикует `gabarit` из ДВУХ блоков, у каждого своя область в словах:
`gabarit.full` — весь документ-модель (эскизы и вспомогательная геометрия включены) и
`gabarit.bodies` — только сплошные тела (`GetGabarit(full=false)`, документированный режим «тела»);
сравнивать с `list_bodies` нужно `gabarit.bodies`. Поле `fingerprint` НЕ меняет состав (эскиз —
часть модели, и отпечаток обязан его замечать), но его область названа в описании `detail`.
Живая строка `CB9.6`: тело ±2 × 1 и эскиз с окружностью в (50,50) дают `bodies=[4,4,1]` и
`full=[53,53,1]` при совпадении `bodies` с измерением `kompas_measure`.

**Поправка 12.11.2026 (`CLIENT_BUGS_0_14_0_GROOVED`): габарит обрезанной аналитической поверхности
консервативен, и это названо.** Дефект заказчика на 0.13.0: после симметричных вырезов на 0° и 180°
`ksPart.GetGabarit(full=false)` отдал 23,0000 мм по X, а точная сетка того же тела — 22,98238 мм.
Справка (`kspart_getgabarit.html`) называет РЕЖИМЫ (`full` — полный/только тела, `customizable` — с
учётом видимости), но не точность параллелепипеда; поведение ядра объясняется тем, что габарит строится
по аналитическим поверхностям и у обрезанной поверхности может быть больше точной оболочки. Правкой
«подгонкой чисел» это не лечится и не лечится этим нарядом. Поэтому ограничение названо там, где
габарит служит доказательством: в области обоих блоков (`GabaritScopeWords.Full`/`.Bodies`, слова
взяты из Domain и покрыты `GabaritScopeTests`), в описаниях `kompas_get_context` (включая отпечаток,
который габаритом пользуется), `kompas_measure` (bbox) и `kompas_export_stl` (сверка габарита сетки с
габаритом тела). Неподвижный или совпавший габарит доказательством неизменности геометрии больше не
выдаётся.

**Поправка 09.12.2026 (наряд `SELFBUILD_DEFECTS_0_19`): ОСИ названы по имени, состав не изменён.**
MEASURED на сквозной сборке «Корпуса»: `kompas_rotated` с `axis_point1_mm`/`axis_point2_mm` оставляет в
модели ось (`IAuxiliaryGeomContainer.Axes3D.Add(o3d_axis2Points)`), и `gabarit.full` включал её отрезок:
ось длиннее материала расширяла полный габарит, а `gabarit.bodies` оставался габаритом тела. Это НЕ
дефект чтения: `ksPart.GetGabarit(full=true)` документирован как полный, вспомогательная геометрия в
нём и должна быть. Дефектом была формулировка: scope говорил «вспомогательная геометрия», а клиент,
создавший ось вызовом `kompas_rotated`, читал этот габарит как габарит ДЕТАЛИ. Состав габарита и
отпечатка оставлен прежним (отпечаток обязан замечать и эскиз, и ось), а `GabaritScopeWords.Full` и
описание `detail` теперь называют оси прямо: «включая ОСИ, созданные самим сервером (поворот по двум
точкам) и лежащие между заданными точками». Строки приёмки `RO.19f`/`RO.20c` (группа `rotation`).

## <a id="suppression-restore-comparison"></a>Снятие подавления сверяется с состоянием ДО подавления (наряд SUPPRESS_RESTORE, 09.10.2026)

**Что наблюдалось.** Прогон `20261009-104230-vertical-122e328-dirty`, вызов 4876:
`kompas_set_feature_suppressed(suppressed=false)` вернул `succeeded`/`structure_checked`, отказа не
было, а модель потеряла ОБА отверстия — объём 79214,60183660254 стал 79999,99999999999 вместо
78429,20367320509, граней 7 → 6, рёбер 14 → 12 (голая плита 100×80×10). Клиент получил «успех» и
неверную модель. Строка `MANIA.20.suppress_restore` падала тем же классом «один раз из трёх»
(21.09.2026 и далее) и ни разу не разбиралась.

**Почему прежние проверки этого не видели.** `volume_changed_on_restore` проверял только то, что
объём ИЗМЕНИЛСЯ: 79214,6 → 80000 — изменение, и проверка проходила. Направление и величина не
проверялись, потому что сверять их было не с чем: состояние до подавления сервер не запоминал.
`expected_volume_mm3` в разобранном вызове не передавался вовсе, поэтому уровень честно оставался
`structure_checked` — и это было ЕДИНСТВЕННОЙ уликой недоказанной геометрии.

**Что решено.** При подавлении сеанс запоминает состояние модели ДО записи и ПОСЛЕ неё
(`SuppressionRecord`: ссылка, имя, ревизия, объём/тела/грани до и после) и публикует проверку
`pre_suppression_state_recorded`. При снятии подавления модель сверяется с запомненным
(`restored_to_pre_suppression_state`); не совпало — вызов НЕ считается успешным: отказ
`GEOMETRY_FAILED` с `partial_effects=true`, в `details` числа «до подавления / подавлено / после
снятия», состояние признака и обе ревизии. Модель молча не откатывается: повторное подавление — не
решение сервера.

**Сверка опирается на ИЗМЕРЕНИЕ, а решение — на чистую функцию.** Решение вынесено в
`Domain/Geometry/SuppressionRestorePolicy` (`SuppressionRecord`, `ModelStateSnapshot`,
`RestoreComparison`), поэтому все ветви покрыты модульными тестами без КОМПАС. Сравниваются три
числа — суммарный объём по телам, число тел и число граней; объём — в том же допуске
`ProfileArea.Tolerance`, что и заявленное ожидание. Сверка НЕДОСТУПНА и НАЗВАНА
(`restore_comparison_unavailable`), когда: подавление выполнено не этим сеансом; ссылка не та, что
записывалась; модель изменилась между подавлением и снятием (ревизия разошлась). «Не смогли сверить»
и «сверили и совпало» обязаны читаться по-разному, поэтому недоступность идёт в `unverified_aspects`,
а не молчит.

**Заявленное ожидание объёма — ОТКАЗ, а не понижение уровня.** Для этого инструмента
`expected_volume_mm3`, переданный клиентом и не совпавший, отклоняет вызов
(`GEOMETRY_FAILED`, `details.code = declared_volume_not_confirmed`) — и на подавлении, и на снятии.
Это НАМЕРЕННО не то правило, что у семейства массивов
(`docs/decisions/adapter-core.md#pattern-declared-volume`, где несбывшееся объявление только
ПОМЕЧАЕТ результат): у массива есть собственный свидетель формы (оси экземпляров, счётчики,
прочитанные параметры), а у подавления свидетеля нет — ожидание объёма и есть проверка геометрии.
Клиент, объявивший ожидание и получивший несовпавшую модель, обязан узнать об этом отказом.

**Чего проверка НЕ видит и это названо.** Различие, сохраняющее ВСЕ ТРИ числа (например, зеркальное
тело, заменённое исходным при равном объёме, числе тел и числе граней), этой сверкой не ловится —
такой класс различает габарит, и его проверяет сам вызывающий. Память хранит ТОЛЬКО ПОСЛЕДНЕЕ
подавление: второе подавление заменяет запись, а сверка для более раннего признака становится
недоступной и названа. `ksFeature.IsValid()` как признак ошибки не используется: измерено, что он
равен `false` у ЛЮБОГО подавленного признака (см. `docs/04_KOMPAS_API_NOTES.md` §4.62).

**Живые строки (группа SR, `--suppress-repeat K`, 12 строк группы, все PASS).** Повтор
«подавить → снять» K раз в одном сеансе по обеим постановкам (`SR.b4m09.*`, `SR.mania20.*`) плюс
контроль в СВЕЖЕМ сеансе, верное и неверное заявленное ожидание и «мутация между подавлением и
снятием». Ожидание появления проверки и есть предмет повтора: молчаливая неверная геометрия обязана
стать отказом с числами.

## <a id="declared-expectation-rule"></a>Единое правило заявленного ожидания (решение заказчика, 09.10.2026)

> **Поправка 09.10.2026 (позже того же дня): строгий отказ ОТМЕНЁН.** Выпуск 0.6.0 был остановлен на
> строке `MANIA.06.create`: два `kompas_hole` из четырёх вернули `GEOMETRY_FAILED` с
> `details.code = declared_expectation_not_confirmed` при ВЕРНОЙ итоговой модели — первый вызов
> измерил 0 снятого объёма вместо 769,6902, второй 1539,3804 (оба отверстия); сумма верна, расхождение
> итогового объёма 1,628e-04 при допуске 1e-3. Модель отстала на одну операцию, и правило превратило
> это в ложный отказ. **Решение заказчика (вариант 1):** несбывшееся заявленное ожидание снова НЕ
> отказ, а успех с проваленной проверкой, предупреждением и пониженным уровнем — как в 0.5.0. Общая
> функция, единый допуск и повторное чтение сохранены. Строгий отказ — **технический долг** до
> исправления отставания модели. Текст ниже описывает ОТМЕНЁННОЕ решение и оставлен как история;
> действующее правило — в `DeclaredExpectation` (`IsNotConfirmed`, `Check`, `Warnings`, `CapLevel`),
> живой текст — в описаниях инструментов (`ToolCatalog.DeclaredExpectationRule`). Прежнее решение по
> массивам («пометка, а не отказ», `#pattern-declared-volume`) снова ДЕЙСТВУЕТ.
> Отчёт: `SOFTEN_DECLARED_EXPECTATION_REPORT_20261009.md`.

**Решение.** Если клиент передал заявленное ожидание результата операции (`expected_volume_mm3`,
`expected_volume_delta_mm3` и любое другое поле того же смысла) и измерение с ним не совпало в
пределах допуска проекта, вызов НЕ считается успешным: отказ `GEOMETRY_FAILED` с
`partial_effects=true`, в `details` — `code = declared_expectation_not_confirmed`, заявленное,
измеренное, разность, допуск и ревизия после операции. Мутация уже применена и молча не откатывается.
Если сравнить нельзя (величина не прочитана) — это НЕ отказ, а `unverified_aspects` с причиной:
«не смогли сверить» и «сверили и не совпало» обязаны читаться по-разному.

> **Поправка 27.10.2026 (дефект клиента MCP-02): сравнение без ожидания не публикуется.**
> `DeclaredExpectation.Check` вызывался ВСЕГДА и при незаданном ожидании давал
> `passed=false, expected="не задано"`, а ветка `!geometryConfirmed` добавляла
> `volume_not_as_expected`. Клиент читал это как проваленную проверку геометрии. Действующее правило:
> проверка сравнения ДОБАВЛЯЕТСЯ ТОЛЬКО при заданном ожидании (`AddIfDeclared`), отсутствие ожидания
> называется одним `expected_volume_not_supplied`, а `volume_not_as_expected` возможен только при
> заданном ожидании и расхождении сверх допуска. Ни один `checks[].passed=false` не означает
> «не проверялось». Отчёт: `CLIENT_BUGS_20261027_REPORT_20261027.md`.

> **Поправка 07.11.2026 (дефект пользователя на 0.13.0): знак назван, зеркальный знак - не «отставание».**
> MEASURED: брусок 20x20x10, сквозной вырез 10x10 снимает 1000 мм3; `kompas_extrude operation=cut`
> ответил `volume_delta_mm3 = +1000` (снятое положительным), а ожидание -1000 дало проваленную проверку,
> уровень `structure_checked` и предупреждение «модель могла отстать на одну операцию» - причину,
> которая зеркальный знак объяснить не может: величина совпала. Правило поля названо ОДНИМ текстом
> (`ToolCatalog.VolumeDeltaSignRule`) и повторено в описаниях `kompas_extrude`, `kompas_hole`,
> `kompas_fillet`, `kompas_chamfer`, `kompas_update_feature`: величина - СКОЛЬКО материала сдвинул
> признак; у признака с одним направлением (base/boss добавляют, cut и отверстие снимают) она ВСЕГДА
> ПОЛОЖИТЕЛЬНА, и отрицательное ожидание отвергается `INVALID_ARGUMENT` ДО КОМАС (Host,
> `SignViolations`), модель не тронута; у признака, который умеет и снимать, и добавлять (фаска, правка
> отверстия), она знаковая как «объём до минус объём после». Ответ `volume_delta_mm3` несёт тот же
> смысл, что ожидание. Зеркальный знак (модули совпали) назван `declared_expectation_sign_mismatch` и
> НЕ сопровождается текстом «модель могла отстать»: этот текст остаётся только для расхождения самой
> величины. Строки `CB13.3`-`CB13.6`, тесты `DeclaredExpectationTests`.

**Одно место.** Правило вынесено в `Domain/Geometry/DeclaredExpectation` — чистая функция двух чисел
(`Evaluate`), поэтому все ветви покрыты модульными тестами без КОМПАС. Отказ собирает
`DeclaredExpectation.Refusal`, проверку в ответе — `DeclaredExpectation.Check`.

**Допуск один.** Раньше инструменты пользовались ДВУМЯ допусками: `ProfileArea.Tolerance`
(`max(1e-3; 1e-9·|V|)`) — подавление, удаление, правка выдавливания, фаски, скругления, вращения,
отверстия, отсечение, булева операция; и `VolumeToleranceMm3` (`max(0.01; 1e-6·|V|)`) — массив,
кинематическая операция, элемент по сечениям, оболочка и правки B5. Сведены к ОДНОМУ —
`ProfileArea.Tolerance`; `VolumeToleranceMm3` остался только там, где сравниваются два внутренних
чтения одного и того же тела, а не заявленное ожидание.

**Кого это касается.** Подавление/снятие подавления, удаление признака, скругление, фаска,
отверстие, вращение, все три массива, правка признака (выдавливание, фаска, скругление, вращение,
отверстие, массив, кинематическая операция, элемент по сечениям, оболочка), булева операция
(создание), отсечение (создание), перенос/поворот. Пути, которые УЖЕ отказывали на несбывшемся
объявлении (правка булевой операции, правка отсечения, правка переноса), сохранили свой код
`NO_GEOMETRY_CHANGE` — его проверяют живые строки, — но решение принимают через общее место и
называют `declared_expectation_not_confirmed` в `details`.

**Чего правило НЕ касается и это названо.** `kompas_extrude` заявленного ожидания от клиента не
принимает вовсе: ожидание объёма выдавливания сервер считает сам по площади профиля и глубине, и это
не клиентское объявление. `kompas_split` при ПРАВКЕ отвергает `expected_volume_mm3` как
`INVALID_ARGUMENT` (сумма объёмов частей при правке не меняется, сверка прошла бы и на бездействии), а
при СОЗДАНИИ пользуется им как признаком «сверить сумму частей с исходным телом» — это другой случай,
и он сохранён. Оба перечислены, а не спрятаны.

**Оценка по правилу версий.** Это изменение СМЫСЛА входного поля у 16 инструментов — по `AGENTS.md`
MINOR до `1.0.0`, входит в накапливаемый `0.6.0` без отдельного номера.

## <a id="declared-expectation-order-and-reread"></a>Порядок сверки и повторное чтение объёма (наряд PRE_RELEASE_0_6_0, 09.10.2026)

**Порядок отказов.** Сверка заявленного ожидания — это проверка геометрии операции, которая
СОСТОЯЛАСЬ. Поэтому отказ, означающий «маршрут не применён» (`CAPABILITY_UNAVAILABLE`, стирание
признака, неперечитанный набор входов), обязан идти ПЕРВЫМ, а сверка — после. Иначе объявленное
расхождение маскирует названный отказ маршрута: строка `L11` получала `GEOMETRY_FAILED` по объёму
там, где верным ответом был `CAPABILITY_UNAVAILABLE` про смену опорного эскиза. Нарушение найдено в
двух местах (`Api5Session.Features.cs` — правка выдавливания; `Api5Session.FilletEdit.cs` — правка
набора скругления) и исправлено переносом «отказ до применения» выше сверки. Проверены ВСЕ места
вызова `DeclaredExpectation`: в остальных сверка стоит после применения и до неё отказов «не
применено» нет.

**Повторное чтение.** ИЗМЕРЕНО: чтение состояния модели иногда отстаёт на одну операцию — на
π·7²·5 у `MANIA.20`, при ВЕРНОЙ модели. Одно такое чтение не должно давать ложный отказ, поэтому
`DeclaredExpectation.Evaluate` принимает третьим доводом ПОВТОР ИЗМЕРЕНИЯ тем же маршрутом
(`ReadVolume`, `ReadModelState`, сумма по телам — что читал первый заход):
* первое чтение совпало — повтора нет;
* первое не совпало — читаем ещё раз: совпало второе — ПОДТВЕРЖДЕНО;
* оба чтения читаемы, СХОДНЫ между собой и оба не совпали — ОТКАЗ;
* чтения РАЗОШЛИСЬ — не отказ, а `unverified_aspects` с причиной «два чтения объёма разошлись: … и …»
  (`declared_expectation_reads_diverged`), уровень не выше `structure_checked`.
Повтор — это повтор ИЗМЕРЕНИЯ, не операции.

**Снятие подавления.** Состояние «до подавления» читается ДВАЖДЫ; расхождение помечает запись
ненадёжной (`pre_suppression_state_unreliable`), и сверка при снятии называется недоступной
(`restore_comparison_unavailable`) с причиной, а не даёт отказ. Состояние «после снятия» при
несовпадении перечитывается тем же правилом: отказ — только когда оба чтения сходны и оба не вернули
модель к записанному состоянию.

**Исправленные ожидания строк прибора.** Смысл `expected_volume_mm3` — тот, что продукт сверяет:
для булевых и многотельных случаев это СУММА объёмов тел документа (решение группы B3M от
18.09.2026). Приведены к сумме, посчитанной аналитически: `B3.29`…`B3.33` (результат + постороннее
тело S 1000; у `B3.32` ещё сохранённый инструмент 24000), `MANIA.09.create` и `MANIA.12.edit`
(главное тело + тело-инструмент пропила 11·28·3 = 924). У `FL23` объявленным стал эталон ДВУХ углов
(`after_2`), потому что на теле есть второе скругление. Ошибочными были ОЖИДАНИЯ строк, не продукт.

## <a id="attach-diagnosis"></a>attach при нуле кандидатов - «не найдено», а не «неоднозначно» (10.10.2026)

**Что было.** При нуле записей КОМПАС в ROT `Attach` отвечал `AMBIGUOUS_APPLICATION` и текстом
«В ROT N записей, но ни одна не сопоставима с КОМПАС», а в `details` клал `rot_sample_names` —
имена ПРОЧИХ записей ROT (у клиента - двух PDF). Клиент прочёл это как «неоднозначность» и как
подсказку про PDF, то есть код и текст увели его в сторону: экземпляров КОМПАС не было НИ ОДНОГО.

**Что решено.** Код выбирает ЧИСТАЯ функция `KompasMcp.Domain.Applications.AttachDiagnosis`:
`APPLICATION_DISCONNECTED` (код «приложение недоступно») с полем `reason`, различающим
`kompas_process_not_running` (процесс не запущен), `kompas_process_not_in_rot` (запущен, но не
зарегистрирован в ROT - другой пользователь или права) и `rot_empty` (перечисление ROT пусто).
`AMBIGUOUS_APPLICATION` остаётся ТОЛЬКО для случая, когда экземпляров КОМПАС действительно больше
одного. В `details` добавлены `kompas_process_ids` (`KompasInteropResolver.SnapshotProcessIds`),
а прежний `rot_sample_names` заменён на `rot_other_entry_names` с пояснением «прочие записи ROT
(не КОМПАС, не рассматриваются как кандидаты attach)»; печатается только ИМЯ файла, не полный путь
чужого документа. Смена кода отказа - изменение контракта, названное в заметках `v0.7.0`.

**Чем подтверждено.** Строка `CB10.13` группы `--client-bugs-20261010` и модульные тесты
`AttachDiagnosisTests` (все ветви таблицы).

## <a id="feature-left"></a>Отказ называет признак, оставшийся в дереве (10.10.2026)

**Что было.** Ветка `NO_GEOMETRY_CHANGE` выдавливания уже отдавала `details.feature_ref` и текст
«Признак ОСТАЛСЯ в дереве», но поля-флага не было, и клиент всё равно искал признак свежим
`list_features`. У прочих семейств (вращение, кинематика, оболочка, фаска, скругление, отверстие,
тела) созданный и оставшийся признак не назывался вовсе.

**Что решено.** Каждый отказ МУТАЦИИ несёт `details.feature_left_in_tree`. Значение ИЗМЕРЯЕТСЯ:
диспетчер читает число признаков (`Api5Session.TryCountFeatures`, документированный маршрут
`o3d_operation`) до мутации и после отказа; стало больше - признак создан и остался. Это чтение, а
не догадка: отказ, не создававший признака, даёт `false`. Если число не прочитано, поле равно
`false`, а рядом кладётся `feature_left_in_tree_note` - «не измерено» названо, а не выдано за «нет».
У документа без дерева признаков модели (чертёж, фрагмент) поле тоже `false`, но примечание иное:
«неприменимо: у чертежа нет дерева признаков модели» - «неприменимо» отделено и от «не измерено», и
от «нет». Вид документа проверяется ДО `PartNow()`, а сама проба обёрнута так, что не бросает ни при
каком виде: вспомогательное чтение для ответа не отменяет мутацию (правка `DRW_REGRESSION_FIX`,
`docs/decisions/contracts.md#feature-left-in-tree`).
Сервер признак НЕ удаляет (решение заказчика 10.10.2026, вариант А «только назвать»): удаляет
клиент одним `kompas_delete_feature` по `details.feature_ref`. Автоудаление, в том числе по флагу
запроса, не вводится.

**Чем подтверждено.** Строки `CB10.11` (признак создан и остался: флаг `true`, ссылка разрешается,
удаление по ней проходит, объём прежний) и `CB10.12` (отказ до создания признака: флаг `false`).

**Поправка 16.12.2026 (наряд `RELEASE_0_21_0`, находка F3.3).** Отказ, у которого измерено
`feature_left_in_tree=false`, больше не несёт утверждения «признак остался в дереве» и не отдаёт
`details.feature_ref`: общий путь диспетчера переписывает известные формулировки и убирает ссылку до
выдачи ответа, а при `true` текст и ссылка остаются прежними. Переписываются и советы удаления
(`Удалите признак ... по feature_ref и повторите.`, в том числе без слова «скругление»/«фаска»), и
текст о частичном эффекте `IBodyReposition`. Строка `B4.12` сверяет это на детали без признака и
одновременно требует, чтобы построенная вспомогательная плоскость осталась названной.

## <a id="disconnect-classification"></a>Классификация обрыва связи: коды сверены со справкой Windows (наряд READ_DISCONNECT, 11.10.2026)

**Что было.** `ComHResult.IsDisconnected` признавал обрыв по двум кодам: `RPC_E_DISCONNECTED`
(0x80010108) и константе с именем `RPC_E_SERVERDIED` и значением 0x80010110.

**Что измерено.** По заголовку Windows SDK (`Include\<версия>\shared\winerror.h` установленного SDK)
0x80010110 - это `RPC_E_VERSION_MISMATCH`, а не «сервер погиб»; опубликованный `RPC_E_SERVER_DIED`
равен 0x80010007. То есть классификатор узнавал несовпадение версий протокола и НИ РАЗУ не узнавал
погибший сервер. Клиентская ошибка при закрытом КОМПАС - `RPC_S_SERVER_UNAVAILABLE` (Win32 1722, то
есть HRESULT 0x800706BA) - не признавалась вовсе; ровно она и пришла в прогоне группы `DC`
(`kompas_health`: `hresult_name = RPC_S_SERVER_UNAVAILABLE`).

**Что решено.** Константа переименована и получила опубликованное значение (`RPC_E_SERVER_DIED` =
0x80010007); добавлены `RPC_E_SERVER_DIED_DNE` (0x80010012), `RPC_S_SERVER_UNAVAILABLE` (0x800706BA) и
`RPC_S_CALL_FAILED` (0x800706BE). `CO_E_SERVER_EXEC_FAILURE` (0x80080005) НАМЕРЕННО оставлен вне
набора: он описывает запуск сервера, а не потерю живого, и проект относит его к
`LICENSE_UNAVAILABLE`; включение его в набор молча переклассифицировало бы отказ запуска.

**Где живёт класс.** Перенесён в `KompasMcp.Domain.Com` рядом с `SafeRead`: типов КОМПАС в нём нет, а
значит модульный тест его ИСПОЛНЯЕТ, а не читает как текст. Тест сверяет каждое число с winerror.h
установленного SDK и ПАДАЕТ (не пропускает), если заголовок не найден.

## <a id="disconnect-latch"></a>Защёлка сеанса: обрыв не глотается локальными catch (наряд READ_DISCONNECT, 11.10.2026)

**Что было.** Клиент 11.10.2026 намеренно закрыл все экземпляры КОМПАС посреди работы. Мутации повели
себя верно, а чтения дали ЛОЖНЫЙ УСПЕХ: `kompas_list_components` ответил `succeeded` с пустым
списком, `kompas_get_context` - `succeeded` со счётчиками -1/0.

**Что измерено.** Причина в устройстве адаптера: около 290 локальных `catch` по `COMException`
отвечают умолчанием (пустой список, -1, null). Для одного неудачного чтения это верно; при потере
связи - нет: каждое такое место превращает потерю в «пусто», и вызов в целом отвечает успехом, а
обрыв до `CommandDispatcher` не доходит.

**Что решено.** Один наблюдатель на весь адаптер: `AppDomain.FirstChanceException` видит исключение
ТАМ, ГДЕ ОНО БРОШЕНО, то есть до любого локального `catch`, и кормит `ComDisconnectLatch` (тоже
`Domain.Com`). Диспетчер после команды-ЧТЕНИЯ, увидев пометку, отвечает `APPLICATION_DISCONNECTED` с
`details` (маршрут `failed_call`, HRESULT и его имя, тип и текст исключения) и
`retry_policy = reacquire_context`; успешный `kompas_connect` снимает пометку, и `kompas_health`
показывает `cad_disconnected` с причиной.

**Почему защёлка, а не фильтр в каждом `catch`.** Правка ~290 мест не проверяема и не устойчива;
наблюдатель один и его поведение доказывается модульными тестами. Смотреть надо на ОБЕ формы обрыва:
исключение в руках может быть самим обрывом, а может быть его следствием с пустым HRESULT -
ИЗМЕРЕНО: `kompas_measure` по мёртвому телу бросает `InvalidCastException` без HRESULT, и без
проверки пометки строка `DC.03` отвечала `VERIFICATION_FAILED`.

**Что намеренно НЕ покрыто защёлкой.** Команды управляющей полосы (`kompas_health`,
`kompas_capabilities`) - они к COM не обращаются, и именно тогда, когда сеанс потерян, их и
спрашивают. `session.inventory` - назван по имени: его потребитель (страж освобождения) уже отказывает
на нечитаемой описи, а пропуск через защёлку сменил бы КОД отказа `kompas_release_session`, поведение
которого наряд оставляет прежним. ИЗМЕРЕНО в прогоне `DC.05`: `kompas_release_session` отказал
`DOCUMENT_DIRTY` - тем же кодом, что и до правки.

**Почему `reacquire_context`, а не `after_reconciliation`.** Чтение ничего не меняет, согласовывать
нечего; устарели ССЫЛКИ - после переподключения идентификаторы и ревизии документов принадлежат
погибшему экземпляру.

**Чем подтверждено.** Строки `DC.01`-`DC.04`, `DC.06` группы `DC` на бинарях поставки.

## <a id="unread-counters"></a>Непрочитанный счётчик - null с причиной, а не число (наряд READ_DISCONNECT, 11.10.2026)

**Что было.** `kompas_get_context` публиковал `body_count = -1` («коллекция тел не ответила») и
`feature_count = 0` (та же неудача) как обычные числа.

**Что измерено.** -1 и 0 читаются клиентом как факт о модели: «тел нет», «признаков нет». Отличить
«не прочитано» от «измерен ноль» по ответу было нельзя.

**Что решено.** `FeatureCount`, `BodyCount`, `ComponentCount` стали nullable; непрочитанный счётчик
публикуется как `null`, а причина - в `unverified_aspects` (список полей с причинами). Ноль остаётся
только ИЗМЕРЕННЫМ нулём. Различены три состояния, каждое своим текстом: «прочитано N»,
«неприменимо» (у чертежа нет трёхмерной модели, у сборки нет дерева признаков) и «не прочитано»
(коллекция не ответила). Тот же класс исправлен у `component_count`: `CountComponents` отвечал 0 и
когда структура сборки не разрешалась.

**Чем подтверждено.** Строка `DC.07` (живой КОМПАС: деталь без тел даёт ИЗМЕРЕННЫЙ 0 и пустой
`unverified_aspects`, пустая сборка - `succeeded` с `[]`) и модульные тесты
`UnreadCounterContractTests`.

## <a id="disconnect-latch-scope"></a>Защёлка: окно наблюдения и подтверждение по СВОЕМУ объекту (замечание заказчика, 11.10.2026)

**Что было.** Защёлка кормилась `AppDomain.FirstChanceException` процесса: любое исключение класса
обрыва, где угодно и от чего угодно, помечало НАШ сеанс потерянным. Замечание заказчика: защёлка не
должна срабатывать от COM-объектов ВНЕ нашего сеанса.

**Что измерено.** (1) Запись погибшего экземпляра в ROT **исчезает вместе с процессом**: после
`taskkill` второго экземпляра `rot_kompas_entries` равен 1 и сразу, и через паузу 2 с - то есть
только наш живой. Значит, чужого COM-объекта в ROT эта постановка не оставляет, и «чужой обрыв» надо
создавать иначе. (2) **Дефект прибора**: исключение, брошенное на STA-потоке внутри команды,
ПЕРЕБРАСЫВАЕТСЯ на ожидающем потоке при `await`, поэтому та же потеря доходила до наблюдателя
дважды, и счётчик потерь «вне команды» считал НАШУ же потерю чужой (в прогоне набегало 8 при полном
отсутствии чужого объекта). Оба измерения сделаны в прогонах группы `DC`.

**Что решено - две границы.**

**(а) ОКНО.** Наблюдение открывается ровно на время одной команды сеанса и только для потока,
который выполняет вызовы КОМПАС. Команды управляющей полосы окна не открывают ВООБЩЕ: их
`kompas_capabilities` перечисляет ROT на своём потоке и СВЯЗЫВАЕТ чужие записи, а запись погибшего
экземпляра даёт тот же класс ошибки, что и потеря нашего. Снятие собственных объектов
(`disconnect`) тоже вне окна: там disconnect-класс HRESULT есть ожидаемое следствие нашего же
действия, а не потеря. Окно вложенное и закрывается на всех путях выхода, включая отказы.

**(б) ПОДТВЕРЖДЕНИЕ.** Прежде чем отказать чтению, диспетчер спрашивает СВОЙ объект дешёвым
документированным обращением (`KompasObject.Visible`) - по приложению, которому принадлежит документ
команды. Живой ответ означает, что наблюдённая потеря чужая: пометка снимается и НАЗЫВАЕТСЯ в
журнале, а чтение продолжается. Мёртвый ответ или «опрашивать нечего» оставляют отказ: непрочитанное
по-прежнему не публикуется.

**Счёт потерь вне команды** ведётся только при ЗАКРЫТОМ окне - иначе он считал бы нашу же потерю
чужой. Потеря на другом потоке при открытом окне не применяется и НЕ считается: это либо тот самый
переброс, либо одновременная команда управляющей полосы, и ни то ни другое не есть чужой объект,
увиденный вне сеанса. Каждая неприменённая потеря пишется в журнал Worker (тип, HRESULT, имя, признак
потока) - «пометки нет» и «чужой обрыв виден и не применён» обязаны различаться.

**Чем подтверждено.** Строки `DC.08`, `DC.08b`, `DC.09` группы `DC`. `DC.08b` измеряет различающую
половину: снятие RCW погибшего экземпляра даёт `cad_disconnect_ignored_outside_session = 4` при
`cad_disconnected = false` и работающем чтении НАШЕГО документа.

## <a id="disconnect-exports"></a>Экспорт при обрыве: файл пишется, модель не меняется (замечание заказчика, 11.10.2026)

**Что было.** `kompas_export_stl` и `kompas_export_image` объявлены мутациями, поэтому потеря связи
во время них отвечала `OUTCOME_UNKNOWN` - «исход неизвестен, согласуйте модель».

**Что решено.** Заказчик потребовал `APPLICATION_DISCONNECTED`. Основание: эти вызовы пишут ФАЙЛ из
модели и модель НЕ меняют, поэтому согласовывать нечего; честный ответ - тот же отказ, что у чтения,
с `retry_policy = reacquire_context`. В Worker введено различение «меняет модель» (`ChangesModel`) и
«пишет файл» (`FileWritingReads`): последние судятся как чтения - и в отказе по обрыву, и в общей
классификации, и в признаке согласования. Хост менять не потребовалось: ошибка кадра мутации и так
доходит до клиента как `failed` с её собственным кодом, а `OUTCOME_UNKNOWN` он делает только из
`OUTCOME_UNKNOWN`.

**LIMIT, НАЗВАННЫЙ.** `kompas_export_step` и `kompas_save_document` в набор НЕ включены: заказчик
назвал два экспорта, а расширение набора переклассифицирует отказ, на который клиент уже может
реагировать. Расширение - одна строка, если заказчик решит.

**Поправка 11.10.2026 (наряд `MANIA_FLAKES`, §2.3b).** Заказчик решил: `kompas_export_step` - в тот
же набор, что STL и снимок. Это тот же случай - вызов пишет ФАЙЛ из модели и модель не меняет,
поэтому согласовывать нечего и честный ответ тот же, что у чтения. `kompas_save_document` остаётся
мутацией: он перезаписывает документ, с которым сверяется модель. Набор - одна строка в
`CommandDispatcher.FileWritingReads`.

**Чем подтверждено.** Строка `DC.10` группы `DC`: `export_stl`, `export_image`, `export_step`,
`list_drawing_views`, `get_title_block` после обрыва СВОЕГО КОМПАС отвечают `APPLICATION_DISCONNECTED`
(ранее первые два отвечали `OUTCOME_UNKNOWN`, `export_step` - `OUTCOME_UNKNOWN` до поправки).

## <a id="rebuild-verify"></a>Перестроение проверяется по объёму и повторяется, если модель сдвинулась (наряд MANIA_FLAKES, 11.10.2026)

**Что было.** `kompas_rebuild` вызывал `RebuildDocument()` и поднимал ревизию. Объём документа до и
после не сверялся: ответ «перестроено» означал только «ядро вернуло true».

**Что измерено** (сценарий `SCEN-MANIA-2021`, группа `MANIA`, прогоны 11.10.2026). Одно
`RebuildDocument()` может оставить признак НЕПРИМЕНЁННЫМ. Наблюдённый вид: у детали сценария
исчезает одна из четырёх цилиндрических граней R7 уха (их было восемь - стенка полости оболочки и
стенка отверстия Ø14 попарно соосны, - остаётся семь), а объём документа становится больше ровно на
стенку одного отверстия: `π·7²·5 = 769,6902` мм³. Это не шум и не задержка чтения: три чтения подряд
дают ОДНО И ТО ЖЕ число, состояние держится через следующие шаги и снимается СЛЕДУЮЩИМ
перестроением. Тем же числом объясняются прежние «плавающие» строки: `MANIA.08.create` в
`--all` 11.10.2026 (техдолг 21) и отказ 09.10.2026 на `MANIA.06.create` («модель отстала на одну
операцию», `769,6902`).

**Что решено.** `kompas_rebuild` читает объём документа ДО перестроения, перестраивает, читает ПОСЛЕ
и повторяет, пока объём не совпадёт с исходным, - не более трёх попыток. Правило вынесено в чистую
функцию `RebuildSettlement` (`Domain/Geometry`) и проверяется подменённым чтением объёма, а не живым
КОМПАС. Итог называется в `context.unverified_aspects`: `rebuild_repeated` - модель вернулась к
исходному объёму не с первой попытки; `rebuild_changed_model` - не вернулась за все попытки;
`rebuild_volume_not_compared` - объём не прочитан. Отказом это НЕ является: перестроение не мутация
клиента, а несбывшееся объявленное ожидание по решению заказчика 09.10.2026 отказом не становится.

**Чего это не закрывает** (ЗАПИСЬ 11.10.2026; закрыто доводкой 12.10.2026 ниже). Внутренние
перестроения ВНУТРИ операций (`kompas_hole`, `kompas_boolean`, `kompas_extrude`) тем же правилом не
проверяются: там сверка объёма уже есть - объявленное ожидание клиента, - и она называет расхождение,
но повтора не делает. Повтор перестроения внутри операции - отдельное решение заказчика (это тот же
вопрос, что техдолг 13), и наряд `MANIA_FLAKES` его не выносил.

**Чем подтверждено.** Строки `MANIA.16.geometry_validation` и `MANIA.19.rebuild` группы `MANIA`:
до правки перестроение уводило объём на 769,6902 мм³ и обе строки падали; после правки перестроение
повторяется и обе строки проходят. Прогоны и снимки - в отчёте `MANIA_FLAKES_REPORT_20261011.md`.

### Доводка 12.10.2026 (наряд `REBUILD_SETTLE`): правило распространено на ВСЕ операции над телом

**Решение заказчика 11.10.2026, вариант (а).** Распространить сверку перестроения на все операции,
меняющие геометрию тела; цена (время операции) значения не имеет, главное - все операции работают
правильно.

**Что решено.** Правило одно и живёт в одном месте: чистая функция `RebuildSettlement`
(`Domain/Geometry`) плюс помощник адаптера `Api5Session.SettleAfterMutation` (маршрут API7 -
`RebuildApi7AndSettle`). Копии правила по операциям нет: у всех мест внутреннего перестроения вызов
один и тот же - 27 вызовов `Api7Bridge.Rebuild` (отверстие, булева операция, разделение, отсечение,
изменение положения, вращение, скругление, фаска, кинематическая операция, элемент по сечениям,
массивы, вспомогательная геометрия, правка объекта эскиза) и перестроения маршрута API5
(`Features`, `Geometry`, `FeatureEdit.B5`, `Shell`, `Sweep`, `Lifecycle`, `VariableBind`,
`VariablesMaterial`). Сверка результата тоже в одном месте: `CommandDispatcher.TaggedAfter`
сбрасывает накопитель перед мутацией, а после неё кладёт итог в `verification.unverified_aspects`
и `context.unverified_aspects` теми же именами, что у `kompas_rebuild`, опускает уровень не выше
`structure_checked`, когда устойчивость НЕ установлена, и добавляет предупреждение; отказ несёт
`details.rebuild_settlement` и `details.rebuild_stability_unestablished`.

**Устойчивость признаётся по ДВУМ признакам сразу, и это измерено (12.10.2026).** Первая редакция
правила сравнивала каждое контрольное чтение с тем, что было ДО первого контрольного перестроения, -
как это делает `kompas_rebuild`, где это число прочитано на построенной модели. На операциях это
оказалось НЕВЕРНО: у `kompas_hole` состояние, прочитанное сразу после СОБСТВЕННОГО перестроения
операции, само оказалось неустойчивым (`110813.6521` против построенных `110043.9619`, разность -
ровно стенка отверстия `769,6902` мм³), поэтому сверка с этим числом не сходилась никогда и назвала
`rebuild_changed_model` там, где модель как раз ПРИШЛА к устойчивому состоянию, - 2 прогона из 52.
Вторая редакция искала только неподвижную точку («два чтения подряд совпали») и на 19-м прогоне
группы `MANIA` из 52 ОСТАВИЛА МОДЕЛЬ НЕУСТОЙЧИВОЙ: у снятия подавления (`MANIA.20.suppress_restore`)
перестроение из неустойчивого состояния снова дало неустойчивое, сверка на третьей попытке
закончилась на нём, и строка упала отказом `GEOMETRY_FAILED` («снятие подавления не вернуло модель к
состоянию ДО подавления: объём `132256.500735` → `133026.190951`, расхождение `+769.690216`; граней
50 → 49»). Ни один из двух признаков по отдельности не годится.

Теперь settle заканчивается на ЛЮБОМ из двух: чтение вернулось к значению, с которого settle начался
(перестроение ничего не изменило), ИЛИ два ЧТЕНИЯ ПОДРЯД совпали (состояние - неподвижная точка
перестроения). Вместе они заканчиваются на состоянии, которого перестроение не двигает: возврат к
начальному значению закрывает случай «начальное значение и было неустойчивым», неподвижная точка -
случай «устойчивое состояние отличается от начального». Тогда `rebuild_repeated` означает «первое
состояние было неустойчивым, модель приведена к устойчивому» (в прогонах - с обоими объёмами и числом
перестроений), а `rebuild_changed_model` - только то, что устойчивое состояние не установлено за три
попытки. Потолок уровня привязан к последнему: состояние, объём которого не прочитан, - не
«сдвинувшееся», а непроверенное, и это названный пробел (`rebuild_volume_not_compared`), а не сдвиг
модели.

**Почему «устойчивое до» даёт КОНЕЦ предыдущей операции, а не отдельное перестроение перед
мутацией.** ИЗМЕРЕНО (docs/04 §4.64): перестроение устаревает ссылку на признак и сбрасывает
топологические ручки. Невидимое клиенту перестроение ПЕРЕД мутацией отвергло бы вызов, который
законно пользуется `face_ref`/`edge_ref`, снятой предыдущей командой: клиент не может знать, что
его ссылку сняло перестроение, которого он не заказывал. Доведение в КОНЦЕ операции даёт тот же
результат без этого отказа - между двумя командами перестроения нет, поэтому каждая команда
начинается с устойчивого состояния, а «до» и «после» оказываются состояниями ОДНОЙ И ТОЙ ЖЕ
построенной модели. Границы, которые мутация не покрывает, доведены там, где они возникают:
`kompas_open_document` и `kompas_import_step` доводят построенную модель до устойчивого состояния
до первого чтения клиента.

**Что НЕ доводится, и почему это названо, а не умолчано.**

| Что | Почему сверка не применяется |
|---|---|
| Чертежи (штамп, размеры, виды: `CreateDrawingViews`, `AddDimension`, `SetTitleBlock`, `SetTechnicalDemand`, `EditView`, `RebuildDrawingViews`) | Объёма у чертежа нет вовсе: сравнивать нечего. Перестроение 2D (`IKompasDocument2D1.RebuildDocument`) к объёму тела отношения не имеет. |
| Сборки и сопряжения (`CreateMate`, `SetMateParameter`, `SetMateFixed`, `DeleteMate`, `InsertComponent`, `SetComponentPlacement`, `ReplaceComponent`) | Объём тела у сборки не читается: у корневой части сборки нет главного тела, а сопряжение двигает размещение компонента, а не тело детали. Документированного чтения объёма/состава сборки, которое можно было бы сравнить, нет; состав проверяют существующие проверки сопряжений и связей. |
| Материал (`SetMaterial`) | Свойство документа; модель не перестраивается и объём не читается. |
| Эскиз как таковой (`CreateSketch`, `FinishSketch`) | Создание пустого эскиза и «закрытие» правки модель не перестраивают: `FinishSketch` только поднимает ревизию. Сверка была бы сравнением объёма с самим собой. |
| Ограничения и размеры эскиза, правка объекта эскиза (`CreateSketchConstraint`, `CreateSketchDimension`, `DeleteSketchConstraint`, `EditSketchEntity`) | Живут в параметрической системе эскиза; зависимое тело строит `sketch.Update()`, который здесь не вызывается. |
| `kompas_rebuild`, `kompas_set_feature_suppressed` | Уже доводят модель до устойчивого состояния сами (запись выше) и называют итог в `context.unverified_aspects`; автоматический накопитель на них не распространяется, иначе итог был бы назван дважды. |
| `kompas_create_document` | Новый документ тела не имеет: сравнивать нечего. |

**Строка про время.** Помощник добавляет по одному контрольному перестроению и два чтения объёма на
каждую операцию над телом. Медианы по `--all` до и после правки названы в отчёте
`REBUILD_SETTLE_REPORT_20261012.md` (прибор `scripts/measure-operation-time.py` читает журнал
операций прогона).

**Чем подтверждено.** Группа `MANIA` - 52 прогона подряд закоммиченной сборкой `77a8cbe`: 0 FAIL,
сверка срабатывала 12 раз в 11 прогонах и называла себя с числами (`kompas_hole` 10,
`kompas_update_feature` 1, `kompas_open_document` 1), уровень во всех случаях `geometry_checked`,
`rebuild_changed_model` - ни разу. Полный `--all` на Release-сборке того же коммита - 1542 строки:
1537 PASS, 5 NAMED, 0 FAIL. Доказательства - `docs/acceptance/evidence/20261012-rebuild-settle-77a8cbe/`.

## <a id="hole-position-frame"></a>Проверка положения отверстия: кадр грани против кадра детали (наряд MANIA_FLAKES, 11.10.2026)

**Что было.** `kompas_hole` с `offset_x_mm`/`offset_y_mm` перечитывал оси найденных цилиндров
(`FindCylinderOrigins`) и сверял их координаты `(x, y)` с запрошенной парой, выдавая проверку
`position_applied`.

**Что измерено** (строка `MANIA.08.create` сценария `SCEN-MANIA-2021`, 11.10.2026). Смещения задаются
ВДОЛЬ ОСЕЙ ОПОРНОЙ ГРАНИ (измерено M.5), а `FindCylinderOrigins` отвечает в координатах ДЕТАЛИ. Для
грани с нормалью `+Y` это разные пары: запрошено `(42, −42)` (то есть `x = 42`, `z = 42`), а
прочитано `(42, −52)`, где второе число — начало оси «насквозь», а не координата в плоскости грани.
Отверстие при этом стоит ВЕРНО: `center_mm = (42, −52, 42)`, объём снят ровно на ожидаемое
приращение `3194,999729`. То есть проверка была систематически ЛОЖНОЙ на верном отверстии, и уровень
подтверждения не поднимался до `geometry_checked` на корректной операции.

**Что решено.** Проверка выполняется только там, где сравнивать ЕСТЬ ЧЕМ: кадр грани совпадает с
кадром детали, если нормаль грани перпендикулярна оси Z детали (справка публикует кадр грани именно
в этом виде и никакого другого не публикует). Для остальных ориентаций `position_applied` не
выдаётся, а в `unverified_aspects` добавляется `position_check_frame_unavailable` с причиной;
прочитанный центр оси по-прежнему публикуется в `center_mm`. Ложная проверка хуже названного
пробела: клиент, увидевший `position_applied=false` на верной операции, ищет дефект там, где его нет.

**Чем подтверждено.** Строка `HO.5r` группы `HO` (грань `+Z`, `(25, 15)`) продолжает требовать
`position_applied = true` и проходит; строка `MANIA.08.create` больше не несёт ложной проверки, а
`center_mm` и объём не изменились.

**Поправка того же дня: записанное состояние обязано быть состоянием ПОСТРОЕННОЙ модели.** Прогон
`--all` на коммите `4c901f3` дал один отказ, `SR.mania20.declared_correct`: снятие подавления
отказало `GEOMETRY_FAILED`, хотя объём ВЕРНУЛСЯ и совпал с объявленным ожиданием
(`127564.6153839594` против `127564.61521549952`). Причина та же: записанное «состояние до
подавления» (`128334.305597019`) было состоянием НЕПОСТРОЕННОЙ модели - оно больше правильного ровно
на `769,690382` мм³, то есть на стенку одного отверстия уха, - а собственное перестроение подавления
модель ПОЧИНИЛО, поэтому сверка снятия с записью и разошлась. `kompas_set_feature_suppressed` теперь
доводит модель до устойчивого состояния (`SettleRebuild`) ПЕРЕД записью состояния и ПОСЛЕ записи,
поэтому обе сравниваемые стороны - состояния построенной модели. Строка
`SR.mania20.declared_correct` проходит.

## <a id="delete-object-kinds"></a>Удаление эскиза и вспомогательной геометрии: вид ссылки решает, а не дерево (наряд DELETE_SKETCH_CONTRACT, 12.10.2026)

**Что было.** `kompas_delete_feature` знал один вид объекта — ПРИЗНАК дерева (коллекция 110). Эскиз и
объект вспомогательной геометрии в это дерево не входят, и до наряда получалось две ошибки сразу.

**Измерено (прибор `--delete-sketch-only`, строки `DSC.*`).**

1. **Перечень кандидатов был ЛОЖНЫМ.** Для эскиза `TreePositionOf` отвечал `-1`, имя не совпадало ни с
   одним элементом дерева, источник позиции выходил `unknown`, и кандидатами становилось ВСЁ дерево.
   Эскиз, на котором НИЧЕГО не построено, отказывался в удалении при наличии ЛЮБОГО чужого признака, а
   в перечне стоял этот чужой признак. Это не осторожность, а дезинформация: клиент читал «на эскизе
   построено выдавливание», которого на нём нет.
2. **Объект вспомогательной геометрии не удалялся вовсе.** Ссылка несла объект API7 (`__ComObject`),
   `RequireFeatureEntity` не находил в нём `ksEntity` и отвечал `STALE_REFERENCE` — с текстом
   «указывает на __ComObject вместо признака», то есть причиной прибора, а не продукта.
3. **Компонент сборки отвергался тем же `STALE_REFERENCE`** — без указания на `kompas_delete_component`,
   у которого свои правила.

**Что решено.**

- **Вид ссылки решает маршрут.** `stored.Kind` разводит три пути: `component` — отказ ДО COM с
  `details.use_tool = kompas_delete_component`; `sketch`/`plane`/`axis`/`point` — удаление объекта, не
  входящего в дерево; остальное — прежний путь признака, не тронутый.
- **Перечень зависимых эскиза достоверен.** Он строится документированным `GetSketch()` определения
  признака (выдавливание, вращение, кинематическая операция, отсечение по эскизу, ребро жёсткости).
  Члена «зависимые объекты» нет ни в API5, ни в API7 (метаданные: 0 совпадений по `Depend*`), поэтому
  это единственный маршрут, и он назван в ответе.
- **Перечень зависимых плоскости — эскизы, лежащие на ней** (`ksSketchDefinition.GetPlane()`).
  Сравнение идёт по тождеству: объект API5 переносится в API7 тем же `TransferInterface`, и «вернулся
  ТОТ ЖЕ объект» не читается как успешный перенос.
- **«Перечень неизвестен» — не «зависимых нет».** Для оси и точки маршрута нет; тогда требуется
  `confirm_dependents=true`, и причина называется в отказе. Пустой перечень выдаётся за пустой только
  там, где маршрут пройден до конца (непрочитанный эскиз делает перечень `null`, а не коротким).
- **Объект API7 принимается ядром только после переноса в API5.** `ksDocument3D.DeleteObject` берёт
  IDispatch, но на объекте API7 отвечает `false` и не удаляет ничего; после `TransferTo5` удаление
  проходит (плоскостей 1→0, осей 1→0, точек 3→2). Способ подачи назван проверкой
  `deletion_target_transfer`, чтобы «переноса не было» нельзя было принять за «удаление не сработало».
- **Проверка удаления перечитывает модель, а не возврат.** Для эскиза — `IsCreated()`, для объекта
  вспомогательной геометрии — счётчик его коллекции: тождество COM переоткрытием не переживает, и
  нечитаемый счётчик считается «объект на месте», чтобы неудачное чтение не стало подтверждением.

**Что уносит ядро (измерено, не предположено).** Удаление эскиза с выдавливанием удаляет и
выдавливание (объём 24000→0, тел 1→0); независимая пара эскиз+выдавливание переживает удаление первой
и её признак остаётся `is_valid=true`; удаление вспомогательной плоскости уносит лежащий на ней эскиз.
Каскад БЫВАЕТ ТРАНЗИТИВНЫМ: признак, построенный на зависимом (массив по выдавливанию), уходит тоже, и
это называется в `cascade_composition_not_confirmed` — перечень прямых зависимых его не покрывает, и
выдавать его за покрывающий нельзя.

**Чего решение НЕ делает.** Базовые плоскости наклонных и смещённых плоскостей и их базовые оси не
проверяются (документированный `ksPlaneAngleDefinition.GetPlane()/GetAxis()` есть, но API5 не
перечисляет вспомогательные плоскости так, как коллекция 5 перечисляет эскизы); это названо в
`dependent_route_note`, а не умолчано.

**Доводка приёмки.** Первая редакция строки `DSC.07` требовала нуля точек после удаления и падала на
верной операции: ось по двум точкам несёт ДВЕ собственные точки построения, и счётчик точек падает
3→2, а не 3→0. Ожидание исправлено на «минус один», а не ослаблено до «меньше».

## <a id="set-placement-flag"></a>`kompas_set_component_placement`: флаг записи убран, успех называет перечитывание (15.10.2026)

**Что решено.** Из ответа убран элемент `checks` с именем `set_placement_returned`. Успех записи
размещения называет ТОЛЬКО `placement_read_back_matches_request` — сверка перечитанной матрицы с
запрошенной (`ksPlacement.GetMatrix3D`). Другой флаг вместо него не выдуман: успех по-прежнему
обязателен, но берётся из чтения.

**Почему.** Документированный маршрут — `part.GetPlacement()` → `ksPlacement.InitByMatrix3D` →
`part.SetPlacement(placement)` → `part.UpdatePlacement()`; обе страницы справки
(`kspart_setplacement.html`, `kspart_updateplacement.html`) обещают `TRUE` «в случае успешного
завершения». Измерено (клиентская приёмка 0.6.0 и 0.7.0, шесть вызовов; повторено этим нарядом
строкой `ASM.04.edit_flag` на `--assembly-only`): на УЖЕ ВСТАВЛЕННОМ компоненте при применённом и
перечитанном размещении `SetPlacement` отвечает `false`, и замена чтения на `UpdatePlacement` ответа
не меняет — тоже `false`. Значит, этот признак не отличает успех от отказа, и публиковать его как
проверку нельзя: клиент видит «запись не удалась» на каждой удачной записи.

**Граница.** Реализация размещения не менялась: `SetPlacement` и `UpdatePlacement` вызываются тем же
порядком, что и раньше. Убран только выдуманный признак. Ответ стал короче на один элемент `checks` —
ломающее изменение контракта ответа, названо в отчёте наряда; для 0.9.0 (до 1.0) это MINOR.

**Чем подтверждено.** Строка `ASM.04.edit_flag` приёмки (элемента `set_placement_returned` в ответе
нет, `placement_read_back_matches_request=true`), строки `ASM.04.*` группы `assembly`.

## <a id="kompas-error-route"></a>Код ошибки КОМПАС: один маршрут чтения для всех мутаций, и почему код не расшифровывается (наряд DEBT_ERROR_CODES, 15.10.2026)

**Что было (долг 8).** Код ошибки КОМПАС читался ТОЛЬКО у выдавливания: `ksResultNULL()` до вызова,
после `Create() = false` — `ksReturnResult()`/`ksStrResult()`. Остальные точки `Create()`/`Update() =
false` (скругление, фаска, оболочка, кинематика, по сечениям, массивы, вращение, булевы операции,
разделение, отсечение, перенос, правки признаков) отказывали без кода.

**Что решено.** Чтение вынесено в ОДНУ точку — `Api5Session.KompasError.cs`
(`ReadKompasFailure`/`ClearKompasResult`/`AddKompasFailure`), и на неё переведены все точки
`Create()`/`Update() = false` перечисленных семейств. Поля отказа: `kompas_result_code`,
`kompas_result_text` (как у выдавливания), плюс документированные поля системы — `kompas_error_code`,
`kompas_error_description`, `kompas_error_is_3d` и оговорка `kompas_error_note`. Нулевой код назван
«КОМПАС кода ошибки не вернул», непрочитанный маршрут — своей причиной; ни то, ни другое не выдаётся
за ноль.

**Документированный маршрут системы (шаг 0 наряда; страницы сняты в
`reference/kompas-sdk-v24/docs-wire-20261015-errors/`, 31 страница, 30 HTTP 200; отрицательный
контроль — два имени-члена дали 404).**

| Звено | Страница | Что даёт |
|---|---|---|
| `IApplication.KompasError` | `iapplication_kompaserror.html` | указатель на `IKompasError`, только чтение; Automation `iObject.KompasError` |
| `IKompasError.Code` | `ikompaserror_code.html` | «Тип данных: из перечисления `ErrorType` и `ErrorType3d`»; таблица выбирается свойством `Error3D` |
| `IKompasError.Error3D` | `ikompaserror_error3d.html` | `TRUE` — код из `ErrorType3d` (`errortype3d.html`), `FALSE` — из `ErrorType` (`errorcodes.html`) |
| `IKompasError.Description` | `ikompaserror_description.html` | строка; **чтение СБРАСЫВАЕТ ошибку** в `etSuccess` |
| `IKompasError` (обзор) | `ikompaserror.html` | «ошибка, возникшая при работе API системы КОМПАС»; снять её можно `Description`, `Report` или `Clear` |
| признак дерева | `ifeature7_objecterror.html`, `ksfeature_objecterror.html` | `ObjectError` — «Получить номер ошибки»; справка API7 заявляет «Номера ошибок соответствуют перечислению `ErrorType3d`» |
| код библиотечной программы | `kompasobject_ksreturnresult.html`, `kompasobject_ksstrresult.html` | «Код ошибки … при выполнении библиотечной программы»; код НЕ привязан справкой к отдельному методу |

**Что измерено.** (1) Оба маршрута читают ОДНО хранилище: на отказе оболочки (`kompas_shell`,
толщина 100 при габарите 32) первый прочитанный маршрут отдал код **49** и текст «Слишком большая
толщина стенки при создании тонкостенного тела», второй — уже ноль. Поэтому порядок чтения — часть
контракта: сначала `Code` и `Error3D`, затем пара библиотечной программы, затем `Description` (он и
сбрасывает). Поле `kompas_error_description` на измеренном отказе пусто и названо пустым, а не
причиной. (2) `Error3D = true` на коде 49, хотя числа 49 нет НИ в `ErrorType3d` (там 123…627, −7,
−1), НИ в `ErrorType`. (3) Ранее измеренные пары `KompasError.Code` 28 «Ошибочный параметр» и 54
«Невозможно выполнить операцию» тоже не совпадают ни с одной таблицей.

**Граница (шаг 0 п. 3).** Справка даёт документированные поля, но (а) не связывает `IKompasError` с
отказом конкретного вызова — это «последняя ошибка системы», и (б) её таблицы не объясняют
наблюдённые пары. Поэтому код НЕ расшифровывается: в ответ идут только `Code`, `Description`,
`Error3D` как есть. Подбор недокументированных маршрутов не делался (`AGENTS.md`).

**Чем подтверждено.** Живые отказы до/после — `docs/acceptance/evidence/20261015-error-codes-<коммит>/`;
`docs/04_KOMPAS_API_NOTES.md` §4.59 заменяет утверждение «код читается только у выдавливания» ссылкой
сюда; прибор `scripts/api-audit-docs.py` не затронут (маршрут не добавлялся в аудит интеропов).

## <a id="volume-bound"></a>Призма профиля выдавливания - ВЕРХНЯЯ ГРАНИЦА, а не равенство (наряд DEBT_VOLUME_READ, 16.10.2026)

**Что было.** Ожидание объёма выдавливания сервер считал сам - площадь нарисованного профиля ×
глубину (для `end_condition=through` - × протяжённость тела вдоль нормали) - и сравнивал его с
измеренной прибавкой **на равенство**. У приклеивания, пересекающего тело, и у вырезания через
полость прибавка честно меньше призмы: клиент на 0.8.0 получил `volume_delta.passed=false` и уровень
`call_returned` на **верных** операциях (отчёт клиента 15.10.2026, §4 P2; `bugs-inbox/`).

**Что измерено** (проба `scripts/probe-extrusion-volume.py`, один вход, два Хоста - `85fc84a` и
правленый; снимки - `docs/acceptance/evidence/20261016-volume-read-5a08964/`):
* boss, частично входящий в тело: призма 30×30×10 = 9000, прибавка **4500** (эскиз внутри пластины,
  половина призмы уже занята телом);
* вырезание ДВУХ кругов R5 через полость: призма 2·π·25·9 = 1413,7, снято **157,1** (пол выемки выше
  дна цилиндров).
Обе операции верны, и обе до правки давали проваленную проверку объёма.

**Что решено.** Призма - **верхняя граница** сдвинутого материала. Правило живёт в Domain
(`VolumeBound`, чистая функция двух чисел, `VolumeBoundTests`):
* равенство в допуске `ProfileArea.Tolerance` - подтверждение (как было), проверка `volume_delta`
  пройдена;
* прибавка в (0, призма] - **не провал**: выдаётся пройденная проверка `volume_upper_bound`, ожидание
  называется невычисленным (`expected_volume_not_computed` в `unverified_aspects` с обоими числами),
  уровень - по действующему правилу для невычисленного аспекта (`call_returned`), а НЕ понижением за
  проваленную эвристику;
* прибавка ВНЕ границы (больше призмы, ноль, знак не тот) - провал, как было: лишний материал и no-op
  по-прежнему ловятся. Точного объёма пересечения инструмента с телом документированного маршрута
  нет (поправка плана 10.10.2026, OBS-028), поэтому призма и не выдаётся за точное ожидание.

**Явное ожидание клиента - отдельно и НЕ слабее.** `kompas_extrude` принимает необязательное
`expected_volume_delta_mm3` - знаковую величину сдвинутого материала (положительная у base/boss, у cut
снятое), кандидат OBS-017(a) поправки плана 10.10.2026. Оно судится общим правилом заявленного
ожидания (`#declared-expectation-rule`, включая повторное чтение) и призму НЕ ослабляет: совпадение
подтверждает геометрию, расхождение - проваленная проверка, предупреждение и уровень не выше
`structure_checked`, но **не отказ**. Правка границы и явное ожидание - два разных судьи одного числа.

**LIMIT названный.** Повторное чтение применяется к заявленному ожиданию; сравнение с призмой читает
прибавку ОДИН раз (как было до наряда). Ложный провал границы из-за отставшего чтения этим нарядом не
закрыт: отставшее чтение ловится правилом перестроения (`#rebuild-verify`), а нулевая прибавка и без
границы отвергается проверкой `target_body_affected`. Остаточный риск назван в отчёте наряда.

**Поправка 12.11.2026 (`CLIENT_BUGS_0_14_0_GROOVED`): у `symmetric` призма ВДВОЕ больше.** Дефект
заказчика на 0.13.0: `cut` с `direction=symmetric`, `depth_mm=0,9` снял по 0,9 мм в КАЖДУЮ сторону
(доказано `get_feature`), а проверка считала призму как площадь × 0,9 = 4,8099 мм³ и объявила верный
вырез материалом из ниоткуда: снято 9,5448 мм³, `volume_delta` провалена, ответ `succeeded`/
`call_returned` с проваленной проверкой. Причина - призма строилась одной формулой для всех сторон.

Что решено: `VolumeBound.PrismMm3(площадь, глубина, direction)` умножает на 2 ТОЛЬКО при
`ExtrudeDirection.Symmetric`, базис ответа - `profile_area_x_depth_x2_symmetric`, а
`VolumeBound.PrismWords` называет обе стороны в сообщении проверки. Справка (§ `ksdirectiontypeenum.html`)
перечисляет `dtBoth` (2) как «в обе стороны», а общую глубину называет ТОЛЬКО для `dtMiddlePlane` (3) -
то есть у `symmetric` глубина откладывается в каждую сторону, что и подтверждено измерением. Описание
`depth_mm` инструмента теперь говорит это прямо. Остаточное расхождение с призмой (тор - не призма)
названо числом в отчёте наряда; объяснённым оно не объявлено: точный объём пересечения инструмента с
телом документированным маршрутом не читается, поэтому после правки такой вырез проходит проверку
`volume_upper_bound` с `expected_volume_not_computed`, а не выдаётся за равенство.

## <a id="volume-read-route"></a>Путь чтения объёма: документированный маршрут и почему чтение «до» бывало устаревшим (наряд DEBT_VOLUME_READ, долг 5)

**Маршрут чтения (документирован).** `ksPart.CalcMassInertiaProperties`
(`kspart_calcmassinertiaproperties.html`: «Определить массово-центровочные характеристики») →
`ksBody.MassInertiaParam` (`ksbody_massinertiaparam.html`: «Получить указатель на интерфейс
массово-центровочных характеристик») → `ksMassInertiaParam.v` (`ksmassinertiaparam_v.html`: «Объем
тела»). В коде это одно место - `MassProperties(body, MassMmKg)?.v` (`Api5Session.Geometry.cs`), и им
пользуются и снимок тела «до», и чтение «после», и `ReReadDelta`.

**Почему чтение «до» бывало устаревшим.** Объём «до» - это ЧТЕНИЕ ТЕКУЩЕГО состояния модели, а не
число, запомненное при предыдущей операции. Ядро само не доводит модель до устойчивого состояния
внутри одной операции: измерено (долг 21, `MANIA.08`/`MANIA.20`), что после мутации модель читалась
на одну операцию позади - расхождение ровно π·7²·5, при верной модели. Документированное средство
есть и названо: `ksDocument3D.RebuildDocument` (`ksdocument3d_rebuilddocument.html`) и
`ksPart.RebuildModel` (`kspart_rebuildmodel.html`). Правило перестроения внутри операции
(`SettleAfterMutation`, `#rebuild-verify`) закрыто нарядом `REBUILD_SETTLE` 12.10.2026 - с тех пор
модель доводится до устойчивого состояния ДО измерения, и чтение «до» описывает ту же модель, что и
чтение «после».

**Что держит защита повторным чтением и нужна ли она ещё.** `DeclaredExpectation.Evaluate` принимает
третьим доводом повтор ИЗМЕРЕНИЯ тем же маршрутом. Защита ОСТАВЛЕНА, потому что отставшее чтение
неотличимо от настоящего расхождения ДО сравнения: правило перестроения убирает измеренную причину,
но не превращает одиночное чтение в доказательство. Отсюда же требование правила: расхождение двух
чтений - названный аспект, а не провал.

**Итог по строке долга 5.** Путь чтения назван документированным маршрутом, причина устаревания
измерена и устранена правилом перестроения, защита повторным чтением оставлена осознанно. Строка
закрывается этим обоснованием.

## <a id="suppress-order"></a>Порядок подавления: `excluded` действует сразу, `Update()` справка не требует (наряд DEBT_SUPPRESS_ORDER, долг 6, 16.10.2026)

**Что утверждала строка долга.** «Порядок `excluded` -> `Update()` -> `RebuildDocument()` при
подавлении, как описывает справка (`ksentity_update.html`)». Проверка справки это утверждение НЕ
подтвердила: страница `ksentity_update.html` описывает не этот порядок, а общее правило для
интерфейса ПАРАМЕТРОВ объекта.

**Что справка v24 говорит на самом деле** (страницы сняты по проводу, HTTP 200, отрицательный
контроль - `ksfeature_update.html` = 404, см. `reference/kompas-sdk-v24/docs-wire-20261016-suppress/`):

* `ksentity_excluded.html` и `kspart_excluded.html`, «Примечание»: «После установки признака Excluded
  в True исключение объекта из расчета происходит сразу, без вызова Update. Поэтому изменение объектов
  (и вызов Update) нужно делать до переключения Excluded в True». Там же: «Начиная с КОМПАС-3D V12,
  исключенные из расчета объекты считаются не валидными».
* `ksfeature_excluded.html` и `ifeature7_excluded.html` - порядок НЕ описан вовсе: страницы несут
  только синтаксис свойства. Порядок документирован на `ksEntity`/`ksPart`, то есть на объекте модели,
  а не на объекте дерева.
* `ksentity_update.html`, «Примечание 1-2»: «Изменение параметров объекта через интерфейс его
  параметров не приводит к перестроению модели. Для перестроения объекта в модели (активизации текущих
  изменений) необходимо вызвать данный метод» - это про интерфейс ПАРАМЕТРОВ (глубина, радиус и т.п.),
  а не про `excluded`.
* `kspart_needrebuild.html` даёт пакетный рецепт для правки свойств НЕСКОЛЬКИХ объектов
  (`needRebuild=FALSE` -> правки -> `ksEntity::Update` каждого -> `ksPart::RebuildModelEx(TRUE)`);
  он сюда не применим: в одном вызове меняется одно свойство одного признака.
* `Update()` у `ksFeature` НЕ существует: страницы `ksfeature_update.html` в справке нет (404), и в
  перечне методов `IFeature` (`ksfeature_methods.html`) его тоже нет. Метод принадлежит `ksEntity`.

**Что решено.** Порядок «свойство -> `Update()` -> перестроение» справка для `excluded` не требует;
она требует ОБРАТНОГО - что никаких отложенных правок перед переключением в True не осталось.
Продукт в этом вызове меняет РОВНО ОДНО свойство (`feature.excluded`) и ничего больше, поэтому
документированное условие выполнено как записано, а `Update()` не нужен ни до, ни после записи.
Поведение кода не менялось - добавлена только ссылка `DOC:` на страницу справки у записи и в
описании класса. Ветка СНЯТИЯ подавления: справка обещает немедленность только для True, для False
молчит, и `Update()` для неё не документирован ничем; продукт опирается на документированное
перестроение (`ksDocument3D.RebuildDocument` + `UpdateDocumentParam`, `#rebuild-verify`), и это
измерено живой пробой. Откат после отказа, который менял бы `excluded`, в продукте отсутствует
осознанно: неверная модель после снятия оставляется как измерена, и это названо в тексте отказа.

**Что измерено** (проба `scripts/probe-suppress-order.py`, три семейства - выдавливание, вырез,
скругление; подавить -> снять -> подавить -> save -> close -> open):

* объём ходит ровно по аналитике: бобышка 30×30×10 на плите 100×80×10 - 89000 -> 80000 -> 89000;
  выемка 60×40×8 - 60800 -> 80000 -> 60800; скругление R3 по вертикальному ребру L=10 -
  79980.68583470577 -> 80000 -> 79980.68583470577;
* `excluded=true` сопровождается `is_valid=false`, снятие возвращает `is_valid=true` (примечание 2);
* состояние ПЕРЕЖИВАЕТ сохранение и переоткрытие: объём переоткрытого документа равен подавленному;
* подавленный признак не показывается `kompas_list_features` (измеренное ограничение контракта,
  `#feature-suppression`), а ссылка, взятая до переоткрытия, отвечает `STALE_REFERENCE` - снять
  подавление в переоткрытом документе клиенту нечем. Это названо в отчёте наряда как находка вне
  наряда, а не исправлено здесь.

**Строки приёмки.** Группа `suppress` получила `SR.<постановка>.save_reopen` и
`SR.<постановка>.suppressed_invalid` - то, чего не держала ни одна прежняя строка (`L03`
переоткрывает документ ДО подавления, `unavailable_cycle` сохраняет между подавлением и снятием, но
файл заново не открывает).

**Итог по строке долга 6.** Справка порядка «`excluded` -> `Update()` -> `RebuildDocument()`» не
описывает; документированное ею условие продукт выполняет, поведение не менялось. Строка закрывается
этим обоснованием. История удаления признака, стоявшая в этом же файле рядом, - `#lifecycle-suppress-delete`.

## <a id="suppress-after-reopen"></a>Подавление после переоткрытия: справка покрывает только указатель дерева (наряд `SUPPRESS_AFTER_REOPEN`, долг 36, 19.10.2026)

**Что утверждала строка долга.** После сохранения и переоткрытия подавленный признак клиенту нечем
вернуть в расчёт: `kompas_list_features` его не показывает, а ссылка, взятая до переоткрытия, отвечает
`STALE_REFERENCE`. В справке v24 есть документированный маршрут выдачи исключённых объектов в
коллекциях — `ksDocument3D.enableRollBackFeaturesInCollections`; продукт его не использует, поведение не
измерялось.

**Что говорит справка v24.** `ksdocument3d_enablerollbackfeaturesincollections.html`, заголовок —
«Выдавать в коллекциях объекты, исключенные указателем в дереве», примечание: «По умолчанию объекты,
исключенные с помощью указателя (зеленая полоска) дерева, не выдаются. Свойство используется для
получения исключенных объектов дерева, которые можно использовать для изменения положения указателя в
дереве». Связанные страницы того же раздела: `ksdocument3d_getrollbackfeature.html` («указатель на
объект дерева ksFeature или IFeature, после которого установлен указатель»),
`ksdocument3d_setrollbackfeature.html`, `ksdocument3d_excludefeaturesafter.html` («после которого нужно
исключить из расчета объекты»), `ifeature7_isrollbacked.html` (свойство `IsRollBacked`, КОМПАС v23).
Все они описывают ОДИН механизм — указатель отката в дереве.

**Вывод о применимости.** Справка НЕ покрывает признаки, исключённые из расчёта (`ksEntity.Excluded`):
поиск по корпусу справки не находит ни одной страницы о подавленных объектах в коллекциях, а
`ksentity_excluded.html` описывает только само переключение и его немедленность. Значит
`enableRollBackFeaturesInCollections` документирован для объектов ПОСЛЕ указателя, а не для подавленных
признаков, и опираться на него в продукте нельзя (`AGENTS.md`, граница документации КОМПАС). Проба
свойства на подавленном признаке не выполнялась осознанно: она проверяла бы недокументированное
применение, а не реализацию документированного поведения, и её результат не дал бы права на маршрут.

**Что решено (вариант 3 наряда).** Поведение не менялось, названный предел назван клиенту: описание
`kompas_set_feature_suppressed` говорит, что сохранённое подавление после переоткрытия этим сервером не
снимается и почему; ответ при подавлении называет то же в `unverified_aspects`
(`hidden_from_list_features`); контракт схем не менялся. Клиент по-прежнему получает `STALE_REFERENCE` на
ссылку, взятую до переоткрытия, и это правда: ссылка мертва, а свежую взять негде — подавленного
признака нет ни в одной коллекции. Работающий обход у клиента один и он вне сервера: снимать подавление
до сохранения либо в самом КОМПАС.

**Строка приёмки.** `SR.<постановка>.limitation_named` читает описание из `tools/list` поставки и
требует, чтобы оно называло ограничение, а ответ после переоткрытия отказывал (не объявлял успех) при
сохранённом объёме.

**Итог по строке долга 36.** Документированного маршрута для подавленных признаков нет, подбирать
недокументированный запрещено границей документации. Строка закрывается названным ограничением, а не
исправлением: продукт больше не обещает того, чего не умеет.

## <a id="import-step-contract"></a>Контракт `kompas_import_step`: идентификаторы Хоста, чистота отказа, `target_path` (наряд `IMPORT_STEP_CONTRACT_FIX`, 16.10.2026)

**Что было.** Три дефекта одного ответа, найденные нарядом `DEBT_IMPORT_STEP_ROW` (долги 32, 33) и
отчётом клиента 15.10.2026 («корпус редуктора» п. 2). (1) `created_document_ids` нёс СЫРОЙ указатель COM
(`«0x13B95153910»`): адресуемый id - тот, что прибавился в `kompas_list_documents`, а по id из ответа
`kompas_get_context` отвечал `INVALID_ARGUMENT`. (2) Отказ импорта (`partial_effects=false`) начинал
каждую попытку с `Create`, регистрировал документ («документ зарегистрирован как Part (id=…)» в
`details.trace`), а снятие регистрации выполнялось только на пути «тел нет»: исключение ПОСЛЕ
регистрации оставляло документ и зарегистрированным, и открытым в КОМПАС. (3) `target_path` не читался -
документ получал путь по имени входного файла, предупреждения не было.

**Что решено.** Сравнение «до/после» ведётся по ИДЕНТИФИКАТОРАМ РЕЕСТРА, а не по указателям COM: реестр -
это то, что отвечает `kompas_list_documents`, поэтому разница и есть множество адресуемых id
(`ImportStepContract.CreatedDocumentIds`). Смена смысла поля - ломающее изменение (до 1.0 MINOR), названо
в описании инструмента, `docs/02_TOOL_CONTRACTS.md` и строке заметок 0.9.0. Снятие регистрации и закрытие
вынесены в `finally` маршрута и выполняются на ЛЮБОМ отказе (нет тел ИЛИ исключение), ДО следующей
попытки и до отказа; закрытие идёт документированным маршрутом API7
`IKompasDocument.Close(kdDoNotSaveChanges)` с откатом на API5-дескриптор. Документ, который закрыть не
удалось, ОСТАВЛЯЕТСЯ и называется (`partial_effects=true` и `details.documents_left_open`) - ответ не
лжёт. `target_path` ПРИМЕНЯЕТСЯ документированным `ksDocument3D.SaveAs` и подтверждается чтением пути
документа; отказ сохранения - отказ импорта с `partial_effects=true`.

**Чем подтверждено.** Строки `STEP.import.discover` (id из ответа принимается `kompas_get_context` и
совпадает с новым id списка), `STEP.import.negative_tests` (список документов не растёт; зарегистрированных
без снятия нет), `STEP.import.save_reopen` (путь документа равен `target_path`, файл на месте, тело и объём
те же после переоткрытия). Модульные опыты - `ImportStepContractTests` на чистую логику (разница реестра и
«создано минус снято»). Измеренные особенности маршрута - `docs/04_KOMPAS_API_NOTES.md` §4.88.

**Граница.** API5 не выдаёт коллекцию документов, поэтому опознать и закрыть документ, открытый
конвертером «сам по себе», продукт не может - названо ограничением, а не угадано.

## <a id="attach-diagnosis-no-foreign-names"></a>Отказ attach отдаёт СЧЁТЧИК прочих записей ROT, а не имена (наряд `CLIENT_REPORT_FIXES`, 17.10.2026)

**Что было.** Когда ни одного кандидата КОМПАС в ROT не нашлось, отказ `APPLICATION_DISCONNECTED`
(`details.reason = kompas_process_not_running`) нёс, кроме счётчиков, поле `rot_other_entry_names` —
до десяти имён файлов ПОСТОРОННИХ записей ROT (без путей) и пояснение к нему. Клиент 15.10.2026 увидел
в диагностике имена двух своих PDF-документов, не относящихся к CAD, и назвал это утечкой: для
объяснения «КОМПАС не найден» счётчиков достаточно.

**Что решено.** Поля `rot_other_entry_names` и `rot_other_entry_names_note` убраны; вместо них —
`rot_other_entries` (ЧИСЛО прочих записей). `kompas_process_ids`, `rot_entries_matching_kompas` и
`rot_total_entries` сохранены без изменений: именно они отличают «процесс не запущен» от «запущен, но
не зарегистрирован в ROT» и от «таблица пуста», и без них отказ неопровержим. Приватный помощник
`FileNameOnly` удалён вместе с полем — он существовал только ради него. Описание `kompas_connect`
приведено к новому составу `details`. Ломающее изменение ответа: поле исчезло, поэтому уровень MINOR
(до 1.0), и строка заметок 0.9.0 обязана назвать его ломающим.

## <a id="import-step-desired-kind"></a>`desired_kind` проверяется по прочитанному типу документа (18.10.2026, наряд `CONTRACT_HONESTY`, долг 39)

**Что было.** Поле `desired_kind` объявлено схемой и описанием («ожидание, влияющее только на
проверку»), но продукт его не читал: `ImportStepCommand.DesiredKind` не использовался ни в одной точке
адаптера. Клиент, передавший `desired_kind = assembly`, не получал ни проверки, ни отказа — ожидание
молча не проверялось.

**Что решено.** Обещание выполнено, а не убрано. Тип полученного документа уже читается при
регистрации импорта документированным вызовом `ksDocument3D.IsDetail` — DOC `ksdocument3d_isdetail.html`
(«Является ли документ деталью»); `DocumentKind` выводится из его ответа. Этот же ответ теперь
сравнивается с ожиданием: `ImportStepContract.DesiredKindCheck` даёт проверку `desired_kind_matched` с
`observed` = прочитанный вид и `expected` = запрошенный. Несовпадение — НЕПРОЙДЕННАЯ проверка в
ответе, а не отказ импорта: документ создан, остаётся открытым и назван в `created_document_ids`, а
`reached_level` не поднимается выше `structure_checked`. `auto` ожидания не объявляет, поэтому
проверка в ответе отсутствует (`null`) — непроведённая проверка не выдаётся за пройденную.

**Уровень — MINOR** (до 1.0): в ответе появилось необязательное поле `desired_kind_check`; входной
контракт не менялся, поменялось описание поля и инструмента. Строки приёмки `STEP.import.desired_kind`
(совпадение) и `STEP.import.desired_kind_mismatch` (несовпадение) стоят в группе `STEP`.

## <a id="list-documents-disconnected"></a>Список документов после отключения - отказ, а не пустой список (CLIENT_FINDINGS_0_13_0, 06.11.2026)

**Что было.** `kompas_disconnect` снимает экземпляр из реестра сеанса. `kompas_list_documents` по
прежнему `application_id` фильтровал реестр документов по этому идентификатору и отвечал УСПЕХОМ с
пустым списком: клиент читал это как «в экземпляре нет документов», хотя экземпляра уже не было.
Пустой список - измеренный ноль, и выдавать за него отключённый сеанс нельзя.

**Что решено.** Команда `doc.list` первым делом требует экземпляр в реестре
(`Api5Session.RequireApplication`) и при его отсутствии отвечает `APPLICATION_DISCONNECTED` с
`retry_policy = reacquire_context`: переподключение делает недействительными идентификаторы
документов прежнего сеанса, поэтому повтор того же вызова успеха не даст. Политика передаётся явным
аргументом, чтобы `retry_policy` отказов остальных команд не менялся.
Чтение документа по `document_id` после отключения уже отвечало названным отказом
(`DOCUMENT_NOT_FOUND` со списком известных документов) и не менялось: контракт
`docs/distribution/v0.8.0.md` («Чтение при потерянной связи») требует у чтения НАЗВАННЫЙ отказ, а не
пустые данные, и это выполнено обоими маршрутами.

**Чем подтверждено.** Строка `DC.11` группы `--disconnect-only` проверяет ветку, которая дефект
действительно различает: `kompas_list_documents` по НЕИЗВЕСТНОМУ `application_id` в живом сеансе.
ИЗМЕРЕНО на сборке до правки: успех с пустым списком (`status=succeeded`, данных нет, COM не
вызывался), после правки - `APPLICATION_DISCONNECTED` с `retry_policy = reacquire_context`, при этом
сеанс продолжает читать свой документ. Строка `DC.12` держит постановку клиента дословно
(`kompas_disconnect(close_owned_application=true)` и чтение по прежнему id) и `kompas_get_context` с
обязательным `detail`. ИЗМЕРЕНО: в этой постановке дефект прежней ветки не воспроизводится - чтение
падает на мёртвом COM и защёлка сеанса называет потерю, то есть `DC.12` проходит и без правки. Строки
`DC.11` и `DC.12` разделены по этой причине, а не для полноты.

## <a id="external-fingerprint-read"></a>Чужую правку ловит сверка отпечатка при чтении контекста (06.11.2026, наряд `CLIENT_FINDINGS_0_13_0_DSH`)

**Что измерено.** Правка из ДРУГОГО процесса через COM того же экземпляра КОМПАС (глубина
выдавливания 10 -> 30, `Update`, `RebuildDocument`, без сохранения) оставила `revision` и
`fingerprint` прежними: `kompas_get_context` отвечал `revision=6` и отпечатком с размером 10 при
живом габарите 60x40x30, менялся только `dirty`. Обещание описания («внешняя правка, перестроившая
модель, поднимает ревизию на 1 без переоткрытия и гасит старые ссылки») не выполнялось, а подписка на
события перестроения чужого процесса не поднимала: в журнале хоста записей о событии нет.

**Решение.** Чтение контекста публикует то, что измеряет: `Api5Session.Context` сначала вызывает
`ApplyObservedFingerprint`, и разошедшийся отпечаток поднимает ревизию на 1, гасит прежние ссылки
(`BumpRevision(..., invalidateAll: true)`) и называется в `unverified_aspects`
(`external_change_detected`). Значение `external_change_detection` больше не заявляет `reliable`:
доставка события перестроения не гарантирована для всех маршрутов правки (правка без
`RebuildDocument` не поднимает ни одного события - см. `#document-events`), поэтому у любого
документа `conservative`, и описание инструмента приведено к этому. Предел назван прямо: гарантия -
«чтение контекста сверяет живую модель»; мутация, отправленная БЕЗ чтения контекста, по-прежнему
судит только по `expected_revision`. Строка прибора - `EV.external.revision` (ревизия +1, отпечаток с
размером 30, старая ссылка `STALE_REFERENCE`, мутация с прежней ревизией `REVISION_CONFLICT`),
`EV.subscribed` (conservative у детали и у чертежа).

**Уточнение (та же правка, после первого зачётного прогона).** Отпечаток, снятый СРАЗУ после своей
мутации, не доказательство чужой правки: ядро пересчитывает габарит между двумя чтениями, и разница
читалась как внешнее изменение - второй подъём ревизии и погашенные ссылки (измерено: принятая смена
опоры эскиза двигала ревизию на 2, после чего строки с прежними ссылками получали
`STALE_REFERENCE`). Поэтому у записи документа есть счётчик своих изменений с последнего наблюдения
(`OwnChangesSinceObservation`): наблюдение, следующее за своей мутацией, ПРИНИМАЕТ измеренное
состояние без подъёма ревизии. Предел назван прямо: чужая правка, попавшая между своей мутацией и
следующим чтением контекста, считается своей.

## <a id="getmatrix3d-name"></a>Матрица размещения документирована как `GetMatrix` - справка и интероп пишут её имя по-разному (наряд `DEBT_DOC_ROUTES_0_14`, 09.11.2026)

**Что было (долг 38).** Инвентарь аудита увидел вызов `ksPlacement.GetMatrix3D` (два места:
`Api5Session.Assembly.cs`, `PlacementMatrixByOrdinal` и `ReadPlacementMatrix`), а страница
`ksplacement_getmatrix3d.html` отвечает 404. Прибор записывал маршрут как «не подтверждено», и
справка ему в этом не помогала: у `ksPlacement` цепочка предков пуста, и спросить её тоже не у кого.

**Что нашла справка.** Страница `ksplacement_methods.html` («IPlacement - методы», раздел
«Положение объекта (Интерфейсы ksPlacement, IPlacement)») называет член `GetMatrix` и ведёт на
`ksplacement_getmatrix.html`: «Automation : VARIANT GetMatrix();», «Синтаксис COM : HRESULT
GetMatrix( VARIANT * Result );», «Возвращаемое значение : - массив SafeAttray типа (VT_ARRAY |
VT_R8)», «1. Элементы матрицы возвращаются в виде одномерного массива из 16 элементов. 2. Матрица
имеет размер 4х4». Это ровно та матрица, которую читает адаптер (`Matrix16` из 16 чисел), у того же
интерфейса. В интеропе установленной библиотеки типов члена `GetMatrix` НЕТ: `ksPlacement` несёт
`Boolean GetMatrix3D(Object& Result)` - то есть имя члена расходится, а соседний член той же страницы
носит суффикс в обеих (`InitByMatrix3D`, страница `ksplacement_initbymatrix3d.html`, маршрут
подтверждён). Расхождение относится к типу, о котором ответ API говорит прямо (массив 16 элементов,
4x4), а не к возвращаемому значению: справка печатает `VARIANT`, интероп - `Boolean` с выходным
параметром, и это обычное расхождение документации API5 с библиотекой типов.

**Почему не взят `IPlacement3D.GetMatrix3D`.** В API7 есть одноимённый документированный член
(`iplacement3d_getmatrix3d.html`, «Получить матрицу системы координат в виде массива. SAFEARRAY
double (VT_ARRAY | VT_R8)»), но это ДРУГОЙ интерфейс другой объектной модели: документированного
перехода от API5 `ksPlacement`, который возвращает `ksPart.GetPlacement()`, к `IPlacement3D` нет, а
подбирать недокументированное приведение (`QueryInterface`) граница документации запрещает. Замена
вызова переписала бы работающее чтение ради иного маршрута - поведение инструментов изменилось бы,
чего наряд не разрешает.

**Решение.** Прибор подтверждает маршрут поимённым перечнем (`NAMED_NAME_MISMATCH`, запись
`ksplacement`/`getmatrix3d`): страница `ksplacement_getmatrix.html` обязана ответить по проводу или
из зеркала И содержать имя `GetMatrix`; подтверждение называется способом `named_name_mismatch`,
рядом с ним стоит дословная цитата, по которой член признан тем же. Продукт не менялся: обе точки
чтения получили строку `DOC:` с именем страницы, поведение прежнее.

**Чем подтверждается.** Самопроверка прибора (запись подтверждает ровно свой маршрут, обратного
направления `ksPlacement.GetMatrix` у неё нет, запись без отвечающей страницы не подтверждает), аудит
по отчёту зачётного `--all` этого наряда: маршрут `ksPlacement.GetMatrix3D` - «Подтверждено»,
`how = named_name_mismatch`, страница `ksplacement_getmatrix.html`. Строка долга 38 закрыта.

## <a id="import-step-assembly-kind"></a>Тип документа при импорте STEP - тот, что создал КОМПАС, а не запрошенный (наряд `CLIENT_BUGS_AURENDER_A`, карточка 02, 28.11.2026)

**Что измерено заказчиком.** `kompas_import_step` с `desired_kind=part` для STEP, несущего сборку,
отвечал `created_document_kinds=["part"]`, `desired_kind_check.passed=true` и `component_count=35`, а
`kompas_get_context` того же id называл `kind=part`, `component_count=0` при ненулевом габарите. На
диске лежал `.a3d` с 35 компонентами, то есть сборка, названная деталью и подтверждённая как «совпало».

**Что измерено на стенде (v24, `ksDocument3D.Create(invisible, typeDoc)`).** Загрузчик кладёт
компоненты сборки в ЛЮБОЙ документ, который ему дали: в документе-детали они тоже появляются (тел=0,
компонентов=2 на собственном STEP стенда). Такой документ отвечает `IsDetail() = true`, его
`PartCollection(true)` бросает `NullReferenceException`, а после `SaveAs` и переоткрытия файл снова
читается как деталь. В документе-СБОРКЕ (`typeDoc=false`) тот же STEP даёт `IsDetail() = false`,
работающий `PartCollection` и два компонента.

**Что решено.** Тип выбирается тем, что ядро построило, а не тем, что попросил клиент. Маршрут
`LoadFromAdditionFormat` пробуется с ОБОИМИ типами документа (`ksdocument3d_create.html`: `typeDoc`
TRUE - деталь, FALSE - сборка), и попытка в документе-детали, где появились компоненты и нет
собственных тел, ОТБРАСЫВАЕТСЯ: документ закрывается и снимается с регистрации, а тот же STEP
загружается в документ-сборку. Решение «это структура сборки» - чистое правило
`ImportStepContract.IsAssemblyStructure(тел, компонентов)`; документ с собственными телами остаётся
деталью, даже если в нём есть вставленные компоненты. Тип в ответе по-прежнему берётся из
документированного чтения `ksDocument3D.IsDetail` уже ОСТАВЛЕННОГО документа: непрочитанный ответ не
подменяется запросом, он остаётся непроверенным (`KindVerified=false`) и назван в `trace`.
`desired_kind=part` на сборке даёт ПРОВАЛЕННУЮ проверку `desired_kind_matched` с `observed=assembly`
- не отказ, документ создан, открыт и назван.

**Класс изменения - MINOR (до 1.0).** Вход не менялся, поля ответа те же; изменились ЗНАЧЕНИЯ
`created_document_kinds` и `desired_kind_check` там, где STEP несёт сборку: клиент, полагавшийся на
ложное «part», теперь видит `assembly` и проваленную проверку.

**Чем подтверждается.** Строки `AUR.02.setup` и `AUR.02.import_assembly_kind` группы
`--aurender-bugs-only` на собственной геометрии стенда (две детали, сборка из них, STEP нативным
конвейером). На базовом коммите строка ПАДАЕТ (`kinds=['part']`, `passed=true`, `component_count=0`),
после правки ПРОХОДИТ (`kinds=['assembly']`, `passed=false`, компонентов 2). Модульные тесты
`ImportStepContractTests` - новое правило структуры и провал проверки на сборке.

## <a id="stale-document-id"></a>Документ, закрытый вне сеанса: названный отказ вместо `NullReferenceException` (наряд `CLIENT_BUGS_AURENDER_A`, карточка 08, 28.11.2026)

**Что измерено заказчиком.** `kompas_list_documents` (#3919), `kompas_list_sketches` и
`kompas_get_context` по старому `document_id` (#5127/#5132/#5154) отвечали `VERIFICATION_FAILED` с
`message="Object reference not set to an instance of an object."`, а `kompas_open_document` того же
пути, что уже открыт (#5153), - `OUTCOME_UNKNOWN` с тем же исключением.

**Что измерено на стенде.** Ссылка на ЗАКРЫТЫЙ документ отвечает `GetPart(-1) = null` (а `IsDetail()`
- `false`, `fileName` - пустая строка), поэтому всякое чтение через `PartNow()` разыменовывало null:
`list_documents` строил строки через `Context()` и падал на ПЕРВОЙ недоступной записи, а отказ
`open_document` приходил как «исход неизвестен», хотя открытие не начиналось.

**Что решено.** (1) `DocumentEntry.PartNow()` - единственная точка получения корневой детали - при
`null` отвечает `DOCUMENT_NOT_FOUND` с причиной `document_closed_outside_session` и политикой
`reacquire_context`: чтение и правка этого id невозможны, нужен новый `document_id`. (2)
`kompas_list_documents` читает записи ПО ОДНОЙ: недоступная запись попадает в список строкой с
нулевыми счётчиками и причиной в `unverified_aspects` (`document_unreadable`), остальные документы
перечисляются. (3) `TryFindDocumentByPath` больше не считает «уже открытым» документ, чья ссылка
мертва: тот же путь открывается заново, а не возвращается зомби. (4) Политика повтора у
`NullReferenceException` в чтении - `reacquire_context`, а не `same_operation_id`: повтор того же
вызова отвечает тем же null. (5) `DropDocument` снимает с регистрации КЭШИРОВАННУЮ деталь, а не
перечитывает её у уже закрытого документа: прежняя строка бросала отказ из `finally` и оставляла
запись в реестре после закрытия.

**Закрытие при потерянной связи не выдаётся за успех.** Пункт (5) убрал `NullReferenceException`,
который вылетал из `finally` уже ПОСЛЕ того, как КОМПАС не подтвердил закрытие; `close_document` при
потерянной связи отвечал `OUTCOME_UNKNOWN` СЛУЧАЙНО — исключение шло из `PartNow()`, а не из
закрытия, — и с исчезновением этого исключения тот же вызов стал отвечать `succeeded`, хотя закрытия
никто не наблюдал. Теперь неудача маршрута закрытия (`IKompasDocument.Close` вернул false, закрытие
бросило, ручки закрытия нет) — названный `OUTCOME_UNKNOWN` с `partial_effects=true` и причиной в
`details.reason`; запись остаётся в реестре, потому что исход неизвестен и выдумывать его нельзя.
Подтверждённое закрытие прежнее, в том числе через более слабый маршрут API5 (он назван в `note`).
Строка `DC.05` группы `--disconnect-only` держит это поведение.

**Чем подтверждается.** Строки `AUR.08.list_and_stale_read` и `AUR.08.open_other_spelling` группы
`--aurender-bugs-only`: список после закрытия отвечает списком без закрытой записи, чтение по
закрытому id - `DOCUMENT_NOT_FOUND`, а тот же файл, поданный коротким именем 8.3 (другая строка пути
для того же файла), открывается названным исходом. Живое измерение мёртвого дескриптора сделано
отдельной пробой на v24 (`scratch/probe-step`, режим `zombie`): открытый документ закрыт, после чего
`IsDetail()` отвечает `false`, `fileName` - пустая строка, `GetPart(-1)` - `null`, `PartCollection` -
`NullReferenceException`; на этом измерении и стоит отказ `PartNow()`. Чего проба НЕ доказала:
документ, закрытый ВНЕ сеанса (человеком в окне КОМПАС или другим клиентом), прибор приёмки создать не
может - закрыть документ здесь можно только вызовами продукта, - поэтому конец-в-конец постановка
заказчика (#3919, #5153) воспроизведена не была; закрыты все ветки, где `null` возможен по коду, и
названо, чем именно.

## <a id="aux-visibility"></a>Вспомогательная геометрия на снимке: общий флаг читается ДО и возвращается ПОСЛЕ (наряд VISIBILITY_CARDS_12_14, карточка 12, 03.12.2026)

**Что измерено заказчиком.** При включённой в КОМПАС видимости вспомогательной геометрии
kompas_export_image кладёт в растр плоскости и оси, в том числе ВНЕ габарита модели, и кадр меняется:
клиент получает снимок не того, что просил.

**Маршрут и его границы.** Справка v24 и v25 объявляет у ksDocument3D свойство
hideAllAuxiliaryGeom типа BOOL с ОБОИМИ доступами («Получить свойство», «Установить свойство»,
ksdocument3d_hideallauxiliarygeom.html); API7 называет тот же флаг у IKompasDocument3D
(ikompasdocument3d_hideallauxiliarygeom.html). Взят маршрут API5: снимок снимается тем же указателем
документа, и второй маршрут к одному флагу не добавляется. Справка ksdocument3d_hideincomponentsmode.html
прямо говорит, что при включённом hideInComponentsMode тот же флаг управляет скрытием «во вставках»
сборки, а не в самом документе, поэтому режим ЧИТАЕТСЯ и публикуется как auxiliary_scope
(document / insertions / null — не прочитан).

**Что решено.** (1) hide_auxiliary — необязательный параметр, по умолчанию false; поведение без него
не меняется ни на байт. (2) Прежнее значение ЧИТАЕТСЯ до записи; если чтение отказало — вызов
отказывает CAPABILITY_UNAVAILABLE, а не скрывает «наугад»: восстановить догадку нельзя, и молчаливое
false оставило бы документ другим. (3) Запись подтверждается ОБРАТНЫМ ЧТЕНИЕМ, а не возвратом
сеттера; не подтвердилось — VERIFICATION_FAILED, снимок не снимается, флаг возвращается. (4)
Возврат стоит в finally и гейтится признаком ПОПЫТКИ, а не подтверждения: чтение могло не
подтвердить запись, но флаг при этом уже сдвинут — именно тогда возврат и нужен. (5) Чертеж
отвергается INVALID_ARGUMENT ДО COM: флаг объявлен у ksDocument3D, у ksDocument2D такого члена
нет.

**Чего это НЕ доказывает.** Восстанавливается ОБЩИЙ флаг документа. Пообъектное состояние отдельных
плоскостей и осей этим маршрутом не читается, поэтому «документ выглядит точно как до снимка» НЕ
заявляется для документа, где часть объектов была скрыта по отдельности; аспект
auxiliary_object_state_not_captured уходит в unverified_aspects. Признак «документ изменён»
читается у ядра (IKompasDocument.Changed) до и после и публикуется парой
document_changed_before/after; если скрытие его ПОДНИМАЕТ, ответ это называет, а не молчит. Единица
«время» и «сохраняется ли флаг в файле» не измерялись.

**Чем подтверждается.** Строки IMG.30.create и IMG.30.read группы --image-only: пластина, рядом
с ней вспомогательная плоскость со смещением 200 мм (вне габарита), три снимка ОДНОГО вида — без флага,
с флагом, снова без флага. Строка требует, чтобы первый и второй РАЗЛИЧАЛИСЬ (иначе скрывать было
нечего и строка не доказывает ничего) и чтобы третий совпал с первым побайтово: это и есть измеренное
«флаг вернулся», а не пересказ ответа. Ревизия модели за три снимка не растёт — проверяется отдельно.

**Отказ называет то же состояние, что успех (наряд DEBT_IMAGE_REFUSAL_STATE_0_18, 05.12.2026).**
Находка R1.hide_auxiliary_refusal клиентской приёмки 0.17.0: `details` успешного ответа несут
`auxiliary_restored` и причину предела пообъектного состояния, а отказ, брошенный ПОСЛЕ скрытия
(измерено на `VIEW_UNAVAILABLE`), не нёс ни того, ни другого — сборка `details` стояла в точке отказа,
до `finally`, — и приходил с `partial_effects=false` при флаге, который в этот момент ещё скрыт.
Решение: весь участок после скрытия обёрнут ОДНИМ `catch`, стоящим ВОКРУГ `finally`; поэтому значения
читаются УЖЕ ПОСЛЕ возврата флага, а не в точке отказа. Отказ публикует те же имена и тот же смысл:
`auxiliary_restored`, `auxiliary_hidden_before/during`, `auxiliary_scope`, `auxiliary_note`,
`document_changed_before/after` и `auxiliary_restore_cause` — имя-причину
(`auxiliary_geometry_not_restored`), если возврат не удался или не подтверждён; отдельно
`auxiliary_state_limit` называет предел пообъектного состояния тем же именем, что `unverified_aspects`
успеха. Возврат, который не удался или не проверен, делает `partial_effects=true`; «без последствий»
заявляется только при доказанном возврате. Отказ ДО скрытия полей не несёт: документ не тронут, и
`auxiliary_state_read=false` уже говорит, чего не хватило. Состояние скрытия теперь создаётся ДО
сеттера: сеттер, бросивший исключение, мог уже сдвинуть флаг, и потерянное состояние оставляло `finally`
без того, что надо вернуть. Форма `details` — чистая `Domain.Imaging.AuxiliaryOutcome`, поэтому
значения и имена проверяются модульными тестами; живая проверка — строка IMG.33.

## <a id="object-visibility"></a>Видимость экземпляра и тела по адресу: наблюдение вместо возврата сеттера (наряд VISIBILITY_CARDS_12_14, карточка 14, 03.12.2026)

**Что измерено заказчиком.** Адресного чтения и изменения видимости экземпляра сборки или тела детали
нет; чтобы снять «вид без панели», клиент удалял экземпляр в несохраняемой копии документа.

**Маршрут.** IModelObject.Hidden (imodelobject_hidden.html: «TRUE - объект скрыт, FALSE - объект
показан») объявлен читаемым и записываемым, и imodelobject_update.html требует Update после
изменения свойств. У тела тот же признак объявлен отдельно (ibody7_hidden.html), у экземпляра он
доступен через IPart7 (наследует IModelObject). Экземпляр пишется и читается ОДНИМ маршрутом API7
(IPart7.Hidden + Update), в том числе ВЛОЖЕННЫЙ: адрес API5 ему не нужен. Тело переносится в API7
тем же мостом, которым уже пользуется булева операция, и пишется через IBody7. Чтение тела отдаёт
kompas_list_bodies (поле hidden), чтение экземпляра — существующий
kompas_get_component_properties (ksPart.hidden, kspart_hidden.html); новых читающих
инструментов не добавлено.

**Что решено.** (1) Один новый инструмент kompas_set_visibility с РОВНО ОДНИМ адресом
(component_ref XOR body_ref); ни одного или оба — INVALID_ARGUMENT до COM. (2) Ответ — НАБЛЮДЕНИЕ:
hidden_before, hidden_after (Hidden, прочитанный ПОСЛЕ записи), observed_state
(hidden|visible|not_read); запись, не подтверждённая обратным чтением, — VERIFICATION_FAILED, а не
успех. Update()=FALSE не отказ сам по себе (он означает «принято»), но называется в 
otes, потому
что доказательство — перечитывание. (3) Состояние ДО записи обязательно: оно отличает «запись
изменила» от «флаг уже был такой», и ревизия растёт ТОЛЬКО при измеренном изменении. (4) Признак
«документ изменён» ядра (IKompasDocument.Changed) публикуется парой до/после. (5) Скрытие — только
отображение: ничего не удаляется и не исключается из расчёта, но объём и масса этим вызовом не
перечитываются, и это названо в unverified_aspects, а не выдано за проверенное.

**Чем подтверждается.** IMG.31.read (--image-only): тело скрывается по body_ref из
kompas_list_bodies, поле hidden после записи TRUE, показать — FALSE, а объём тела до и после
скрытия совпадает (скрытие не удаление). ASM.09.read (--assembly-only): экземпляр скрывается и
показывается по component_ref, и наблюдение записи СОВПАДАЕТ с независимым чтением
kompas_get_component_properties (два маршрута к одному флагу), состав BOM и число тел не меняются.
IMG.32.negative_tests и ASM.09.negative_tests: неизвестная ссылка — STALE_REFERENCE, пустой адрес
и адрес другого вида — INVALID_ARGUMENT, модель не меняется.

**Почему «объём/масса сборки не изменились» доказывается составом.** На уровне документа продукт массу
сборки не читает (kompas_measure берёт ссылку на тело или грань, а не документ), поэтому для
экземпляра строка утверждает неизменность СОСТАВА (BOM и число тел компонента), а не массы. Для тела
объём читается и сравнивается — там измерение прямое. Разница названа, чтобы «не удаление» не
выдавалось за измеренную массу.

## <a id="model-color"></a>Цвет и оптика модели: один маршрут IColorParam7 на три адреса (наряд MODEL_COLOR_0_18, просьба заказчика 04.12.2026)

**Что просил заказчик.** В свойствах модели КОМПАС можно выбрать «Способ задания: Вручную» и менять
цвет, прозрачность и оптику (Прозрачность, Общий цвет, Диффузия, Зеркальность, Блеск, Излучение), а MCP
этого не позволял: в src/ не было ни IColorParam7, ни иного маршрута к цвету модели.

**Маршрут и его граница.** IColorParam7 объявлен дополнительным интерфейсом для IModelObject,
IBody7, IEmbodiment и получается через IUnknown::QueryInterface
(icolorparam7.html примечание 1; imodelobject.html п.6; ibody7.html п.3) — страницы сняты по
проводу в 
eference/kompas-sdk-v24/docs-wire-20261205-color/; в v25 те же страницы лежат в зеркале и
ТЕКСТ совпадает дословно (сверено, различается только оглавление страницы usecolor). Члены: Color
(long), UseColor (перечисление UseColor), Ambient, Diffuse, Specularity, Shininess,
Transparency, Emission (double, «от 0 до 1» на странице каждого) и парные GetAdvancedColor/
SetAdvancedColor; последние два не взяты — парный вызов читает и пишет СЕМЬ значений сразу, а
инструмент пишет только переданные поля, что парная форма выразить не может.

**Три адреса — один интерфейс.** Модель целиком — это IKompasDocument3D.TopPart
(«TopPart - Верхний компонент (сам документ)»), IPart7 которого приводится к IModelObject
(imodelobject.html п.3), а тот — к IColorParam7. Экземпляр сборки адресуется тем же IPart7, что
уже держит component_ref (вложенный тоже: это вид той же вставки в API7, номер в
ksDocument3D.PartCollection не нужен). Тело — IBody7 того тела, которое продукт уже находит по
IUnknown среди элементов BodyCollection, и его дополнительный интерфейс IColorParam7. Грань и
исполнение справка тоже называет объектами оптики, но адреса грани и исполнения у продукта нет —
LIMIT, а не «не проверено».

**Что измерено (проба scripts/probe-model-color.py, v24).** (1) Чтение и запись работают на всех трёх
адресах: записанные цвет и шесть оптических свойств читаются обратно тем же значением (шум double
1e-16). (2) Ядро хранит оптику ШАГОМ 0.01: записанное 0.375 читается как 0.37 — отсюда допуск
сравнения 0.005 (полшага), а расхождение меньше шага названо в 
otes, а не выдано за ошибку записи.
(3) UseColor — НЕ поле записи: у верхнего компонента он читается unknown (-1) до записи, после
записи и после переоткрытия, у тела и у экземпляра становится own сам, как только записан собственный
цвет, а после save → reopen тело снова читает owner. Значение выводится из состояния объекта, поэтому
публикуется как наблюдение, и чтение, которого нет в таблице справки для этого вида (тело читает
owner), названо в 
otes. (4) Цвет ПИШЕТСЯ В ДОКУМЕНТ: после save → close → open все значения
(включая 0.37) совпадают на модели, на теле и на экземпляре. (5) IModelObject::Update вызывается у
модели и экземпляра (imodelobject_update.html: «метод Update необходимо вызвать для объекта, свойства
которого были изменены … чтобы эти изменения вступили в силу»); у тела такого предписания для цвета нет
(ibody7_update.html перечисляет имя, обозначение и ММХ), и это названо в unverified_aspects.

**Что решено.** (1) Две операции реестра: kompas_get_color и kompas_set_color; они не публикуются
прямыми инструментами, поэтому потолок 	ools/list не меняется. (2) Адрес — НЕ БОЛЕЕ ОДНОГО:
component_ref XOR body_ref; оба — INVALID_ARGUMENT до реестра ссылок, ни одного — сама модель.
(3) Пишутся только переданные поля; пустой набор — INVALID_ARGUMENT до COM. (4) Оптика вне 0…1
отвергается и схемой, и адаптером, с именем поля. (5) Ответ — НАБЛЮДЕНИЕ: before/after,
written_fields, changed_fields; расхождение сверх допуска — VERIFICATION_FAILED с обоими
значениями и partial_effects=true. (6) Ревизия поднимается, когда значение действительно сдвинулось, и
это делается ДО отказа после частичной записи: иначе отказ оставлял бы живые ссылки на изменённую
модель. (7) Цвет — свойство отображения: объём и масса не перечитываются, и это в unverified_aspects.

**Формат Color не документирован.** icolorparam7_color.html называет только «Тип данных: long» —
ни RGB, ни BGR, ни COLORREF. Поэтому значение передаётся и возвращается как число ядра и как цвет не
истолковывается; разбор «#RRGGBB» в продукт не входит (по AGENTS.md такой формат без решения
заказчика не включается, а измеренный порядок байтов жил бы только в этом разделе).

**Чем подтверждается.** Группа IMG (--image-only): цвет задаётся МОДЕЛИ и телу, чтение совпадает,
use_color назван; прозрачность и оптика — в пределах измеренного шага; save → close → open даёт те же
значения; неверный адрес и значение вне 0…1 — названные коды. Группа ASM (--assembly-only):
экземпляр сборки — тот же маршрут через component_ref.


## <a id="document-state-refusal"></a>Код вида документа не публикуется, когда COM-объект документа не отвечает (наряд SELFBUILD_DEFECTS_0_19, 09.12.2026)

**Что наблюдалось.** Прогон `scratch/mcp-smoke/runs/20261209-141933-all-47949f75`, вызовы seq 15819-15821
(v25, видимый экземпляр): `kompas_save_document` ответил `OUTCOME_UNKNOWN`, соседние `kompas_get_context` -
`APPLICATION_DISCONNECTED`, а `kompas_create_drawing_views` ответил `WRONG_DOCUMENT_KIND` («это не чертёж либо
коллекция недоступна в этой сборке»). Экземпляр был мёртв, и клиенту назвали неверную причину: он пошёл бы
чинить тип документа, а не связь.

**Почему это стало возможным.** Код вида документа рождался не из исключения COM, а из ПУСТОГО результата
документированного приведения: `Api7Views.Of` спрашивает `IKompasDocument2D`, на трупе приведение
интерфейса не удаётся без исключения, и вызывающий честно сообщал «коллекции нет». Локальная правка одного
инструмента оставила бы остальные: тот же класс кода (`WRONG_DOCUMENT_KIND`, `DOCUMENT_NOT_FOUND`) сводят к
свойствам документа ещё два десятка мест.

**Правило - общее, в одном месте.** `ComHResult.IsDocumentStateRefusal` называет два кода, которые
утверждают СВОЙСТВО ДОКУМЕНТА. `CommandDispatcher` заменяет такой отказ, когда защёлка сеанса
(`ComDisconnectLatch`) уже видела потерю связи В ЭТОЙ команде, и только после ПОДТВЕРЖДЕНИЯ потери на СВОЁМ
объекте (`ProbeApplication`): на живом экземпляре отказ остаётся своим. Замена: чтение - `APPLICATION_DISCONNECTED`
с `reacquire_context`, мутация - `OUTCOME_UNKNOWN` с `after_reconciliation` и пометкой `NeedsReconciliation`,
как у любого неизвестного исхода мутации. Исходный код и его сообщение уходят в `details` (`refused_code`,
`refused_message`), поэтому после разбора видно и утверждение, и причину, по которой оно не могло стоять.

**Чего правило не делает.** Оно не переклассифицирует отказы, которые ничего о документе не утверждают
(`GEOMETRY_FAILED`, `STALE_REFERENCE`, `VERIFICATION_FAILED`): на мёртвом объекте они и так не звучат как факт о
модели, а расширение множества переписало бы отказы других инструментов. Оно не трогает мутации, которые
отказали ДО обращения к COM (валидация аргументов идёт на Хосте).

**Чем подтверждается.** Модульный тест `DocumentStateRefusalTests` (какие коды попадают в множество, а какие
нет) и тест защёлки `ComDisconnectClassificationTests`. Живой отказ воспроизводится только убийством
экземпляра посреди команды, поэтому строки приёмки у правила нет - названное ограничение, а не забытая
проверка.
﻿
## <a id="topology-filter"></a>Узкое чтение топологии: фильтры и краткий режим (наряд `SELFBUILD_USABILITY_0_19`, 10.12.2026)

**Что было.** `kompas_read_topology` всегда отдавал ВСЕ грани и рёбра тела с числами по каждому. В
профиле сквозной сборки корпуса 13 чтений дали 418 614 символов - 77 % всего объёма ответов, - а нужны
были единицы рёбер: стыки цилиндров прилива и фаски бобышки. Клиент отбирал их сам, по вершинам и
радиусам, то есть платил за весь список, чтобы воспользоваться его малой частью.

**Что сделано.** Пять независимых сужений и краткий режим; каждое поле принимается только тем видом
элемента, к которому относится:

- `curve_types` (рёбра: `line`/`arc`/`circle`/`other`) и `surface_types` (грани:
  `plane`/`cylinder`/`cone`/`sphere`/`torus`/`other`) - отбор по виду;
- `region_mm` (`min_mm`/`max_mm`, та же форма, что `$defs/bbox`) - ребро остаётся, когда ОБА его конца
  лежат в ящике; ребро без читаемых концов «в область не доказано» и не показывается;
- `radius_range_mm` - радиус круглого или дугового ребра и цилиндрической грани в `[мин, макс]`; элемент
  с непрочитанным радиусом не проходит (его радиус не доказан);
- `limit` - предел СТРОК каждого вида отдельно;
- `detail=brief` - строка несёт только адрес и вид элемента; числа не читаются вовсе.

**Ответ говорит, что осталось за фильтром.** `matched_face_count`/`matched_edge_count` - сколько
элементов прошло фильтр ДО предела строк; `truncated` - урезал ли предел; `detail` - каким режимом
читали; `notes` - сколько рёбер вне области, без читаемых концов и без прочитанного радиуса, и полный
текст урезания (`row_limit`). Без этих чисел «такого ребра нет» и «оно вне области» читались бы
одинаково, и клиент строил бы признак по неполному набору.

**Почему `region_mm` только для рёбер.** У грани не измерены ни точка, ни собственный габарит: `GetArea`
и нормаль есть, положения нет. Проверять «грань в области» по центру цилиндра значило бы выдумать
маршрут, которого нет в справке; поэтому сочетание `region_mm` с `include=both/faces` отвергается
`INVALID_ARGUMENT` с причиной, а не игнорируется.

**Почему НЕ сделаны ссылки на грани как фильтр рёбер.** Наряд называл их кандидатом; замер журнала
корпуса показал, что клиент отбирает рёбра по ГЕОМЕТРИИ (вершины, радиус, вид), а не по принадлежности
грани, и что для отбора по граням ему пришлось бы сначала прочитать грани - лишний вызов на каждое
сужение. Фильтр по `face_refs` не заведён; если клиентская приёмка его попросит, это добавление поля,
а не переделка.

**Почему `brief` - это «адрес и вид», а не «все числа, кроме длины».** Состав строки измерен по
журналу: вершины 42 %, адрес 20 %, длина 12 %, центр 11 %, вид 8 %, радиус 7 %. Вершины, радиус и центр
и есть ТО, ЧЕМ клиент выбирает ребро или грань, поэтому «убрать лишние числа» экономит 12 %, а
«оставить адрес и вид» - 60 % строки: 75 символов против 190 на ребро (ответ на 14 рёбрах: 2 311 против
2 841 символа). Краткий режим годится для вопроса «какие элементы есть», полный - для выбора по
геометрии.

**Побочное следствие: `null` в строке больше не публикуется.** Поля строки, которых нет у вида
(`radius_mm`, `center_mm`, `normal_at_center`, `height_mm`, `axis_mm`, `normal_ambiguous`, `length_mm`,
`area_mm2`), теперь ОПУСКАЮТСЯ, а не пишутся как `null` (`JsonIgnore(WhenWritingNull)`): у полной строки
это те же 60 % объёма, что у краткой, потому что у большинства рёбер половина полей была `null`. Смысл
«не прочитано/неприменимо» остался прежним - отсутствие поля читается как `null`, - и это названо в
описании инструмента. Заодно исчез `NaN` в `area_mm2`/`length_mm`: `NaN` не JSON, и строка с ним не
сериализовалась бы вовсе.

**Версия.** MINOR: только новые необязательные поля входа и новые имена в открытой нагрузке ответа;
`required` не менялся, `contract-diff.py` - 0 ломок, `tools/list` не вырос (операции в нём нет -
`read_topology` вызывается через `kompas_run`).

**Чем подтверждено.** Модульные `TopologyFilterTests` (8 проверок: отбор по виду, область, радиус,
предел, краткий режим, отказ чужого поля); строки `TN.03`…`TN.07` приёмки; проба на живом КОМПАСе
(плита 60×40×10 с отверстием Ø16: 14 рёбер, круговых 2; `curve_types`+`radius_range_mm` оставили 2,
область z≈10 - 5, предел 2 из 14 назвал урезание, `detail=brief` - 14 строк без геометрии).

**Дополнение 12.12.2026 (наряд `DEBT_BRIEF_ACCOUNTING_0_20`): счёт состава складывается.** Правило
«every filter that DROPS an element says so, with a number» выполнялось не для всех причин:
цилиндрическая грань, у которой радиус ПРОЧИТАН и лежал вне `radius_range_mm`, не попадала ни в
`matched_*`, ни в `notes` (измерено приёмкой 0.19.0: тело 8 граней и 16 рёбер, `matched` 3, в
`notes` 20, сумма 23). Теперь `notes` называют числом КАЖДУЮ причину выброса отдельно - вид
поверхности, вид кривой, область, «радиус не прочитан и потому не проверен», «радиус прочитан и вне
диапазона», «вид поверхности грани не прочитан», - и по каждому запрошенному виду выполняется:
`matched_*` плюс все эти числа равны прочитанному составу вида (`face_count` у граней,
`unique_edge_count` у рёбер). Число пишется рядом со словом вида («граней N», «рёбер N»), чтобы его
можно было сложить из текста; причина у элемента одна - его считает первая проверка, которая его
выбросила. `row_limit` выбросом не является: он называет, сколько строк отдано из `matched`. Счёт
живёт в чистой `TopologyNotes`/`TopologyReadCounts` (`src/KompasMcp.Domain/Geometry`), поэтому
складывается в модульном тесте без КОМПАСа.

**Ожидание строки клиентской приёмки `R1.topology_brief`** (её техлид переносит в задание
`RELEASE_0_20_0`): «сумма `matched` и чисел из `notes` равна составу, а `notes` называют, что
именно посчитано».

## <a id="semantic-selection"></a>Ссылки по смыслу: одно тело, документ из ссылки, ребро в резолвере (наряд `SEMREF_0_20`, 13.12.2026)

**Что было.** Журнал benchmark (21 прогон, `roadmap.md#checkpoint-semantic`) показал: из 25 чтений
топологии 15 передали `body_ref`, а 10 - ни одного, и все 12 отказов чтения были `INVALID_ARGUMENT`
ровно двух причин - «задан ни один» адрес (10) и «`body_ref` без `document_id`» (2). Ни одно чтение не
воспользовалось сужениями. Резолвер вызывался 2 раза и умел только предикат грани.

**Что сделано (решение - `roadmap.md#checkpoint-semantic`, пункты 1-5 «Принятой формы»).**

1. `kompas_read_topology`: `body_ref` и `component_ref` по-прежнему взаимоисключающие, но оба могут
   отсутствовать. Тогда читаются тела документа по ПРАВИЛУ ОДНОГО ТЕЛА: ровно одно - оно и берётся
   (`body_source: "only_body"` в ответе); ни одного - `NO_BODY`; больше одного - `AMBIGUOUS_BODY` с
   `candidates`, теми же строками, что даёт `kompas_list_bodies`. Список берётся ТЕМ ЖЕ маршрутом
   (`ListBodies`), поэтому принятое тело и кандидаты отказа не могут разойтись.
2. `document_id` стал необязательным, когда дана ссылка на тело: документ - тот, на который она
   указывает. Названный `document_id`, расходящийся со ссылкой, отвергается реестром ссылок
   (`STALE_REFERENCE`), как и раньше; без ссылки `document_id` обязателен, и его отсутствие названо.
3. `kompas_resolve_selection`: поле `element` (`face` | `edge`, умолчание `face`). Предикат грани не
   изменился; для ребра берётся СЛОВАРЬ ЧТЕНИЯ (`curve_types`, `radius_range_mm`, `region_mm`) -
   `TopologyFilter.From` того же чтения, второго словаря нет. `body_ref` необязателен по правилу одного
   тела; добавлено необязательное `document_id` - без него правило одного тела не сработало бы.
4. Ответ: успех - РОВНО ОДНА ссылка (форма прежняя: список из одной строки `ReferenceDto`, чтобы
   существующие клиенты и мутирующие потребители не сломались); несколько - `AMBIGUOUS_SELECTION` с
   `candidates` (строки чтения: площадь, радиус, вершины); ни одного - `NO_MATCH` с `present`: сколько
   граней и рёбер прочитано, сколько по каждому виду, наблюдённые диапазоны площади и радиуса, счёт
   выбросов по причинам и `notes` чтения дословно. Ранжирования и полей `pick`/`order` нет.
5. Поле вне словаря ВЫБРАННОГО `element` отвергается `INVALID_ARGUMENT` с `foreign_fields` и
   `allowed_fields`: схема объявляет ОБА словаря, и только выбранный элемент знает, какая половина
   применима. Проверка стоит до КОМПАС и на обоих путях вызова (`--semref-only` и `kompas_run`).

**Почему ответ резолвера остался списком.** Смена типа нагрузки ответа - ломающее изменение
(`src/KompasMcp.Host/ToolInvoker.cs`: «the four read tools whose payload is a bare JSON array …
cannot carry a block without changing the payload type»), а наряд ждёт 0 ломок. Поэтому `resolved` -
это одна строка списка (её `id` и `semantic_hint` называют вид и радиус/площадь), а строки чтения
ездят только в отказах, где они и нужны. Блок `verification` у резолвера по той же причине не
публикуется.

**`require_unique=false` оставлен и значит то, что написан.** Поле было в контракте до наряда, и его
`false` - явное разрешение клиента на несколько совпадений: тогда возвращается список до `limit` (не
первый элемент!), а `AMBIGUOUS_SELECTION` - поведение по умолчанию (`true`), то есть правило «неоднозначно -
отказ с `candidates`» действует для того, кто требует ОДИН элемент. Молча менять смысл поля на «всегда
один» значило бы отказать существующему клиенту без документации; список из ссылок выбор не подменяет -
каждая ссылка несёт свою подсказку, а числа клиент берёт чтением.

**Почему `present` публикует наблюдённые диапазоны.** «Ничего не подошло» - утверждение о МОДЕЛИ, и
клиенту нужно знать, что там есть. Чтение для этого идёт БЕЗ фильтра (`detail=full`), а словарь
применяется к готовым строкам его же предикатами (`KeepsCurveType`/`KeepsRegion`/`KeepsRadius`) в
порядке чтения: вид, область, радиус. Каждый элемент считается под ПЕРВОЙ проверкой, которая его
выбросила, поэтому `matched` плюс все выбросы равны прочитанному составу - это проверено модульным
тестом на тех же числах.

**Почему предикат грани видит нормаль и на цилиндре.** Строка чтения публикует нормаль только у
плоской грани (у цилиндра она не одна), а предикат резолвера исторически читал нормаль в середине
параметрической области у ЛЮБОЙ грани. Чтобы выбор по нормали не изменился молча, резолвер берёт
нормаль строки, а где её нет - читает её тем же маршрутом.

**Версия.** MINOR: новые необязательные поля входа (`element`, `document_id` у резолвера, необязательный
`document_id` у чтения) и два новых кода отказа (`AMBIGUOUS_BODY`, `NO_MATCH`; `NO_BODY` был);
`contract-diff.py` - 0 ломок, число инструментов не изменилось.

**Чем подтверждено.** Модульные `SemanticSelectionTests` (11 проверок: правило 0/1/2 тел, документ из
ссылки, разбор `element` и словаря, состав `present`), строки `SEM.01`…`SEM.05` приёмки (`SEM.05` -
чтение без адреса на сборке с компонентом: у сборки своих тел нет, список тел пуст, правило одного
тела отвечает `NO_BODY` и не выдаёт тело компонента за тело сборки; группа `--semref-only` входит в
`--all`) и полный прогон `--all` на Release-сборке закоммиченного дерева; его
единственный FAIL был старым требованием прибора (`ASM.13`: чтение топологии без адреса обязано быть
`INVALID_ARGUMENT`), снятым вместе с этим контрактом, - разбор и перепрогон группы `pattern_path` в отчёте
наряда `SEMREF_0_20`.

### <a id="selection-refusal-details"></a>Отказ резолвера до COM: поля словаря и `allowed` перечисления (наряд `SELECTION_REFUSAL_FIELDS_0_21`, 14.12.2026)

**Измерено.** При допустимом `element` поле вне его словаря отвергает Хост до COM
(`ToolInvoker.ArgumentViolations`): прямой вызов и `kompas_run` получают отказ на одном валидаторе. Поле
`element=vertex` отвергает проверка `enum` той же схемы. До наряда `details` нёс только `violations[]`.

**Правило.** Отказ Хоста по полю вне словаря резолвера публикует `element`, `foreign_fields` и
`allowed_fields` рядом с `violations[]`; значения те же, что у адаптера (`SemanticSelection.AllowedFields`),
и текст сохраняет перечень. Отказ `enum` в `violations[]` несёт необязательный `allowed` со значениями
перечисления из схемы; это общее правило валидатора для любого `enum`, а `allowed_fields` для неверного
`element` не выдумывается. `violations[]` остаётся на обоих путях.

## <a id="study-edition-process-name"></a>Имя процесса КОМПАС - из LocalServer32, а не литерал (наряд `STUDY_EDITION_ATTACH`, 16.12.2026)

**Что было.** Процесс сервера зашит литералом `"KOMPAS"` в трёх точках `Api5Session` (снимок до и
после `launch`, диагностика `attach`), в `CommandDispatcher` (`runningInstances`) и в
`DiagnosticPackage` (фильтр процессов). Учебная версия запускает `kStudy.exe`, поэтому снимок
процессов её не видел: измерено на `study` (`LocalServer32` - `...\KOMPAS-3D_v24_Study\Bin\kStudy.exe`),
`running_instances = 0` при `rot_kompas_entries = 1` в `kompas_capabilities`.

**Справка v24 редакций не различает.** `sdk-docs/automation.html` описывает Automation через
`IDispatch`, `sdk-docs/iapplication.html` (примечание 1) называет ProgID `KOMPAS.Application.7`;
отдельного маршрута подключения к Учебной версии нет. `sdk-docs/kskompasvariantenum.html`
перечисляет `ksKompasStudy` (`8192`, «КОМПАС-Study») только как вариант реализации. Подключение идёт
тем же документированным COM-маршрутом (`KOMPAS.Application.7` / ROT), меняется лишь имя файла
сервера, который узнаётся из `LocalServer32`.

**Что решено.** Один читатель регистрации `KompasServerRegistration`
(`src/KompasMcp.Domain/Applications/KompasServerRegistration.cs`) читает
`ProgID` -> `CLSID` -> `LocalServer32` и берёт имя файла без расширения. Все пять вызовов снимка
процессов идут через него. Нет записи - имя `KOMPAS` остаётся запасным, а `Source` называет и
причину, и сам факт запаса. `kompas_connect` в отказе, `kompas_capabilities` (среда Worker) и
`DiagnosticPackage` (`environment.json`, `processes.json`) публикуют `kompas_process_name` и
`kompas_process_name_source` (в пакете - `searched_process_name*`). Имя не зависит от регистра,
пробелов и подчёркиваний в пути установки. `KompasInteropResolver.ProgIdToClsid`/`LocalServerPath`
делегируют тому же читателю. Тесты - `KompasServerRegistrationTests` (обычная, Учебная, нет записи).