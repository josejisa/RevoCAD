"""RevoCAD Ultra-Low-Token AutoCAD MCP Server (Windows COM + Zero-SECURELOAD AutoLISP).

Design principles for minimal token footprint:
1. Only 5 consolidated batch tools (~650 tokens schema total vs ~36,000 in 240-tool servers).
2. Zero-SECURELOAD inline S-expression runner executes arbitrary AutoLISP synchronously.
3. Compact rounded JSON responses with deduplicated geometry and server-side CSV export.
"""

from __future__ import annotations

import csv
import json
import math
import os
import re
import sys
import tempfile
import time
import uuid
from typing import Any, Dict, List, Optional

try:
    from mcp.server.fastmcp import FastMCP
except ImportError:  # pragma: no cover - fallback for standalone fastmcp package
    from fastmcp import FastMCP  # type: ignore

try:
    import pythoncom
    import win32com.client
except ImportError:  # pragma: no cover - allows syntax/import inspection off-Windows
    pythoncom = None  # type: ignore
    win32com = None  # type: ignore


mcp = FastMCP("revocad-autocad")

JOB_DIR = os.path.join(tempfile.gettempdir(), "revocad_mcp")
ACAD_PROGIDS = (
    "AutoCAD.Application",
    "AutoCAD.Application.26",
    "AutoCAD.Application.25",
    "AutoCAD.Application.24",
)
RPC_RETRY_CODES = (-2147418111, -2147417846)  # RPC_E_CALL_REJECTED, RPC_E_SERVERCALL_RETRYLATER


def _ensure_job_dir() -> str:
    os.makedirs(JOB_DIR, exist_ok=True)
    return JOB_DIR


def _round_compact(obj: Any) -> Any:
    if isinstance(obj, float):
        if math.isnan(obj) or math.isinf(obj):
            return 0.0
        r = round(obj, 4)
        return 0 if r == 0 else (int(r) if r == int(r) else r)
    if isinstance(obj, list):
        return [_round_compact(x) for x in obj]
    if isinstance(obj, dict):
        return {k: _round_compact(v) for k, v in obj.items() if v is not None and v != ""}
    return obj


def _compact_json(data: Any) -> str:
    return json.dumps(_round_compact(data), ensure_ascii=False, separators=(",", ":"))


def _com_call(fn, *args, retries: int = 18, delay: float = 0.08):
    last_err = None
    for _ in range(retries):
        try:
            return fn(*args)
        except Exception as exc:  # noqa: BLE001
            hresult = getattr(exc, "hresult", None)
            if hresult is None and getattr(exc, "args", None):
                hresult = exc.args[0] if isinstance(exc.args[0], int) else None
            if hresult in RPC_RETRY_CODES:
                last_err = exc
                time.sleep(delay)
                continue
            raise
    raise RuntimeError(f"AutoCAD COM busy after {retries} retries: {last_err}")


def _get_acad_doc():
    if win32com is None or pythoncom is None:
        raise RuntimeError(
            "This AutoCAD MCP server requires Windows with pywin32 installed (pip install pywin32)."
        )
    pythoncom.CoInitialize()
    app = None
    for progid in ACAD_PROGIDS:
        try:
            app = win32com.client.GetActiveObject(progid)
            if app is not None:
                break
        except Exception:
            continue
    if app is None:
        raise RuntimeError(
            "No running AutoCAD instance found. Open AutoCAD with your drawing first."
        )
    try:
        doc = _com_call(lambda: app.ActiveDocument)
    except Exception as exc:
        raise RuntimeError(f"AutoCAD is running without an active drawing: {exc}") from exc
    if doc is None:
        raise RuntimeError("AutoCAD has no active document open.")
    return app, doc


def _escape_lisp_str(value: str) -> str:
    s = str(value or "")
    s = s.replace("\\", "\\\\").replace('"', '\\"').replace("\r", "").replace("\n", "\\n").replace("\t", "\\t")
    return f'"{s}"'


