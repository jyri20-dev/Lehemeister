# Batch cleaner guidance Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement task-by-task. Steps use checkbox syntax for tracking.

**Goal:** Ship source-object selection, current-batch role rules, safe geometry review and separate CUT/ENGRAVE retention.

**Architecture:** Add source geometry and deterministic role evaluation before legacy contour assembly. Keep cut outlines, open cuts and engraving paths separate through Part serialization and CAD transforms; WPF owns selection/review/session state. Existing ordinary imports retain their default behavior.

**Tech Stack:** .NET 8, WPF, DrawingPrep.Core, ACadSharp 3.8.0, netDxf 2023.11.10; existing console regression harnesses.

**Spec:** ../specs/2026-10-19-batch-cleaner-guidance-design.md (approved by user: “ja tee”).

## Global Constraints

- App identity remains Calculaator; ET/EN; existing WPF theme/native controls.
- Original customer drawings stay local and unchanged; only synthetic fixtures committed.
- CUT and ENGRAVE retain one owner-relative coordinate frame; engraving never changes collision/area/hole geometry or cut pricing.
- Per-batch rules transfer only roles, never another file's view, work area, owner or scale confirmation.
- Conflicts, unsupported selected engraving, unknown scale and ambiguous contour topology require review.
- No automatic merge/deployment; PR #1 remains human-owned. Feature builds on e4-drawingprep and is reviewed as a dependent PR.
- User authorized execution; coordinator selects parallel independent implementation with final fresh review. No extra permission checkpoint for routine code/test work.

## Review Focus

- ByLayer/ByBlock/true color and repeated INSERT IDs: source tests must prove distinct identities and effective properties.
- One view producing material islands: geometry/batch test must prevent a green auto-confirmed result.
- Stale async result after role edits: session/review tests must reject old revision and clear affected confirmations.
- Nonzero source origin, rotation/mirror and multiple owners: path/export tests must prove no independent engraving normalization.
- Downstream clone/project/CAD export: tests must preserve paths or explicitly block unsupported output, never drop silently.

## Interfaces and Ownership

Part data worker owns shared Core/Part.cs, new Core/PartPath.cs, DrawingContours path-attachment overload, PreparedDxfExportService, PartPlacement, app CalcRowItem/ProjectFile and their import/save/clone mappers, solver clones, NestingDxfExportService and unsupported SVG guards. Contract:
`PartPath { string Id; List<string> SourceObjectIds; List<Point2D> Points; bool Closed; }`
`Part.OpenCutPaths`, `Part.EngravingPaths`: `List<PartPath>`.
Add `DrawingContours.MakeParts(selected,widthMm,name,openCuts,engravings,out touches)` overload with owner validation and one common scale/origin transform. Existing overload remains.

Source worker owns new source/role models, DxfGeometryCollector/AsciiReader/ImportService source capture, new DrawingRoleService, and DrawingPreparationService source attachment. Contract:
`DrawingObjectRole { Automatic, Cut, Engrave, Exclude }`.
`SourceDrawing` contains original hash/path, units and `List<SourceObject>`.
`SourceObject`: stable ID, handle/block path, effective layer/color/linetype, kind, Points/Closed, visibility, supported geometry flag and reference text.
`SourceRoleRule`: ID, optional layer/RGB/linetype/entity-type match, role.
`DrawingRoleSelection`: rules, object overrides, explicitly confirmed open-cut IDs and revision.
`SourceRoleEvaluator.Evaluate(source,selection)` returns roles, conflicts and diagnostics.
`DrawingRoleService.AnalyzeAsync(source,selection,workspace,ct,language)` returns role analysis with a PreparedDrawing plus separate source-object OpenCuts/Engravings and diagnostic conflicts. Source matching must not make arbitrary scale/owner choices.
`PreparedDrawing.Source` exposes the unchanged source objects; legacy AnalyzeAsync populates it.

Coordinator owns WPF role editor/session/batch integration, UiLanguage role copy, geometry confidence guard, docs/verification and Git integration. Workers use isolated worktrees, edit only their owned files, never merge/push. Interfaces are coordinated before integration; root handles all Git actions.

### Task 1: Part paths, persistence and CAD transforms

Files: shared Core/Part.cs, PartPath.cs, DrawingContours.cs; Core/Geometry/PartPlacement.cs; App/Services/Prepared export lives in shared App; App NestingDxfExportService, CalcRowItem, ProjectFile, MainWindow, CalcPage, NestPage_additions; solver clone services and SVG export guard. Tests: Ui.Smoke/RolePathSmoke.cs, linked test section in Program.cs.

