"""Single-line stroke laser DXF part-marking (ETCH_MARK layer + UP arrow) and Fusion flat-pattern DXF export."""
from __future__ import annotations
import os
from typing import Any, Dict, List, Tuple

from core.suite_core import SuiteSettings, format_thickness_tag, sanitize_filename, log_warn
from core.fusion_scanner import ScannedComponent
from modules.dxf_vnotch_module import process_dxf_file

# Normalized single-stroke CNC/Laser font on 0..1 x 0..1 cell
GLYPHS: Dict[str, List[Tuple[float, float, float, float]]] = {
    "0": [(0.1,0, 0.9,0), (0.9,0, 0.9,1), (0.9,1, 0.1,1), (0.1,1, 0.1,0), (0.1,0.15, 0.9,0.85)],
    "1": [(0.25,0.8, 0.55,1), (0.55,1, 0.55,0), (0.2,0, 0.9,0)],
    "2": [(0.1,0.8, 0.3,1), (0.3,1, 0.75,1), (0.75,1, 0.9,0.8), (0.9,0.8, 0.9,0.6), (0.9,0.6, 0.1,0), (0.1,0, 0.9,0)],
    "3": [(0.1,0.85, 0.3,1), (0.3,1, 0.75,1), (0.75,1, 0.9,0.8), (0.9,0.8, 0.7,0.52), (0.35,0.52, 0.7,0.52), (0.7,0.52, 0.9,0.25), (0.9,0.25, 0.75,0), (0.75,0, 0.25,0), (0.25,0, 0.1,0.15)],
    "4": [(0.75,0, 0.75,1), (0.75,1, 0.1,0.32), (0.1,0.32, 0.92,0.32)],
    "5": [(0.9,1, 0.15,1), (0.15,1, 0.15,0.55), (0.15,0.55, 0.72,0.55), (0.72,0.55, 0.9,0.38), (0.9,0.38, 0.9,0.15), (0.9,0.15, 0.72,0), (0.72,0, 0.2,0), (0.2,0, 0.1,0.15)],
    "6": [(0.85,0.9, 0.65,1), (0.65,1, 0.3,1), (0.3,1, 0.1,0.75), (0.1,0.75, 0.1,0.18), (0.1,0.18, 0.3,0), (0.3,0, 0.75,0), (0.75,0, 0.9,0.18), (0.9,0.18, 0.9,0.42), (0.9,0.42, 0.72,0.55), (0.72,0.55, 0.1,0.55)],
    "7": [(0.1,1, 0.9,1), (0.9,1, 0.35,0)],
    "8": [(0.25,0.52, 0.75,0.52), (0.25,0.52, 0.12,0.72), (0.12,0.72, 0.28,1), (0.28,1, 0.72,1), (0.72,1, 0.88,0.72), (0.88,0.72, 0.75,0.52), (0.25,0.52, 0.1,0.28), (0.1,0.28, 0.28,0), (0.28,0, 0.72,0), (0.72,0, 0.9,0.28), (0.9,0.28, 0.75,0.52)],
    "9": [(0.15,0.1, 0.35,0), (0.35,0, 0.72,0), (0.72,0, 0.9,0.25), (0.9,0.25, 0.9,0.82), (0.9,0.82, 0.72,1), (0.72,1, 0.28,1), (0.28,1, 0.1,0.82), (0.1,0.82, 0.1,0.58), (0.1,0.58, 0.28,0.45), (0.28,0.45, 0.9,0.45)],
    "A": [(0.05,0, 0.5,1), (0.5,1, 0.95,0), (0.22,0.35, 0.78,0.35)],
    "B": [(0.1,0, 0.1,1), (0.1,1, 0.7,1), (0.7,1, 0.88,0.82), (0.88,0.82, 0.88,0.65), (0.88,0.65, 0.7,0.52), (0.1,0.52, 0.72,0.52), (0.72,0.52, 0.9,0.35), (0.9,0.35, 0.9,0.15), (0.9,0.15, 0.72,0), (0.72,0, 0.1,0)],
    "C": [(0.9,0.82, 0.72,1), (0.72,1, 0.3,1), (0.3,1, 0.1,0.78), (0.1,0.78, 0.1,0.22), (0.1,0.22, 0.3,0), (0.3,0, 0.72,0), (0.72,0, 0.9,0.18)],
    "D": [(0.1,0, 0.1,1), (0.1,1, 0.65,1), (0.65,1, 0.9,0.75), (0.9,0.75, 0.9,0.25), (0.9,0.25, 0.65,0), (0.65,0, 0.1,0)],
    "E": [(0.9,1, 0.1,1), (0.1,1, 0.1,0), (0.1,0, 0.9,0), (0.1,0.52, 0.72,0.52)],
    "F": [(0.9,1, 0.1,1), (0.1,1, 0.1,0), (0.1,0.52, 0.72,0.52)],
    "G": [(0.9,0.82, 0.72,1), (0.72,1, 0.3,1), (0.3,1, 0.1,0.78), (0.1,0.78, 0.1,0.22), (0.1,0.22, 0.3,0), (0.3,0, 0.75,0), (0.75,0, 0.9,0.2), (0.9,0.2, 0.9,0.48), (0.9,0.48, 0.55,0.48)],
    "H": [(0.1,0, 0.1,1), (0.9,0, 0.9,1), (0.1,0.52, 0.9,0.52)],
    "I": [(0.25,1, 0.75,1), (0.5,1, 0.5,0), (0.25,0, 0.75,0)],
    "J": [(0.2,1, 0.85,1), (0.7,1, 0.7,0.2), (0.7,0.2, 0.52,0), (0.52,0, 0.25,0), (0.25,0, 0.1,0.2)],
    "K": [(0.1,0, 0.1,1), (0.9,1, 0.1,0.45), (0.35,0.62, 0.9,0)],
    "L": [(0.15,1, 0.15,0), (0.15,0, 0.9,0)],
    "M": [(0.05,0, 0.05,1), (0.05,1, 0.5,0.42), (0.5,0.42, 0.95,1), (0.95,1, 0.95,0)],
    "N": [(0.1,0, 0.1,1), (0.1,1, 0.9,0), (0.9,0, 0.9,1)],
    "O": [(0.28,1, 0.72,1), (0.72,1, 0.9,0.78), (0.9,0.78, 0.9,0.22), (0.9,0.22, 0.72,0), (0.72,0, 0.28,0), (0.28,0, 0.1,0.22), (0.1,0.22, 0.1,0.78), (0.1,0.78, 0.28,1)],
    "P": [(0.1,0, 0.1,1), (0.1,1, 0.72,1), (0.72,1, 0.9,0.82), (0.9,0.82, 0.9,0.62), (0.9,0.62, 0.72,0.48), (0.72,0.48, 0.1,0.48)],
    "Q": [(0.28,1, 0.72,1), (0.72,1, 0.9,0.78), (0.9,0.78, 0.9,0.22), (0.9,0.22, 0.72,0), (0.72,0, 0.28,0), (0.28,0, 0.1,0.22), (0.1,0.22, 0.1,0.78), (0.1,0.78, 0.28,1), (0.55,0.28, 0.95,-0.08)],
    "R": [(0.1,0, 0.1,1), (0.1,1, 0.72,1), (0.72,1, 0.9,0.82), (0.9,0.82, 0.9,0.62), (0.9,0.62, 0.72,0.48), (0.72,0.48, 0.1,0.48), (0.52,0.48, 0.9,0)],
    "S": [(0.88,0.85, 0.72,1), (0.72,1, 0.28,1), (0.28,1, 0.1,0.82), (0.1,0.82, 0.1,0.65), (0.1,0.65, 0.28,0.52), (0.28,0.52, 0.72,0.48), (0.72,0.48, 0.9,0.34), (0.9,0.34, 0.9,0.16), (0.9,0.16, 0.72,0), (0.72,0, 0.28,0), (0.28,0, 0.1,0.15)],
    "T": [(0.05,1, 0.95,1), (0.5,1, 0.5,0)],
    "U": [(0.1,1, 0.1,0.22), (0.1,0.22, 0.3,0), (0.3,0, 0.7,0), (0.7,0, 0.9,0.22), (0.9,0.22, 0.9,1)],
    "V": [(0.05,1, 0.5,0), (0.5,0, 0.95,1)],
    "W": [(0.02,1, 0.24,0), (0.24,0, 0.5,0.6), (0.5,0.6, 0.76,0), (0.76,0, 0.98,1)],
    "X": [(0.1,1, 0.9,0), (0.1,0, 0.9,1)],
    "Y": [(0.08,1, 0.5,0.5), (0.92,1, 0.5,0.5), (0.5,0.5, 0.5,0)],
    "Z": [(0.1,1, 0.9,1), (0.9,1, 0.1,0), (0.1,0, 0.9,0)],
    "-": [(0.15,0.5, 0.85,0.5)],
    "_": [(0.05,0, 0.95,0)],
    ".": [(0.45,0.02, 0.55,0.02), (0.55,0.02, 0.55,0.12), (0.55,0.12, 0.45,0.12), (0.45,0.12, 0.45,0.02)],
    "/": [(0.15,0, 0.85,1)],
    ":": [(0.45,0.2, 0.55,0.2), (0.45,0.75, 0.55,0.75)],
    "+": [(0.15,0.5, 0.85,0.5), (0.5,0.15, 0.5,0.85)],
    "#": [(0.28,0, 0.38,1), (0.62,0, 0.72,1), (0.1,0.35, 0.9,0.35), (0.1,0.68, 0.9,0.68)],
    "^": [(0.15,0.45, 0.5,1), (0.5,1, 0.85,0.45), (0.5,1, 0.5,0)],
    " ": [],
}