def _normalize_lisp_single_line(src: str) -> str:
    """Strip ';' comments and collapse top-level whitespace/newlines safely outside strings."""
    out: List[str] = []
    in_str = False
    escaped = False
    i = 0
    n = len(src)
    while i < n:
        ch = src[i]
        if in_str:
            if escaped:
                out.append(ch)
                escaped = False
            elif ch == "\\":
                out.append(ch)
                escaped = True
            elif ch == '"':
                out.append(ch)
                in_str = False
            elif ch == "\r":
                pass
            elif ch == "\n":
                out.append("\\n")
            else:
                out.append(ch)
        else:
            if ch == ";":
                while i < n and src[i] != "\n":
                    i += 1
                out.append(" ")
                continue
            if ch == '"':
                out.append(ch)
                in_str = True
            elif ch in ("\r", "\n", "\t"):
                out.append(" ")
            else:
                out.append(ch)
        i += 1
    return re.sub(r" {2,}", " ", "".join(out)).strip()


def _split_top_level_forms(src: str) -> List[str]:
    """Split normalized AutoLISP code into top-level S-expression lines."""
    norm = _normalize_lisp_single_line(src)
    forms: List[str] = []
    depth = 0
    in_str = False
    escaped = False
    start = -1
    for i, ch in enumerate(norm):
        if in_str:
            if escaped:
                escaped = False
            elif ch == "\\":
                escaped = True
            elif ch == '"':
                in_str = False
            continue
        if ch == '"':
            in_str = True
            if depth == 0 and start == -1:
                start = i
        elif ch == "(":
            if depth == 0:
                start = i
            depth += 1
        elif ch == ")":
            depth -= 1
            if depth == 0 and start != -1:
                forms.append(norm[start : i + 1])
                start = -1
    if start != -1:
        forms.append(norm[start:].strip())
    return [f for f in forms if f]


# Compact shared AutoLISP helper library (each form emitted as a single line, zero SECURELOAD)
_LISP_RUNTIME = r"""
(vl-load-com)
(defun _revo_jstr (s / out ch)
  (if (not s) (setq s ""))
  (setq out "\"")
  (foreach ch (vl-string->list (vl-princ-to-string s))
    (cond
      ((= ch 34) (setq out (strcat out "\\\"")))
      ((= ch 92) (setq out (strcat out "\\\\")))
      ((= ch 10) (setq out (strcat out "\\n")))
      ((= ch 13) (setq out out))
      ((= ch 9)  (setq out (strcat out "\\t")))
      ((< ch 32) (setq out (strcat out " ")))
      (T (setq out (strcat out (chr ch))))
    )
  )
  (strcat out "\"")
)
(defun _revo_num (x) (rtos (float x) 2 4))
(defun _revo_pt2 (p) (strcat "[" (_revo_num (car p)) "," (_revo_num (cadr p)) "]"))
(defun _revo_pt3 (p) (strcat "[" (_revo_num (car p)) "," (_revo_num (cadr p)) "," (_revo_num (cond ((caddr p)) (T 0.0))) "]"))
(defun _revo_bbox (ent / obj res mn mx p1 p2)
  (setq obj (vlax-ename->vla-object ent))
  (setq res (vl-catch-all-apply (quote vla-getboundingbox) (list obj (quote mn) (quote mx))))
  (if (vl-catch-all-error-p res)
    nil
    (list (vlax-safearray->list mn) (vlax-safearray->list mx))
  )
)
(defun _revo_write (path txt / fh)
  (setq fh (open path "w"))
  (if fh (progn (write-line txt fh) (close fh)))
)
"""


