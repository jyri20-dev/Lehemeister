"""Inspect PDF input or audit a DXF using independent drawing libraries."""

import argparse
from collections import Counter
import json
from pathlib import Path


def inspect_pdf(path, page_number, preview):
    import pdfplumber

    with pdfplumber.open(path) as document:
        if not 1 <= page_number <= len(document.pages):
            raise ValueError(f"Lehekülg peab olema vahemikus 1–{len(document.pages)}.")
        page = document.pages[page_number - 1]
        result = {
            "pages": len(document.pages),
            "page": page_number,
            "size_pt": [page.width, page.height],
            "words": len(page.extract_words()),
            "lines": len(page.lines),
            "rectangles": len(page.rects),
            "curves": len(page.curves),
            "images": len(page.images),
        }
        if preview is not None:
            image = page.to_image(resolution=96)
            with preview.open("xb") as output:
                image.save(output, format="PNG")
        return result


def inspect_dxf(path):
    import ezdxf

    document = ezdxf.readfile(path)
    audit = document.audit()
    return {
        "version": document.dxfversion,
        "modelspace_entities": dict(Counter(entity.dxftype() for entity in document.modelspace())),
        "audit_errors": [entry.message for entry in audit.errors],
        "audit_fixes": [entry.message for entry in audit.fixes],
    }


def main():
    parser = argparse.ArgumentParser(description="Kontrolli PDF- või DXF-joonist.")
    parser.add_argument("drawing", type=Path)
    parser.add_argument("--page", type=int, help="PDF-i lehekülje number. Vaikimisi 1.")
    parser.add_argument("--preview", type=Path, help="Salvesta valitud PDF-i lehest PNG.")
    args = parser.parse_args()
    extension = args.drawing.suffix.lower()
    if extension == ".pdf":
        try:
            result = inspect_pdf(args.drawing, 1 if args.page is None else args.page, args.preview)
        except (OSError, ValueError) as error:
            parser.error(str(error))
    elif extension == ".dxf":
        if args.page is not None or args.preview is not None:
            parser.error("--page ja --preview on PDF-i jaoks.")
        result = inspect_dxf(args.drawing)
    else:
        parser.error("Vali PDF või DXF.")
    print(json.dumps(result, indent=2, ensure_ascii=False))
    return int(bool(result.get("audit_errors") or result.get("audit_fixes")))


if __name__ == "__main__":
    raise SystemExit(main())
