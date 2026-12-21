# Jyri Calculator

<!-- impeccable:product-schema 1 -->

## Platform

Windows desktop, WPF (.NET 8). This existing application is not a web surface.

## Users

Sheet-metal estimating and drawing-preparation operators. Jüri tests the calculator and its drawing cleaner.

## Product Purpose

Prepare sheet-material parts for calculation and cutting. The approved PDF/image feature extracts individual reviewed parts, scales them to millimetres and exports one DXF per part into thickness folders.

## Operating Context

An operator selects the correct complete view, checks or edits its outer contour and holes, confirms a proposed scale or supplies a measured length, and checks the part name, thickness and optional quantity. Multiple parts on a sheet have independent review state. Drawing content and OCR stay local.

## Capabilities and Constraints

The approved scope and acceptance criteria are in `docs/superpowers/specs/2026-10-20-image-to-dxf-design.md`. An automatically associated reliable dimension needs confirmation without retyping. Ambiguous input retains manual contour, scale and metadata entry. Missing quantity stays missing. Source files and earlier exports are preserved. Existing CAD cutting/engraving and output-folder workflows continue to use their current interfaces.

## Accessibility & Inclusion

The approved new workflow requires Estonian and English, keyboard operation, accessible control names and usable layouts at 125% and 150% display scaling.