def _run_lisp_job(
    body_forms: List[str],
    timeout_s: float = 25.0,
    cancel_active: bool = False,
) -> Dict[str, Any]:
    """Execute AutoLISP forms synchronously via SendCommand + file handshake (zero SECURELOAD)."""
    _app, doc = _get_acad_doc()

    cmdactive = int(_com_call(lambda: doc.GetVariable("CMDACTIVE")))
    if cmdactive > 0 and not cancel_active:
        raise RuntimeError(
            f"AutoCAD currently has an active command (CMDACTIVE={cmdactive}). Finish/ESC it or pass cancel_active=True."
        )

    job_dir = _ensure_job_dir()
    job_id = uuid.uuid4().hex[:10]
    lsp_path = os.path.join(job_dir, f"job_{job_id}.lsp").replace("\\", "/")
    out_path = os.path.join(job_dir, f"out_{job_id}.json").replace("\\", "/")
    done_path = os.path.join(job_dir, f"done_{job_id}.ok").replace("\\", "/")

    for p in (lsp_path, out_path, done_path):
        if os.path.exists(p):
            try:
                os.remove(p)
            except OSError:
                pass

    runtime_forms = _split_top_level_forms(_LISP_RUNTIME)
    user_forms: List[str] = []
    for raw in body_forms:
        user_forms.extend(_split_top_level_forms(raw))

    # Runner captures return JSON string of (_revo_job) and protects CMDECHO / DIMZIN / *error*
    runner = f"""
(defun _revo_run_safe ( / _old_ce _old_dz _old_err _res)
  (setq _old_ce (getvar "CMDECHO"))
  (setq _old_dz (getvar "DIMZIN"))
  (setq _old_err *error*)
  (defun *error* (msg)
    (setvar "CMDECHO" _old_ce)
    (setvar "DIMZIN" _old_dz)
    (setq *error* _old_err)
    (_revo_write {_escape_lisp_str(out_path)} (strcat "{{\\"ok\\":false,\\"error\\":" (_revo_jstr msg) "}}"))
    (_revo_write {_escape_lisp_str(done_path)} "ERR")
    (princ)
  )
  (setvar "CMDECHO" 0)
  (setvar "DIMZIN" 0)
  (setq _res (_revo_job))
  (setvar "CMDECHO" _old_ce)
  (setvar "DIMZIN" _old_dz)
  (setq *error* _old_err)
  (_revo_write {_escape_lisp_str(out_path)} (if (= (type _res) (quote STR)) _res "{{\\"ok\\":true}}"))
  (_revo_write {_escape_lisp_str(done_path)} "OK")
  (princ)
)
(_revo_run_safe)
"""
    all_lines = runtime_forms + user_forms + _split_top_level_forms(runner)

    try:
        with open(lsp_path, "w", encoding="utf-8") as fh:
            for line in all_lines:
                fh.write(line + "\n")

        prefix = "\x03\x03" if cancel_active and cmdactive > 0 else ""
        # Uses (open) + (eval (read _rl)) so AutoCAD NEVER checks SECURELOAD/TRUSTEDPATHS
        inline_cmd = (
            f'{prefix}(progn (setq _rf (open "{lsp_path}" "r")) '
            f'(while (setq _rl (read-line _rf)) (if (/= _rl "") (eval (read _rl)))) '
            f'(close _rf) (princ))\n'
        )
        t0 = time.perf_counter()
        _com_call(doc.SendCommand, inline_cmd)

        deadline = t0 + max(1.0, timeout_s)
        while not os.path.exists(done_path):
            if time.perf_counter() > deadline:
                raise TimeoutError(
                    f"AutoCAD did not finish within {timeout_s:.1f}s. Check if a modal dialog is open in AutoCAD."
                )
            time.sleep(0.025)

        # Wait briefly until out_path is readable/flushed
        raw_out = ""
        for _ in range(20):
            if os.path.exists(out_path):
                with open(out_path, "r", encoding="utf-8", errors="replace") as f:
                    raw_out = f.read().strip()
                if raw_out:
                    break
            time.sleep(0.015)

        elapsed_ms = round((time.perf_counter() - t0) * 1000.0, 1)
        if not raw_out:
            return {"ok": False, "error": "Empty response from AutoCAD", "elapsed_ms": elapsed_ms}
        try:
            parsed = json.loads(raw_out)
        except json.JSONDecodeError as je:
            return {
                "ok": False,
                "error": f"Invalid JSON from AutoCAD: {je}",
                "raw": raw_out[:500],
                "elapsed_ms": elapsed_ms,
            }
        if isinstance(parsed, dict):
            parsed.setdefault("elapsed_ms", elapsed_ms)
        return parsed
    finally:
        for p in (lsp_path, out_path, done_path):
            try:
                if os.path.exists(p):
                    os.remove(p)
            except OSError:
                pass


