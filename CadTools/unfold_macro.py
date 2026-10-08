"""Run only inside installed FreeCAD GUI with SheetMetal workbench available.
Adapter API reference: shaise/FreeCAD_SheetMetal a1cf212d8b86b3849e5cc12070226d5d4bded2a3.
No external source is vendored; this adapter calls the installed workbench.
"""
import json
import os
import sys
from pathlib import Path
import FreeCAD as App
import FreeCADGui as Gui
import Part
from PySide import QtCore, QtWidgets

request = json.loads(Path(os.environ['CAD_UNFOLD_REQUEST']).read_text(encoding='utf-8'))
doc = None
try:
    sys.path.insert(0, os.environ['CAD_UNFOLD_LIBRARY'])
    from freecad_unfold import run_request
    result = run_request(request)
except Exception as exc:
    result = {'ok':False,'error':str(exc)}
finally:
    if doc is not None: App.closeDocument(doc.Name)
    Path(request['result']).write_text(json.dumps(result,ensure_ascii=False),encoding='utf-8')
    QtCore.QTimer.singleShot(0, QtWidgets.QApplication.instance().quit)
