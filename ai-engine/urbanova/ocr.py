"""Text from scanned PDF pages with Tesseract OCR (stage S13). English and Arabic.

A page without a text layer is rendered at OCR_DPI with pypdfium2 and read by the Tesseract command-line program
(`-l ara+eng`, page segmentation mode 6). Tesseract is a separate free program: on a server
`apt install tesseract-ocr tesseract-ocr-ara`; on Windows the UB-Mannheim build with Arabic language data. The program
is found through URBANOVA_TESSERACT (full path), then PATH, then the usual Windows install folder. Language data can
be pointed to with URBANOVA_TESSDATA. When Tesseract or the Arabic data is missing, `available()` says why and the
caller reports the page as unreadable, exactly as before OCR existed.

OCR text is never trusted on its own: callers mark everything found on an OCR page as low confidence and ask the user
to compare it with the page.
"""

from __future__ import annotations

import csv
import io
import os
import shutil
import subprocess
import tempfile
from functools import lru_cache
from pathlib import Path

OCR_DPI = 300
LANGS = "ara+eng"
TIMEOUT_S = 120
WINDOWS_DEFAULT = Path(r"C:\Program Files\Tesseract-OCR\tesseract.exe")


def _binary() -> str | None:
    env = os.environ.get("URBANOVA_TESSERACT")
    if env:
        return env if Path(env).exists() else None
    found = shutil.which("tesseract")
    if found:
        return found
    return str(WINDOWS_DEFAULT) if WINDOWS_DEFAULT.exists() else None


def _base_args() -> list[str]:
    args = [_binary() or "tesseract"]
    if os.environ.get("URBANOVA_TESSDATA"):
        args += ["--tessdata-dir", os.environ["URBANOVA_TESSDATA"]]
    return args


@lru_cache(maxsize=1)
def available() -> tuple[bool, str]:
    """(usable, reason). Usable means the program runs and has both the Arabic and English language data."""
    if not _binary():
        return False, "Tesseract OCR is not installed on this server (set URBANOVA_TESSERACT or install tesseract-ocr with Arabic data)."
    try:
        r = subprocess.run(_base_args() + ["--list-langs"], capture_output=True, text=True, timeout=30)
    except (OSError, subprocess.SubprocessError) as exc:
        return False, f"Tesseract OCR could not be started ({type(exc).__name__})."
    langs = set((r.stdout + r.stderr).split())
    missing = [x for x in ("ara", "eng") if x not in langs]
    if missing:
        return False, f"Tesseract OCR is installed but its language data for {', '.join(missing)} is missing."
    return True, ""


def render_page(pdf_path: str, index: int, dpi: int = OCR_DPI):
    """Page `index` (0-based) as a greyscale PIL image."""
    import pypdfium2 as pdfium

    pdf = pdfium.PdfDocument(pdf_path)
    try:
        img = pdf[index].render(scale=dpi / 72.0, grayscale=True).to_pil()
    finally:
        pdf.close()
    return img


def read_image(img) -> tuple[str, float | None]:
    """(text, mean word confidence 0–100 or None). One Tesseract run writes the plain text (right-to-left lines in
    reading order) and the TSV word table (for the confidences)."""
    with tempfile.TemporaryDirectory(prefix="urbanova_ocr_") as tmp:
        src, out = Path(tmp) / "page.png", Path(tmp) / "out"
        img.save(src)
        r = subprocess.run(_base_args() + [str(src), str(out), "-l", LANGS, "--psm", "6", "txt", "tsv"],
                           capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=TIMEOUT_S)
        if r.returncode != 0:
            raise RuntimeError(f"Tesseract failed: {(r.stderr or '').strip()[:200]}")
        text = out.with_suffix(".txt").read_text(encoding="utf-8", errors="replace")
        tsv = out.with_suffix(".tsv").read_text(encoding="utf-8", errors="replace")
    confs = []
    for row in csv.DictReader(io.StringIO(tsv), delimiter="	", quoting=csv.QUOTE_NONE):
        try:
            conf = float(row.get("conf") or -1)
        except ValueError:
            continue
        if conf >= 0 and (row.get("text") or "").strip():
            confs.append(conf)
    return text.strip(), (round(sum(confs) / len(confs), 1) if confs else None)


def read_pdf_page(pdf_path: str, index: int) -> tuple[str, float | None]:
    return read_image(render_page(pdf_path, index))