@mcp.tool()
def cad_status() -> str:
    """Return active DWG name, units, active space/layer, selection count, and CMDACTIVE."""
    lisp = """
(defun _revo_job ( / ss_i cnt doc spc)
  (setq doc (vla-get-activedocument (vlax-get-acad-object)))
  (setq ss_i (ssget "_I"))
  (setq cnt (if ss_i (sslength ss_i) 0))
  (setq spc (if (= (vla-get-activespace doc) 1) "Model" (getvar "CTAB")))
  (strcat
    "{\\"ok\\":true"
    ",\\"doc\\":" (_revo_jstr (getvar "DWGNAME"))
    ",\\"dir\\":" (_revo_jstr (getvar "DWGPREFIX"))
    ",\\"space\\":" (_revo_jstr spc)
    ",\\"layer\\":" (_revo_jstr (getvar "CLAYER"))
    ",\\"insunits\\":" (itoa (getvar "INSUNITS"))
    ",\\"lunits\\":" (itoa (getvar "LUNITS"))
    ",\\"pickfirst\\":" (itoa cnt)
    ",\\"cmdactive\\":" (itoa (getvar "CMDACTIVE"))
    "}"
  )
)
"""
    return _compact_json(_run_lisp_job([lisp], timeout_s=10.0))


@mcp.tool()
def cad_scan(
    scope: str = "pickfirst",
    handles: Optional[List[str]] = None,
    layer: Optional[str] = None,
    box: Optional[List[float]] = None,
    detail: str = "summary",
    max_items: int = 120,
) -> str:
    """Batch-read entities in 1 call. scope: pickfirst|space|window|handles; detail: summary|geometry."""
    scope_l = (scope or "pickfirst").strip().lower()
    detail_l = (detail or "summary").strip().lower()
    cap = max(1, min(1000, int(max_items)))

    if scope_l == "handles":
        h_list = " ".join(_escape_lisp_str(h) for h in (handles or []))
        ss_builder = f'(setq _ss (ssadd)) (foreach h (list {h_list}) (if (and (setq _e (handent h)) (entget _e)) (ssadd _e _ss)))'
    elif scope_l == "window" and box and len(box) >= 4:
        flt = f'(list (cons 8 {_escape_lisp_str(layer)}))' if layer else "nil"
        ss_builder = (
            f'(setq _ss (ssget "_C" (list {float(box[0])} {float(box[1])}) '
            f'(list {float(box[2])} {float(box[3])}) {flt}))'
        )
    elif scope_l == "space":
        if layer:
            ss_builder = f'(setq _ss (ssget "_X" (list (cons 410 (getvar "CTAB")) (cons 8 {_escape_lisp_str(layer)}))))'
        else:
            ss_builder = '(setq _ss (ssget "_X" (list (cons 410 (getvar "CTAB")))))'
    else:
        ss_builder = '(setq _ss (ssget "_I"))'

    is_geo = "T" if detail_l == "geometry" else "nil"

    lisp = f"""
(defun _revo_poly_pts (ed ent / pts item)
  (setq pts "")
  (foreach item ed
    (if (= (car item) 10)
      (setq pts (strcat pts (if (= pts "") "" ",") (_revo_pt2 (trans (cdr item) ent 0))))
    )
  )
  (strcat "[" pts "]")
)
(defun _revo_ent_json (ent want_geo / ed etyp h lyr bb mn mx sx sy sz extra)
  (setq ed (entget ent))
  (setq etyp (cdr (assoc 0 ed)))
  (setq h (cdr (assoc 5 ed)))
  (setq lyr (cdr (assoc 8 ed)))
  (setq bb (_revo_bbox ent))
  (setq extra "")
  (if want_geo
    (cond
      ((= etyp "LINE")
        (setq extra (strcat ",\\"p1\\":" (_revo_pt2 (cdr (assoc 10 ed))) ",\\"p2\\":" (_revo_pt2 (cdr (assoc 11 ed))))))
      ((= etyp "CIRCLE")
        (setq extra (strcat ",\\"c\\":" (_revo_pt2 (trans (cdr (assoc 10 ed)) ent 0)) ",\\"r\\":" (_revo_num (cdr (assoc 40 ed))))))
      ((= etyp "ARC")
        (setq extra (strcat ",\\"c\\":" (_revo_pt2 (trans (cdr (assoc 10 ed)) ent 0)) ",\\"r\\":" (_revo_num (cdr (assoc 40 ed))) ",\\"a1\\":" (_revo_num (cdr (assoc 50 ed))) ",\\"a2\\":" (_revo_num (cdr (assoc 51 ed))))))
      ((= etyp "ELLIPSE")
        (setq extra (strcat ",\\"c\\":" (_revo_pt2 (cdr (assoc 10 ed))) ",\\"m\\":" (_revo_pt2 (cdr (assoc 11 ed))) ",\\"ratio\\":" (_revo_num (cdr (assoc 40 ed))))))
      ((= etyp "LWPOLYLINE")
        (setq extra (strcat ",\\"closed\\":" (if (= 1 (logand 1 (cond ((cdr (assoc 70 ed))) (T 0)))) "true" "false") ",\\"pts\\":" (_revo_poly_pts ed ent))))
      ((= etyp "DIMENSION")
        (setq extra (strcat
          ",\\"val\\":" (_revo_num (cond ((cdr (assoc 42 ed))) (T 0.0)))
          ",\\"ovr\\":" (_revo_jstr (cond ((cdr (assoc 1 ed))) (T "")))
          ",\\"loc\\":" (_revo_pt2 (cdr (assoc 10 ed)))
          (if (assoc 13 ed) (strcat ",\\"p1\\":" (_revo_pt2 (cdr (assoc 13 ed)))) "")
          (if (assoc 14 ed) (strcat ",\\"p2\\":" (_revo_pt2 (cdr (assoc 14 ed)))) "")
        )))
      ((or (= etyp "TEXT") (= etyp "MTEXT"))
        (setq extra (strcat ",\\"txt\\":" (_revo_jstr (cond ((cdr (assoc 1 ed))) (T ""))) ",\\"pos\\":" (_revo_pt2 (cdr (assoc 10 ed))))))
      ((= etyp "INSERT")
        (setq extra (strcat ",\\"blk\\":" (_revo_jstr (cdr (assoc 2 ed))) ",\\"pos\\":" (_revo_pt2 (cdr (assoc 10 ed))))))
    )
  )
  (if bb
    (progn
      (setq mn (car bb) mx (cadr bb))
      (setq sx (- (car mx) (car mn)) sy (- (cadr mx) (cadr mn)) sz (- (cond ((caddr mx)) (T 0.0)) (cond ((caddr mn)) (T 0.0))))
      (strcat "{{\\"h\\":" (_revo_jstr h) ",\\"t\\":" (_revo_jstr etyp) ",\\"l\\":" (_revo_jstr lyr)
        ",\\"box\\":[" (_revo_num (car mn)) "," (_revo_num (cadr mn)) "," (_revo_num (cond ((caddr mn)) (T 0.0))) "," (_revo_num (car mx)) "," (_revo_num (cadr mx)) "," (_revo_num (cond ((caddr mx)) (T 0.0))) "]"
        ",\\"sz\\":[" (_revo_num sx) "," (_revo_num sy) "," (_revo_num sz) "]"
        extra "}}")
    )
    (strcat "{{\\"h\\":" (_revo_jstr h) ",\\"t\\":" (_revo_jstr etyp) ",\\"l\\":" (_revo_jstr lyr) extra "}}")
  )
)
(defun _revo_job ( / _ss _e _i _n _items _limit _sep)
  {ss_builder}
  (if (not _ss) (setq _ss (ssadd)))
  (setq _n (sslength _ss))
  (setq _limit (min _n {cap}))
  (setq _items "" _i 0 _sep "")
  (while (< _i _limit)
    (setq _e (ssname _ss _i))
    (setq _items (strcat _items _sep (_revo_ent_json _e {is_geo})))
    (setq _sep ",")
    (setq _i (1+ _i))
  )
  (strcat "{{\\"ok\\":true,\\"total\\":" (itoa _n) ",\\"count\\":" (itoa _limit) ",\\"items\\":[" _items "]}}")
)
"""
    res = _run_lisp_job([lisp], timeout_s=20.0)
    if res.get("ok") and detail_l == "summary" and isinstance(res.get("items"), list):
        res["items"].sort(key=lambda it: (it.get("box", [0])[0], -it.get("box", [0, 0])[1]))
    return _compact_json(res)


