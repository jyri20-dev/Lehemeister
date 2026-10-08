# CAD/PDF import dependencies

The full Windows bundle includes these Python packages and their wheel license files in `StepTools/runtime/Lib/site-packages`:

- pdfplumber 0.11.8 — MIT — https://github.com/jsvine/pdfplumber
- pdfminer.six (pdfplumber dependency) — MIT — https://github.com/pdfminer/pdfminer.six
- ezdxf 1.4.4 — MIT — https://github.com/mozman/ezdxf
- ReportLab 4.4.9 — BSD — https://www.reportlab.com/
- pypdfium2 / PDFium and their bundled notices — Apache-2.0 / BSD and third-party notices — https://github.com/pypdfium2-team/pypdfium2
- Pillow, NumPy, fontTools, cryptography, cffi, charset-normalizer, pyparsing, typing_extensions and pycparser retain their distribution notices in the runtime.

DWG conversion invokes a user-installed ODA File Converter. ODA is not bundled.
Unfolding invokes a user-installed FreeCAD and SheetMetal workbench. Their code is not bundled or copied into this project. The adapter refers to SheetMetal API commit a1cf212d8b86b3849e5cc12070226d5d4bded2a3. See their respective licenses: https://www.freecad.org/license.php and https://github.com/shaise/FreeCAD_SheetMetal.
