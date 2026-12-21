# Existing calculator interface

The document-detail editor extends the existing Windows WPF application. Preserve the current visual system and native controls; the approved implementation plan fixes its composition and workflow.

Visual authority is `src/Calculaator.App/Themes/ThemeTokens.xaml`, the light/dark palettes, `ThemeService.cs` and existing drawing-preparation views. Use dynamic theme resources for surfaces and text. Keep the established system typography, blue action accent, compact form controls and spacing tokens. Do not introduce a new font, palette or decorative identity for this feature.

The detail workflow is an operating surface: a part list, a shared source-image/contour canvas, and the active part's editable fields and measurement evidence. Keep recovery actions close to the problem. Make selection, editing and calibration modes explicit. Geometry colours distinguish roles and selection in combination with text or line treatment. The source image remains readable in either application theme.

The confirmed window dimensions, minimum canvas area, localisation, keyboard and scaling requirements are recorded in Task 9 of the approved implementation plan. Verify the built interface in one batched inspection and one correction pass when needed.
