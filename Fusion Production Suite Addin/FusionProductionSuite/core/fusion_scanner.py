"""Component data model and Autodesk Fusion Design scanner (safe fallback when imported outside Fusion)."""
from __future__ import annotations
import math
import re
from dataclasses import dataclass, field
from typing import Any, List, Optional, Tuple


HARDWARE_RE = re.compile(
    r"\b(bolt|screw|nut|washer|rivet|pem|stud|standoff|insert|din|iso|ansi|asme|shcs|bhcs|fhcs|hex|m3|m4|m5|m6|m8|m10|m12|m16|circlip|dowel|pin|hinge|latch|lock|grommet|caster|bearing|o-ring|fastener|clinch)\b",
    re.IGNORECASE,
)
TUBE_RE = re.compile(
    r"\b(rhs|shs|chs|tube|pipe|channel|angle|i-beam|h-beam|beam|c-channel|u-channel|square hollow|rectangular hollow|flat bar|round bar|extrusion|80/20|t-slot)\b",
    re.IGNORECASE,
)


@dataclass
class HoleInfo:
    diameter_mm: float
    center_x_mm: float = 0.0
    center_y_mm: float = 0.0
    min_bend_dist_mm: float = -1.0


@dataclass
class BendInfo:
    index: int
    length_mm: float
    angle_deg: float = 90.0
    radius_mm: float = 1.5
    direction: str = "UP"
    flange_length_mm: float = 30.0


@dataclass
class ScannedComponent:
    unique_key: str
    part_name: str
    part_number: str = ""
    description: str = ""
    category: str = "MachinedOrSolid"  # SheetMetal, TubeOrFrame, MachinedOrSolid, HardwareFastener, PurchasedComponent
    material: str = "Mild Steel"
    quantity: int = 1
    mass_kg: float = 0.0
    surface_area_sqm: float = 0.0
    thickness_mm: float = 0.0
    blank_length_mm: float = 0.0
    blank_width_mm: float = 0.0
    folded_length_mm: float = 0.0
    folded_width_mm: float = 0.0
    folded_height_mm: float = 0.0
    cut_perimeter_mm: float = 0.0
    pierce_count: int = 1
    bend_count: int = 0
    has_flat_pattern: bool = False
    finish: str = ""
    process_route: str = ""
    revision: str = ""
    vendor: str = ""
    notes: str = ""
    frame_profile: str = ""
    frame_cut_length_mm: float = 0.0
    holes: List[HoleInfo] = field(default_factory=list)
    bends: List[BendInfo] = field(default_factory=list)
    fusion_component: Any = None


def classify_component(is_sheet_metal: bool, name: str, desc: str = "", part_num: str = "") -> str:
    if is_sheet_metal:
        return "SheetMetal"
    text = f"{name} {desc} {part_num}".replace("_", " ")
    if TUBE_RE.search(text) and not HARDWARE_RE.search(text):
        return "TubeOrFrame"
    if HARDWARE_RE.search(text):
        return "HardwareFastener"
    return "MachinedOrSolid"


def suggest_default_route(category: str) -> str:
    return {
        "SheetMetal": "Laser -> Bend -> Weld -> Paint",
        "TubeOrFrame": "Saw/Tube Laser -> Weld -> Paint",
        "MachinedOrSolid": "CNC Machining -> Deburr",
        "HardwareFastener": "Stock / Hardware Kit",
        "PurchasedComponent": "Purchase / Assembly",
    }.get(category, "Assembly")


def _get_attr(comp: Any, name: str, default: str = "") -> str:
    try:
        attr = comp.attributes.itemByName("FusionProductionSuite", name)
        return str(attr.value).strip() if attr and attr.value is not None else default
    except Exception:
        return default


def set_component_attr(comp: Any, name: str, value: str) -> None:
    try:
        comp.attributes.add("FusionProductionSuite", name, str(value))
    except Exception:
        pass


def scan_fusion_design(design: Any, ensure_flat_patterns: bool = True) -> List[ScannedComponent]:
    """Recursively scans an active Autodesk Fusion Design for unique components, quantities, and physical/SM metrics."""
    root = design.rootComponent
    comp_counts: dict[str, Tuple[Any, int]] = {}

    # Count leaf occurrences recursively
    def walk_occurrences(occ_list: Any) -> None:
        for occ in occ_list:
            try:
                if occ.isSuppressed or not occ.isLightBulbOn:
                    continue
                child_occs = occ.childOccurrences
                if child_occs and child_occs.count > 0:
                    walk_occurrences(child_occs)
                    # Also include subassembly component if it holds its own solid bodies
                    if occ.component.bRepBodies.count == 0:
                        continue
                c = occ.component
                key = c.id
                if key in comp_counts:
                    comp_counts[key] = (c, comp_counts[key][1] + 1)
                else:
                    comp_counts[key] = (c, 1)
            except Exception:
                pass

    if root.occurrences.count > 0:
        walk_occurrences(root.occurrences)
    elif root.bRepBodies.count > 0:
        comp_counts[root.id] = (root, 1)

    results: List[ScannedComponent] = []
    for key, (comp, qty) in comp_counts.items():
        results.append(_extract_component(comp, qty, ensure_flat_patterns))

    results.sort(key=lambda x: (x.category, x.material.lower(), x.thickness_mm, x.part_name.lower()))
    return results


