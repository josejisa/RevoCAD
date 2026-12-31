---
name: autocad-mcp-workflow
description: Ultra-low-token workflow for automating AutoCAD (solids, 2D views, batch dimensioning, and Revit Lookup CSV export) using the 5-tool revocad-autocad MCP server.
---

# AutoCAD MCP Low-Token Workflow (`revocad-autocad`)

Follow these rules to minimize tokens and roundtrips when operating live AutoCAD:

1. **Always inspect in 1 batch call:**
   - Start with `cad_status()` only if needed, or go straight to `cad_scan(scope="pickfirst", detail="summary")` (or `scope="window"` / `scope="space"`).
   - Sort variants left-to-right by `box[0]` (`minX`).

2. **Use native AutoCAD commands / AutoLISP in `cad_exec` for geometry work:**
   - Never recreate 2D geometry primitive-by-primitive from the LLM. Run one batch `cad_exec(lisp=...)` loop across all variants.
   - Avoid dialog-only commands (e.g., `FLATSHOT` opens a modal UI). Prefer command-line variants (`_-SECTIONPLANE`, `_-VIEW`, `_SOLPROF`, `_EXPLODE`, `vla-Copy`, `vla-Move`, `vla-Boolean`) or AutoLISP ActiveX inside `cad_exec`.

3. **Always scan 2D view geometry ONCE before dimensioning:**
   - Call `cad_scan(scope="window", box=[minX, minY, maxX, maxY], detail="geometry")` once per view (or one combined `cad_exec` script) to get exact snap points (`LINE`, `CIRCLE`, `ARC`, `ELLIPSE`, `LWPOLYLINE`) rounded to 4 decimals.
   - Place or update all dimensions across all variants in **1 single `cad_annotate(dims=[...], overrides=[...])` call**.

4. **Export Revit Lookup CSV directly on disk:**
   - Call `cad_revit_csv(csv_path=..., from_boxes=[...], key_col=..., key_type=..., key_unit=...)` so the MCP reads `DIMENSION` entities directly from AutoCAD and writes/merges the UTF-8 BOM Revit Lookup `.csv` (`Name##type##unit`) without echoing tables in chat.