def format_etch_text(template: str, part_number: str, part_name: str, rev: str, thk_mm: float, qty: int = 1) -> str:
    raw = (template or "{PartNumber}").strip()
    thk = f"{thk_mm:.2f}".rstrip("0").rstrip(".") if thk_mm > 0 else ""
    out = (
        raw.replace("{PartNumber}", part_number or "")
        .replace("{PartName}", part_name or "")
        .replace("{Rev}", rev or "")
        .replace("{Thk}", thk)
        .replace("{Qty}", str(qty))
    )
    return " ".join(out.split()).upper()


def apply_etch_to_dxf_content(
    dxf_content: str,
    label_text: str,
    layer: str = "ETCH_MARK",
    aci_color: int = 3,
    text_height: float = 8.0,
    include_up_arrow: bool = True,
) -> Tuple[str, bool, int]:
    text = (label_text or "").strip().upper()
    if include_up_arrow and text:
        text = "^ " + text
    if not text:
        return dxf_content, False, 0

    lines = dxf_content.replace("\r\n", "\n").split("\n")
    min_x = min_y = 1e18
    max_x = max_y = -1e18
    in_entities = False
    entities_end_idx = -1
    max_handle = 0x100

    for i in range(0, len(lines) - 1, 2):
        code = lines[i].strip()
        val = lines[i + 1].strip()
        if code == "5":
            try:
                h = int(val, 16)
                if h > max_handle:
                    max_handle = h
            except ValueError:
                pass
        if code == "2" and val.upper() == "ENTITIES":
            in_entities = True
            continue
        if in_entities and code == "0" and val.upper() == "ENDSEC":
            entities_end_idx = i
            break
        if in_entities:
            if code in ("10", "11"):
                try:
                    x = float(val)
                    min_x = min(min_x, x)
                    max_x = max(max_x, x)
                except ValueError:
                    pass
            elif code in ("20", "21"):
                try:
                    y = float(val)
                    min_y = min(min_y, y)
                    max_y = max(max_y, y)
                except ValueError:
                    pass

    if entities_end_idx < 0 or min_x >= max_x or min_y >= max_y:
        return dxf_content, False, 0

    part_w = max_x - min_x
    part_h = max_y - min_y
    cx = (min_x + max_x) * 0.5
    cy = (min_y + max_y) * 0.5
    vertical = part_h > part_w * 1.45
    avail_long = (part_h if vertical else part_w) * 0.72
    avail_short = (part_w if vertical else part_h) * 0.45
    h = min(text_height, avail_short, avail_long / max(1.0, len(text) * 0.78))
    h = max(1.5, h)

    char_w = h * 0.60
    spacing = h * 0.18
    total_w = len(text) * char_w + max(0, len(text) - 1) * spacing
    start_x = -total_w * 0.5
    start_y = -h * 0.5

    strokes: List[Tuple[float, float, float, float]] = []
    for idx, ch in enumerate(text):
        segs = GLYPHS.get(ch, GLYPHS["-"])
        ox = start_x + idx * (char_w + spacing)
        for gx1, gy1, gx2, gy2 in segs:
            lx1, ly1 = ox + gx1 * char_w, start_y + gy1 * h
            lx2, ly2 = ox + gx2 * char_w, start_y + gy2 * h
            if vertical:
                strokes.append((cx - ly1, cy + lx1, cx - ly2, cy + lx2))
            else:
                strokes.append((cx + lx1, cy + ly1, cx + lx2, cy + ly2))

    next_h = max_handle + 16
    injected: List[str] = []
    for x1, y1, x2, y2 in strokes:
        injected.extend([
            "0", "LINE", "5", f"{next_h:X}", "100", "AcDbEntity",
            "8", layer, "62", str(aci_color), "100", "AcDbLine",
            "10", f"{x1:.4f}", "20", f"{y1:.4f}", "30", "0.0",
            "11", f"{x2:.4f}", "21", f"{y2:.4f}", "31", "0.0",
        ])
        next_h += 1

    out_lines = lines[:entities_end_idx] + injected + lines[entities_end_idx:]
    new_seed = f"{next_h + 32:X}"
    for i in range(len(out_lines) - 2):
        if out_lines[i].strip() == "$HANDSEED" and out_lines[i + 1].strip() == "5":
            out_lines[i + 2] = new_seed
            break

    return "\r\n".join(out_lines), True, len(strokes)


