# PackingSolver (irregular)

- Projekt: https://github.com/fontanf/packingsolver (MIT, © 2020 Florian Fontan, vt LICENSE)
- Binaar: release `latest`, fail `packingsolver-windows-x64.zip` (avaldatud 2026-07-28, üles laadinud github-actions[bot])
- Zip SHA256: `b142bfbcdd2668968553e100ac21f02f3eddaf1838b07c05cb1bdd9f4cbefc74` (ühtib GitHubi digestiga)
- `packingsolver_irregular.exe` SHA256: `308b0849e9ae4ba4eb55ca6066ba1f1fcb1e1add5a010bf11a16e1379b39edac`
- Lähtekoodi viide kontrolliks: commit `9bfb9431b8c30c1c53640bf9a43a9297463839f5`
- Alla laaditud 2026-09-18.

Kalkulaator kutsub seda eraldi protsessina (`PackingSolverNestingService`). Uuendamisel asenda exe, uuenda räsid ja käivita `tests/Nesting.Regression` ning `tests/Nesting.Benchmark`.
