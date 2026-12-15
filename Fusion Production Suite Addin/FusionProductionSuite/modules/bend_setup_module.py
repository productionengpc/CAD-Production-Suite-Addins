"""Press-Brake Bend Setup Sheet & Operator Guide generator for Fusion Sheet Metal components."""
from __future__ import annotations
import html
import os
from typing import List

from core.fusion_scanner import ScannedComponent
from core.suite_core import SuiteSettings


def estimate_air_bend_tonnage(material: str, thickness_mm: float, bend_len_mm: float, v_die_mm: float) -> float:
    if thickness_mm <= 0 or bend_len_mm <= 0 or v_die_mm <= 0:
        return 0.0
    m = (material or "").lower()
    uts = 620.0 if any(k in m for k in ("stainless", "304", "316")) else (220.0 if "alum" in m else 420.0)
    return round((1.33 * uts * bend_len_mm * thickness_mm * thickness_mm) / (v_die_mm * 9810.0), 1)


def export_bend_setup_sheet_html(doc_name: str, components: List[ScannedComponent], settings: SuiteSettings, html_path: str) -> int:
    sm_parts = [c for c in components if c.category == "SheetMetal"]
    os.makedirs(os.path.dirname(html_path) or ".", exist_ok=True)
    cards: List[str] = []

    for c in sm_parts:
        v_die = max(6.0, round(c.thickness_mm * settings.v_die_multiplier, 0))
        min_flange = round(0.67 * v_die, 1)
        bends_sorted = sorted(c.bends, key=lambda b: b.length_mm)  # shortest outer flanges first heuristic
        rows = []
        max_tons = 0.0
        for step_idx, b in enumerate(bends_sorted, start=1):
            tons = estimate_air_bend_tonnage(c.material, c.thickness_mm, b.length_mm, v_die)
            max_tons = max(max_tons, tons)
            rows.append(
                f"<tr><td><strong>#{step_idx}</strong></td><td>B{b.index}</td><td>{b.angle_deg:.1f}° {b.direction}</td>"
                f"<td>{b.length_mm:.1f} mm</td><td>R{b.radius_mm:.1f}</td><td>V{v_die:.0f}</td><td>{tons:.1f} t</td></tr>"
            )
        rows_html = "".join(rows) or "<tr><td colspan='7'>Flat laser part (0 bends).</td></tr>"
        cards.append(
            f"<div class='card'><h2>{html.escape(c.part_number)} — {html.escape(c.part_name)} (Qty: {c.quantity})</h2>"
            f"<p>Material: <strong>{html.escape(c.material)}</strong> | Thickness: <strong>{c.thickness_mm:.2f} mm</strong> | "
            f"Flat Blank: <strong>{c.blank_length_mm:.1f} × {c.blank_width_mm:.1f} mm</strong> | "
            f"Recommended V-Die: <strong>V{v_die:.0f}</strong> (min flange {min_flange:.1f} mm) | Max Force: <strong>{max_tons:.1f} t</strong></p>"
            f"<table><thead><tr><th>Step</th><th>Bend ID</th><th>Angle / Dir</th><th>Bend Length</th><th>Inner R</th><th>V-Die</th><th>Est. Tonnage</th></tr></thead>"
            f"<tbody>{rows_html}</tbody></table></div>"
        )

    with open(html_path, "w", encoding="utf-8") as f:
        f.write(
            f"<!DOCTYPE html><html><head><meta charset='utf-8'><title>Bend Setup Sheets - {html.escape(doc_name)}</title>"
            "<style>body{font-family:'Barlow',sans-serif;background:#f8fafc;color:#0f172a;margin:24px;}h1,h2{color:#1b365d;}.card{background:#fff;border:1px solid #cbd5e1;border-left:5px solid #ea580c;border-radius:8px;padding:14px 18px;margin-bottom:18px;page-break-inside:avoid;}table{width:100%;border-collapse:collapse;font-size:13px;}th{background:#1b365d;color:#fff;padding:7px 10px;text-align:left;}td{padding:7px 10px;border-bottom:1px solid #e2e8f0;}</style></head><body>"
            f"<h1>Press-Brake Bend Sequence &amp; Setup Sheets: {html.escape(doc_name)}</h1>"
            f"{''.join(cards) or '<p>No Sheet Metal parts found in active design.</p>'}</body></html>"
        )
    return len(sm_parts)