def _extract_component(comp: Any, qty: int, ensure_flat: bool) -> ScannedComponent:
    name = comp.name or "Component"
    part_num = (comp.partNumber or "").strip() or name
    desc = (comp.description or "").strip()
    is_sm = False
    try:
        is_sm = bool(comp.isSheetMetal)
    except Exception:
        pass

    cat = classify_component(is_sm, name, desc, part_num)

    # Material
    material = "Mild Steel"
    try:
        if comp.material and comp.material.name:
            material = comp.material.name.strip()
        elif comp.bRepBodies.count > 0 and comp.bRepBodies.item(0).material:
            material = comp.bRepBodies.item(0).material.name.strip()
    except Exception:
        pass

    # Physical properties (Fusion units: cm, cm^2, kg)
    mass_kg = 0.0
    area_sqm = 0.0
    try:
        pp = comp.physicalProperties
        mass_kg = round(float(pp.mass), 4)
        area_sqm = round(float(pp.area) / 10000.0, 4)
    except Exception:
        pass

    # Folded bounding box (cm -> mm)
    dims = [0.0, 0.0, 0.0]
    try:
        bb = comp.boundingBox
        dims = sorted([
            abs(bb.maxPoint.x - bb.minPoint.x) * 10.0,
            abs(bb.maxPoint.y - bb.minPoint.y) * 10.0,
            abs(bb.maxPoint.z - bb.minPoint.z) * 10.0,
        ])
    except Exception:
        pass

    sc = ScannedComponent(
        unique_key=comp.id,
        part_name=name,
        part_number=part_num,
        description=desc,
        category=cat,
        material=material,
        quantity=qty,
        mass_kg=mass_kg,
        surface_area_sqm=area_sqm,
        folded_length_mm=round(dims[2], 2),
        folded_width_mm=round(dims[1], 2),
        folded_height_mm=round(dims[0], 2),
        finish=_get_attr(comp, "Finish", ""),
        process_route=_get_attr(comp, "ProcessRoute", "") or suggest_default_route(cat),
        revision=_get_attr(comp, "Revision", ""),
        vendor=_get_attr(comp, "Vendor", ""),
        notes=_get_attr(comp, "ProductionNotes", ""),
        fusion_component=comp,
    )

    if cat == "TubeOrFrame":
        sc.frame_cut_length_mm = round(dims[2], 1)
        sc.frame_profile = desc or f"{round(dims[1], 1)}x{round(dims[0], 1)}"

    if is_sm:
        _extract_sheet_metal_metrics(comp, sc, ensure_flat)

    return sc


def _extract_sheet_metal_metrics(comp: Any, sc: ScannedComponent, ensure_flat: bool) -> None:
    try:
        rule = comp.activeSheetMetalRule
        if rule and rule.thickness:
            sc.thickness_mm = round(float(rule.thickness.value) * 10.0, 3)
    except Exception:
        pass

    fp = None
    try:
        fp = comp.flatPattern
        if fp is None and ensure_flat and comp.bRepBodies.count > 0:
            # Find largest planar face as stationary face for flat pattern creation
            best_face = None
            best_area = -1.0
            for body in comp.bRepBodies:
                if not body.isSheetMetal:
                    continue
                for face in body.faces:
                    try:
                        if face.geometry.surfaceType == 0 and face.area > best_area:
                            best_area = face.area
                            best_face = face
                    except Exception:
                        pass
            if best_face is not None:
                fp = comp.createFlatPattern(best_face)
    except Exception:
        fp = None

    if fp is None:
        sc.has_flat_pattern = False
        return

    sc.has_flat_pattern = True
    try:
        body = fp.flatBody
        bb = body.boundingBox
        dx = abs(bb.maxPoint.x - bb.minPoint.x) * 10.0
        dy = abs(bb.maxPoint.y - bb.minPoint.y) * 10.0
        dz = abs(bb.maxPoint.z - bb.minPoint.z) * 10.0
        sdims = sorted([dx, dy, dz])
        if sc.thickness_mm <= 0:
            sc.thickness_mm = round(sdims[0], 3)
        sc.blank_width_mm = round(sdims[1], 2)
        sc.blank_length_mm = round(sdims[2], 2)

        # Extract top face holes, pierce count, and laser cut perimeter
        top_face = fp.topFace
        if top_face is not None:
            perim_mm = 0.0
            pierces = 0
            for loop in top_face.loops:
                pierces += 1
                edges = loop.edges
                for edge in edges:
                    try:
                        perim_mm += float(edge.length) * 10.0
                    except Exception:
                        pass
                # Detect circular holes
                if edges.count == 1:
                    try:
                        geo = edges.item(0).geometry
                        if hasattr(geo, "radius"):
                            dia = round(float(geo.radius) * 20.0, 3)
                            sc.holes.append(HoleInfo(
                                diameter_mm=dia,
                                center_x_mm=round(geo.center.x * 10.0, 2),
                                center_y_mm=round(geo.center.y * 10.0, 2),
                            ))
                    except Exception:
                        pass
            sc.pierce_count = max(1, pierces)
            sc.cut_perimeter_mm = round(perim_mm, 1)

        # Extract bend lines from flat pattern
        bends_found = 0
        try:
            bend_edges = fp.bendLines
            if bend_edges:
                bends_found = bend_edges.count
                for i in range(bend_edges.count):
                    e = bend_edges.item(i)
                    sc.bends.append(BendInfo(
                        index=i + 1,
                        length_mm=round(float(e.length) * 10.0, 1),
                        angle_deg=90.0,
                        radius_mm=max(0.5, sc.thickness_mm),
                    ))
        except Exception:
            pass
        sc.bend_count = bends_found
    except Exception:
        pass