@mcp.tool()
def cad_exec(
    lisp: Optional[str] = None,
    commands: Optional[List[Any]] = None,
    cancel_active: bool = False,
    timeout_s: float = 30.0,
) -> str:
    """Execute AutoLISP code and/or native AutoCAD command tokens synchronously; returns created handles."""
    cmd_part = ""
    if commands:
        tokens: List[str] = []
        for tok in commands:
            if tok is None or tok == "":
                tokens.append('""')
            elif isinstance(tok, (int, float)):
                tokens.append(_revo_lisp_num(tok))
            elif isinstance(tok, list):
                pts = " ".join(_revo_lisp_num(c) for c in tok[:3])
                tokens.append(f"(list {pts})")
            else:
                tokens.append(_escape_lisp_str(str(tok)))
        cmd_part = f'(command {" ".join(tokens)})'

    user_part = lisp.strip() if lisp and lisp.strip() else ""

    wrapper = f"""
(defun _revo_collect_after (prev_ent / cur hs sep)
  (setq hs "" sep "")
  (setq cur (if prev_ent (entnext prev_ent) (entnext)))
  (while cur
    (setq hs (strcat hs sep (_revo_jstr (cdr (assoc 5 (entget cur))))))
    (setq sep ",")
    (setq cur (entnext cur))
  )
  (strcat "[" hs "]")
)
(defun _revo_job ( / _last _val _created)
  (setq _last (entlast))
  (setq _val nil)
  {cmd_part}
  {f"(setq _val (progn {user_part}))" if user_part else ""}
  (setq _created (_revo_collect_after _last))
  (strcat "{{\\"ok\\":true,\\"result\\":" (_revo_jstr _val) ",\\"created\\":" _created "}}")
)
"""
    return _compact_json(_run_lisp_job([wrapper], timeout_s=timeout_s, cancel_active=cancel_active))