def apply_etch_to_file(dxf_path: str, label_text: str, settings: SuiteSettings) -> Tuple[bool, int]:
    with open(dxf_path, "r", encoding="utf-8", errors="ignore") as f:
        content = f.read()
    updated, ok, count = apply_etch_to_dxf_content(
        content,
        label_text,
        layer=settings.etch_layer_name,
        aci_color=settings.etch_aci_color,
        text_height=settings.etch_text_height_mm,
        include_up_arrow=settings.etch_include_up_arrow,
    )
    if ok:
        with open(dxf_path, "w", encoding="utf-8") as f:
            f.write(updated)
    return ok, count


def build_dxf_filename(sc: ScannedComponent, settings: SuiteSettings, revision: str = "", qty: int = 1) -> str:
    thk = format_thickness_tag(sc.thickness_mm)
    qty_part = f"_Qty{qty}" if settings.append_quantity_to_filename else ""
    rev_part = f"_{sanitize_filename(revision)}" if revision else ""
    if settings.thickness_as_prefix:
        stem = f"{thk}_{sanitize_filename(sc.part_name)}{qty_part}{rev_part}"
    else:
        stem = f"{sanitize_filename(sc.part_name)}_{thk}{qty_part}{rev_part}"
    return f"{stem}.dxf"


