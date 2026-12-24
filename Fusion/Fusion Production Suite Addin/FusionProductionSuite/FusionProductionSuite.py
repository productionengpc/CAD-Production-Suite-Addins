"""Autodesk Fusion Add-In Entry Point: Unified Design & Production Suite.
Registers a dedicated 'DESIGN & PRODUCTION' tab in Fusion's Design workspace containing all
sheet-metal, laser DXF/etch, DFM, PEM, bulk properties, ECO diff, BOM/costing, 2D nesting,
weldment/hardware kitting, press-brake capacity, barcode job travelers, packing/CG,
one-click release packager, and SolidWorks 12-direction Mouse Gestures tools.
"""
from __future__ import annotations
import json
import os
import sys
import traceback
import webbrowser

ADDIN_DIR = os.path.dirname(os.path.abspath(__file__))
if ADDIN_DIR not in sys.path:
    sys.path.insert(0, ADDIN_DIR)

import adsk.core
import adsk.fusion

from core.fusion_scanner import scan_fusion_design, set_component_attr
from core.icon_generator import ensure_all_icons
from core.suite_core import SuiteSettings, log_error, log_info, sanitize_filename
from modules.bend_setup_module import export_bend_setup_sheet_html
from modules.bom_cost_module import build_bom_report, export_bom_outputs
from modules.browser_organizer_module import group_sheet_metal_by_thickness
from modules.dfm_pem_module import export_dfm_reports, run_dfm_audit, run_pem_hole_audit
from modules.dxf_etch_module import apply_etch_to_file, build_dxf_filename, build_dxf_subfolder, export_fusion_flat_dxf
from modules.eco_module import capture_snapshot, export_eco_diff_and_delta_dxfs, load_snapshot, save_snapshot
from modules.kitting_module import build_press_brake_plan, build_weldment_kitting
from modules.nesting_module import export_nesting_outputs, run_2d_nesting
from modules.packing_cg_module import analyze_fusion_packing, export_packing_cg_outputs
from modules.release_packager_module import run_one_click_release
from modules.sw_gestures_fusion import (
    FusionGestureService,
    detect_fusion_context,
    execute_fusion_gesture_command,
    load_gesture_profile,
    save_gesture_profile,
)
from modules.traveler_module import export_shop_travelers_html

_app: adsk.core.Application = None
_ui: adsk.core.UserInterface = None
_handlers: list = []
_created_cmd_ids: list[str] = []
_created_panel_ids: list[str] = []
_tab_id = "FPS_DesignProductionTab"
_gesture_event_id = "FPS_ExecuteGestureCommandEvent"
_gesture_custom_event = None
_gesture_service: FusionGestureService | None = None


def _get_active_design():
    prod = _app.activeProduct
    design = adsk.fusion.Design.cast(prod)
    if not design:
        _ui.messageBox("Please open a Fusion Design before running this tool.", "Design & Production Suite")
        return None, ""
    doc_name = sanitize_filename(_app.activeDocument.name if _app.activeDocument else "Design")
    return design, doc_name


def _pick_folder(title: str) -> str | None:
    dlg = _ui.createFolderDialog()
    dlg.title = title
    if dlg.showDialog() != adsk.core.DialogResults.DialogOK:
        return None
    return dlg.folder


def _open_in_os(path: str) -> None:
    try:
        if os.path.exists(path):
            if os.name == "nt":
                os.startfile(path)
            else:
                webbrowser.open("file://" + path)
    except Exception:
        pass


# =========================================================================
#  GENERIC COMMAND DISPATCHER
# =========================================================================

class _SimpleActionHandler(adsk.core.CommandEventHandler):
    def __init__(self, fn):
        super().__init__()
        self._fn = fn

    def notify(self, args):
        try:
            self._fn()
        except Exception:
            err = traceback.format_exc()
            log_error(err)
            if _ui:
                _ui.messageBox(f"Command failed:\n\n{err}", "Design & Production Suite - Error")


class _SimpleCreatedHandler(adsk.core.CommandCreatedEventHandler):
    def __init__(self, fn):
        super().__init__()
        self._fn = fn

    def notify(self, args):
        try:
            cmd = args.command
            exec_h = _SimpleActionHandler(self._fn)
            cmd.execute.add(exec_h)
            _handlers.append(exec_h)
        except Exception:
            log_error(traceback.format_exc())


class _GestureCustomEventHandler(adsk.core.CustomEventHandler):
    def notify(self, args):
        try:
            data = json.loads(args.additionalInfo or "{}")
            if data.get("sync_ctx"):
                if _gesture_service:
                    _gesture_service.send_context_to_helper(detect_fusion_context(_app))
                return
            req_ctx = str(data.get("req_ctx", "All") or "All")
            if req_ctx != "All" and detect_fusion_context(_app) != req_ctx:
                return
            cmd_alias = data.get("cmd", "")
            sector = int(data.get("sector", -1))
            prof = _gesture_service.profile if _gesture_service else load_gesture_profile()
            execute_fusion_gesture_command(_app, _ui, cmd_alias, sector=sector, profile=prof)
        except Exception:
            log_error(traceback.format_exc())