def _revo_lisp_num(v: float) -> str:
    return f"{float(v):.6f}".rstrip("0").rstrip(".") or "0"


@mcp.tool()
def cad_annotate(
    dims: Optional[List[Dict[str, Any]]] = None,
    overrides: Optional[List[Dict[str, str]]] = None,
    texts: Optional[List[Dict[str, Any]]] = None,
    layer: str = "DIM",
) -> str:
    """Batch-create dims (type: H|V|A|D|R, p1, p2, loc, text) + overrides ([{handle,text}]) + texts in 1 call."""
    dim_forms: List[str] = []
    for d in dims or []:
        dtype = str(d.get("type", "H")).upper()
        p1 = d.get("p1", [0.0, 0.0])
        p2 = d.get("p2", [0.0, 0.0])
        loc = d.get("loc", [0.0, 0.0])
        txt = d.get("text")
        dlyr = str(d.get("layer") or layer or "DIM")
        txt_set = f'(if (not (vl-catch-all-error-p _do)) (vla-put-textoverride _do {_escape_lisp_str(str(txt))}))' if txt is not None else ""
        lyr_set = f'(if (not (vl-catch-all-error-p _do)) (vla-put-layer _do {_escape_lisp_str(dlyr)}))'

        if dtype == "A":
            call = (
                f'(setq _do (vl-catch-all-apply (quote vla-adddimaligned) '
                f'(list _spc (vlax-3d-point {_revo_lisp_num(p1[0])} {_revo_lisp_num(p1[1])} 0.0) '
                f'(vlax-3d-point {_revo_lisp_num(p2[0])} {_revo_lisp_num(p2[1])} 0.0) '
                f'(vlax-3d-point {_revo_lisp_num(loc[0])} {_revo_lisp_num(loc[1])} 0.0))))'
            )
        elif dtype == "D":
            c = d.get("center", p1)
            r = float(d.get("radius", 0.5))
            ang = float(d.get("angle_deg", 45.0)) * math.pi / 180.0
            c1x = float(c[0]) - r * math.cos(ang)
            c1y = float(c[1]) - r * math.sin(ang)
            c2x = float(c[0]) + r * math.cos(ang)
            c2y = float(c[1]) + r * math.sin(ang)
            ldr = float(d.get("leader", max(0.2, r * 0.5)))
            call = (
                f'(setq _do (vl-catch-all-apply (quote vla-adddimdiametric) '
                f'(list _spc (vlax-3d-point {_revo_lisp_num(c1x)} {_revo_lisp_num(c1y)} 0.0) '
                f'(vlax-3d-point {_revo_lisp_num(c2x)} {_revo_lisp_num(c2y)} 0.0) {_revo_lisp_num(ldr)})))'
            )
        elif dtype == "R":
            c = d.get("center", p1)
            r = float(d.get("radius", 0.5))
            ang = float(d.get("angle_deg", 45.0)) * math.pi / 180.0
            px = float(c[0]) + r * math.cos(ang)
            py = float(c[1]) + r * math.sin(ang)
            ldr = float(d.get("leader", max(0.2, r * 0.5)))
            call = (
                f'(setq _do (vl-catch-all-apply (quote vla-adddimradial) '
                f'(list _spc (vlax-3d-point {_revo_lisp_num(c[0])} {_revo_lisp_num(c[1])} 0.0) '
                f'(vlax-3d-point {_revo_lisp_num(px)} {_revo_lisp_num(py)} 0.0) {_revo_lisp_num(ldr)})))'
            )
        else:
            rot = 0.0 if dtype == "H" else math.pi * 0.5
            if "angle_deg" in d:
                rot = float(d["angle_deg"]) * math.pi / 180.0
            call = (
                f'(setq _do (vl-catch-all-apply (quote vla-adddimrotated) '
                f'(list _spc (vlax-3d-point {_revo_lisp_num(p1[0])} {_revo_lisp_num(p1[1])} 0.0) '
                f'(vlax-3d-point {_revo_lisp_num(p2[0])} {_revo_lisp_num(p2[1])} 0.0) '
                f'(vlax-3d-point {_revo_lisp_num(loc[0])} {_revo_lisp_num(loc[1])} 0.0) {_revo_lisp_num(rot)})))'
            )

        dim_forms.append(
            f'(_revo_ensure_layer _doc {_escape_lisp_str(dlyr)}) {call} {txt_set} {lyr_set} '
            f'(if (not (vl-catch-all-error-p _do)) (setq _dc (1+ _dc)))'
        )

    ovr_forms: List[str] = []
    for ov in overrides or []:
        h = str(ov.get("handle", "")).strip()
        txt = str(ov.get("text", "<>"))
        if not h:
            continue
        ovr_forms.append(
            f'(if (and (setq _e (handent {_escape_lisp_str(h)})) (entget _e)) '
            f'(progn (vla-put-textoverride (vlax-ename->vla-object _e) {_escape_lisp_str(txt)}) (setq _oc (1+ _oc))))'
        )

    txt_forms: List[str] = []
    for tx in texts or []:
        pos = tx.get("pos", [0.0, 0.0])
        val = str(tx.get("text", ""))
        th = float(tx.get("h", 0.12))
        tlyr = str(tx.get("layer") or layer or "DIM")
        txt_forms.append(
            f'(_revo_ensure_layer _doc {_escape_lisp_str(tlyr)}) '
            f'(setq _to (vla-addtext _spc {_escape_lisp_str(val)} (vlax-3d-point {_revo_lisp_num(pos[0])} {_revo_lisp_num(pos[1])} 0.0) {_revo_lisp_num(th)})) '
            f'(vla-put-layer _to {_escape_lisp_str(tlyr)}) (setq _tc (1+ _tc))'
        )

    lisp = f"""
(defun _revo_ensure_layer (doc name)
  (if (and name (/= name "") (not (tblsearch "LAYER" name)))
    (vla-add (vla-get-layers doc) name)
  )
)
(defun _revo_job ( / _doc _spc _dc _oc _tc _do _to _e)
  (setq _doc (vla-get-activedocument (vlax-get-acad-object)))
  (setq _spc (if (= (vla-get-activespace _doc) 1) (vla-get-modelspace _doc) (vla-get-paperspace _doc)))
  (setq _dc 0 _oc 0 _tc 0)
  {" ".join(dim_forms)}
  {" ".join(ovr_forms)}
  {" ".join(txt_forms)}
  (strcat "{{\\"ok\\":true,\\"dims_created\\":" (itoa _dc) ",\\"overrides_updated\\":" (itoa _oc) ",\\"texts_created\\":" (itoa _tc) "}}")
)
"""
    return _compact_json(_run_lisp_job([lisp], timeout_s=25.0))


