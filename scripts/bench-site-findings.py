"""Translate the recorded checks of a part or drawing into short engineering observations."""

import argparse
import math
import re


GEOMETRY = {
    "hausdorff": ("Форма поверхности", "Surface shape", "мм", "mm", 1),
    "bbox": ("Габариты", "Outer bounds", "мм", "mm", 1),
    "topology": ("Число твёрдых тел", "Solid bodies", "", "", 1),
    "symdiff": ("Объём несовпадающих частей", "Non-overlapping volume", "см³", "cm³", 0.001),
    "volume": ("Объём детали", "Part volume", "см³", "cm³", 0.001),
    "area": ("Площадь поверхности", "Surface area", "см²", "cm²", 0.01),
    "centroid": ("Центр масс", "Centre of mass", "мм", "mm", 1),
    "moments": ("Главные моменты инерции", "Principal moments of inertia", "%", "%", 100),
}

GROUPS = {
    "projections": ("Проекции", "Projections"),
    "dimensions": ("Размеры", "Dimensions"),
    "views_sections": ("Виды и разрезы", "Views and sections"),
    "technical_demand": ("Технические требования", "Drawing notes"),
    "layout": ("Оформление листа", "Sheet layout"),
    "scale": ("Масштаб видов", "View scale"),
    "title": ("Основная надпись", "Title block"),
}

CHECKS = {
    "views_from_model": ("Виды по модели", "Views linked to the part"),
    "projection_size": ("Габариты проекций", "Projection extents"),
    "base_view": ("Главный вид", "Base view"),
    "base_orientation": ("Ориентация главного вида", "Base view orientation"),
    "sections_present": ("Разрезы", "Sections"),
    "sections_position": ("Положение секущих плоскостей", "Cutting plane positions"),
    "technical_demand_lines": ("Пункты требований", "Notes"),
    "section_designations": ("Обозначения разрезов", "Section labels"),
    "sheet_format": ("Формат", "Sheet size"),
    "sheet_orientation": ("Ориентация листа", "Sheet orientation"),
    "title_name": ("Наименование", "Part name"),
    "title_material": ("Материал", "Material"),
    "views_base": ("Основные виды", "Base views"),
    "views_sections": ("Разрезы и сечения", "Sections"),
}


def _number(value):
    return type(value) in (float, int) and math.isfinite(value)


