"""ECO Revision Baseline Snapshot, Geometry/BOM Diff, and Delta Laser DXF Packager for Fusion."""
from __future__ import annotations
import html
import json
import os
from datetime import datetime
from typing import Any, Dict, List, Tuple

from core.fusion_scanner import ScannedComponent
from core.suite_core import SuiteSettings, sanitize_filename
from core.xlsx_writer import SimpleXlsxWorkbook
from modules.dxf_etch_module import export_fusion_flat_dxf


def capture_snapshot(doc_name: str, rev_tag: str, components: List[ScannedComponent]) -> dict:
    return {
        "document_name": doc_name,
        "revision_tag": rev_tag or "REV_A",
        "captured_at": datetime.now().isoformat(timespec="minutes"),
        "parts": [
            {
                "part_number": c.part_number or c.part_name,
                "part_name": c.part_name,
                "category": c.category,
                "material": c.material,
                "thickness_mm": round(c.thickness_mm, 2),
                "blank_length_mm": round(c.blank_length_mm, 1),
                "blank_width_mm": round(c.blank_width_mm, 1),
                "cut_perimeter_mm": round(c.cut_perimeter_mm, 1),
                "bend_count": c.bend_count,
                "mass_kg": round(c.mass_kg, 4),
                "quantity": c.quantity,
                "finish": c.finish,
                "process_route": c.process_route,
            }
            for c in components
        ],
    }


def save_snapshot(snapshot: dict, path: str) -> None:
    os.makedirs(os.path.dirname(path) or ".", exist_ok=True)
    with open(path, "w", encoding="utf-8") as f:
        json.dump(snapshot, f, indent=2)


def load_snapshot(path: str) -> dict:
    with open(path, "r", encoding="utf-8") as f:
        return json.load(f)


def compare_snapshots(baseline: dict, current: dict) -> List[dict]:
    def key_of(p: dict) -> str:
        return f"{p.get('part_number','').strip().lower()}|{p.get('part_name','').strip().lower()}"

    old_map = {key_of(p): p for p in baseline.get("parts", [])}
    new_map = {key_of(p): p for p in current.get("parts", [])}
    rows: List[dict] = []

    for k, curr in new_map.items():
        if k not in old_map:
            rows.append({
                "status": "Added", "part_number": curr["part_number"], "part_name": curr["part_name"],
                "old_qty": 0, "new_qty": curr["quantity"], "summary": "NEW PART",
                "action": "RELEASE TO LASER / FAB", "recut": True,
            })
            continue
        prev = old_map[k]
        geo = []
        if prev.get("material", "").lower() != curr.get("material", "").lower():
            geo.append(f"Material: {prev['material']} -> {curr['material']}")
        if abs(prev.get("thickness_mm", 0) - curr.get("thickness_mm", 0)) > 0.05:
            geo.append(f"Thk: {prev['thickness_mm']} -> {curr['thickness_mm']}mm")
        if abs(prev.get("blank_length_mm", 0) - curr.get("blank_length_mm", 0)) > 0.5 or abs(prev.get("blank_width_mm", 0) - curr.get("blank_width_mm", 0)) > 0.5:
            geo.append(f"Blank: {prev['blank_length_mm']}x{prev['blank_width_mm']} -> {curr['blank_length_mm']}x{curr['blank_width_mm']}")
        if prev.get("bend_count", 0) != curr.get("bend_count", 0):
            geo.append(f"Bends: {prev['bend_count']} -> {curr['bend_count']}")
        if abs(prev.get("mass_kg", 0) - curr.get("mass_kg", 0)) > max(0.015, prev.get("mass_kg", 0) * 0.015):
            geo.append(f"Mass: {prev['mass_kg']} -> {curr['mass_kg']}kg")

        if geo:
            rows.append({
                "status": "GeometryModified", "part_number": curr["part_number"], "part_name": curr["part_name"],
                "old_qty": prev["quantity"], "new_qty": curr["quantity"], "summary": "; ".join(geo),
                "action": "SCRAP OLD / RE-CUT & RE-BEND", "recut": True,
            })
        elif prev["quantity"] != curr["quantity"]:
            diff = curr["quantity"] - prev["quantity"]
            rows.append({
                "status": "QuantityChanged", "part_number": curr["part_number"], "part_name": curr["part_name"],
                "old_qty": prev["quantity"], "new_qty": curr["quantity"], "summary": f"Qty {prev['quantity']} -> {curr['quantity']}",
                "action": f"CUT {diff} MORE" if diff > 0 else f"REDUCE BY {-diff}", "recut": diff > 0,
            })
        else:
            rows.append({
                "status": "Unchanged", "part_number": curr["part_number"], "part_name": curr["part_name"],
                "old_qty": prev["quantity"], "new_qty": curr["quantity"], "summary": "No change",
                "action": "Use existing stock", "recut": False,
            })

    for k, prev in old_map.items():
        if k not in new_map:
            rows.append({
                "status": "Removed", "part_number": prev["part_number"], "part_name": prev["part_name"],
                "old_qty": prev["quantity"], "new_qty": 0, "summary": "REMOVED FROM DESIGN",
                "action": "CANCEL / REMOVE FROM NEST", "recut": False,
            })
    return rows


