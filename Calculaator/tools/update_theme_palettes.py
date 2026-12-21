"""Regenerate WPF palette dictionaries from semantic color references in XAML.

Run only when UI colors are deliberately added; checked-in palette files are the runtime assets.

Jüri 03.11.2026: the palettes are no longer generated output. Since 27.10 they are curated by hand (dark text hierarchy,
AA greys, SystemColors overrides for WPF default templates, scroll bar and table header hover keys, comments), see also
tools/refresh_visual_palette.py. This script keeps existing values (also the {x:Static SystemColors.*} keys) but drops the
comments and rewrites literal colours in App.xaml, MainWindow.xaml and Views; edit Themes/Theme.Palette.*.xaml directly
and run tests/Theme.Contrast (contrast of the text/background pairs in both themes) afterwards.
"""
from __future__ import annotations

import colorsys
import re
from pathlib import Path
from xml.etree import ElementTree
from xml.sax.saxutils import escape

ROOT = Path(__file__).resolve().parents[1] / "src" / "Calculaator.App"
FILES = [ROOT / "App.xaml", ROOT / "MainWindow.xaml", *sorted((ROOT / "Views").glob("*.xaml"))]
BRUSH_PROPERTIES = {
    "Background", "Foreground", "BorderBrush", "Fill", "Stroke", "RowBackground",
    "AlternatingRowBackground", "HorizontalGridLinesBrush", "VerticalGridLinesBrush", "CaretBrush",
}
NAMED = {
    "BgBrush": ("#EDF3F7", "#111D29"),
    "PanelBrush": ("#FFFFFF", "#192839"),
    "Panel2Brush": ("#F4F8FB", "#203146"),
    "SidebarBrush": ("#F3F7FA", "#182737"),
    "SidebarActiveBrush": ("#E8F2F5", "#254357"),
    "SidebarHoverBrush": ("#EDF4F6", "#24394A"),
    "AccentBrush": ("#176A80", "#68C7DC"),
    "Accent2Brush": ("#124D60", "#226A7E"),
    "AccentLightBrush": ("#E8F2F5", "#284153"),
    "TextBrush": ("#111827", "#ECF2F8"),
    "Text2Brush": ("#374151", "#D0DBE6"),
    "MutedBrush": ("#506276", "#B3C3D2"),
    "BorderBrush": ("#BDCFDE", "#43596D"),
    "BorderFocusBrush": ("#176A80", "#69CEE0"),
    "SuccessBrush": ("#16A34A", "#6BDBA7"),
    "SuccessBgBrush": ("#DCFCE7", "#1C4039"),
    "WarningBrush": ("#D97706", "#F2BC77"),
    "WarningBgBrush": ("#FEF3C7", "#453826"),
    "DangerBrush": ("#DC2626", "#F09A9A"),
    "DangerBgBrush": ("#FEE2E2", "#452C35"),
    "RowAltBrush": ("#F9FBFE", "#203044"),
}


def dark_color(color: str, role: str) -> str:
    if color == "#FFFFFF" and role == "Foreground":
        return "#F8FAFC"
    red, green, blue = (int(color[i:i + 2], 16) / 255 for i in (1, 3, 5))
    hue, saturation, value = colorsys.rgb_to_hsv(red, green, blue)
    luminance = .2126 * red + .7152 * green + .0722 * blue
    if role == "Foreground":
        if saturation < .16:
            return "#EBF2F8" if luminance < .31 else "#B6C6D6" if luminance < .76 else "#A9BDCE"
        if hue < .08 or hue > .96:
            return "#F3A6AA"
        if .08 <= hue < .17:
            return "#F1C084"
        if .17 <= hue < .48:
            return "#74DEAA"
        if .48 <= hue < .73:
            return "#8BCBEB"
        return "#D3B8F4"
    if role == "BorderBrush" or role in {"Stroke", "HorizontalGridLinesBrush", "VerticalGridLinesBrush"}:
        if luminance > .72:
            return "#486075" if saturation < .22 else "#527C91"
        if luminance > .36:
            return "#5D8295"
        return color if luminance > .17 else "#40566A"
    if role == "CaretBrush":
        return "#85D9E7"
    # Background, Fill and row backgrounds. Dark canvases stay dark, while light cards form visible layers.
    if luminance < .25:
        return color
    if saturation > .24 and luminance < .69:
        if hue < .08 or hue > .96:
            return "#984D56"
        if hue < .17:
            return "#92602C"
        if hue < .48:
            return "#226C55"
        if hue < .73:
            return "#23677F"
        return "#625080"
    if saturation > .10 and luminance > .69:
        if hue < .09 or hue > .96:
            return "#42303A"
        if hue < .17:
            return "#463725"
        if hue < .47:
            return "#213F39"
        if hue < .75:
            return "#254055"
        return "#35334E"
    if luminance >= .97:
        return "#192839"
    if luminance >= .88:
        return "#213247"
    return "#293C50"


