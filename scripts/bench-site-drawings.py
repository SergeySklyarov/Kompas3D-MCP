"""Convert full sheet rasters in a staged benchmark site to PDF and JPEG downloads.

Run with the same Python environment as the preview renderer.
--batch job.json takes {"out_dir": "...", "items": [{"image": "...", "pdf": "..."}]}.
Paths in items are relative to out_dir. An original PDF is optional and is never rewritten.
"""

import argparse
import json
from pathlib import Path
import tempfile
import zlib

from PIL import Image, ImageOps


def raster_pdf(target, rgb, dpi):
    """Wrap the original RGB pixels in a single PDF page without JPEG compression."""
    # INVARIANT: compress the RGB data losslessly. A second lossy conversion can erase thin dimension lines.
    # DOC: ISO 32000 defines the cross-reference table, Flate filter and image XObject for embedded raster sheets.
    w, h = rgb.size
    width, height = (f"{side * 72 / dpi:.5f}" for side in rgb.size)
    pixels = zlib.compress(rgb.tobytes())
    paint = f"q {width} 0 0 {height} 0 0 cm /Sheet Do Q".encode("ascii")
    objects = [
        (" /Type /Catalog /Pages 2 0 R", None),
        (" /Type /Pages /Kids [3 0 R] /Count 1", None),
        (f" /Type /Page /Parent 2 0 R /MediaBox [0 0 {width} {height}] /Contents 4 0 R"
         " /Resources << /XObject << /Sheet 5 0 R >> >>", None),
        ("", paint),
        (f" /Type /XObject /Subtype /Image /Width {w} /Height {h} /ColorSpace /DeviceRGB"
         " /BitsPerComponent 8 /Filter /FlateDecode", pixels),
    ]
    with target.open("wb") as stream:
        stream.write(b"%PDF-1.4\n%\xe2\xe3\xcf\xd3\n")
        offsets = []
        for i, (fields, data) in enumerate(objects, 1):
            offsets.append(stream.tell())
            if data is not None:
                fields += f" /Length {len(data)}"
            stream.write(f"{i} 0 obj\n<<{fields} >>\n".encode("ascii"))
            if data is not None:
                stream.write(b"stream\n")
                stream.write(data)
                stream.write(b"\nendstream\n")
            stream.write(b"endobj\n")
        start = stream.tell()
        count = len(objects) + 1
        stream.write(f"xref\n0 {count}\n0000000000 65535 f \n".encode("ascii"))
        for offset in offsets:
            stream.write(f"{offset:010d} 00000 n \n".encode("ascii"))
        stream.write(f"trailer\n<< /Size {count} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n".encode("ascii"))


def drawing_files(out_dir, image, pdf=None):
    """Return site-relative links to one sheet's PDF and full-resolution JPEG."""
    root = Path(out_dir).resolve()
    source = (root / image).resolve()
    document = (root / pdf).resolve() if pdf else source.with_suffix(".pdf")
    jpeg = source if source.suffix.lower() in (".jpg", ".jpeg") else source.with_suffix(".jpg")
    for path in (source, document, jpeg):
        if not path.resolve().is_relative_to(root):
            raise ValueError(f"site: sheet path outside output directory: {path}")
    if pdf:
        with document.open("rb") as stream:
            if stream.read(5) != b"%PDF-":
                raise ValueError(f"site: invalid original PDF: {pdf}")
    with Image.open(source, formats=("PNG", "JPEG")) as original:
        # ASSUMPTION: a raster without density represents a viewing copy. Use square pixels to retain proportions.
        density = original.info.get("dpi")
        dpi = round(density[0]) if density and 1 <= density[0] <= 65535 else 150
        sheet = ImageOps.exif_transpose(original)
        if "A" in sheet.getbands() or "transparency" in sheet.info:
            rgba = sheet.convert("RGBA")
            rgb = Image.new("RGB", rgba.size, "white")
            rgb.paste(rgba, mask=rgba.getchannel("A"))
        else:
            rgb = sheet.convert("RGB")
        if jpeg != source:
            rgb.save(jpeg, "JPEG", quality=97, subsampling=0, optimize=True, dpi=(dpi, dpi))
        if not pdf:
            raster_pdf(document, rgb, dpi)
    return {"pdf": document.relative_to(root).as_posix(), "jpeg": jpeg.relative_to(root).as_posix()}


def batch(job):
    return [drawing_files(job["out_dir"], **item) for item in job["items"]]


def self_test():
    with tempfile.TemporaryDirectory() as temp:
        root = Path(temp)
        folder = root / "files"
        folder.mkdir()
        image = Image.new("RGBA", (40, 80), (0, 0, 0, 0))
        image.paste("black", (0, 0, 40, 40))
        image.save(folder / "sheet.png")
        image.transpose(Image.Transpose.ROTATE_90).save(folder / "input.png")
        job = {"out_dir": temp, "items": [{"image": "files/sheet.png"}, {"image": "files/input.png"}]}
        result, other = batch(job)
        assert result == {"pdf": "files/sheet.pdf", "jpeg": "files/sheet.jpg"}
        with Image.open(root / result["jpeg"]) as check:
            assert check.format == "JPEG" and check.size == image.size
            assert max(check.getpixel((20, 10))) < 5 and min(check.getpixel((20, 70))) > 250
        doc = (root / result["pdf"]).read_bytes()
        assert doc.startswith(b"%PDF-") and doc.endswith(b"%%EOF\n")
        assert doc[int(doc.split(b"startxref\n")[1].splitlines()[0]):].startswith(b"xref\n")
        assert zlib.decompress(doc.split(b"/FlateDecode")[1].split(b"stream\n")[1]) == (
            b"\x00" * 4800 + b"\xff" * 4800)
        assert (root / other["pdf"]).read_bytes() != doc
        links = drawing_files(temp, "files/input.png", result["pdf"])
        assert links["pdf"] == result["pdf"] and (root / links["pdf"]).read_bytes() == doc
        try:
            drawing_files(temp, "../outside.png")
        except ValueError:
            pass
        else:
            raise AssertionError("sheet outside the output directory was accepted")
    print("bench-site-drawings: OK")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--self-test", action="store_true")
    mode.add_argument("--batch", type=Path)
    args = parser.parse_args()
    if args.self_test:
        self_test()
    else:
        print(json.dumps(batch(json.loads(args.batch.read_text(encoding="utf-8-sig")))))
