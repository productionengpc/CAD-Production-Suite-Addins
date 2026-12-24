"""Browser thickness grouping for Autodesk Fusion assemblies (parity with Inventor & SOLIDWORKS).

Groups all visible, non-suppressed Sheet Metal occurrences by rounded sheet thickness into
named Fusion Browser Selection Sets ("<thickness> Bracket", e.g., "2mm Bracket", "3mm Bracket")
without disturbing assembly joints, rigid groups, or timeline history.
"""
from __future__ import annotations
from typing import Any, Dict, List, Tuple

from core.suite_core import build_thickness_folder_name, log_warn


def _get_sheet_metal_thickness_mm(comp: Any) -> float:
    try:
        if not comp.isSheetMetal:
            return 0.0
    except Exception:
        return 0.0

    try:
        rule = comp.activeSheetMetalRule
        if rule and rule.thickness:
            return round(float(rule.thickness.value) * 10.0, 3)
    except Exception:
        pass

    try:
        fp = comp.flatPattern
        if fp and fp.flatBody:
            bb = fp.flatBody.boundingBox
            dims = sorted([
                abs(bb.maxPoint.x - bb.minPoint.x) * 10.0,
                abs(bb.maxPoint.y - bb.minPoint.y) * 10.0,
                abs(bb.maxPoint.z - bb.minPoint.z) * 10.0,
            ])
            if dims[0] > 0:
                return round(dims[0], 3)
    except Exception:
        pass

    return 0.0


def group_sheet_metal_by_thickness(design: Any) -> Dict[str, Any]:
    """Creates Browser Selection Sets named '<thickness> Bracket' for every Sheet Metal thickness."""
    result: Dict[str, Any] = {
        "total_found": 0,
        "groups": [],
        "removed_old": 0,
        "message": "",
    }
    if design is None:
        result["message"] = "No active Fusion design."
        return result

    root = design.rootComponent
    by_thickness: Dict[float, List[Any]] = {}

    def walk(occ_list: Any) -> None:
        for occ in occ_list:
            try:
                if occ.isSuppressed or not occ.isLightBulbOn:
                    continue
                if occ.childOccurrences and occ.childOccurrences.count > 0:
                    walk(occ.childOccurrences)
                thk = _get_sheet_metal_thickness_mm(occ.component)
                if thk > 0:
                    key = round(thk, 3)
                    by_thickness.setdefault(key, []).append(occ)
                    result["total_found"] += 1
            except Exception as ex:
                log_warn(f"Group-by-thickness skipped occurrence: {ex}")

    if root.occurrences.count > 0:
        walk(root.occurrences)

    if not by_thickness:
        result["message"] = "No Sheet Metal occurrences with valid thickness were found in the active Fusion design."
        return result

    sel_sets = design.selectionSets
    # Remove any previous "* Bracket" selection sets so re-running stays clean
    try:
        to_delete = []
        for i in range(sel_sets.count):
            ss = sel_sets.item(i)
            if (ss.name or "").strip().lower().endswith(" bracket"):
                to_delete.append(ss)
        for ss in to_delete:
            try:
                ss.deleteMe()
                result["removed_old"] += 1
            except Exception:
                pass
    except Exception:
        pass

    for thk in sorted(by_thickness.keys()):
        occs = by_thickness[thk]
        folder_name = build_thickness_folder_name(thk)
        try:
            sel_sets.add(occs, folder_name)
            result["groups"].append((folder_name, thk, len(occs)))
        except Exception as ex:
            log_warn(f"Could not create selection set '{folder_name}': {ex}")

    result["message"] = (
        f"Grouped {result['total_found']} Sheet Metal occurrence(s) into "
        f"{len(result['groups'])} Browser Selection Set(s) under Selection Sets."
    )
    return result