def build_dxf_subfolder(sc: ScannedComponent, settings: SuiteSettings) -> str:
    thk = format_thickness_tag(sc.thickness_mm)
    if settings.sort_into_material_subfolders and settings.sort_into_thickness_subfolders:
        return f"{sanitize_filename(sc.material)}_{thk}"
    if settings.sort_into_thickness_subfolders:
        return thk
    if settings.sort_into_material_subfolders:
        return sanitize_filename(sc.material)
    return ""


def export_fusion_flat_dxf(
    design: Any,
    sc: ScannedComponent,
    output_dxf_path: str,
    settings: SuiteSettings,
    revision: str = "",
    qty: int = 1,
) -> Tuple[bool, str]:
    """Exports a Fusion Sheet Metal flat pattern to DXF, cuts V-notches, and stamps ETCH_MARK."""
    comp = sc.fusion_component
    if comp is None or not sc.has_flat_pattern:
        return False, "No flat pattern available."

    fp = comp.flatPattern
    if fp is None:
        return False, "FlatPattern is None."

    os.makedirs(os.path.dirname(output_dxf_path) or ".", exist_ok=True)
    exported = False
    try:
        export_mgr = design.exportManager
        opts = export_mgr.createDXFFlatPatternExportOptions(output_dxf_path, fp)
        opts.isSplineConvertedToPolyline = True
        # Project bend centerlines when cutting V-notches or preserving bend lines
        opts.isCenterLinesProject = bool(settings.enable_notches or settings.include_bend_lines)
        opts.isExtentLinesProject = False
        exported = bool(export_mgr.execute(opts))
    except Exception as ex:
        log_warn(f"DXFFlatPatternExportOptions failed for {sc.part_name}: {ex}")
        try:
            sk = fp.sketches.add(fp.topFace)
            exported = bool(sk.saveAsDXF(output_dxf_path))
            sk.deleteMe()
        except Exception as ex2:
            return False, f"DXF export failed: {ex2}"

    if not exported or not os.path.exists(output_dxf_path):
        return False, "Fusion did not create DXF file."

    # Apply bend-line V-notches, duplicate cleanup, bend-line toggle, and horizontal orientation
    try:
        process_dxf_file(output_dxf_path, sc.thickness_mm, settings)
    except Exception as ex:
        log_warn(f"V-Notch post-processing warning for {sc.part_name}: {ex}")

    if settings.enable_auto_dxf_etch:
        label = format_etch_text(settings.etch_template, sc.part_number, sc.part_name, revision or sc.revision, sc.thickness_mm, qty)
        apply_etch_to_file(output_dxf_path, label, settings)

    return True, output_dxf_path
