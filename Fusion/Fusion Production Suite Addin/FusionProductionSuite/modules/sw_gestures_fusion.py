"""SolidWorks-style 4/8/12-direction Mouse Gestures (compact 104px wheel) for Autodesk Fusion on Windows.
Launches gesture_helper_proc.py in an isolated headless subprocess so Fusion's main Python GIL is NEVER
blocked by mouse hooks, tkinter runs on its own main thread, and Activate/Deactivate is instantaneous (<10ms).
"""
from __future__ import annotations
import json
import math
import os
import socket
import subprocess
import sys
import threading
from typing import Any, Dict, List, Optional

from core.suite_core import get_app_data_dir, log_info, log_warn

FUSION_CMD_ALIASES: Dict[str, List[str]] = {
    "Circle":       ["CircleCenterDiameter", "CircleCenterRadius", "SketchCircleCenterDiameter", "FusionDrawingCircleCommand"],
    "FinishSk":     ["FinishSketch", "SketchStop", "FusionDrawingSketchCloseCommand"],
    "Line":         ["DrawPolyline", "SketchLine", "LineCommand", "FusionDrawingLineCommand"],
    "Dimension":    ["SketchDimension", "FDWGSketchSmartConstarintDimCommand", "FusionDrawingSingleDimensionCmd", "DimensionCommand"],
    "Offset":       ["Offset", "SketchOffset", "FusionSurfaceOffsetCommand", "FusionDrawingOffsetCommand"],
    "CornerRect":   ["ShapeRectangleTwoPoint", "TwoPointRectangle", "SketchRectangleTwoPoint", "FusionDrawingRectangleCommand"],
    "CenterRect":   ["ShapeRectangleCenter", "CenterRectangle", "SketchRectangleCenter"],
    "Trim":         ["TrimSketchCmd", "Trim", "SketchTrim", "FusionDrawingTrimCommand"],
    "Spline":       ["DrawSpline", "FitPointSpline", "SketchSpline"],
    "Measure":      ["MeasureCommand", "InspectMeasure", "FusionDrawingMeasureCommand"],
    "NormalTo":     ["LookAtCommand", "ViewLookAt"],
    "Isometric":    ["HomeCommand", "ViewCubeHomeCommand", "HomeViewCommand"],
    "Flange":       ["FusionSheetMetalFlangeCommand", "SheetMetalFlange", "SMFlange"],
    "Extrude":      ["Extrude", "FusionExtrudeCommand", "SurfaceExtrude"],
    "Chamfer":      ["FusionChamferCommand", "Chamfer", "SketchChamfer"],
    "Fillet":       ["FusionFilletEdgesCommand", "Fillet", "FilletSketchCmd"],
    "ZoomFit":      ["FitCommand", "ZoomFitCommandGroup", "ZoomFitCommand", "FusionDrawingFitCmd"],
    "RectPattern":  ["PatternRectangular", "FusionRectangularPatternCommand", "RectangularSketchPatternCommand"],
    "Flatten":      ["FusionSheetMetalFlatPatternCmd", "FusionSheetMetalFlatPatternActivateCmd", "FusionSheetmetalUnfoldCommand", "SheetMetalCreateFlatPattern", "SheetMetalUnfold"],
    "CircPattern":  ["PatternCircular", "FusionCircularPatternCommand", "CircularSketchPatternCommand"],
    "Mirror":       ["MirrorCommand", "FusionMirrorCommand", "MirrorSketchCommand", "MirrorComponentsCmd", "MirrorDrawingCommand"],
    "PlaceComp":    ["FusionImportCommand", "FusionCreateNewComponentCommand", "InsertIntoCurrentDesignCommand", "NewComponentCommand"],
    "Rebuild":      ["FusionComputeAllCommand", "ComputeAllCommand", "UpdateAllCommand"],
    "Inspect":      ["InterferenceCheckCommand", "FusionHalfSectionViewCommand", "InterferenceCommand", "SectionAnalysisCommand"],
    "MateJoint":    ["JointAssembleCmdNew", "JointConstraintCmd", "JointAsBuiltCmd", "JointCommand", "AsBuiltJointCommand"],
    "RotateComp":   ["FusionMoveComponentsCommand", "MoveCommand", "FusionMoveCommand", "SketchMoveCmd", "FusionDrawingMoveCmd"],
    "Centermark":   ["FusionDrawingCentermarkCommand", "DrawingCenterMarkCmd", "CenterMarkCommand"],
    "ProjView":     ["FusionDrawingViewProjectCommand", "DrawingProjectedViewCmd", "ProjectedViewCommand"],
    "ModelItems":   ["FusionDrawingSingleDimensionCmd", "DrawingDimensionCmd", "DimensionCommand"],
    "Section":      ["FusionHalfSectionViewCommand", "FusionDrawingViewSectionCommand", "SectionAnalysisCommand", "DrawingSectionViewCmd"],
    "Note":         ["FusionDrawingMTextCommand", "MTextCmd", "DrawingTextCmd", "TextCommand"],
    "BaseView":     ["FusionDrawingViewBaseCommand", "DrawingBaseViewCmd", "BaseViewCommand"],
    "PartsList":    ["FusionDrawingCreatePartsListCommand", "FusionDrawingPartsListTableCommand", "DrawingPartsListCmd", "PartsListCommand"],
    "ShowHide":     ["VisibilityToggleCmd", "ShowHideBodyCmd", "SketchShowHideCommand", "FusionDrawingShowHideCommand"],
    "DirectEdit":   ["ParaMeshBaseFeatureCreateCommand", "ConvertToDMDesignCommand"],
    "PressPull":    ["FusionPressPullCommand", "FusionOffsetFacesCommand", "PressPullCommand"],
    "Hole":         ["FusionHoleCommand", "Hole"],
    "Shell":        ["FusionShellBodyCommand", "FusionShellCommand", "Shell"],
}