# =========================================================================
#  COMMAND IMPLEMENTATIONS
# =========================================================================

class _DxfOptionsExecuteHandler(adsk.core.CommandEventHandler):
    def notify(self, args):
        try:
            inputs = args.command.commandInputs
            settings = SuiteSettings.load()
            settings.enable_notches = inputs.itemById("chk_notches").value
            shape_dd = inputs.itemById("dd_shape")
            if shape_dd and shape_dd.selectedItem:
                settings.notch_shape = shape_dd.selectedItem.name
            settings.auto_notch_size_by_thickness = inputs.itemById("chk_auto_size").value
            settings.notch_width_mm = max(0.4, float(inputs.itemById("val_w").value) * 10.0)
            settings.notch_depth_mm = max(0.4, float(inputs.itemById("val_d").value) * 10.0)
            settings.include_bend_lines = inputs.itemById("chk_bends").value
            settings.orient_longest_side_horizontal = inputs.itemById("chk_horiz").value
            settings.enable_auto_dxf_etch = inputs.itemById("chk_etch").value
            settings.sort_into_thickness_subfolders = inputs.itemById("chk_thk_dir").value
            settings.sort_into_material_subfolders = inputs.itemById("chk_mat_dir").value
            settings.thickness_as_prefix = inputs.itemById("chk_prefix").value
            settings.append_quantity_to_filename = inputs.itemById("chk_qty").value
            settings.save()

            _run_batch_export_dxf_with_settings(settings)
        except Exception:
            err = traceback.format_exc()
            log_error(err)
            if _ui:
                _ui.messageBox(f"Batch DXF Export failed:\n\n{err}", "Batch Export DXF - Error")


class _DxfOptionsCreatedHandler(adsk.core.CommandCreatedEventHandler):
    def notify(self, args):
        try:
            cmd = args.command
            inputs = cmd.commandInputs
            s = SuiteSettings.load()

            inputs.addBoolValueInput("chk_notches", "Enable Bend-Line V-Notches", True, "", s.enable_notches)
            dd = inputs.addDropDownCommandInput("dd_shape", "Notch Shape", adsk.core.DropDownStyles.TextListDropDownStyle)
            for sh in ("Triangle", "Circle", "U-Slot", "Rectangle"):
                dd.listItems.add(sh, sh.lower() == (s.notch_shape or "Triangle").lower())
            inputs.addBoolValueInput("chk_auto_size", "Auto-Size Notch by Thickness", True, "", s.auto_notch_size_by_thickness)
            inputs.addValueInput("val_w", "Manual Notch Width", "mm", adsk.core.ValueInput.createByReal(s.notch_width_mm / 10.0))
            inputs.addValueInput("val_d", "Manual Notch Depth", "mm", adsk.core.ValueInput.createByReal(s.notch_depth_mm / 10.0))
            inputs.addBoolValueInput("chk_bends", "Keep Bend Lines in DXF", True, "", s.include_bend_lines)
            inputs.addBoolValueInput("chk_horiz", "Orient Longest Side Horizontal", True, "", s.orient_longest_side_horizontal)
            inputs.addBoolValueInput("chk_etch", f"Stamp {s.etch_layer_name} + UP Arrow", True, "", s.enable_auto_dxf_etch)
            inputs.addBoolValueInput("chk_thk_dir", "Sort into Thickness Subfolders", True, "", s.sort_into_thickness_subfolders)
            inputs.addBoolValueInput("chk_mat_dir", "Include Material in Subfolder", True, "", s.sort_into_material_subfolders)
            inputs.addBoolValueInput("chk_prefix", "Thickness as Filename Prefix", True, "", s.thickness_as_prefix)
            inputs.addBoolValueInput("chk_qty", "Append Quantity (_Qty#) to Filename", True, "", s.append_quantity_to_filename)

            eh = _DxfOptionsExecuteHandler()
            cmd.execute.add(eh)
            _handlers.append(eh)
        except Exception:
            log_error(traceback.format_exc())


class _SettingsExecuteHandler(adsk.core.CommandEventHandler):
    def notify(self, args):
        try:
            inputs = args.command.commandInputs
            s = SuiteSettings.load()
            s.default_revision = inputs.itemById("set_rev").value.strip() or "REV A"
            s.currency = inputs.itemById("set_cur").value.strip() or "$"
            s.sheet_width_mm = max(100.0, float(inputs.itemById("set_sw").value) * 10.0)
            s.sheet_height_mm = max(100.0, float(inputs.itemById("set_sh").value) * 10.0)
            s.bar_length_mm = max(100.0, float(inputs.itemById("set_bar").value) * 10.0)
            s.etch_layer_name = inputs.itemById("set_etch").value.strip() or "ETCH_MARK"
            s.enable_notches = inputs.itemById("set_notch").value
            s.auto_notch_size_by_thickness = inputs.itemById("set_autonotch").value
            s.save()
            if _ui:
                _ui.messageBox("Fusion Production Suite settings saved.", "Suite Settings")
        except Exception:
            log_error(traceback.format_exc())


