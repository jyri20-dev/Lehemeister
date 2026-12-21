# Material and Thickness Time Additions Implementation Plan
> **For agentic workers:** Use superpowers:executing-plans inline; independent whole-branch review after implementation.

**Goal:** Add the approved percentage and per-piece minute additions to cutting time by material group and thickness.
**Architecture:** A Core rule model/policy validates and matches one rule. SettingsRepository persists and shares it; PricingService applies it after all base time sources converge. The existing WPF settings tab edits a material-derived table and uses its existing autosave flow.
**Tech Stack:** .NET 8, C#, WPF, existing executable regression suites.
**Spec:** docs/superpowers/specs/2026-10-19-material-thickness-time.md

## Global Constraints
- No changes to PR #1/e4-drawingprep, application identity or real client data.
- Defaults preserve existing time, price and audit-hash behavior.
- No visible test windows or writes to user settings/logs.

## Review Focus
- All four time sources and both quantity overloads apply the addition once.
- Exact group/thickness matching and invalid/duplicate rules do not silently change quotes.
- Settings roundtrip, packages and shared settings retain rules.
- DataGrid decimal comma input, last edited cell and filtered rows save correctly.
- Calculation explanation and previously nested PDF/XLSX snapshots use current corrected time.

### Task 1: Calculation and persistence
**Files:** new Core Models/CutTimeAdjustment.cs and Services/CutTimeAdjustmentPolicy.cs; modify AppSettings.cs, SettingsRepository.cs, ConfigValidator.cs, PricingService.cs; tests/CutTime.Calibration/TimeAdjustmentTests.cs.
**Interface:** AppSettings.CutTimeAdjustments: List<CutTimeAdjustment>; rule fields MaterialGroup, ThicknessMm, Percent, MinutesPerPart. Policy Key, TryParse, TryValidate, Find. CalcResult.CutTimeAdjustmentMin stores the total additional per-piece minutes.
- [x] Write integration tests through real settings JSON and PricingService; observe numerical failure before implementation.
- [x] Implement validation/storage/sharing and per-piece correction; include the table in audit hash only when nonzero.
- [x] Verify combined and separate additions, unmatched group/thickness, quantities, source flags, setup/handling, cost/idempotence, serialization and malformed imports.
- [x] Run CutTime.Calibration, Settings.Package and relevant server/config tests.

### Task 2: Settings table
**Files:** new CutTimeHumanFactorTab.TimeAdjustments.cs; modify tab XAML/codebehind and English translation map; new Ui.Smoke/TimeAdjustmentSmoke.cs.
**Interface:** ShowTimeAdjustments(AppSettings), TryReadTimeAdjustments(out List<CutTimeAdjustment>) use existing settings autosave.
- [x] Write a UI behavior test for a material-derived table, comma input, zero defaults, invalid edits and filter preservation.
- [x] Add a compact group filter and virtualized editable grid matching existing controls, units explicit.
- [x] Persist only nonzero rows and preserve saved material pairs absent from the catalog.
- [x] Run UI smoke tests and inspect a rendered settings view.

### Task 3: Explanations, exports and final verification
**Files:** CalcPage audit explanation, PDF export snapshot refresh if existing refresh is insufficient, regression tests, README and both changelogs.
- [x] Show base components + explicit time adjustment = corrected time.
- [x] Test refreshed export times after changing settings on an existing nest.
- [x] Run full build and all suites, document any pre-existing/timing failure accurately.
- [x] Independent review, fix material findings, commit and open draft PR for Jüri. Do not merge.