def active_slot_indices(direction_count: int) -> List[int]:
    if direction_count == 4:
        return [0, 3, 6, 9]
    if direction_count == 8:
        return [0, 2, 3, 5, 6, 7, 9, 11]
    return list(range(12))


def compute_sector_index(dx: float, dy: float, direction_count: int = 12, cancel_radius_px: float = 18.0) -> int:
    dist = math.hypot(dx, dy)
    if dist < cancel_radius_px:
        return -1
    n = direction_count if direction_count in (4, 8, 12) else 12
    deg = math.degrees(math.atan2(dx, -dy))
    if deg < 0:
        deg += 360.0
    slice_deg = 360.0 / n
    shifted = (deg + slice_deg * 0.5) % 360.0
    return max(0, min(n - 1, int(shifted / slice_deg)))


def default_fusion_gesture_profile() -> dict:
    return {
        "enabled": True,
        "direction_count": 12,
        "trigger": "RightClickDrag",
        "drag_threshold_px": 18,
        "wheel_radius_px": 104,
        "gestures": {
            "Sketch": [
                {"slot": 0,  "cmd": "Circle",     "label": "Circle"},
                {"slot": 1,  "cmd": "FinishSk",   "label": "Finish Sk"},
                {"slot": 2,  "cmd": "Line",       "label": "Line"},
                {"slot": 3,  "cmd": "Dimension",  "label": "Dimension"},
                {"slot": 4,  "cmd": "Offset",     "label": "Offset"},
                {"slot": 5,  "cmd": "CornerRect", "label": "Corner Rect"},
                {"slot": 6,  "cmd": "CenterRect", "label": "Center Rect"},
                {"slot": 7,  "cmd": "Trim",       "label": "Trim"},
                {"slot": 8,  "cmd": "Spline",     "label": "Spline"},
                {"slot": 9,  "cmd": "Measure",    "label": "Measure"},
                {"slot": 10, "cmd": "NormalTo",   "label": "Normal To"},
                {"slot": 11, "cmd": "Isometric",  "label": "Isometric"},
            ],
            "Design": [
                {"slot": 0,  "cmd": "Flange",      "label": "Flange"},
                {"slot": 1,  "cmd": "Extrude",     "label": "Extrude Cut"},
                {"slot": 2,  "cmd": "Chamfer",     "label": "Chamfer"},
                {"slot": 3,  "cmd": "Fillet",      "label": "Fillet"},
                {"slot": 4,  "cmd": "ZoomFit",     "label": "Zoom Fit"},
                {"slot": 5,  "cmd": "RectPattern", "label": "Linear Pat"},
                {"slot": 6,  "cmd": "Flatten",     "label": "Flatten"},
                {"slot": 7,  "cmd": "CircPattern", "label": "Circular Pat"},
                {"slot": 8,  "cmd": "Mirror",      "label": "Mirror"},
                {"slot": 9,  "cmd": "Measure",     "label": "Measure"},
                {"slot": 10, "cmd": "NormalTo",    "label": "Normal To"},
                {"slot": 11, "cmd": "Extrude",     "label": "Extrude Boss"},
            ],
            "Assembly": [
                {"slot": 0,  "cmd": "PlaceComp",   "label": "Insert Comp"},
                {"slot": 1,  "cmd": "Rebuild",     "label": "Rebuild"},
                {"slot": 2,  "cmd": "Inspect",     "label": "Inspect"},
                {"slot": 3,  "cmd": "MateJoint",   "label": "Mate/Joint"},
                {"slot": 4,  "cmd": "ZoomFit",     "label": "Zoom Fit"},
                {"slot": 5,  "cmd": "RectPattern", "label": "Linear Pat"},
                {"slot": 6,  "cmd": "RotateComp",  "label": "Rotate"},
                {"slot": 7,  "cmd": "CircPattern", "label": "Circular Pat"},
                {"slot": 8,  "cmd": "Mirror",      "label": "Mirror"},
                {"slot": 9,  "cmd": "Measure",     "label": "Measure"},
                {"slot": 10, "cmd": "NormalTo",    "label": "Normal To"},
                {"slot": 11, "cmd": "Isometric",   "label": "Isometric"},
            ],
            "Drawing": [
                {"slot": 0,  "cmd": "Centermark",  "label": "Centermark"},
                {"slot": 1,  "cmd": "ProjView",    "label": "Proj View"},
                {"slot": 2,  "cmd": "Circle",      "label": "Circle"},
                {"slot": 3,  "cmd": "Dimension",   "label": "Dimension"},
                {"slot": 4,  "cmd": "CornerRect",  "label": "Rectangle"},
                {"slot": 5,  "cmd": "Line",        "label": "Line"},
                {"slot": 6,  "cmd": "ModelItems",  "label": "Model Items"},
                {"slot": 7,  "cmd": "Section",     "label": "Section"},
                {"slot": 8,  "cmd": "Note",        "label": "Note"},
                {"slot": 9,  "cmd": "Measure",     "label": "Measure"},
                {"slot": 10, "cmd": "BaseView",    "label": "Base View"},
                {"slot": 11, "cmd": "PartsList",   "label": "BOM / List"},
            ],
        },
        "enable_s_key_bar": True,
        "s_bar_key": "S",
        "enable_keyboard_shortcuts": True,
        "s_bar_items": {
            "Sketch": [
                {"cmd": "Line",        "label": "Line"},
                {"cmd": "CornerRect",  "label": "Corner Rect"},
                {"cmd": "CenterRect",  "label": "Center Rect"},
                {"cmd": "Circle",      "label": "Circle"},
                {"cmd": "Dimension",   "label": "Dimension"},
                {"cmd": "Trim",        "label": "Trim"},
                {"cmd": "Offset",      "label": "Offset"},
                {"cmd": "Fillet",      "label": "Fillet"},
                {"cmd": "Mirror",      "label": "Mirror"},
                {"cmd": "Spline",      "label": "Spline"},
                {"cmd": "Measure",     "label": "Measure"},
                {"cmd": "FinishSk",    "label": "Finish Sketch"},
            ],
            "Design": [
                {"cmd": "Extrude",      "label": "Extrude"},
                {"cmd": "Flange",       "label": "Flange"},
                {"cmd": "Fillet",       "label": "Fillet"},
                {"cmd": "Chamfer",      "label": "Chamfer"},
                {"cmd": "Mirror",       "label": "Mirror"},
                {"cmd": "RectPattern",  "label": "Linear Pat"},
                {"cmd": "CircPattern",  "label": "Circular Pat"},
                {"cmd": "Flatten",      "label": "Flatten"},
                {"cmd": "Measure",      "label": "Measure"},
                {"cmd": "NormalTo",     "label": "Normal To"},
                {"cmd": "FPS_BatchDxf", "label": "Batch DXF"},
                {"cmd": "FPS_DfmCheck", "label": "DFM Check"},
            ],
            "Assembly": [
                {"cmd": "PlaceComp",       "label": "Insert Comp"},
                {"cmd": "MateJoint",       "label": "Mate/Joint"},
                {"cmd": "RotateComp",      "label": "Move/Rotate"},
                {"cmd": "RectPattern",     "label": "Linear Pat"},
                {"cmd": "Mirror",          "label": "Mirror"},
                {"cmd": "Inspect",         "label": "Inspect"},
                {"cmd": "Measure",         "label": "Measure"},
                {"cmd": "Rebuild",         "label": "Rebuild"},
                {"cmd": "FPS_ProdBom",     "label": "Prod BOM"},
                {"cmd": "FPS_Nesting",     "label": "2D Nesting"},
                {"cmd": "FPS_DfmCheck",    "label": "DFM Check"},
                {"cmd": "FPS_ReleasePack", "label": "Release Pack"},
            ],
            "Drawing": [
                {"cmd": "BaseView",    "label": "Base View"},
                {"cmd": "ProjView",    "label": "Proj View"},
                {"cmd": "Section",     "label": "Section"},
                {"cmd": "Dimension",   "label": "Dimension"},
                {"cmd": "Centermark",  "label": "Centermark"},
                {"cmd": "Note",        "label": "Note"},
                {"cmd": "PartsList",   "label": "BOM / List"},
                {"cmd": "Measure",     "label": "Measure"},
            ],
        },
        "keyboard_shortcuts": [
            {"key": "Ctrl+8",       "cmd": "NormalTo",        "label": "Look At / Normal To",    "context": "All"},
            {"key": "Ctrl+Shift+D", "cmd": "FPS_BatchDxf",    "label": "Batch Export Laser DXF", "context": "All"},
            {"key": "Ctrl+Shift+M", "cmd": "FPS_DfmCheck",    "label": "DFM & Design Check",     "context": "All"},
            {"key": "Ctrl+Shift+B", "cmd": "FPS_ProdBom",     "label": "Production BOM & Cost",  "context": "All"},
            {"key": "Ctrl+Shift+N", "cmd": "FPS_Nesting",     "label": "2D Sheet Nesting",       "context": "All"},
            {"key": "Ctrl+Shift+R", "cmd": "FPS_ReleasePack", "label": "One-Click Release Pack", "context": "All"},
        ],
    }


