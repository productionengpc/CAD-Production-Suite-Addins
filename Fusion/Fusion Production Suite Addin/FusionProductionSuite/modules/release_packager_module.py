"""One-Click Production Release Packager orchestrating ALL Fusion Production Suite modules."""
from __future__ import annotations
import html
import os
from datetime import datetime
from typing import Any, Dict, List

from core.fusion_scanner import scan_fusion_design
from core.suite_core import SuiteSettings, sanitize_filename
from modules.bend_setup_module import export_bend_setup_sheet_html
from modules.bom_cost_module import build_bom_report, export_bom_outputs
from modules.dfm_pem_module import export_dfm_reports, run_dfm_audit, run_pem_hole_audit
from modules.dxf_etch_module import export_fusion_flat_dxf
from modules.eco_module import capture_snapshot, save_snapshot
from modules.kitting_module import build_press_brake_plan, build_weldment_kitting
from modules.nesting_module import export_nesting_outputs, run_2d_nesting
from modules.packing_cg_module import analyze_fusion_packing, export_packing_cg_outputs
from modules.traveler_module import export_shop_travelers_html


def run_one_click_release(
    design: Any,
    doc_name: str,
    out_root: str,
    rev_tag: str,
    batch: int,
    settings: SuiteSettings,
) -> Dict[str, Any]:
    safe_name = sanitize_filename(doc_name)
    safe_rev = sanitize_filename(rev_tag or settings.default_revision)
    rel_dir = os.path.join(out_root, f"{safe_name}_{safe_rev}_{datetime.now().strftime('%Y%m%d')}")
    os.makedirs(rel_dir, exist_ok=True)

    comps = scan_fusion_design(design, ensure_flat_patterns=True)
    artifacts: List[str] = []

    # 00. DFM & PEM Audit + ECO Baseline
    dfm = run_dfm_audit(safe_name, comps, settings)
    dfm_xlsx = os.path.join(rel_dir, "00_DFM_Audit", f"{safe_name}_DFM_Audit.xlsx")
    dfm_html = os.path.join(rel_dir, "00_DFM_Audit", f"{safe_name}_DFM_Audit.html")
    export_dfm_reports(dfm, dfm_xlsx, dfm_html)
    artifacts.extend([dfm_xlsx, dfm_html])

    pem_xlsx = os.path.join(rel_dir, "00_DFM_Audit", f"{safe_name}_PEM_Hole_Map.xlsx")
    pem_html = os.path.join(rel_dir, "00_DFM_Audit", f"{safe_name}_PEM_Hole_Map.html")
    run_pem_hole_audit(safe_name, comps, pem_xlsx, pem_html)
    artifacts.extend([pem_xlsx, pem_html])

    eco_json = os.path.join(rel_dir, f"00_ECO_Baseline_{safe_name}_{safe_rev}.eco.json")
    save_snapshot(capture_snapshot(safe_name, safe_rev, comps), eco_json)
    artifacts.append(eco_json)

    # 01. Laser DXFs (etched & grouped by Material_Thickness)
    dxf_count = 0
    for c in comps:
        if c.category == "SheetMetal" and c.has_flat_pattern:
            sub = f"{sanitize_filename(c.material)}_{c.thickness_mm:.2f}mm"
            qty = max(1, c.quantity) * max(1, batch)
            dxf_path = os.path.join(rel_dir, "01_Laser_DXF", sub, f"{sanitize_filename(c.part_name)}_{c.thickness_mm:.2f}mm_Qty{qty}.dxf")
            ok, _ = export_fusion_flat_dxf(design, c, dxf_path, settings, safe_rev, qty)
            if ok:
                dxf_count += 1

    # 02. Bend Setup Sheets
    bend_html = os.path.join(rel_dir, "02_Bend_Setup_Sheets", f"{safe_name}_Bend_Setup.html")
    export_bend_setup_sheet_html(safe_name, comps, settings, bend_html)
    artifacts.append(bend_html)

    # 03. CNC & Tube STEP Export
    step_count = 0
    try:
        exp_mgr = design.exportManager
        for c in comps:
            if c.category in ("TubeOrFrame", "MachinedOrSolid") and c.fusion_component is not None:
                sub = "TubeLaser" if c.category == "TubeOrFrame" else "CNC_Machined"
                qty = max(1, c.quantity) * max(1, batch)
                stp = os.path.join(rel_dir, "03_CNC_Tube_STEP", sub, f"{sanitize_filename(c.part_name)}_Qty{qty}.step")
                os.makedirs(os.path.dirname(stp), exist_ok=True)
                opts = exp_mgr.createSTEPExportOptions(stp, c.fusion_component)
                if exp_mgr.execute(opts):
                    step_count += 1
    except Exception:
        pass

    # 04. Production BOM & 2D Sheet Nesting
    bom = build_bom_report(safe_name, comps, settings, batch)
    bom_xlsx = os.path.join(rel_dir, "04_BOM_Costing_Nesting", f"{safe_name}_Production_BOM.xlsx")
    bom_csv = os.path.join(rel_dir, "04_BOM_Costing_Nesting", f"{safe_name}_Production_BOM.csv")
    bom_html = os.path.join(rel_dir, "04_BOM_Costing_Nesting", f"{safe_name}_Cost_Sheet.html")
    export_bom_outputs(bom, bom_xlsx, bom_csv, bom_html)
    artifacts.extend([bom_xlsx, bom_html])

    nest = run_2d_nesting(safe_name, comps, settings, batch)
    nest_xlsx = os.path.join(rel_dir, "04_BOM_Costing_Nesting", f"{safe_name}_Sheet_Nesting.xlsx")
    nest_html = os.path.join(rel_dir, "04_BOM_Costing_Nesting", f"{safe_name}_Sheet_Nesting.html")
    export_nesting_outputs(nest, nest_xlsx, nest_html)
    artifacts.extend([nest_xlsx, nest_html])

    # 05. Weldment 1D Bar Nesting & Hardware Kitting
    kit_xlsx = os.path.join(rel_dir, "05_Weldment_Kitting", f"{safe_name}_Weldment_Kit.xlsx")
    kit_html = os.path.join(rel_dir, "05_Weldment_Kitting", f"{safe_name}_Shop_Saw_Kit.html")
    bars, hw_pcs = build_weldment_kitting(safe_name, comps, settings, batch, kit_xlsx, kit_html)
    artifacts.extend([kit_xlsx, kit_html])

    # 06. Shop Job Travelers (Barcodes) + Press-Brake Plan
    trav_html = os.path.join(rel_dir, "06_Shop_Travelers_And_BrakePlan", f"{safe_name}_{safe_rev}_Travelers.html")
    export_shop_travelers_html(safe_name, comps, trav_html, rev=safe_rev, batch=batch)
    brake_xlsx = os.path.join(rel_dir, "06_Shop_Travelers_And_BrakePlan", f"{safe_name}_PressBrake_Plan.xlsx")
    brake_html = os.path.join(rel_dir, "06_Shop_Travelers_And_BrakePlan", f"{safe_name}_PressBrake_Plan.html")
    build_press_brake_plan(safe_name, comps, settings, batch, brake_xlsx, brake_html)
    artifacts.extend([trav_html, brake_xlsx, brake_html])

    # 07. Packing & Lifting CG Sheet
    pack = analyze_fusion_packing(design, safe_name, settings)
    pack_xlsx = os.path.join(rel_dir, "07_Packing_Shipping_CG", f"{safe_name}_Packing_CG.xlsx")
    pack_html = os.path.join(rel_dir, "07_Packing_Shipping_CG", f"{safe_name}_Packing_CG.html")
    export_packing_cg_outputs(pack, pack_xlsx, pack_html)
    artifacts.extend([pack_xlsx, pack_html])

    # Master Manifest HTML
    manifest = os.path.join(rel_dir, "00_RELEASE_MANIFEST.html")
    links = "".join(
        f"<li><a href='{os.path.relpath(a, rel_dir).replace(os.sep, '/')}'>{html.escape(os.path.relpath(a, rel_dir))}</a></li>"
        for a in artifacts
    )
    with open(manifest, "w", encoding="utf-8") as mf:
        mf.write(
            f"<!DOCTYPE html><html><head><meta charset='utf-8'><title>Fusion Release Pack - {html.escape(safe_name)}</title>"
            "<style>body{font-family:'Barlow',sans-serif;background:#f8fafc;margin:24px;max-width:1050px;}h1{color:#1b365d;}.grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(160px,1fr));gap:12px;margin:16px 0;}.card{background:#fff;border:1px solid #cbd5e1;border-top:4px solid #1b365d;border-radius:8px;padding:12px;}.card b{font-size:22px;display:block;}li{margin:6px 0;}</style></head><body>"
            f"<h1>Autodesk Fusion Production Release: {html.escape(safe_name)} ({html.escape(safe_rev)})</h1>"
            f"<div class='grid'><div class='card'>DFM Audit<b>{dfm.error_count} Err / {dfm.warning_count} Warn</b></div>"
            f"<div class='card'>Laser DXFs<b>{dxf_count}</b></div><div class='card'>CNC/Tube STEPs<b>{step_count}</b></div>"
            f"<div class='card'>Raw Sheets<b>{nest.total_sheets}</b></div><div class='card'>Stock Bars<b>{bars}</b></div>"
            f"<div class='card'>Total Mass<b>{bom.total_mass_kg:.1f} kg</b></div><div class='card'>Est. Fab Cost<b>{html.escape(bom.currency)}{bom.grand_total_cost:,.2f}</b></div></div>"
            f"<h2>Deliverables</h2><ul>{links}</ul></body></html>"
        )

    return {
        "release_dir": rel_dir,
        "manifest": manifest,
        "components": len(comps),
        "dxfs": dxf_count,
        "steps": step_count,
        "sheets": nest.total_sheets,
        "bars": bars,
        "hw_pcs": hw_pcs,
        "dfm_errors": dfm.error_count,
        "dfm_warnings": dfm.warning_count,
        "mass_kg": bom.total_mass_kg,
        "cost": bom.grand_total_cost,
    }