def light_color(color: str, role: str) -> str:
    if role == "Foreground":
        return {
            "#94A3B8": "#52667A", "#9CA3AF": "#536579", "#8B949E": "#536579",
            "#64748B": "#495E73", "#6B7280": "#4D5E70", "#475569": "#40556B",
        }.get(color, color)
    if role in {"BorderBrush", "Stroke", "HorizontalGridLinesBrush", "VerticalGridLinesBrush"}:
        return {
            "#E2E8F0": "#C2D0DD", "#E5E9F0": "#C8D5E1", "#E8EDF4": "#C7D4E0",
            "#D1D9E6": "#B9C9D8", "#EEF2F7": "#D2DDE7", "#EDF1F7": "#C8D6E2",
        }.get(color, color)
    if role == "Background":
        return {"#F9FBFE": "#F0F5F9", "#F7F9FC": "#ECF2F7", "#F4F7FB": "#EDF3F8"}.get(color, color)
    return color


entries: dict[str, tuple[str, str]] = {}
for name, pair in NAMED.items():
    entries[f"Theme.Named.{name}"] = pair
light_palette = ROOT / "Themes" / "Theme.Palette.Light.xaml"
dark_palette = ROOT / "Themes" / "Theme.Palette.Dark.xaml"
if light_palette.exists() and dark_palette.exists():
    namespace = "{http://schemas.microsoft.com/winfx/2006/xaml/presentation}"
    key_attribute = "{http://schemas.microsoft.com/winfx/2006/xaml}Key"
    light = {item.get(key_attribute): item.get("Color") for item in ElementTree.parse(light_palette).getroot().findall(namespace + "SolidColorBrush")}
    dark = {item.get(key_attribute): item.get("Color") for item in ElementTree.parse(dark_palette).getroot().findall(namespace + "SolidColorBrush")}
    entries.update({key: (value, dark[key]) for key, value in light.items()
                    if key in dark})


def replace_literal(match: re.Match[str]) -> str:
    attr, color = match.group(1), match.group(2).upper()
    if attr not in BRUSH_PROPERTIES:
        return match.group(0)
    role = "Background" if attr in {"RowBackground", "AlternatingRowBackground", "Fill"} else attr
    key = f"Theme.{role}.{color[1:]}"
    entries[key] = (light_color(color, role), dark_color(color, role))
    return f'{attr}="{{DynamicResource {key}}}"'


def replace_setter(match: re.Match[str]) -> str:
    prefix, prop, middle, color, suffix = match.groups()
    if prop not in BRUSH_PROPERTIES:
        return match.group(0)
    role = "Background" if prop in {"RowBackground", "AlternatingRowBackground", "Fill"} else prop
    color = color.upper()
    key = f"Theme.{role}.{color[1:]}"
    entries[key] = (light_color(color, role), dark_color(color, role))
    return prefix + prop + middle + "{DynamicResource " + key + "}" + suffix


for path in FILES:
    source = path.read_text(encoding="utf-8")
    # Named brushes have semantic values independent of their original literal values.
    for name in NAMED:
        source = source.replace("{StaticResource " + name + "}", "{DynamicResource Theme.Named." + name + "}")
    if path.name == "App.xaml":
        # Keep the old keys for code that calls FindResource; all XAML now uses theme keys.
        if "Themes/Theme.Palette.Light.xaml" not in source:
            source = source.replace("    <Application.Resources>\n", "    <Application.Resources>\n        <ResourceDictionary>\n            <ResourceDictionary.MergedDictionaries>\n                <ResourceDictionary Source=\"Themes/Theme.Palette.Light.xaml\"/>\n            </ResourceDictionary.MergedDictionaries>\n", 1)
            source = source.replace("    </Application.Resources>", "        </ResourceDictionary>\n    </Application.Resources>", 1)
    # Do not rewrite the Color property of existing brush declarations or gradients.
    source = re.sub(r'\b(Background|Foreground|BorderBrush|Fill|Stroke|RowBackground|AlternatingRowBackground|HorizontalGridLinesBrush|VerticalGridLinesBrush|CaretBrush)="(#[0-9A-Fa-f]{6})"', replace_literal, source)
    source = re.sub(r'(<Setter\s+Property=")(\w+)("\s+Value=")(#[0-9A-Fa-f]{6})(")', replace_setter, source)
    path.write_text(source, encoding="utf-8")

for theme in ("Light", "Dark"):
    output = ROOT / "Themes" / f"Theme.Palette.{theme}.xaml"
    rows = [
        '<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"',
        '                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">',
        '    <!-- Semantic brushes shared by all pages; generated by tools/update_theme_palettes.py. -->',
    ]
    for key, colors in sorted(entries.items()):
        color = colors[0 if theme == "Light" else 1]
        # Entries already carry their theme-specific values. Preserve the curated
        # palette rather than remapping its colours a second time.
        rows.append(f'    <SolidColorBrush x:Key="{escape(key)}" Color="{color}"/>')
    rows.append('</ResourceDictionary>')
    output.write_text("\n".join(rows) + "\n", encoding="utf-8")
print(f"Generated {len(entries)} shared theme brushes")