def build_fusion_command_catalog(ui: Any = None) -> List[Dict[str, str]]:
    """Collect curated SolidWorks defaults, Production Suite tools, and live Fusion CommandDefinitions."""
    curated: List[Dict[str, str]] = [
        # Curated SolidWorks Gesture Defaults & Common Modeling Commands
        {"cmd": "Circle",      "name": "Center Diameter Circle",        "label": "Circle",       "category": "Sketch"},
        {"cmd": "FinishSk",    "name": "Finish Sketch",                 "label": "Finish Sk",    "category": "Sketch"},
        {"cmd": "Line",        "name": "Line",                          "label": "Line",         "category": "Sketch"},
        {"cmd": "Dimension",   "name": "Sketch Dimension",              "label": "Dimension",    "category": "Sketch"},
        {"cmd": "Offset",      "name": "Sketch Offset",                 "label": "Offset",       "category": "Sketch"},
        {"cmd": "CornerRect",  "name": "2-Point Rectangle",             "label": "Corner Rect",  "category": "Sketch"},
        {"cmd": "CenterRect",  "name": "Center Rectangle",              "label": "Center Rect",  "category": "Sketch"},
        {"cmd": "Trim",        "name": "Sketch Trim",                   "label": "Trim",         "category": "Sketch"},
        {"cmd": "Spline",      "name": "Fit Point Spline",              "label": "Spline",       "category": "Sketch"},
        {"cmd": "Flange",      "name": "Sheet Metal Flange",            "label": "Flange",       "category": "Solid & Sheet Metal"},
        {"cmd": "Extrude",     "name": "Extrude (Boss / Cut)",          "label": "Extrude",      "category": "Solid & Sheet Metal"},
        {"cmd": "Chamfer",     "name": "Chamfer",                       "label": "Chamfer",      "category": "Solid & Sheet Metal"},
        {"cmd": "Fillet",      "name": "Fillet",                        "label": "Fillet",       "category": "Solid & Sheet Metal"},
        {"cmd": "Flatten",     "name": "Create Flat Pattern / Unfold",  "label": "Flatten",      "category": "Solid & Sheet Metal"},
        {"cmd": "RectPattern", "name": "Rectangular Pattern",           "label": "Linear Pat",   "category": "Solid & Sheet Metal"},
        {"cmd": "CircPattern", "name": "Circular Pattern",              "label": "Circular Pat", "category": "Solid & Sheet Metal"},
        {"cmd": "Mirror",      "name": "Mirror",                        "label": "Mirror",       "category": "Solid & Sheet Metal"},
        {"cmd": "PlaceComp",   "name": "Insert / New Component",        "label": "Insert Comp",  "category": "Assembly"},
        {"cmd": "Rebuild",     "name": "Compute All / Rebuild",         "label": "Rebuild",      "category": "Assembly"},
        {"cmd": "MateJoint",   "name": "Joint / Mate",                  "label": "Mate/Joint",   "category": "Assembly"},
        {"cmd": "RotateComp",  "name": "Move / Rotate Component",       "label": "Rotate",       "category": "Assembly"},
        {"cmd": "Measure",     "name": "Measure",                       "label": "Measure",      "category": "View & Inspect"},
        {"cmd": "Inspect",     "name": "Interference / Section Inspect","label": "Inspect",      "category": "View & Inspect"},
        {"cmd": "ZoomFit",     "name": "Zoom Fit All",                  "label": "Zoom Fit",     "category": "View & Inspect"},
        {"cmd": "NormalTo",    "name": "Look At / Normal To",           "label": "Normal To",    "category": "View & Inspect"},
        {"cmd": "Isometric",   "name": "Home / Isometric View",         "label": "Isometric",    "category": "View & Inspect"},
        {"cmd": "ShowHide",    "name": "Show / Hide (Design Toggle)",   "label": "Show/Hide",    "category": "View & Inspect"},
        {"cmd": "PressPull",   "name": "Press Pull / Offset Faces",     "label": "Press Pull",   "category": "Solid & Sheet Metal"},
        {"cmd": "Hole",        "name": "Hole",                          "label": "Hole",         "category": "Solid & Sheet Metal"},
        {"cmd": "Shell",       "name": "Shell",                         "label": "Shell",        "category": "Solid & Sheet Metal"},
        {"cmd": "DirectEdit",  "name": "Direct Edit (Base Feature)",    "label": "Direct Edit",  "category": "Solid & Sheet Metal"},
        {"cmd": "Centermark",  "name": "Drawing Centermark",            "label": "Centermark",   "category": "Drawing"},
        {"cmd": "ProjView",    "name": "Projected View",                "label": "Proj View",    "category": "Drawing"},
        {"cmd": "ModelItems",  "name": "Drawing Dimension",             "label": "Model Items",  "category": "Drawing"},
        {"cmd": "Section",     "name": "Section View / Analysis",       "label": "Section",      "category": "Drawing"},
        {"cmd": "Note",        "name": "Text / Note",                   "label": "Note",         "category": "Drawing"},
        {"cmd": "BaseView",    "name": "Base View",                     "label": "Base View",    "category": "Drawing"},
        {"cmd": "PartsList",   "name": "Parts List / BOM",              "label": "BOM / List",   "category": "Drawing"},
        # Design & Production Suite Commands
        {"cmd": "FPS_BatchDxf",    "name": "Batch Export Laser DXF",        "label": "Batch DXF",    "category": "Production Suite"},
        {"cmd": "FPS_EtchDxf",     "name": "Laser Etch DXFs",               "label": "Laser Etch",   "category": "Production Suite"},
        {"cmd": "FPS_BendSetup",   "name": "Bend Setup Sheets",             "label": "Bend Setup",   "category": "Production Suite"},
        {"cmd": "FPS_DfmCheck",    "name": "DFM & Design Check",            "label": "DFM Check",    "category": "Production Suite"},
        {"cmd": "FPS_PemCheck",    "name": "PEM & ISO Hole Check",          "label": "PEM Check",    "category": "Production Suite"},
        {"cmd": "FPS_BulkProps",   "name": "Properties & Routing",          "label": "Properties",   "category": "Production Suite"},
        {"cmd": "FPS_EcoDiff",     "name": "ECO Revision Diff",             "label": "ECO Diff",     "category": "Production Suite"},
        {"cmd": "FPS_ProdBom",     "name": "Production BOM & Cost",         "label": "Prod BOM",     "category": "Production Suite"},
        {"cmd": "FPS_Nesting",     "name": "2D Sheet Nesting",              "label": "2D Nesting",   "category": "Production Suite"},
        {"cmd": "FPS_Kitting",     "name": "Weldment & Hardware Kit",       "label": "Weld Kit",     "category": "Production Suite"},
        {"cmd": "FPS_BrakePlan",   "name": "Press-Brake Planner",           "label": "Brake Plan",   "category": "Production Suite"},
        {"cmd": "FPS_Travelers",   "name": "Shop Job Travelers",            "label": "Travelers",    "category": "Production Suite"},
        {"cmd": "FPS_PackingCg",   "name": "Packing & Lifting CG",          "label": "Packing CG",   "category": "Production Suite"},
        {"cmd": "FPS_ReleasePack", "name": "One-Click Release Pack",        "label": "Release Pack", "category": "Production Suite"},
    ]

    result: List[Dict[str, str]] = []
    # Add SW Gesture Defaults copy at top for instant filtering
    for item in curated:
        if item["category"] != "Production Suite":
            result.append({**item, "category": "SW Gesture Defaults"})
    result.extend(curated)

    seen_ids = {item["cmd"] for item in curated}
    for aliases in FUSION_CMD_ALIASES.values():
        seen_ids.update(aliases)

    # Scan live Fusion ui.commandDefinitions for every built-in command
    if ui is not None:
        live_entries: List[Dict[str, str]] = []
        try:
            defs = ui.commandDefinitions
            for i in range(defs.count):
                cd = defs.item(i)
                if not cd:
                    continue
                cid = str(getattr(cd, "id", "") or "").strip()
                cname = str(getattr(cd, "name", "") or "").strip()
                if not cid or not cname or cid in seen_ids or cid.startswith("FPS_"):
                    continue
                seen_ids.add(cid)
                low = f"{cid} {cname}".lower()
                if any(k in cid for k in ("Publisher", "Sim", "CAM", "Iron", "Electron", "Ecad", "MAGNest")):
                    cat = "Other Fusion Commands"
                elif "sketch" in low:
                    cat = "Sketch"
                elif any(k in low for k in ("drawing", "callout", "balloon", "partslist", "view")):
                    cat = "Drawing"
                elif any(k in low for k in ("joint", "component", "asbuilt", "rigid", "assembly", "contact")):
                    cat = "Assembly"
                elif any(k in low for k in ("sheet", "flange", "bend", "extrude", "fillet", "chamfer", "hole", "shell", "loft", "sweep", "revolve", "combine", "split", "pattern", "mirror")):
                    cat = "Solid & Sheet Metal"
                elif any(k in low for k in ("measure", "inspect", "section", "zoom", "lookat", "camera", "orbit", "pan", "visibility")):
                    cat = "View & Inspect"
                else:
                    cat = "Other Fusion Commands"
                live_entries.append({"cmd": cid, "name": cname, "label": cname[:14], "category": cat})
        except Exception:
            pass
        live_entries.sort(key=lambda d: (d["category"], d["name"].lower()))
        result.extend(live_entries)

    return result