class _SettingsCreatedHandler(adsk.core.CommandCreatedEventHandler):
    def notify(self, args):
        try:
            cmd = args.command
            inputs = cmd.commandInputs
            s = SuiteSettings.load()
            inputs.addStringValueInput("set_rev", "Default Revision Tag", s.default_revision)
            inputs.addStringValueInput("set_cur", "Currency Symbol", s.currency)
            inputs.addValueInput("set_sw", "Stock Sheet Length", "mm", adsk.core.ValueInput.createByReal(s.sheet_width_mm / 10.0))
            inputs.addValueInput("set_sh", "Stock Sheet Width", "mm", adsk.core.ValueInput.createByReal(s.sheet_height_mm / 10.0))
            inputs.addValueInput("set_bar", "Stock Bar Length", "mm", adsk.core.ValueInput.createByReal(s.bar_length_mm / 10.0))
            inputs.addStringValueInput("set_etch", "Laser Etch Layer", s.etch_layer_name)
            inputs.addBoolValueInput("set_notch", "Enable Bend-Line V-Notches", True, "", s.enable_notches)
            inputs.addBoolValueInput("set_autonotch", "Auto-Size V-Notches by Thickness", True, "", s.auto_notch_size_by_thickness)
            eh = _SettingsExecuteHandler()
            cmd.execute.add(eh)
            _handlers.append(eh)
        except Exception:
            log_error(traceback.format_exc())


def _run_batch_export_dxf_with_settings(settings: SuiteSettings) -> None:
    design, doc_name = _get_active_design()
    if not design:
        return
    folder = _pick_folder("Select Output Folder for Laser-Ready Sheet Metal DXFs")
    if not folder:
        return
    comps = scan_fusion_design(design, ensure_flat_patterns=True)
    sm_parts = [c for c in comps if c.category == "SheetMetal"]
    if not sm_parts:
        _ui.messageBox("No Sheet Metal components were found in the active Fusion design.", "Batch Export DXF")
        return
    ok_cnt = 0
    for c in sm_parts:
        sub = build_dxf_subfolder(c, settings)
        fname = build_dxf_filename(c, settings, settings.default_revision, c.quantity)
        out = os.path.join(folder, sub, fname) if sub else os.path.join(folder, fname)
        ok, _ = export_fusion_flat_dxf(design, c, out, settings, settings.default_revision, c.quantity)
        if ok:
            ok_cnt += 1
    notch_lbl = f"V-Notches: {settings.notch_shape}" if settings.enable_notches else "V-Notches: OFF"
    _ui.messageBox(
        f"Exported {ok_cnt} / {len(sm_parts)} laser-ready DXF(s).\n{notch_lbl} | Etch: {settings.etch_layer_name if settings.enable_auto_dxf_etch else 'OFF'}\nFolder: {folder}",
        "Batch Export DXF + V-Notch",
    )
    _open_in_os(folder)


def _cmd_group_by_thickness() -> None:
    design, _ = _get_active_design()
    if not design:
        return
    res = group_sheet_metal_by_thickness(design)
    lines = [res["message"]]
    if res["groups"]:
        lines.append("")
        lines.append("Selection Sets created:")
        for name, _, cnt in res["groups"]:
            lines.append(f"  • {name} ({cnt} part(s))")
    _ui.messageBox("\n".join(lines), "Group by Thickness")


def _cmd_batch_export_step() -> None:
    design, _ = _get_active_design()
    if not design:
        return
    folder = _pick_folder("Select Output Folder for CNC & Tube/Structural STEP Files")
    if not folder:
        return
    comps = scan_fusion_design(design, ensure_flat_patterns=False)
    targets = [c for c in comps if c.category in ("TubeOrFrame", "MachinedOrSolid") and c.fusion_component is not None]
    if not targets:
        _ui.messageBox("No CNC / Machined or Tube/Frame components found in the active Fusion design.", "Batch Export STEP")
        return
    exp_mgr = design.exportManager
    ok_cnt = 0
    for c in targets:
        sub = "TubeLaser" if c.category == "TubeOrFrame" else "CNC_Machined"
        out_path = os.path.join(folder, sub, f"{sanitize_filename(c.part_name)}_Qty{c.quantity}.step")
        os.makedirs(os.path.dirname(out_path), exist_ok=True)
        try:
            opts = exp_mgr.createSTEPExportOptions(out_path, c.fusion_component)
            if exp_mgr.execute(opts):
                ok_cnt += 1
        except Exception as ex:
            log_error(f"STEP export failed for {c.part_name}: {ex}")
    _ui.messageBox(f"Exported {ok_cnt} / {len(targets)} STEP file(s) to:\n{folder}", "Batch Export STEP")
    _open_in_os(folder)


