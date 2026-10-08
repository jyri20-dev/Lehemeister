# STEP runtime dependencies

The application invokes the unmodified Python/OCP runtime as a separate worker. Its source is in `StepTools/step_splitter.py`.

- **Python 3.11.9**, Python Software Foundation. Official Windows x64 NuGet package: https://www.nuget.org/packages/python/3.11.9 . Python and bundled dependency licenses remain in `StepTools/runtime/LICENSE.txt` and the runtime package directories. The NuGet distribution is documented at https://docs.python.org/3.11/using/windows.html#the-nuget-org-packages . CPython source: https://github.com/python/cpython/tree/v3.11.9 .
- **cadquery-ocp-novtk 7.8.1.1.post1**, an OCP build without VTK. The wheel's Apache 2.0 notice is retained at `StepTools/runtime/Lib/site-packages/cadquery_ocp_novtk/LICENSE`. Distribution: https://pypi.org/project/cadquery-ocp-novtk/7.8.1.1.post1/ . OCP source: https://github.com/CadQuery/OCP .
- **Open CASCADE Technology 7.8.1**, underlying native geometry kernel, LGPL 2.1 with the Open CASCADE exception. License and exception are in this directory. Matching kernel source: https://github.com/Open-Cascade-SAS/OCCT/tree/V7_8_1 . Native shared libraries are retained separately in `StepTools/runtime/Lib/site-packages/cadquery_ocp_novtk.libs`; the application does not modify them.

The runtime includes all wheel metadata and notices. `runtime-source.json` records the pinned versions, download location and Python package SHA-256 for the assembled package. This file is attribution and distribution information; it does not change the dependencies' licenses.