def _extract_var_from_override(ovr: str) -> str:
    s = (ovr or "").strip()
    if not s:
        return ""
    # Strip trailing AutoCAD measured token <> and separators (=, :)
    s = re.sub(r"<>.*$", "", s).strip()
    s = re.sub(r"[=:\-\s]+$", "", s).strip()
    return s


@mcp.tool()
def cad_revit_csv(
    csv_path: str,
    rows: Optional[List[Dict[str, Any]]] = None,
    from_boxes: Optional[List[Dict[str, Any]]] = None,
    key_col: str = "ND",
    key_type: str = "length",
    key_unit: str = "inches",
    default_dim_type: str = "length",
    default_dim_unit: str = "inches",
    param_specs: Optional[Dict[str, Dict[str, str]]] = None,
    merge_existing: bool = True,
) -> str:
    """Write or update a Revit Lookup CSV (UTF-8 BOM, Name##type##unit) from rows or directly from DWG view boxes."""
    specs = param_specs or {}
    collected_rows: List[Dict[str, Any]] = list(rows or [])

    if from_boxes:
        for entry in from_boxes:
            box = entry.get("box")
            if not box or len(box) < 4:
                continue
            scan = json.loads(
                cad_scan(scope="window", box=box, detail="geometry", max_items=300)
            )
            if not scan.get("ok"):
                return _compact_json(scan)
            row_dict: Dict[str, Any] = {
                "_row_name": str(entry.get("name", "")),
                key_col: entry.get("key", ""),
            }
            for item in scan.get("items", []):
                if item.get("t") != "DIMENSION":
                    continue
                var_name = _extract_var_from_override(str(item.get("ovr", "")))
                if not var_name:
                    continue
                row_dict[var_name] = item.get("val", 0.0)
            collected_rows.append(row_dict)

    if not collected_rows:
        return _compact_json({"ok": False, "error": "Provide rows or from_boxes with dimensions."})

    # Discover ordered parameter columns (principal key_col first, then alphabetical/encountered params)
    param_names: List[str] = [key_col] if key_col else []
    for r in collected_rows:
        for k in r.keys():
            if k in ("_row_name", key_col):
                continue
            if k not in param_names:
                param_names.append(k)

    def _fmt_header(col: str) -> str:
        if col == key_col:
            t, u = key_type, key_unit
        else:
            sp = specs.get(col, {})
            t = sp.get("type", default_dim_type)
            u = sp.get("unit", default_dim_unit)
        return f"{col}##{t}##{u}"

    existing_headers: List[str] = []
    existing_rows: List[List[str]] = []
    if merge_existing and os.path.exists(csv_path):
        with open(csv_path, "r", encoding="utf-8-sig", newline="") as fh:
            reader = list(csv.reader(fh))
            if reader:
                existing_headers = reader[0]
                existing_rows = reader[1:]

    # Map normalized header prefix (name before ##) -> full header
    if existing_headers:
        headers = list(existing_headers)
        existing_prefixes = [h.split("##", 1)[0] for h in headers]
        for p in param_names:
            if p not in existing_prefixes:
                headers.append(_fmt_header(p))
                existing_prefixes.append(p)
    else:
        headers = [""] + [_fmt_header(p) for p in param_names]
        existing_prefixes = [""] + param_names

    col_index = {pref: idx for idx, pref in enumerate(existing_prefixes)}
    key_idx = col_index.get(key_col, 1 if len(headers) > 1 else 0)

    # Pad existing rows to match header count
    table_rows: List[List[str]] = []
    for er in existing_rows:
        padded = list(er) + [""] * max(0, len(headers) - len(er))
        table_rows.append(padded[: len(headers)])

    updated_count = 0
    added_count = 0
    for r in collected_rows:
        kval = str(r.get(key_col, "")).strip()
        rname = str(r.get("_row_name", "")).strip()
        match_idx = None
        for idx, trow in enumerate(table_rows):
            if kval and key_idx < len(trow) and trow[key_idx].strip() == kval:
                match_idx = idx
                break
            if not kval and rname and trow[0].strip() == rname:
                match_idx = idx
                break

        if match_idx is not None:
            trow = table_rows[match_idx]
            if rname:
                trow[0] = rname
            updated_count += 1
        else:
            trow = [""] * len(headers)
            trow[0] = rname
            table_rows.append(trow)
            added_count += 1

        for k, v in r.items():
            if k == "_row_name":
                continue
            ci = col_index.get(k)
            if ci is not None and ci < len(trow):
                trow[ci] = str(_round_compact(v))

    os.makedirs(os.path.dirname(os.path.abspath(csv_path)), exist_ok=True)
    with open(csv_path, "w", encoding="utf-8-sig", newline="") as fh:
        writer = csv.writer(fh)
        writer.writerow(headers)
        writer.writerows(table_rows)

    return _compact_json(
        {
            "ok": True,
            "path": os.path.abspath(csv_path),
            "columns": len(headers),
            "total_rows": len(table_rows),
            "added": added_count,
            "updated": updated_count,
        }
    )


if __name__ == "__main__":
    mcp.run()
