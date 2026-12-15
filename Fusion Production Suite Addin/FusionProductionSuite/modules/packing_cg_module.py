"""Packing, Crating, Volume (CBM), Container Fit & Center-of-Gravity (CG) Rigging Sheet for Fusion."""
from __future__ import annotations
import html
import os
from dataclasses import dataclass
from typing import Any

from core.suite_core import SuiteSettings
from core.xlsx_writer import SimpleXlsxWorkbook


@dataclass
class PackingCgResult:
    doc_name: str
    prod_l: float
    prod_w: float
    prod_h: float
    net_mass_kg: float
    crate_l: float
    crate_w: float
    crate_h: float
    tare_kg: float
    gross_kg: float
    cbm: float
    cg_dx: float
    cg_dy: float
    cg_dz: float
    cg_max_pct: float
    unbalanced: bool
    carrier: str
    advisory: str


def compute_packing_cg(
    doc_name: str,
    dim_x_mm: float,
    dim_y_mm: float,
    dim_z_mm: float,
    net_mass_kg: float,
    cg_dx_mm: float,
    cg_dy_mm: float,
    cg_dz_mm: float,
    settings: SuiteSettings,
) -> PackingCgResult:
    l = round(max(1.0, dim_x_mm), 1)
    w = round(max(1.0, dim_y_mm), 1)
    h = round(max(1.0, dim_z_mm), 1)

    cl = round(l + 2 * settings.crate_side_clr_mm)
    cw = round(w + 2 * settings.crate_side_clr_mm)
    ch = round(h + settings.crate_top_clr_mm + settings.pallet_base_height_mm)
    tare = round(max(settings.min_crate_tare_kg, net_mass_kg * (settings.crate_tare_pct / 100.0)), 1)
    gross = round(net_mass_kg + tare, 1)
    cbm = round((cl / 1000.0) * (cw / 1000.0) * (ch / 1000.0), 3)

    off_x_pct = round(100.0 * abs(cg_dx_mm) / max(1.0, l), 1)
    off_y_pct = round(100.0 * abs(cg_dy_mm) / max(1.0, w), 1)
    max_pct = max(off_x_pct, off_y_pct)
    unbalanced = max_pct > settings.max_cg_offset_pct

    fmax, fmin = max(cl, cw), min(cl, cw)
    if fmax <= 1200 and fmin <= 800 and gross <= 1500:
        carrier = "Standard Euro Pallet (1200x800)"
    elif fmax <= 1200 and fmin <= 1000 and gross <= 2000:
        carrier = "ISO Industrial Pallet (1200x1000)"
    elif cl <= 5890 and cw <= 2340 and ch <= 2280 and gross <= 28000:
        carrier = "Custom Crate — Fits 20ft Container / Truck"
    else:
        carrier = "Oversized Crate — 40ft HC / Flatbed"

    advisory = (
        f"WARNING: Horizontal CG offset {max_pct:.1f}% exceeds {settings.max_cg_offset_pct:.0f}% — mark asymmetric lifting points!"
        if unbalanced else f"Balanced lifting CG (max horizontal offset {max_pct:.1f}%)."
    )
    return PackingCgResult(doc_name, l, w, h, round(net_mass_kg, 2), cl, cw, ch, tare, gross, cbm, round(cg_dx_mm, 1), round(cg_dy_mm, 1), round(cg_dz_mm, 1), max_pct, unbalanced, carrier, advisory)


