# Batch cleaner guidance validation — 19.10.2026

Implementation verified on `feat/batch-cleaner-guidance`; handed off as [dependent draft PR #3](https://github.com/jyri20-dev/Calculaator/pull/3). No release or merge.
Base: PR #1 / `e4-drawingprep`, `8d5cdead350f4a48e22e5c6c1ad65ce05bf6ce99` (still open and unmerged at handoff).
Final reviewed code: `8b945ff2fe7ae1edb11c932c12438ab20c6fc990`. Later handoff changes are documentation only.

## Scope

Original colored source-object review, explicit CUT/ENGRAVE/Exclude, current-batch role rules and undo, per-file view/work area/scale, and separate owner-relative machining paths through project/calculation/nesting and checked DXF. Engraving is excluded from cutting time and shown as an unpriced operation. Original customer drawings, names and detailed evidence stay outside Git.

## Build and automated tests

- Release solution build after the final code changes: zero warnings and errors (`delta-solution-build.log`).
- `tests\run-all.cmd Release` on integrated code `23e6d2e`: **ALL SUITES PASSED**, including nesting, UI, import, cleaner and roles (`full-suite-final.log`). UI then had 1609 passed / 0 failed.
- After the final unresolved-color gate, dark-theme correction and test-dialog handling, the complete UI suite passed unattended: **1617 passed / 0 failed** (`delta-ui-full.log`). Relevant complete suites also passed: **roles 60**, **cleaner 151**, **DXF import 355** (`delta-roles-green.log`, `delta-cleaner-green.log`, `delta-import-green.log`). Unchanged timed nesting suites were not rerun after this final delta.
- The first full UI run needed one owned test-fixture review dialog closed to resume its static language scan. The fixture now dismisses only its own source-review dialog and asserts that exactly one automatic review opened; the final unattended UI run verified this. Production review behavior remains intact.
- Regressions cover source colors/ByLayer/ByBlock/TrueColor/inserts; explicit roles and conflicts; cache eviction, source changes and stale async revisions; view/work-area isolation; selected CUT loss; shared source provenance; path persistence/transforms/fingerprints; DXF reopen validation; and refusal of output/import paths that would silently lose annotations. Unresolved active colors require review; manually confirmed source roles remain usable.

## Real drawing corpus

All **122/122** original DWGs completed using the final frozen integration binaries, two files concurrently. Limits were 180 seconds per analysis, 4096 MB per process tree and 3072 MB per converter. Exceptions, timeouts and harness failures: **0**. Source inventory was available for all 122 files; no Python fallback was used.

The earlier main/PR #1 baseline and final results are shown below. Status colors have priority over other pending checks; they are not independent counts of all review reasons.

| Display status | Baseline | Final service only | Final fresh batch default |
|---|---:|---:|---:|
| OK / green | 90 | 71 | 71 |
| Warning / yellow | 16 | 42 | 43 |
| View choice / blue | 14 | 7 | 7 |
| Error / red | 2 | 2 | 1 |

Independent gates in both final paths remain **14 files needing a view choice** and **2 files blocked by scale**. One scale-blocked file displays a source-role warning first; the lower red count does not mean its scale was resolved. Only **71** files are auto-markable. Geometry/source review is required for 28 service results and 29 batch-default results; the extra batch gate detects a possible engraving color.

All **four formerly unsafe green cases** now have an explicit geometry-review warning and cannot be marked by Mark All. Their scale remains usable, so the geometry warning is not masked by a scale failure. This does not establish the engineering correctness of any ambiguous half-/quarter-circle hole. A status-parsed legacy part-count field is not used as evidence of actual geometry.

Before and after SHA-256 checks matched for **122/122 local copies and 122/122 original UNC files**. Integration DLL/EXE hashes stayed unchanged throughout the survey. The corpus harness exercised service analysis and the fresh batch-default gates; interactive queue/rule edits/confirmation are covered separately by the UI suite.

## Visual and export audit

A generated nonzero-origin fixture checked original colors/references, separate open and closed engraving, unchanged cut geometry, DXF CUT/ENGRAVE colors, units, coordinates, closure and owner/source identities: **23 passed / 0 failed** on the final binaries. Native offscreen editor captures were inspected in **Estonian and English, light and dark**. The initial dark source-list contrast defect was fixed; the second and final batched inspection found no remaining material defect. The coordinator also inspected the final English dark capture. No audit windows were shown. Customer drawing images were not rendered or transmitted in this audit.

A fresh-context read-only whole-diff reviewer signed off code commit `8b945ff2fe7ae1edb11c932c12438ab20c6fc990` with no unresolved Critical, Important or Minor findings. The reviewer checked code and test logs; the corpus and image audit were performed separately.

## Evidence location

Detailed logs, generated fixtures/captures, corpus results and hash manifests remain in the local `Jyri_calc/analyys/cleaner-2026-10-19` audit folder. Corpus/render evidence is under `validation-guidance-20261019`; the checked-in report intentionally contains only aggregate results.

## Practical limits

Engraving has no new speed or price model. Selected text is not converted to font outlines. XML/SVG and legacy output paths without role support reject annotated output; use checked CUT/ENGRAVE DXF. Ordinary reimport of an annotated cleaner DXF directs the operator back to the cleaner; ordinary cut-only import remains supported. Binary DXF source review requires an ASCII DXF saved from CAD because complete unsupported-object inventory is unavailable. The operator rule UI supports layer, color and linetype combinations; entity type is available in the model but not exposed as a rule condition in this version. Geometry and scale confidence stay separate. Native CAD rendering, actual machine cutting and operator engineering approval remain untested.