# Material and thickness time additions
Approved in chat on 2026-10-19.
- Settings → Cutting time: a table of material group, thickness mm, time addition %, extra min/part.
- Populate available group/thickness pairs from material data, keeping saved rows for removed materials.
- One shared table applies to every machine and every cutting-time source.
- Per-piece time = base cutting time * (1 + percent / 100) + minutes_per_part; multiply by quantity only in the existing quantity calculation.
- Defaults are zero. Setup and human handling times are unchanged.
- Match trimmed material group case-insensitively and exact thickness (numerical tolerance 0.000001 mm), without interpolation or fallback to nearby thickness.
- Only finite positive thickness and finite nonnegative additions are accepted; reject duplicate pairs and invalid imports.
- Persist as settings.json cut_time_adjustments with material_group, thickness_mm, percent, minutes_per_part. Include normal settings export/import, settings package and shared cut-time settings.
- Show the addition separately in the calculation explanation; corrected times and costs propagate to exports.
- Preserve existing results and audit hashes with an empty or zero table.
- Estonian and English UI. Keep the existing application name, style and branding.
- Cleaner errors are a separate investigation awaiting a failing drawing and error message.