def _cmd_batch_export_dxf() -> None:
    _run_batch_export_dxf_with_settings(SuiteSettings.load())


def _cmd_laser_etch_folder() -> None:
    folder = _pick_folder("Select Folder of Existing DXF Files to Stamp with Laser Etch Part IDs")
    if not folder:
        return
    settings = SuiteSettings.load()
    ok_cnt = 0
    for root, _, files in os.walk(folder):
        for fn in files:
            if fn.lower().endswith(".dxf"):
                p = os.path.join(root, fn)
                ok, _ = apply_etch_to_file(p, os.path.splitext(fn)[0], settings)
                if ok:
                    ok_cnt += 1
    _ui.messageBox(f"Stamped {ok_cnt} DXF file(s) with single-line stroke text on layer '{settings.etch_layer_name}'.", "Laser Etch DXF")
    _open_in_os(folder)


def _cmd_bend_setup_sheet() -> None:
    design, doc_name = _get_active_design()
    if not design:
        return
    folder = _pick_folder("Select Output Folder for Press-Brake Bend Setup Sheets")
    if not folder:
        return
    settings = SuiteSettings.load()
    comps = scan_fusion_design(design, ensure_flat_patterns=True)
    out = os.path.join(folder, f"{doc_name}_Bend_Setup.html")
    n = export_bend_setup_sheet_html(doc_name, comps, settings, out)
    _ui.messageBox(f"Generated Press-Brake Setup Sheet for {n} Sheet Metal part(s):\n{out}", "Bend Setup Sheets")
    _open_in_os(out)


def _cmd_dfm_check() -> None:
    design, doc_name = _get_active_design()
    if not design:
        return
    folder = _pick_folder("Select Output Folder for DFM & Pre-Release Audit Reports")
    if not folder:
        return
    settings = SuiteSettings.load()
    comps = scan_fusion_design(design, ensure_flat_patterns=True)
    rep = run_dfm_audit(doc_name, comps, settings)
    xlsx = os.path.join(folder, f"{doc_name}_DFM_Audit.xlsx")
    html_p = os.path.join(folder, f"{doc_name}_DFM_Audit.html")
    export_dfm_reports(rep, xlsx, html_p)
    _ui.messageBox(
        f"DFM Audit Complete!\n\nChecked: {rep.total_checked} components ({rep.sm_checked} Sheet Metal)\n"
        f"Errors: {rep.error_count}   |   Warnings: {rep.warning_count}\n\nExcel: {xlsx}\nHTML: {html_p}",
        "DFM & Pre-Release Checker",
    )
    _open_in_os(html_p)


def _cmd_pem_hole_check() -> None:
    design, doc_name = _get_active_design()
    if not design:
        return
    folder = _pick_folder("Select Output Folder for PEM & ISO Hole Map")
    if not folder:
        return
    comps = scan_fusion_design(design, ensure_flat_patterns=True)
    xlsx = os.path.join(folder, f"{doc_name}_PEM_Hole_Map.xlsx")
    html_p = os.path.join(folder, f"{doc_name}_PEM_Hole_Map.html")
    total, flagged = run_pem_hole_audit(doc_name, comps, xlsx, html_p)
    _ui.messageBox(f"PEM & ISO Hole Check Complete!\n\nHoles Checked: {total}\nNear-Miss / Non-Standard: {flagged}\n\nExcel: {xlsx}", "PEM & ISO Hole Check")
    _open_in_os(html_p)


def _cmd_bulk_properties() -> None:
    design, doc_name = _get_active_design()
    if not design:
        return
    prefix, cancelled = _ui.inputBox("Enter Part Number prefix for auto-numbering fabricated parts (leave blank to keep existing):", "Bulk Properties & Routing", doc_name.split("_")[0].upper())
    if cancelled:
        return
    finish, cancelled2 = _ui.inputBox("Enter default Finish / Coating (e.g. Powder Coat RAL 7035):", "Bulk Properties & Routing", SuiteSettings.load().default_finish)
    if cancelled2:
        return
    rev, cancelled3 = _ui.inputBox("Enter Revision Tag (e.g. REV A):", "Bulk Properties & Routing", SuiteSettings.load().default_revision)
    if cancelled3:
        return

    comps = scan_fusion_design(design, ensure_flat_patterns=True)
    seq = 101
    updated = 0
    for c in comps:
        fc = c.fusion_component
        if fc is None:
            continue
        if prefix.strip() and c.category in ("SheetMetal", "TubeOrFrame", "MachinedOrSolid"):
            new_pn = f"{prefix.strip()}-{seq:03d}"
            try:
                fc.partNumber = new_pn
            except Exception:
                pass
            seq += 1
        set_component_attr(fc, "Finish", finish.strip())
        set_component_attr(fc, "Revision", rev.strip())
        set_component_attr(fc, "ProcessRoute", c.process_route)
        if c.category == "SheetMetal":
            set_component_attr(fc, "SheetThicknessMm", f"{c.thickness_mm:.2f}")
            set_component_attr(fc, "BlankSize", f"{c.blank_length_mm:.1f} x {c.blank_width_mm:.1f} mm")
            set_component_attr(fc, "BendCount", str(c.bend_count))
        updated += 1

    _ui.messageBox(f"Updated properties, routing & sheet-metal metadata on {updated} component(s)!", "Bulk Properties & Routing")