def get_gesture_profile_path() -> str:
    return os.path.join(get_app_data_dir(), "fusion_sw_gestures.json")


def load_gesture_profile() -> dict:
    path = get_gesture_profile_path()
    defaults = default_fusion_gesture_profile()
    try:
        if os.path.exists(path):
            with open(path, "r", encoding="utf-8") as f:
                prof = json.load(f)
            # Ensure all 4 contexts and S-Key / Keyboard Shortcut sections exist without overwriting user edits
            gestures = prof.setdefault("gestures", {})
            changed = False
            for ctx, slots in defaults["gestures"].items():
                if ctx not in gestures or not gestures[ctx]:
                    gestures[ctx] = slots
                    changed = True
            for k in ("enable_s_key_bar", "s_bar_key", "enable_keyboard_shortcuts", "keyboard_shortcuts"):
                if k not in prof:
                    prof[k] = defaults[k]
                    changed = True
            sbar = prof.setdefault("s_bar_items", {})
            for ctx, items in defaults["s_bar_items"].items():
                if ctx not in sbar or not sbar[ctx]:
                    sbar[ctx] = items
                    changed = True
            if changed:
                save_gesture_profile(prof)
            return prof
    except Exception:
        pass
    save_gesture_profile(defaults)
    return defaults


def save_gesture_profile(prof: dict) -> None:
    try:
        with open(get_gesture_profile_path(), "w", encoding="utf-8") as f:
            json.dump(prof, f, indent=2)
    except Exception:
        pass