def export_eco_diff_and_delta_dxfs(
    design: Any,
    baseline: dict,
    current: dict,
    components: List[ScannedComponent],
    out_folder: str,
    settings: SuiteSettings,
) -> Tuple[List[dict], int]:
    rows = compare_snapshots(baseline, current)
    os.makedirs(out_folder, exist_ok=True)
    doc_name = sanitize_filename(current.get("document_name", "Design"))

    wb = SimpleXlsxWorkbook()
    s = wb.add_sheet("ECO Revision Diff")
    s.set_headers("Status", "Part Number", "Part Name", "Old Qty", "New Qty", "What Changed", "Shop Action")
    html_rows = []
    for r in rows:
        if r["status"] == "Unchanged":
            continue
        kind = "success" if r["status"] == "Added" else ("error" if r["status"] == "Removed" else "warning")
        s.add_styled_row(kind, r["status"], r["part_number"], r["part_name"], r["old_qty"], r["new_qty"], r["summary"], r["action"])
        html_rows.append(
            f"<tr><td><b>{r['status']}</b></td><td>{html.escape(r['part_number'])}</td><td>{html.escape(r['part_name'])}</td>"
            f"<td>{r['old_qty']}</td><td>{r['new_qty']}</td><td>{html.escape(r['summary'])}</td><td><b>{html.escape(r['action'])}</b></td></tr>"
        )
    wb.save(os.path.join(out_folder, f"{doc_name}_ECO_Diff.xlsx"))

    with open(os.path.join(out_folder, f"{doc_name}_ECO_Diff.html"), "w", encoding="utf-8") as hf:
        hf.write(
            "<!DOCTYPE html><html><head><meta charset='utf-8'><style>body{font-family:'Barlow',sans-serif;background:#f8fafc;margin:24px;}h1{color:#1b365d;}table{width:100%;border-collapse:collapse;background:#fff;font-size:13px;}th{background:#1b365d;color:#fff;padding:8px;text-align:left;}td{padding:8px;border-bottom:1px solid #e2e8f0;}</style></head><body>"
            f"<h1>ECO Revision Diff: {html.escape(doc_name)} ({html.escape(baseline.get('revision_tag',''))} &rarr; {html.escape(current.get('revision_tag',''))})</h1>"
            f"<table><thead><tr><th>Status</th><th>Part Number</th><th>Part Name</th><th>Old Qty</th><th>New Qty</th><th>Details</th><th>Shop Action</th></tr></thead><tbody>{''.join(html_rows) or '<tr><td colspan=7>No changes detected.</td></tr>'}</tbody></table></body></html>"
        )

    # Export Delta DXFs for Added/Modified Sheet Metal parts
    recut_map = {f"{r['part_number'].lower()}|{r['part_name'].lower()}": r for r in rows if r["recut"]}
    dxf_exported = 0
    if design is not None:
        for c in components:
            if c.category != "SheetMetal" or not c.has_flat_pattern:
                continue
            k = f"{(c.part_number or c.part_name).lower()}|{c.part_name.lower()}"
            if k not in recut_map:
                continue
            r = recut_map[k]
            qty = max(1, (r["new_qty"] - r["old_qty"]) if r["status"] == "QuantityChanged" else r["new_qty"])
            tag = "NEW" if r["status"] == "Added" else "MOD"
            dxf_path = os.path.join(out_folder, "Delta_Laser_DXF", f"{tag}_{sanitize_filename(c.part_name)}_{c.thickness_mm:.2f}mm_Qty{qty}.dxf")
            ok, _ = export_fusion_flat_dxf(design, c, dxf_path, settings, current.get("revision_tag", ""), qty)
            if ok:
                dxf_exported += 1
    return rows, dxf_exported