def analyze_fusion_packing(design: Any, doc_name: str, settings: SuiteSettings) -> PackingCgResult:
    root = design.rootComponent
    bb = root.boundingBox
    dx = abs(bb.maxPoint.x - bb.minPoint.x) * 10.0
    dy = abs(bb.maxPoint.y - bb.minPoint.y) * 10.0
    dz = abs(bb.maxPoint.z - bb.minPoint.z) * 10.0
    mx = (bb.minPoint.x + bb.maxPoint.x) * 5.0
    my = (bb.minPoint.y + bb.maxPoint.y) * 5.0
    mz = (bb.minPoint.z + bb.maxPoint.z) * 5.0

    mass_kg = 0.0
    cg_dx = cg_dy = cg_dz = 0.0
    try:
        pp = root.physicalProperties
        mass_kg = float(pp.mass)
        com = pp.centerOfMass
        cg_dx = com.x * 10.0 - mx
        cg_dy = com.y * 10.0 - my
        cg_dz = com.z * 10.0 - mz
    except Exception:
        pass
    return compute_packing_cg(doc_name, dx, dy, dz, mass_kg, cg_dx, cg_dy, cg_dz, settings)


def export_packing_cg_outputs(res: PackingCgResult, xlsx_path: str, html_path: str) -> None:
    wb = SimpleXlsxWorkbook()
    s = wb.add_sheet("Packing & Lifting CG")
    s.set_headers("Parameter", "Value")
    s.add_row("Product", res.doc_name)
    s.add_row("Product Net L x W x H (mm)", f"{res.prod_l} x {res.prod_w} x {res.prod_h}")
    s.add_row("Net Mass (kg)", res.net_mass_kg)
    s.add_row("Crate Outer L x W x H (mm)", f"{res.crate_l:.0f} x {res.crate_w:.0f} x {res.crate_h:.0f}")
    s.add_row("Crate Tare (kg)", res.tare_kg)
    s.add_total_row("GROSS SHIPPING WEIGHT (kg)", res.gross_kg)
    s.add_row("Volume (CBM / m³)", res.cbm)
    s.add_row("CG Offset from Center (mm)", f"dX={res.cg_dx}, dY={res.cg_dy}, dZ={res.cg_dz} (max {res.cg_max_pct}%)")
    s.add_styled_row("warning" if res.unbalanced else "success", "Rigging Advisory", res.advisory)
    s.add_row("Recommended Carrier", res.carrier)
    wb.save(xlsx_path)

    box_bg = "#fef3c7" if res.unbalanced else "#dcfce7"
    os.makedirs(os.path.dirname(html_path) or ".", exist_ok=True)
    with open(html_path, "w", encoding="utf-8") as f:
        f.write(
            "<!DOCTYPE html><html><head><meta charset='utf-8'><style>body{font-family:'Barlow',sans-serif;background:#f8fafc;margin:24px;max-width:860px;}h1{color:#1b365d;}.box{padding:12px;border-radius:6px;margin:14px 0;}table{width:100%;border-collapse:collapse;background:#fff;}th{background:#1b365d;color:#fff;padding:8px;text-align:left;}td{padding:8px;border-bottom:1px solid #e2e8f0;}</style></head><body>"
            f"<h1>Packing, Crating &amp; Lifting CG Sheet: {html.escape(res.doc_name)}</h1>"
            f"<div class='box' style='background:{box_bg};'><strong>{html.escape(res.advisory)}</strong></div>"
            f"<table><thead><tr><th>Specification</th><th>Value</th></tr></thead><tbody>"
            f"<tr><td>Crate Size (L×W×H)</td><td><b>{res.crate_l:.0f} × {res.crate_w:.0f} × {res.crate_h:.0f} mm</b></td></tr>"
            f"<tr><td>Net / Tare / Gross Weight</td><td>{res.net_mass_kg:.2f} kg + {res.tare_kg:.1f} kg = <b>{res.gross_kg:.1f} kg</b></td></tr>"
            f"<tr><td>Shipping Volume (CBM)</td><td><b>{res.cbm:.3f} m³</b></td></tr>"
            f"<tr><td>CG Offset (dX, dY, dZ)</td><td>{res.cg_dx:+.1f} mm, {res.cg_dy:+.1f} mm, {res.cg_dz:+.1f} mm ({res.cg_max_pct:.1f}%)</td></tr>"
            f"<tr><td>Recommended Packing / Transport</td><td><b>{html.escape(res.carrier)}</b></td></tr>"
            "</tbody></table></body></html>"
        )
