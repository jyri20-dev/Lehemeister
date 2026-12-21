# Verification — material/thickness cutting-time additions

Date: 2026-10-19. Platform: Windows; target .NET 8.
Base: a49d29369ace302be7e6e3ff969d389d84280272. Branch: feat/material-thickness-time.

## Results
- Initial baseline: CutTime.Calibration252 passed.
- Added arithmetic/storage/import tests first:20 expected failures before implementation.
- Final CutTime.Calibration:347 passed,0 failed (including real selection of LTT, PAR, calibration and rules; exact14-minute example; quantity/idempotence; costs; validation; hashes).
- Settings.Package:78 passed,0 failed, including transfer of both additions to another configuration.
- Focused settings/export UI tests:146 passed,0 failed.
- Full tests/run-all.cmd Release:21 suites passed; Ui.Smoke had1442 passes and one obsolete expectation that the tab had10 expanders. The approved new table makes11; that expectation now also checks the named new section.
- Complete Ui.Smoke rerun after updating that expectation:1443 passed,0 failed; no writes to the user's app.log.
- Final dotnet build Calculaator.sln -c Release --no-incremental:0 warnings,0 errors.
- All22 suites therefore passed across the full run and the corrected complete UI rerun. The full run itself is not claimed to have exited0.
- Nesting.Quality94 and Nesting.Responsiveness52 passed in the full run.

## Review and UI verification
Independent fresh-context native code review found one bound-label localization issue. A reproducing live-language-switch test failed before the fix and passed after it; table edits and material filter are preserved.
No other actionable findings were reported. The reviewer performed static review; test commands were run by the implementer.
The settings table was rendered for layout inspection with synthetic materials in light/dark and Estonian/English variants; existing native settings styles are retained.

The cleaner failure reported by Jüri is outside this change and still requires a failing drawing and exact error text.
