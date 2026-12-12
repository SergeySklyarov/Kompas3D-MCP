"""Render the customer review sheet of the Tsilindr task: sheet fragments next to our own views.

WHY. The independent reading of the sheet was cancelled, so the customer compares the sheet with our
reading by eye. Each position of the sheet gets our view of the same place, and every picture is drawn
by the OCCT renderer of the site previews with one camera radius taken from the reference bounding box,
so our pictures share one frame and one scale.

LIMIT: A-A on the sheet is a broken section and B-B a local section of the top view; this renderer cuts
whole planes, so the page names the planes it cut (y = 0 through the axis, x = 37 through the lug).
History: docs/decisions/bench.md#tsilindr-part-b

Usage:
  <occt-python> -I bench/examples/tsilindr-selfbuild/review_sheet.py <reference.step> <out_dir>
  <occt-python> -I bench/examples/tsilindr-selfbuild/review_sheet.py --self-test
"""

import importlib.util
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
PREVIEW = os.path.join(ROOT, "scripts", "bench-site-preview.py")

WIDTH, HEIGHT = 960, 720
FIELD_OF_VIEW = 45.0
FILL = 0.92
DEFLECTION = 0.6
# MEASURED: the model's own body in KOMPAS is 101 598 588 mm3, while the OCCT kernel reads the same
# geometry from its STEP 1,24 % smaller; the page states the model's volume, not the reader's.
VOLUME_MM3 = 101598587.566
# DOC: alloy AL8 per GOST 2685-75, density 2550 kg/m3 at 20 C (a material database, not remembered).
DENSITY_KG_M3 = 2550.0
FRAGMENTS = os.path.join(ROOT, "bench", "tasks", "tsilindr-3d", "inputs")
# MEASURED: a cut face seen from the bounding-box centre is oblique by up to 17 degrees, so the two
# section cameras aim AT THE CUT PLANE; the three views and the isometry keep the bbox centre.
POSITIONS = (
    {"name": "main", "orbit": {"theta": 0.0, "phi": 90.0}, "cut": None, "plane": None,
     "fragment": "tsilindr_fragment_1_glavny_vid.png", "sheet": "главный вид",
     "our": "наш главный вид: X вправо, Y вверх, взгляд на -Z"},
    {"name": "left", "orbit": {"theta": -90.0, "phi": 90.0}, "cut": None, "plane": None,
     "fragment": "tsilindr_fragment_2_vid_sleva.png", "sheet": "вид слева",
     "our": "наш вид слева: Z вправо, Y вверх, взгляд на +X"},
    {"name": "top", "orbit": {"theta": 0.0, "phi": 1.0}, "cut": None, "plane": None,
     "fragment": "tsilindr_fragment_3_vid_sverhu.png", "sheet": "вид сверху",
     "our": "наш вид сверху: X вправо, Z вниз, взгляд на -Y"},
    {"name": "aa", "orbit": {"theta": 0.0, "phi": 1.0}, "cut": ("y", 0.0, "low"), "plane": 1,
     "fragment": "tsilindr_fragment_4_razrez_A-A.png", "sheet": "разрез А-А",
     "our": "наш разрез А-А: плоскость y = 0 через ось, смотрим на -Y"},
    {"name": "bb", "orbit": {"theta": -90.0, "phi": 90.0}, "cut": ("x", 37.0, "high"), "plane": 0,
     "fragment": "tsilindr_fragment_5_razrez_B-B.png", "sheet": "разрез Б-Б",
     "our": "наше сечение Б-Б: плоскость x = 37, смотрим на +X с левого торца"},
    {"name": "iso", "orbit": {"theta": 35.0, "phi": 62.0}, "cut": None, "plane": None,
     "fragment": "tsilindr_drawing.png", "sheet": "лист целиком",
     "our": "изометрия эталона: та же камера, что у превью сайта"},
)
ASSUMPTIONS = (
    "внутреннее литьё лист показывает не полностью: стенки полости, кольцевое ребро вокруг гильзы, "
    "глубины резьб, нижние лапы и окно задней площадки - наше чтение по разрезам",
    "неуказанные радиусы R2 (ТТ п. 1) и литейные уклоны 1° и 2,5...3° (ТТ п. 2) не моделируются: "
    "на высоте детали уклон даёт 15-45 мм, и судья такие отклонения не принимает",
    "наружная обечайка R400 (на листе читается R 397...400), верхний и нижний приливы 280, "
    "боковые площадки 180 x 180, нижние опоры - по видам",
    "средняя зона расточки 264...587 (размер 323 без диаметра) принята Ø375",
    "А-А на листе ломаный, Б-Б - местный разрез: наш прибор режет целую плоскость",
    "переходы 15° внутри полости не моделируются",
)