def detect_fusion_context(app: Any) -> str:
    try:
        prod = app.activeProduct
        if prod and "Drawing" in str(getattr(prod, "productType", "")):
            return "Drawing"
        edit_obj = app.activeEditObject
        if edit_obj and "Sketch" in type(edit_obj).__name__:
            return "Sketch"
        if prod and hasattr(prod, "rootComponent") and prod.rootComponent.occurrences.count > 1:
            return "Assembly"
    except Exception:
        pass
    return "Design"


def execute_fusion_gesture_command(app: Any, ui: Any, cmd_alias: str, sector: int = -1, profile: Optional[dict] = None) -> bool:
    if not cmd_alias and sector >= 0 and profile is not None:
        ctx = detect_fusion_context(app)
        all_slots = profile.get("gestures", {}).get(ctx, [])
        ndir = int(profile.get("direction_count", 12))
        indices = active_slot_indices(ndir if ndir in (4, 8, 12) else 12)
        if 0 <= sector < len(indices):
            slot_idx = indices[sector]
            if slot_idx < len(all_slots):
                cmd_alias = all_slots[slot_idx].get("cmd", "")
    if not cmd_alias:
        return False

    candidates = FUSION_CMD_ALIASES.get(cmd_alias, [cmd_alias])
    found_disabled = False
    for cid in candidates:
        try:
            cd = ui.commandDefinitions.itemById(cid)
            if cd is not None:
                ctrl_def = getattr(cd, "controlDefinition", None)
                if ctrl_def is not None and hasattr(ctrl_def, "isEnabled") and not ctrl_def.isEnabled:
                    found_disabled = True
                    continue
                cd.execute()
                return True
        except Exception as ex:
            log_warn(f"Fusion command '{cid}' execution error: {ex}")
    if found_disabled:
        log_warn(f"Fusion command '{cmd_alias}' is currently disabled in the active workspace/selection.")
    else:
        log_warn(f"Fusion command alias '{cmd_alias}' did not match an active CommandDefinition.")
    return False


