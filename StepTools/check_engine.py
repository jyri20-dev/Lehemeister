"""Check the portable runtime used by both CAD import and STEP splitting."""
import importlib.metadata
import json
import sys

EXPECTED = {
    "cadquery-ocp-novtk": "7.8.1.1.post1",
    "pdfplumber": "0.11.8",
    "reportlab": "4.4.9",
    "ezdxf": "1.4.4",
}


def main():
    if sys.platform == "win32" and sys.version_info[:3] != (3, 11, 9):
        raise RuntimeError("The portable engine requires Python 3.11.9.")
    versions = {name: importlib.metadata.version(name) for name in EXPECTED}
    for name, expected in EXPECTED.items():
        if versions[name] != expected:
            raise RuntimeError(f"{name}: expected {expected}, found {versions[name]}")
    # Imports load native DLLs as well as checking installed package metadata.
    from OCP.STEPCAFControl import STEPCAFControl_Reader, STEPCAFControl_Writer
    from OCP.XCAFDoc import XCAFDoc_DocumentTool
    import ezdxf
    import pdfplumber
    from reportlab.pdfgen import canvas

    print(json.dumps({"ready": True, "python": sys.version.split()[0], "packages": versions}))


if __name__ == "__main__":
    main()