def _cmd_eco_diff() -> None:
    design, doc_name = _get_active_design()
    if not design:
        return
    res = _ui.messageBox(
        "Choose ECO Action:\n\nYES = Compare against a previous .eco.json Baseline & Export Delta DXFs\nNO = Save Current Design as a New .eco.json Baseline Snapshot",
        "ECO Revision Diff & Delta Release",
        adsk.core.MessageBoxButtonTypes.YesNoCancelButtonType,
    )
    if res == adsk.core.DialogResults.DialogCancel:
        return
    settings = SuiteSettings.load()
    comps = scan_fusion_design(design, ensure_flat_patterns=True)

    if res == adsk.core.DialogResults.DialogNo:
        folder = _pick_folder("Select Folder to Save ECO Baseline Snapshot (.eco.json)")
        if not folder:
            return
        rev, cancelled = _ui.inputBox("Revision Tag for this Baseline:", "Save ECO Baseline", settings.default_revision)
        if cancelled:
            return
        snap_path = os.path.join(folder, f"{doc_name}_{sanitize_filename(rev)}.eco.json")
        save_snapshot(capture_snapshot(doc_name, rev, comps), snap_path)
        _ui.messageBox(f"Saved ECO Baseline ({len(comps)} parts):\n{snap_path}", "ECO Baseline Saved")
        return

    fd = _ui.createFileDialog()
    fd.title = "Select Previous ECO Baseline Snapshot (.eco.json)"
    fd.filter = "ECO Snapshot (*.eco.json;*.json);;All Files (*.*)"
    if fd.showOpen() != adsk.core.DialogResults.DialogOK:
        return
    out_folder = _pick_folder("Select Output Folder for ECO Diff Report & Delta Laser DXFs")
    if not out_folder:
        return
    baseline = load_snapshot(fd.filename)
    curr = capture_snapshot(doc_name, settings.default_revision, comps)
    rows, dxfs = export_eco_diff_and_delta_dxfs(design, baseline, curr, comps, out_folder, settings)
    changed = sum(1 for r in rows if r["status"] != "Unchanged")
    _ui.messageBox(f"ECO Diff Complete!\n\nChanged/Added/Removed items: {changed}\nDelta Laser DXFs exported: {dxfs}\nFolder: {out_folder}", "ECO Revision Diff")
    _open_in_os(os.path.join(out_folder, f"{doc_name}_ECO_Diff.html"))


def _cmd_production_bom() -> None:
    design, doc_name = _get_active_design()
    if not design:
        return
    batch_str, cancelled = _ui.inputBox("Production Batch Multiplier:", "Production BOM & Costing", "1")
    if cancelled:
        return
    batch = max(1, int(batch_str)) if batch_str.strip().isdigit() else 1
    folder = _pick_folder("Select Output Folder for Production BOM (.xlsx, .csv, .html)")
    if not folder:
        return
    settings = SuiteSettings.load()
    comps = scan_fusion_design(design, ensure_flat_patterns=True)
    rep = build_bom_report(doc_name, comps, settings, batch)
    xlsx = os.path.join(folder, f"{doc_name}_Production_BOM.xlsx")
    csv_p = os.path.join(folder, f"{doc_name}_Production_BOM.csv")
    html_p = os.path.join(folder, f"{doc_name}_Cost_Sheet.html")
    export_bom_outputs(rep, xlsx, csv_p, html_p)
    _ui.messageBox(f"Production BOM Generated!\n\nMass: {rep.total_mass_kg:.2f} kg | Paint: {rep.total_paint_sqm:.2f} m²\nEst. Cost: {rep.currency}{rep.grand_total_cost:,.2f}\n\nExcel: {xlsx}", "Production BOM & Costing")
    _open_in_os(html_p)


def _cmd_2d_nesting() -> None:
    design, doc_name = _get_active_design()
    if not design:
        return
    batch_str, cancelled = _ui.inputBox("Production Batch Multiplier:", "2D Sheet Nesting", "1")
    if cancelled:
        return
    batch = max(1, int(batch_str)) if batch_str.strip().isdigit() else 1
    folder = _pick_folder("Select Output Folder for 2D Sheet Nesting Plan (.xlsx + Visual SVG HTML)")
    if not folder:
        return
    settings = SuiteSettings.load()
    comps = scan_fusion_design(design, ensure_flat_patterns=True)
    rep = run_2d_nesting(doc_name, comps, settings, batch)
    xlsx = os.path.join(folder, f"{doc_name}_Sheet_Nesting.xlsx")
    html_p = os.path.join(folder, f"{doc_name}_Sheet_Nesting.html")
    export_nesting_outputs(rep, xlsx, html_p)
    _ui.messageBox(f"2D Nesting Complete!\n\nRaw Stock Sheets Needed: {rep.total_sheets}\nParts Nested: {rep.total_parts}\nOverall Utilization: {rep.overall_util_pct:.1f}%", "2D Sheet Nesting")
    _open_in_os(html_p)