class _Report:
    def __init__(self, verify, lang):
        self.verify = verify
        self.ru = lang == "ru"
        self.items = {item["id"]: item for item in verify.get("items") or [] if item.get("id")}

    def t(self, ru, en):
        return ru if self.ru else en

    def num(self, value, places=2):
        text = f"{value:.{places}f}".rstrip("0").rstrip(".")
        return text.replace(".", ",") if self.ru else text

    def geometry(self):
        rows = {r.get("id"): r for r in self.verify.get("rows") or []}
        for key, (ru, en, unit_ru, unit_en, factor) in GEOMETRY.items():
            row = rows.get(key, {})
            status = row.get("status")
            title = self.t(ru, en)
            if status == "inconclusive":
                yield dict(kind="info", title=title, detail=self.t("Нет измерения", "No measurement"))
            if status not in ("passed", "failed"):
                continue
            detail = self.t("В пределах допуска", "Within tolerance") if status == "passed" else (
                self.t("За пределами допуска", "Outside tolerance"))
            delta, limit = row.get("deviation"), row.get("tolerance")
            if key == "topology":
                actual = (row.get("model") or {}).get("solids")
                target = (row.get("reference") or {}).get("solids")
                if _number(actual) and _number(target):
                    detail = self.t(f"В модели {actual}, в образце {target}",
                                    f"{actual} in the model, {target} in the reference")
            elif _number(delta) and _number(limit):
                unit = self.t(unit_ru, unit_en)
                delta, limit = delta * factor, limit * factor
                places = 2
                while places < 8 and (0 < limit < 10**-places or
                                      (delta > limit and round(delta, places) == round(limit, places))):
                    places += 1
                value = self.num(delta, places)
                if 0 < delta < 10**-places:
                    value = "< " + self.num(10**-places, places)
                label = self.t("Разница", "Difference")
                if key == "hausdorff":
                    label = self.t("Отклонение в измеренных точках до", "Largest sampled deviation")
                elif key == "bbox":
                    label = self.t("Смещение границ до", "Largest boundary offset")
                elif key == "moments":
                    label = self.t("Максимальное отклонение", "Maximum deviation")
                elif key == "symdiff":
                    label = self.t("Лишний и недостающий материал вместе", "Extra and missing material combined")
                elif key == "centroid":
                    label = self.t("Смещение", "Offset")
                detail = f"{label} {value} {unit}, {self.t('допуск', 'tolerance')} {self.num(limit, places)} {unit}"
            yield dict(kind="match" if status == "passed" else "difference", title=title, detail=detail)

    def dimensions(self):
        dims = self.verify.get("dimensions") or self.items.get("dimensions") or {}
        matched, expected = dims.get("matched"), dims.get("expected")
        if _number(matched) and _number(expected):
            yield self.t(f"Совпало {matched} из {expected}", f"{matched} of {expected} matched")
        for key, ru, en in (("missing", "Не найдено на листе", "Missing"), ("wrong", "Дополнительно", "Extra")):
            values = dims.get(key) or self.verify.get(key) or []
            numbers = [self.num(v, 4) + self.t(" мм", " mm") for v in values if _number(v)]
            if numbers:
                yield self.t(ru, en) + " " + ", ".join(numbers)

    def scale(self, row):
        def ratio(scale):
            if scale < 1 and math.isclose(1 / scale, round(1 / scale)):
                return "1:%d" % round(1 / scale)
            return self.num(scale, 4) + ":1"

        wanted = row.get("expected")
        if not _number(wanted) or wanted <= 0:
            return self.t("Масштаб", "Scale")
        if row.get("passed"):
            return self.t("Масштаб ", "Scale ") + ratio(wanted)
        views = (self.verify.get("reading") or {}).get("views") or []
        different = []
        for view in views:
            value, number = view.get("scale"), view.get("number")
            if (view.get("view_type") != "vt_System" and _number(number) and _number(value)
                    and value > 0 and abs(value - wanted) > 1e-9):
                different.append(self.t(f"Вид {number} в масштабе ", f"View {number} at ") + ratio(value))
        if different:
            return ", ".join(different) + self.t(" вместо ", " instead of ") + ratio(wanted)
        return self.t("Требуется масштаб ", "Required scale ") + ratio(wanted)

    def check_detail(self, key, item):
        if key == "scale":
            return self.scale(item)
        if key not in CHECKS:
            return ""
        label = self.t(*CHECKS[key])
        read, expected = item.get("read"), item.get("expected")
        if key == "sheet_format" and re.fullmatch("a[0-9]", str(expected), re.I):
            return label + " " + expected.upper()
        if key == "sheet_orientation" and expected in ("landscape", "portrait"):
            return self.t("Альбомная ориентация", "Landscape") if expected == "landscape" else (
                self.t("Книжная ориентация", "Portrait"))
        if key == "base_view":
            return self.t("Есть главный вид", "Base view present") if item["passed"] else (
                self.t("Нет главного вида заданной детали", "No base view of the assigned part"))
        if _number(read):
            if not item["passed"] and _number(expected):
                return self.t(f"{label} {read} из {expected}", f"{label} {read} of {expected}")
            return f"{label} ({read})"
        # INVARIANT: the reader may append diagnostics after a count or return title block macros.
        # Only the numeric pair belongs on the public page, never the raw field or the judge's note.
        count = re.match(r"^(\d+) из (\d+)\b", str(read))
        if count:
            return label + " " + count[1] + self.t(" из ", " of ") + count[2]
        return label

    def notes(self, entries):
        matched = sum(item["passed"] for item in entries)
        yield self.t(f"Совпало {matched} из {len(entries)}", f"{matched} of {len(entries)} notes matched")
        for item in entries:
            if item["passed"]:
                continue
            number = item["id"].split("_")[-1]
            if not number.isdigit():
                continue
            text = self.t(f"Расхождение в пункте {number}", f"Note {number} differs")
            expected, read = str(item.get("expected") or ""), str(item.get("read") or "")
            if re.search(r"\d,\d", expected) and expected.replace(",", ".").lower() in read.lower():
                text = self.t(f"В пункте {number} десятичная точка вместо запятой",
                              f"Note {number} uses a decimal point instead of a comma")
            yield text

    def drawing(self):
        critical = self.verify.get("critical") or []
        for code, ru, en in (("no_model_view", "Нет видов по заданной детали", "No views of the assigned part"),
                             ("foreign_model", "Есть вид другой детали", "A view shows another part")):
            if code in critical:
                yield dict(kind="difference", title=self.t(*GROUPS["projections"]), detail=self.t(ru, en))
        criteria = {c["id"]: c for c in self.verify.get("criteria") or [] if c.get("id")}
        for key, names in GROUPS.items():
            criterion = criteria.get(key, {})
            if criteria and not criterion:
                continue
            if criteria:
                checks = [item for name, item in self.items.items()
                          if item.get("criterion") == key or name in (criterion.get("checks") or [])]
            else:
                checks = [item for name, item in self.items.items() if _legacy_group(name) == key]
            checks = [item for item in checks if isinstance(item.get("passed"), bool)]
            if not criterion and not checks:
                continue
            differences = [item for item in checks if not item["passed"]]
            points, weight = criterion.get("points"), criterion.get("weight")
            has_score = _number(points) and _number(weight)
            ok = criterion.get("passed", not differences and (not has_score or points == weight))
            if key == "dimensions":
                details = list(self.dimensions())
            elif key == "technical_demand" and not criteria:
                details = list(self.notes(checks))
            else:
                details = [self.check_detail(item["id"], item) for item in differences or checks]
                details = [text for text in details if text]
                if differences:
                    if all(item["id"] in ("title_material", "title_name") for item in differences):
                        if len(details) == 1:
                            details = [details[0] + self.t(" отличается от задания", " differs from the task")]
                        else:
                            details = [self.t("Наименование и материал отличаются от задания",
                                              "Part name and material differ from the task")]
                    elif any(item["id"] in ("sheet_format", "sheet_orientation") for item in differences):
                        details = [self.t("Требования к листу", "Required layout")] + details
            if not details:
                details = [self.t("Совпадает с заданием", "Matches the task") if ok else
                           self.t("Есть расхождения с заданием", "Differs from the task")]
            result = dict(kind="match" if ok else "difference", title=self.t(*names), detail=" · ".join(details))
            if has_score:
                result["score"] = f"{self.num(points)} / {self.num(weight)}"
            yield result