def _resolve_fusion_python_exe() -> Optional[str]:
    candidates = [
        os.path.join(sys.prefix, "python.exe"),
        os.path.join(os.path.dirname(sys.executable), "Python", "python.exe"),
        sys.executable,
    ]
    for p in candidates:
        if p and p.lower().endswith("python.exe") and os.path.exists(p):
            return p
    return None


class FusionGestureService:
    """Manages the zero-GIL isolated gesture_helper_proc.py subprocess + visual editor + localhost UDP bridge."""

    def __init__(self, app: Any, custom_event_id: str):
        self.app = app
        self.custom_event_id = custom_event_id
        self.profile = load_gesture_profile()
        self._proc: Optional[subprocess.Popen] = None
        self._editor_proc: Optional[subprocess.Popen] = None
        self._sock: Optional[socket.socket] = None
        self._udp_port: int = 0
        self._listener: Optional[threading.Thread] = None
        self._stop_evt = threading.Event()
        self._helper_ctrl_port: int = 0

    def is_running(self) -> bool:
        return self._proc is not None and self._proc.poll() is None

    def _ensure_udp_bridge(self) -> int:
        if self._sock is not None and self._udp_port > 0:
            return self._udp_port
        self._stop_evt.clear()
        self._sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self._sock.bind(("127.0.0.1", 0))
        self._sock.settimeout(0.3)
        self._udp_port = int(self._sock.getsockname()[1])
        self._listener = threading.Thread(target=self._udp_loop, name="FPS_UdpBridge", daemon=True)
        self._listener.start()
        return self._udp_port

    def _any_hook_feature_enabled(self) -> bool:
        p = self.profile or {}
        return bool(
            p.get("enabled", True)
            or p.get("enable_s_key_bar", True)
            or p.get("enable_keyboard_shortcuts", True)
        )

    def start(self) -> None:
        if os.name != "nt":
            return
        self._ensure_udp_bridge()
        self.profile = load_gesture_profile()
        if not self._any_hook_feature_enabled():
            self.stop_helper()
            return
        if self.is_running():
            return

        py_exe = _resolve_fusion_python_exe()
        helper_script = os.path.join(os.path.dirname(os.path.abspath(__file__)), "gesture_helper_proc.py")
        if not py_exe or not os.path.exists(helper_script):
            log_warn(f"Could not locate Fusion python.exe ({py_exe}) or helper ({helper_script}).")
            return

        creation_flags = getattr(subprocess, "CREATE_NO_WINDOW", 0x08000000)
        self._proc = subprocess.Popen(
            [py_exe, helper_script, str(self._udp_port), str(os.getpid()), get_gesture_profile_path()],
            creationflags=creation_flags,
            close_fds=True,
        )
        log_info(f"Fusion Mouse Gesture helper started (PID={self._proc.pid}, zero-GIL isolated).")

    def stop_helper(self) -> None:
        if self._helper_ctrl_port and self._sock:
            try:
                self._sock.sendto(b'{"quit":true}', ("127.0.0.1", self._helper_ctrl_port))
            except Exception:
                pass
        if self._proc is not None:
            try:
                self._proc.terminate()
            except Exception:
                pass
            self._proc = None
        self._helper_ctrl_port = 0

    def stop(self) -> None:
        self.stop_helper()
        if self._editor_proc is not None:
            try:
                self._editor_proc.terminate()
            except Exception:
                pass
            self._editor_proc = None
        self._stop_evt.set()
        if self._sock is not None:
            try:
                self._sock.close()
            except Exception:
                pass
            self._sock = None
        self._udp_port = 0

    def reload_profile(self) -> None:
        """Hot-reloads fusion_sw_gestures.json after Save & Apply in the visual customizer."""
        self.profile = load_gesture_profile()
        if not self._any_hook_feature_enabled():
            self.stop_helper()
            return
        if not self.is_running():
            self.start()
            return
        if self._helper_ctrl_port and self._sock:
            try:
                self._sock.sendto(b'{"reload":true,"paused":false}', ("127.0.0.1", self._helper_ctrl_port))
            except Exception:
                pass

    def set_helper_paused(self, paused: bool) -> None:
        if self._helper_ctrl_port and self._sock:
            try:
                self._sock.sendto(json.dumps({"paused": bool(paused)}).encode("utf-8"), ("127.0.0.1", self._helper_ctrl_port))
            except Exception:
                pass

    def open_customizer(self, ui: Any, initial_ctx: str = "Design") -> bool:
        """Launches the standalone Barlow visual wheel customizer window (zero GIL impact)."""
        if os.name != "nt":
            return False
        udp_port = self._ensure_udp_bridge()
        py_exe = _resolve_fusion_python_exe()
        editor_script = os.path.join(os.path.dirname(os.path.abspath(__file__)), "gesture_editor_proc.py")
        if not py_exe or not os.path.exists(editor_script):
            log_warn(f"Could not locate Fusion python.exe ({py_exe}) or editor ({editor_script}).")
            return False

        # Close previous editor instance if still open so user never gets duplicates
        if self._editor_proc is not None and self._editor_proc.poll() is None:
            try:
                self._editor_proc.terminate()
            except Exception:
                pass
            self._editor_proc = None

        # Dump live Fusion + Suite command catalog for instant search in the editor
        catalog_path = os.path.join(get_app_data_dir(), "fusion_commands_cache.json")
        try:
            catalog = build_fusion_command_catalog(ui)
            with open(catalog_path, "w", encoding="utf-8") as f:
                json.dump(catalog, f)
        except Exception:
            catalog_path = ""

        # Ensure profile file exists on disk
        load_gesture_profile()

        creation_flags = getattr(subprocess, "CREATE_NO_WINDOW", 0x08000000)
        self._editor_proc = subprocess.Popen(
            [py_exe, editor_script, get_gesture_profile_path(), catalog_path or "NONE", str(udp_port), str(os.getpid()), initial_ctx],
            creationflags=creation_flags,
            close_fds=True,
        )
        log_info(f"Fusion Mouse Gesture visual customizer opened (PID={self._editor_proc.pid}).")
        return True

    def send_context_to_helper(self, ctx: str) -> None:
        if self._helper_ctrl_port and self._sock:
            try:
                self._sock.sendto(json.dumps({"ctx": ctx}).encode("utf-8"), ("127.0.0.1", self._helper_ctrl_port))
            except Exception:
                pass

    def _udp_loop(self) -> None:
        while not self._stop_evt.is_set() and self._sock is not None:
            try:
                data, _ = self._sock.recvfrom(4096)
                msg = json.loads(data.decode("utf-8"))
                if "hello_ctrl_port" in msg:
                    self._helper_ctrl_port = int(msg["hello_ctrl_port"])
                    continue
                if msg.get("reload_profile"):
                    self.reload_profile()
                    continue
                if "editor_paused" in msg:
                    self.set_helper_paused(bool(msg["editor_paused"]))
                    continue
                if self.app is not None:
                    self.app.fireCustomEvent(self.custom_event_id, json.dumps(msg))
            except socket.timeout:
                continue
            except OSError:
                break
            except Exception:
                continue