def _cmd_weldment_kit() -> None:
    design, doc_name = _get_active_design()
    if not design:
        return
    folder = _pick_folder("Select Output Folder for Weldment 1D Bar Nesting & Hardware Pick-List")
    if not folder:
        return
    settings = SuiteSettings.load()
    comps = scan_fusion_design(design, ensure_flat_patterns=False)
    xlsx = os.path.join(folder, f"{doc_name}_Weldment_Hardware_Kit.xlsx")
    html_p = os.path.join(folder, f"{doc_name}_Shop_Saw_Kit.html")
    bars, hw_pcs = build_weldment_kitting(doc_name, comps, settings, 1, xlsx, html_p)
    _ui.messageBox(f"Weldment & Hardware Kit Created!\n\n6000mm Stock Bars Needed: {bars}\nHardware Pieces to Pick: {hw_pcs}", "Weldment & Hardware Kit")
    _open_in_os(html_p)


def _cmd_brake_planner() -> None:
    design, doc_name = _get_active_design()
    if not design:
        return
    folder = _pick_folder("Select Output Folder for Press-Brake Capacity & V-Die Schedule")
    if not folder:
        return
    settings = SuiteSettings.load()
    comps = scan_fusion_design(design, ensure_flat_patterns=True)
    xlsx = os.path.join(folder, f"{doc_name}_PressBrake_Plan.xlsx")
    html_p = os.path.join(folder, f"{doc_name}_PressBrake_Plan.html")
    parts, hrs, over = build_press_brake_plan(doc_name, comps, settings, 1, xlsx, html_p)
    _ui.messageBox(f"Press-Brake Capacity Plan Ready!\n\nBent Parts: {parts} | Shop Load: {hrs:.2f} hrs | Over-Capacity Alerts: {over}", "Press-Brake Capacity Planner")
    _open_in_os(html_p)


def _cmd_shop_travelers() -> None:
    design, doc_name = _get_active_design()
    if not design:
        return
    wo, cancelled = _ui.inputBox("Work Order Number:", "Shop-Floor Job Travelers", "WO-001")
    if cancelled:
        return
    folder = _pick_folder("Select Output Folder for Printable Barcode Job Travelers")
    if not folder:
        return
    comps = scan_fusion_design(design, ensure_flat_patterns=True)
    html_p = os.path.join(folder, f"{doc_name}_{sanitize_filename(wo)}_Travelers.html")
    cnt = export_shop_travelers_html(doc_name, comps, html_p, wo_number=wo)
    _ui.messageBox(f"Generated {cnt} Printable Job Traveler card(s) with Code-128 barcodes:\n{html_p}", "Shop Job Travelers")
    _open_in_os(html_p)


def _cmd_packing_cg() -> None:
    design, doc_name = _get_active_design()
    if not design:
        return
    folder = _pick_folder("Select Output Folder for Packing, Crating & Lifting CG Sheet")
    if not folder:
        return
    settings = SuiteSettings.load()
    res = analyze_fusion_packing(design, doc_name, settings)
    xlsx = os.path.join(folder, f"{doc_name}_Packing_CG.xlsx")
    html_p = os.path.join(folder, f"{doc_name}_Packing_CG.html")
    export_packing_cg_outputs(res, xlsx, html_p)
    _ui.messageBox(
        f"Packing & Lifting CG Sheet Ready!\n\nCrate: {res.crate_l:.0f} × {res.crate_w:.0f} × {res.crate_h:.0f} mm ({res.cbm:.3f} m³)\n"
        f"Gross Weight: {res.gross_kg:.1f} kg (Net {res.net_mass_kg:.1f} kg)\n{res.advisory}",
        "Packing & Lifting CG",
    )
    _open_in_os(html_p)


def _cmd_one_click_release() -> None:
    design, doc_name = _get_active_design()
    if not design:
        return
    rev, cancelled = _ui.inputBox("Release Revision Tag (e.g. REV A):", "One-Click Production Release Pack", SuiteSettings.load().default_revision)
    if cancelled:
        return
    batch_str, cancelled2 = _ui.inputBox("Production Batch Multiplier:", "One-Click Production Release Pack", "1")
    if cancelled2:
        return
    batch = max(1, int(batch_str)) if batch_str.strip().isdigit() else 1
    folder = _pick_folder("Select Root Folder for Complete Production Release Package")
    if not folder:
        return
    settings = SuiteSettings.load()
    res = run_one_click_release(design, doc_name, folder, rev, batch, settings)
    _ui.messageBox(
        f"One-Click Production Release Pack Complete!\n\n"
        f"Folder: {res['release_dir']}\n"
        f"Components: {res['components']} | Laser DXFs: {res['dxfs']} | STEPs: {res['steps']}\n"
        f"Raw Sheets: {res['sheets']} | Stock Bars: {res['bars']} | DFM: {res['dfm_errors']} Err / {res['dfm_warnings']} Warn\n"
        f"Mass: {res['mass_kg']:.1f} kg | Est. Fab Cost: {settings.currency}{res['cost']:,.2f}",
        "Production Release Complete",
    )
    _open_in_os(res["manifest"])