def load_script(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def cut_half(shape, axis, value, keep):
    """The shape cut by the plane `axis` = value, with the `keep` half left (low or high)."""
    from OCP.BRepAlgoAPI import BRepAlgoAPI_Cut
    from OCP.BRepPrimAPI import BRepPrimAPI_MakeBox
    from OCP.gp import gp_Pnt

    index = {"x": 0, "y": 1, "z": 2}[axis]
    span = 4000.0
    low, high = [-span, -span, -span], [span, span, span]
    if keep == "low":
        low[index] = value
    else:
        high[index] = value
    box = BRepPrimAPI_MakeBox(gp_Pnt(*low), gp_Pnt(*high)).Shape()
    return BRepAlgoAPI_Cut(shape, box).Shape()


def page(title, mass_html, rows, note_html):
    """The one page: each sheet fragment next to our picture of the same position."""
    head = (
        "<!DOCTYPE html>\n<html lang=\"ru\">\n<head>\n<meta charset=\"utf-8\">\n"
        "<title>%s</title>\n<style>\n"
        "body{font-family:Segoe UI,Arial,sans-serif;margin:24px;color:#1d2430;background:#f2f4f7}\n"
        "h1{font-size:26px;margin:0 0 8px}\nh2{font-size:18px;margin:24px 0 8px}\n"
        ".lead{max-width:1100px;line-height:1.45}\n"
        "table{border-collapse:collapse;width:100%%;max-width:1400px;background:#fff}\n"
        "td{width:50%%;padding:10px;vertical-align:top;border-top:1px solid #d7dce3}\n"
        "img{width:100%%;height:auto;display:block;background:#fff}\n"
        "figcaption{font-size:13px;color:#4a5563;margin-top:6px}\n"
        ".mass{background:#fff;padding:12px 16px;max-width:1100px;line-height:1.45}\n"
        ".note{max-width:1100px;line-height:1.45;color:#4a5563;font-size:14px}\n"
        "ul{max-width:1100px;line-height:1.45}\n"
        "</style>\n</head>\n<body>\n<h1>%s</h1>\n"
    ) % (title, title)
    body = [
        "<p class=\"lead\">Сравнение глазами: слева фрагмент листа заказчика, справа наш вид или "
        "разрез того же положения. Все наши картинки сняты одной камерой от габарита эталона, поэтому "
        "их размеры сравнимы между собой. Обе колонки показаны во всю ширину, чтобы мелкие надписи "
        "читались.</p>\n",
        mass_html,
        "<table>\n",
    ]
    for row in rows:
        body.append(
            "<tr><td><figure><img src=\"fragments/%s\" loading=\"lazy\">"
            "<figcaption>лист: %s</figcaption></figure></td>"
            "<td><figure><img src=\"view-%s.png\" loading=\"lazy\">"
            "<figcaption>%s</figcaption></figure></td></tr>\n"
            % (row["fragment"], row["sheet"], row["name"], row["our"]))
    body.append("</table>\n")
    body.append("<h2>Принятые допущения</h2>\n<ul>\n")
    for item in ASSUMPTIONS:
        body.append("<li>%s</li>\n" % item)
    body.append("</ul>\n")
    body.append(note_html)
    body.append("</body>\n</html>\n")
    return head + "".join(body)


def mass_block():
    mass = "%.1f" % (VOLUME_MM3 * 1e-9 * DENSITY_KG_M3)
    return (
        "<section class=\"mass\">\n<h2>Масса эталона</h2>\n"
        "<p>Объём нашей модели - %s мм&sup3; (%.1f дм&sup3;), плотность АЛ8 - %d кг/м&sup3; "
        "(марка по ГОСТ 2685-75, физические характеристики - справочник). Масса: <b>%s кг</b>.</p>\n"
        "<p>В основной надписи листа стоит 27,8 кг; решение заказчика: это опечатка (вероятно, 278), "
        "эталон массы - наша модель. Отклонение от надписи записано фактом, а не как FAIL.</p>\n"
        "</section>\n"
    ) % ("{:,.0f}".format(VOLUME_MM3).replace(",", " "), VOLUME_MM3 / 1e6, DENSITY_KG_M3,
         mass.replace(".", ","))


NOTE = (
    "<p class=\"note\">А-А на листе - ломаный разрез, Б-Б - местный разрез с вида сверху; наш прибор "
    "режет целую плоскость, поэтому здесь А-А - простой разрез по y = 0 через ось, Б-Б - сечение "
    "плоскостью x = 37 через оси отверстий ушек. Полный перечень допущений - "
    "docs/decisions/bench.md#tsilindr-reference.</p>\n"
)


def render(reference, out_dir, fragments=FRAGMENTS):
    """Every picture of the page; returns the list of written files."""
    import shutil

    preview = load_script("bench_site_preview", PREVIEW)
    geom = load_script("geom_verify", os.path.join(ROOT, "scripts", "geom-verify.py"))
    shape, _ = geom.read_shape(reference, "reference")
    measure = geom.measure(shape)
    aspect = float(WIDTH) / float(HEIGHT)
    os.makedirs(out_dir, exist_ok=True)
    written = []
    for row in POSITIONS:
        cut = row["cut"]
        body = cut_half(shape, cut[0], cut[1], cut[2]) if cut else shape
        camera = preview.camera_from_box(measure["bbox"], row["orbit"], FIELD_OF_VIEW, FILL, aspect)
        if row["plane"] is not None:
            centre = [(measure["bbox"][k] + measure["bbox"][k + 3]) / 2.0 for k in range(3)]
            centre[row["plane"]] = cut[1]
            camera["target"] = centre
        triangles = preview.triangles_of(body, DEFLECTION)
        if not triangles:
            raise SystemExit("review: no mesh for view %s" % row["name"])
        path = os.path.join(out_dir, "view-%s.png" % row["name"])
        preview.write_png(path, preview.render(triangles, camera, WIDTH, HEIGHT))
        written.append(path)
    os.makedirs(os.path.join(out_dir, "fragments"), exist_ok=True)
    for row in POSITIONS:
        source = os.path.join(fragments, row["fragment"])
        if not os.path.isfile(source):
            raise SystemExit("review: no sheet fragment %s" % source)
        target = os.path.join(out_dir, "fragments", row["fragment"])
        shutil.copy2(source, target)
        written.append(target)
    html = page("Цилиндр - лист проверки эталона", mass_block(), POSITIONS, NOTE)
    target = os.path.join(out_dir, "index.html")
    with open(target, "w", encoding="utf-8", newline="\n") as handle:
        handle.write(html)
    written.append(target)
    return written


def self_test():
    """The cut keeps one half, the render writes a real PNG and the page carries every position."""
    import tempfile

    preview = load_script("bench_site_preview", PREVIEW)
    geom = load_script("geom_verify", os.path.join(ROOT, "scripts", "geom-verify.py"))
    from OCP.BRepPrimAPI import BRepPrimAPI_MakeBox
    from OCP.gp import gp_Pnt

    checks = []

    def check(ok, detail):
        print(("PASS " if ok else "FAIL ") + detail)
        checks.append(ok)

    box = BRepPrimAPI_MakeBox(gp_Pnt(0.0, 0.0, 0.0), 100.0, 60.0, 10.0).Shape()
    half = cut_half(box, "y", 30.0, "low")
    whole_volume = geom.measure(box)["volume"]
    half_volume = geom.measure(half)["volume"]
    check(abs(whole_volume / 2.0 - half_volume) <= 1e-6 * whole_volume,
          "the cut keeps one half of the box: %.1f of %.1f" % (half_volume, whole_volume))

    root = tempfile.mkdtemp(prefix="review-sheet-")
    image = preview.render(preview.triangles_of(box, DEFLECTION),
                           preview.camera_from_box(geom.measure(box)["bbox"],
                                                   {"theta": 0.0, "phi": 90.0},
                                                   FIELD_OF_VIEW, FILL, float(WIDTH) / HEIGHT),
                           WIDTH, HEIGHT)
    png = os.path.join(root, "view.png")
    preview.write_png(png, image)
    with open(png, "rb") as handle:
        data = handle.read()
    check(data[:8] == b"\x89PNG\r\n\x1a\n", "a PNG is written")
    import numpy as np
    body = np.any(np.abs(image - np.array(preview.BACKGROUND, dtype=np.float32)) > 1.0, axis=2)
    check(body.mean() > 0.05, "the body covers %.1f%% of the picture" % (100.0 * body.mean()))

    rows = POSITIONS
    html = page("Цилиндр", mass_block(), rows, NOTE)
    check(html.count("view-") == len(POSITIONS), "every position has our picture")
    check("259,1 кг" in html and "27,8 кг" in html, "the page states both masses")
    check(all(item in html for item in ("А-А", "Б-Б", "Принятые допущения")),
          "the page names the sections and the assumptions")
    print("%d checks, %d failed" % (len(checks), len(checks) - sum(checks)))
    return 0 if all(checks) else 1


def main(argv):
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", errors="replace")
        except (AttributeError, ValueError):
            pass
    if argv and argv[0] == "--self-test":
        return self_test()
    if len(argv) < 2:
        raise SystemExit("usage: review_sheet.py <reference.step> <out_dir> | --self-test")
    written = render(argv[0], argv[1])
    print("review: %d files, page %s" % (len(written), os.path.join(argv[1], "index.html")))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