- [x] Add failing tests: open + closed engraving remains separate from Outlines; two nonzero-origin parts attach their paths correctly; ambiguous ownership fails; project/CalcRow/solver copies retain IDs and all points.
- [x] Run focused test and record expected pre-feature failure.
- [x] Implement additive data + common transforms/owner-aware MakeParts overload; open CUT contributes cut length/pierces but not area; unknown/unsupported path blocks CAD export.
- [x] Implement CUT green/ENGRAVE yellow export and reopen validation; preserve model/layout transforms; guard unsupported SVG role output.
- [x] Run focused exports/roundtrip/placement tests; keep all legacy defaults compatible. Coordinator commits isolated result after review.

### Task 2: Source provenance and pure role analysis

Files: new shared Core/SourceDrawing.cs, SourceRoleRule.cs; Infra/Dxf source capture and reader; App/DrawingRoleService.cs; DrawingPreparationService.cs. Tests: DrawingPrep.Regression/RoleChecks.cs + new --role-checks dispatch.

- [x] Add failing synthetic tests for green cut/yellow engraving source data, ByLayer, ByBlock, true color, repeated inserts, hidden/reference objects and stable source IDs.
- [x] Add failing role tests for per-object override priority, equal-priority conflicting rules, unknown unsupported selected geometry, explicitly confirmed open cuts and unchanged source data.
- [x] Run --role-checks red and save log.
- [x] Capture source before filtering; retain legacy import behavior; expose source on PreparedDrawing. Preserve reference text and dimension anchors when available and mark conversion fidelity limits explicitly.
- [x] Build CUT-only contours with existing native pipeline; return engraving/open-cut source paths independently. Do not turn unsupported text into outlines or silently discard selected data.
- [x] Run role tests and legacy cleaner checks green. Coordinator commits isolated result after review.

### Task 3: Interactive source editor and current-batch session

Files: App/Views/DrawingRoleEditorWindow.cs plus focused partials, App/Services/DrawingRoleSession.cs, UiLanguage.DrawingRoles.cs; DrawingPreparationWindow/BatchPreparationWindow integration. Tests: Ui.Smoke/DrawingRoleSmoke.cs.

- [x] Add failing tests for source hit selection (including overlapping lines), role undo/redo, work-area selection that does not clip geometry, same role assignment via keyboard/list, batch-rule match count/conflict and reset on a new batch.
- [x] Run focused red tests and capture failures.
- [x] Render original source objects and processed preview with shared pan/zoom; source colors remain visible with a distinct selection highlight and a readable yellow treatment.
- [x] Add Cut/Engrave/Exclude + outer/hole contour selection, supported reference warnings, current-file overrides, rule conditions and before/after affected-file preview. Confirmation passes parts through owner-aware MakeParts.
- [x] Add revisioned session state, undo and explicit application to matching loaded files; rule changes invalidate prior review. Later-added files require applicability review; new session clears rules.
- [x] Run focused UI/session tests and offscreen ET/EN/light/dark rendering.

### Task 4: Review queue and topology guard

Files: DrawingBatchPreparationWindow partials; DrawingContourSelection.cs; new focused drawing geometry confidence helper; regression + Ui.Smoke tests.

- [x] Reproduce framed boundary-touching hole-island mismatch with a synthetic measured drawing; assert it cannot remain auto-confirmed green.
- [x] Add stale revision and queue tests: one review at a time, first ambiguous drawing offered automatically, later ambiguity queued without stealing focus; source cache survives per-file temp cleanup.
- [x] Unify boundary containment with conservative confidence warnings; never claim that a selected half-hole is the verified engineering hole.
- [x] Connect source editor to single/batch workflow, keep per-file scale/view checks, allow background analysis and cancellation; reject stale assignments and preserve manual overrides.
- [x] Run complete focused UI/cleaner suites and validate ordinary cut-only behavior.

### Task 5: Whole-branch validation and handoff

- [x] Run Release solution build and tests/run-all.cmd Release; inspect all results and repair verified failures with focused regressions.
- [x] Run 122 local drawings through baseline/new comparison, keep IDs/logs local and inspect the four previously unsafe cases plus representative source-color/role exports. Verify original hashes unchanged.
- [x] Batch native visual review: readable original/clean comparison, pan/zoom/selection, overlapping objects, queue/state controls, ET/EN and light/dark. Fix discovered defects in one batch and recheck.
- [x] Obtain fresh-context independent whole-diff review; fix important findings and run targeted verification.
- [x] Update README, cleaner docs, both change logs and validation report. Commit only intended code/tests/docs, push feature branch without force, open dependent draft PR against e4-drawingprep and attach it to chat. Verify remote head equals tested commit. No merge/release.
Handoff: [draft PR #3](https://github.com/jyri20-dev/Calculaator/pull/3), target `e4-drawingprep`. Final reviewed/tested code: `8b945ff2fe7ae1edb11c932c12438ab20c6fc990`; subsequent commits update documentation only. PR #1 remains unmerged. No release or merge performed.