def _cmd_gesture_settings() -> None:
    if _gesture_service is None:
        _ui.messageBox("Mouse Gesture service is not initialized.", "Mouse Gestures")
        return
    ctx = detect_fusion_context(_app)
    if not _gesture_service.open_customizer(_ui, initial_ctx=ctx):
        _open_in_os(os.path.join(os.path.dirname(SuiteSettings.settings_path()), "fusion_sw_gestures.json"))


# =========================================================================
#  ADD-IN LIFECYCLE (run / stop)
# =========================================================================

def _register_custom_dialog_btn(panel: adsk.core.ToolbarPanel, cmd_id: str, label: str, tooltip: str, icon_name: str, created_handler) -> None:
    res_dir = os.path.join(ADDIN_DIR, "resources", icon_name)
    cmd_def = _ui.commandDefinitions.itemById(cmd_id)
    if cmd_def:
        cmd_def.deleteMe()
    cmd_def = _ui.commandDefinitions.addButtonDefinition(cmd_id, label, tooltip, res_dir)
    cmd_def.commandCreated.add(created_handler)
    _handlers.append(created_handler)
    _created_cmd_ids.append(cmd_id)
    ctrl = panel.controls.addCommand(cmd_def)
    ctrl.isPromoted = True


def _register_btn(panel: adsk.core.ToolbarPanel, cmd_id: str, label: str, tooltip: str, icon_name: str, fn) -> None:
    res_dir = os.path.join(ADDIN_DIR, "resources", icon_name)
    cmd_def = _ui.commandDefinitions.itemById(cmd_id)
    if cmd_def:
        cmd_def.deleteMe()
    cmd_def = _ui.commandDefinitions.addButtonDefinition(cmd_id, label, tooltip, res_dir)
    h = _SimpleCreatedHandler(fn)
    cmd_def.commandCreated.add(h)
    _handlers.append(h)
    _created_cmd_ids.append(cmd_id)
    ctrl = panel.controls.addCommand(cmd_def)
    ctrl.isPromoted = True


