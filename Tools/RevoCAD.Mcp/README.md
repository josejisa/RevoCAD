# RevoCAD AutoCAD MCP (`revocad-autocad`)

Ultra-low-token Model Context Protocol server for **live Autodesk AutoCAD (2021–2027)** on Windows via **COM + zero-`SECURELOAD` AutoLISP**.

## Why it uses ~50x fewer tokens
- **5 consolidated batch tools** (`cad_status`, `cad_scan`, `cad_exec`, `cad_annotate`, `cad_revit_csv`) instead of 240+ granular tools (~650 tokens schema overhead vs ~36,000 tokens).
- **In-process AutoLISP batch execution**: inspects hundreds of entities, runs native AutoCAD commands (`_-SECTIONPLANE`, `_EXPLODE`, etc.), creates/updates all dimensions (`A=<>`), and exports Revit Lookup `.csv` files directly on disk without per-entity roundtrips.
- **Zero `SECURELOAD` popups**: evaluates S-expressions via `(open)` + `(eval (read ...))` instead of `(load ...)`.

## Quick Setup (Windows)

> **Important:** Run Antigravity in a **local Windows session** (Antigravity App / IDE / CLI on your PC where AutoCAD is running), not a remote cloud sandbox.

### 1. Install dependencies (Python 3.10+)
```powershell
cd C:\Users\<TU_USUARIO>\source\repos\josejisa\RevoCAD\Tools\RevoCAD.Mcp
python -m venv .venv
.\.venv\Scripts\pip install -r requirements.txt
```

### 2. Register in Antigravity (`~/.gemini/config/mcp_config.json`)
In Antigravity App: **Plugins > Installed > MCP Servers > Copy Config File Path** (or edit `C:\Users\<TU_USUARIO>\.gemini\config\mcp_config.json`):

```json
{
  "mcpServers": {
    "revocad-autocad": {
      "command": "C:\\Users\\<TU_USUARIO>\\source\\repos\\josejisa\\RevoCAD\\Tools\\RevoCAD.Mcp\\.venv\\Scripts\\python.exe",
      "args": [
        "C:\\Users\\<TU_USUARIO>\\source\\repos\\josejisa\\RevoCAD\\Tools\\RevoCAD.Mcp\\server.py"
      ]
    }
  }
}
```

### 3. Open AutoCAD & verify
1. Open AutoCAD with your `.dwg` (make sure no modal dialog or active command is open).
2. In a local Antigravity chat, ask: *"Revisa el estado de AutoCAD con cad_status"*.

## Available Tools
1. `cad_status()` — Active DWG name, units, active space/layer, pickfirst selection count, `CMDACTIVE`.
2. `cad_scan(scope, handles, layer, box, detail, max_items)` — Batch-reads `pickfirst`, `space`, `window`, or `handles` (`summary` boxes or full `geometry`).
3. `cad_exec(lisp, commands, cancel_active, timeout_s)` — Executes AutoLISP and/or native AutoCAD command tokens synchronously and returns created entity handles.
4. `cad_annotate(dims, overrides, texts, layer)` — Batch-creates `H`/`V`/`A`/`D`/`R` dimensions, applies `TextOverride` (`A=<>`), and places labels in 1 call.
5. `cad_revit_csv(csv_path, rows, from_boxes, ...)` — Reads dimensions from view boxes or structured rows and writes/merges a UTF-8 BOM Revit Lookup `.csv` (`Name##type##unit`).