def _legacy_group(name):
    if name.startswith("technical_demand_"):
        return "technical_demand"
    if name in ("sheet_format", "sheet_orientation"):
        return "layout"
    if name in ("title_name", "title_material"):
        return "title"
    if name in ("views_base", "views_sections"):
        return "views_sections"
    return name


def findings(task, run, lang):
    """Public observations, ordered by usefulness when checking a result against the task."""
    verify = run.get("verify") or {}
    report = _Report(verify, lang)
    geometry = (task.get("verify") or {}).get("kind") == "geom"
    rows = list(report.geometry() if geometry else report.drawing())
    if rows:
        order = {"difference": 0, "info": 1, "match": 2}
        return sorted(rows, key=lambda row: order[row["kind"]])
    title = report.t("Модель", "Part") if geometry else report.t("Чертёж", "Drawing")
    detail = report.t("Нет данных для сравнения", "No comparison available")
    if verify.get("reason") in ("no_export", "file_missing") or "no_export" in (verify.get("critical") or []):
        detail = report.t("Нет файла для сравнения", "No file available for comparison")
    elif verify.get("reason") == "no_solid":
        detail = report.t("В модели не найдено твёрдое тело", "No solid body found")
    elif run.get("status") in ("limit", "timeout"):
        detail = report.t("Работа завершилась до оценки", "Work ended before evaluation")
    elif _number(verify.get("items_total")) and _number(verify.get("items_passed")):
        count, total = verify["items_passed"], verify["items_total"]
        detail = report.t(f"Совпало пунктов {count} из {total}", f"{count} of {total} checks matched")
    return [dict(kind="info", title=title, detail=detail)]


def self_test():
    part = {"verify": {"kind": "geom"}}
    sheet = {"verify": {"kind": "drawing"}}
    rows = [{"id": "bbox", "status": "passed", "deviation": 0.01, "tolerance": 1.1},
            {"id": "hausdorff", "status": "failed", "deviation": 2.5, "tolerance": 1.1},
            {"id": "symdiff", "status": "inconclusive", "note": "internal"}]
    data = findings(part, {"verify": {"rows": rows}}, "ru")
    assert [row["kind"] for row in data] == ["difference", "info", "match"]
    assert "2,5 мм" in data[0]["detail"] and "1,1 мм" in data[0]["detail"] and "internal" not in str(data)
    assert "2.5 mm" in findings(part, {"verify": {"rows": rows}}, "en")[0]["detail"]
    items = [{"id": "title_material", "passed": False, "read": "internal"},
             {"id": "scale", "passed": False, "expected": 1},
             {"id": "dimensions", "passed": False, "matched": 1, "expected": 2}]
    reading = {"views": [{"scale": 0.5, "number": 2}]}
    data = findings(sheet, {"verify": {"items": items, "reading": reading}}, "ru")
    assert "1 из 2" in data[0]["detail"] and "Вид 2 в масштабе 1:2" in data[1]["detail"]
    assert "Материал" in data[2]["detail"] and "internal" not in str(data)
    verify = {"criteria": [{"id": "dimensions", "weight": 30, "points": 0, "passed": False}],
              "dimensions": {"missing": [12.5], "wrong": [1.25]}}
    data = findings(sheet, {"verify": verify}, "en")
    assert data[0]["score"] == "0 / 30" and "12.5 mm" in data[0]["detail"] and "1.25 mm" in data[0]["detail"]
    assert findings(part, {"status": "timeout", "verify": None}, "en")[0]["kind"] == "info"
    print("bench-site-findings: OK")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--self-test", action="store_true", required=True)
    parser.parse_args()
    self_test()