def run(context):
    global _app, _ui, _gesture_custom_event, _gesture_service
    try:
        _app = adsk.core.Application.get()
        _ui = _app.userInterface

        ensure_all_icons(os.path.join(ADDIN_DIR, "resources"))

        ws = _ui.workspaces.itemById("FusionSolidEnvironment")
        if not ws:
            return

        tab = ws.toolbarTabs.itemById(_tab_id)
        if not tab:
            tab = ws.toolbarTabs.add(_tab_id, "DESIGN & PRODUCTION")

        def make_panel(pid: str, title: str) -> adsk.core.ToolbarPanel:
            p = tab.toolbarPanels.itemById(pid)
            if not p:
                p = tab.toolbarPanels.add(pid, title)
            _created_panel_ids.append(pid)
            return p

        p_sm = make_panel("FPS_Panel_SheetMetal", "Sheet Metal & Laser")
        _register_custom_dialog_btn(p_sm, "FPS_BatchDxf", "Export DXF + V-Notch", "Export Sheet Metal flat patterns to laser-ready DXFs with bend-line V-notches, orientation & ETCH_MARK.", "batch_dxf", _DxfOptionsCreatedHandler())
        _register_btn(p_sm, "FPS_EtchDxf", "Laser Etch DXFs", "Stamp a folder of existing DXFs with single-line stroke Part IDs & UP arrow.", "etch", _cmd_laser_etch_folder)
        _register_btn(p_sm, "FPS_GroupThk", "Group by Thickness", "Organize Sheet Metal occurrences into '<thickness> Bracket' Browser Selection Sets without breaking joints.", "group_thk", _cmd_group_by_thickness)
        _register_btn(p_sm, "FPS_BendSetup", "Bend Setup Sheets", "Generate press-brake V-die, tonnage & bend sequence setup sheets.", "bend", _cmd_bend_setup_sheet)

        p_qc = make_panel("FPS_Panel_Quality", "Quality & DFM")
        _register_btn(p_qc, "FPS_DfmCheck", "DFM & Design Check", "Audit active design for laser hole/t, V-die flange, blank size, missing flat patterns & duplicate P/N.", "dfm", _cmd_dfm_check)
        _register_btn(p_qc, "FPS_PemCheck", "PEM & ISO Hole Check", "Audit sheet-metal holes against PEM clinch nuts/studs, Rivet-Nuts & ISO tap/clearance charts.", "pem", _cmd_pem_hole_check)

        p_eng = make_panel("FPS_Panel_EngData", "Engineering & ECO")
        _register_btn(p_eng, "FPS_BulkProps", "Properties & Routing", "Batch auto-number Part Numbers, set Finish/Revision, and sync sheet-metal attributes.", "props", _cmd_bulk_properties)
        _register_btn(p_eng, "FPS_EcoDiff", "ECO Revision Diff", "Save revision baselines, diff Rev A vs Rev B, and export Delta DXFs for changed parts only.", "eco", _cmd_eco_diff)

        p_bom = make_panel("FPS_Panel_BomNest", "BOM, Nesting & Plan")
        _register_btn(p_bom, "FPS_ProdBom", "Production BOM & Cost", "Generate fabrication BOM, material purchasing rollup, paint area & cost sheet (.xlsx/.csv/.html).", "bom", _cmd_production_bom)
        _register_btn(p_bom, "FPS_Nesting", "2D Sheet Nesting", "Fast 2D MaxRects nesting onto stock sheets with visual SVG layouts & sheet count.", "nest", _cmd_2d_nesting)
        _register_btn(p_bom, "FPS_Kitting", "Weldment & Hardware Kit", "1D stock-bar saw nesting for tubes/frames + printable fastener/hardware pick-list.", "kit", _cmd_weldment_kit)
        _register_btn(p_bom, "FPS_BatchStep", "Batch Export STEP", "Batch export CNC Machined and Tube/Structural components to .STEP files.", "step", _cmd_batch_export_step)
        _register_btn(p_bom, "FPS_BrakePlan", "Press-Brake Planner", "Assign bent parts to shop press brakes, flag over-tonnage & batch by V-die.", "brake", _cmd_brake_planner)

        p_rel = make_panel("FPS_Panel_Release", "Shop Floor & Release")
        _register_btn(p_rel, "FPS_Travelers", "Shop Job Travelers", "Generate printable A4 Work Order routing cards with scannable Code-128 barcodes.", "traveler", _cmd_shop_travelers)
        _register_btn(p_rel, "FPS_PackingCg", "Packing & Lifting CG", "Calculate shipping crate dimensions, gross weight, CBM volume & lifting CG balance.", "packing", _cmd_packing_cg)
        _register_btn(p_rel, "FPS_ReleasePack", "One-Click Release Pack", "Generate full revision-stamped production release folder with all deliverables & manifest.", "release", _cmd_one_click_release)

        p_sw = make_panel("FPS_Panel_Gestures", "Gestures & Settings")
        _register_btn(p_sw, "FPS_SwGestures", "Gestures & Shortcuts", "Configure SolidWorks 4/8/12-direction Mouse Gestures, floating 'S'-Key Quick Bar, and Custom Keyboard Shortcuts for any Fusion or Suite feature.", "gestures", _cmd_gesture_settings)
        _register_custom_dialog_btn(p_sw, "FPS_SuiteSettings", "Suite Settings", "Configure revision, currency, stock sheet/bar sizes, etch layer & default V-notch options.", "settings", _SettingsCreatedHandler())

        # Register CustomEvent + start SolidWorks 12-Direction Mouse Gestures service
        try:
            _app.unregisterCustomEvent(_gesture_event_id)
        except Exception:
            pass
        _gesture_custom_event = _app.registerCustomEvent(_gesture_event_id)
        gh = _GestureCustomEventHandler()
        _gesture_custom_event.add(gh)
        _handlers.append(gh)

        _gesture_service = FusionGestureService(_app, _gesture_event_id)
        _gesture_service.start()

        log_info("Fusion Production Suite activated successfully.")
    except Exception:
        err = traceback.format_exc()
        log_error(err)
        if _ui:
            _ui.messageBox(f"Fusion Production Suite failed to start:\n\n{err}")


def stop(context):
    global _gesture_service, _gesture_custom_event
    try:
        if _gesture_service:
            _gesture_service.stop()
            _gesture_service = None
        if _app and _gesture_custom_event:
            try:
                _app.unregisterCustomEvent(_gesture_event_id)
            except Exception:
                pass
            _gesture_custom_event = None

        ws = _ui.workspaces.itemById("FusionSolidEnvironment") if _ui else None
        tab = ws.toolbarTabs.itemById(_tab_id) if ws else None
        if tab:
            for pid in _created_panel_ids:
                p = tab.toolbarPanels.itemById(pid)
                if p:
                    p.deleteMe()
            tab.deleteMe()

        for cid in _created_cmd_ids:
            cd = _ui.commandDefinitions.itemById(cid)
            if cd:
                cd.deleteMe()

        _created_cmd_ids.clear()
        _created_panel_ids.clear()
        _handlers.clear()
        log_info("Fusion Production Suite stopped cleanly.")
    except Exception:
        log_error(traceback.format_exc())
