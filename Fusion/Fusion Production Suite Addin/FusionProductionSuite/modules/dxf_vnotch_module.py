"""Pure-Python DXF Bend-Line V-Notch & Flat-Pattern Post-Processor (parity with Inventor & SOLIDWORKS).

Supports:
- Bend-line V-notches in 4 shapes: Triangle, Circle, U-Slot, Rectangle
- Auto-sizing by sheet thickness or manual width/depth
- Duplicate overlapping LINE removal
- Optional bend-line retention or removal after cutting notches
- Optional 90-degree rotation so longest blank side lies horizontal
- Clean $HANDSEED update for AutoCAD / laser compatibility
"""
from __future__ import annotations
import math
from dataclasses import dataclass
from typing import Dict, List, Optional, Tuple

from core.suite_core import SuiteSettings


@dataclass
class DxfLineSeg:
    x1: float
    y1: float
    x2: float
    y2: float
    layer: str = "0"
    color: int = 7
    is_bend: bool = False
    is_notch: bool = False
    is_etch: bool = False


def is_bend_layer(layer_name: str) -> bool:
    if not layer_name:
        return False
    u = layer_name.upper()
    return ("BEND" in u) or ("FOLD" in u) or ("CENTERLINE" in u) or ("IV_BEND" in u)


def _dist(x1: float, y1: float, x2: float, y2: float) -> float:
    return math.hypot(x2 - x1, y2 - y1)


def _norm_angle(a: float) -> float:
    two_pi = 2.0 * math.pi
    while a < 0.0:
        a += two_pi
    while a >= two_pi:
        a -= two_pi
    return a


def _add_poly_arc(
    segs: List[DxfLineSeg],
    cx: float,
    cy: float,
    r: float,
    s1x: float,
    s1y: float,
    s2x: float,
    s2y: float,
    nx: float,
    ny: float,
    layer: str,
    color: int,
) -> None:
    steps = 8
    a1 = math.atan2(s1y - cy, s1x - cx)
    a2 = math.atan2(s2y - cy, s2x - cx)
    mid_a = math.atan2(ny, nx)
    diff = _norm_angle(a2 - a1)
    mid_diff = _norm_angle(mid_a - a1)
    sweep = diff if mid_diff <= diff else (diff - 2.0 * math.pi)

    px, py = s1x, s1y
    for k in range(1, steps + 1):
        a = a1 + sweep * (k / float(steps))
        qx = s2x if k == steps else cx + r * math.cos(a)
        qy = s2y if k == steps else cy + r * math.sin(a)
        segs.append(DxfLineSeg(px, py, qx, qy, layer=layer, color=color, is_notch=True))
        px, py = qx, qy


def _try_insert_notch(
    contour_segs: List[DxfLineSeg],
    px: float,
    py: float,
    in_x: float,
    in_y: float,
    width: float,
    depth: float,
    shape: str,
) -> bool:
    half_w = width * 0.5
    hit_idx = -1
    best_dist = 0.65
    hit_t = 0.0

    for i, seg in enumerate(contour_segs):
        if seg.is_notch or seg.is_etch:
            continue
        length = _dist(seg.x1, seg.y1, seg.x2, seg.y2)
        if length < width + 0.8:
            continue
        dx = (seg.x2 - seg.x1) / length
        dy = (seg.y2 - seg.y1) / length
        proj = (px - seg.x1) * dx + (py - seg.y1) * dy
        if proj < half_w + 0.25 or proj > length - half_w - 0.25:
            continue
        cx = seg.x1 + dx * proj
        cy = seg.y1 + dy * proj
        d = _dist(px, py, cx, cy)
        if d < best_dist:
            best_dist = d
            hit_idx = i
            hit_t = proj

    if hit_idx < 0:
        return False

    target = contour_segs.pop(hit_idx)
    seg_len = _dist(target.x1, target.y1, target.x2, target.y2)
    ex = (target.x2 - target.x1) / seg_len
    ey = (target.y2 - target.y1) / seg_len
    cx0 = target.x1 + ex * hit_t
    cy0 = target.y1 + ey * hit_t

    nx, ny = -ey, ex
    if nx * in_x + ny * in_y < 0.0:
        nx, ny = -nx, -ny

    p1x, p1y = cx0 - ex * half_w, cy0 - ey * half_w
    p2x, p2y = cx0 + ex * half_w, cy0 + ey * half_w

    contour_segs.append(DxfLineSeg(target.x1, target.y1, p1x, p1y, target.layer, target.color))
    contour_segs.append(DxfLineSeg(p2x, p2y, target.x2, target.y2, target.layer, target.color))

    sh = (shape or "Triangle").strip().lower()
    if sh.startswith("rect"):
        b1x, b1y = p1x + nx * depth, p1y + ny * depth
        b2x, b2y = p2x + nx * depth, p2y + ny * depth
        contour_segs.append(DxfLineSeg(p1x, p1y, b1x, b1y, target.layer, target.color, is_notch=True))
        contour_segs.append(DxfLineSeg(b1x, b1y, b2x, b2y, target.layer, target.color, is_notch=True))
        contour_segs.append(DxfLineSeg(b2x, b2y, p2x, p2y, target.layer, target.color, is_notch=True))
    elif sh.startswith("u"):
        straight_d = max(0.2, depth - half_w)
        b1x, b1y = p1x + nx * straight_d, p1y + ny * straight_d
        b2x, b2y = p2x + nx * straight_d, p2y + ny * straight_d
        contour_segs.append(DxfLineSeg(p1x, p1y, b1x, b1y, target.layer, target.color, is_notch=True))
        contour_segs.append(DxfLineSeg(b2x, b2y, p2x, p2y, target.layer, target.color, is_notch=True))
        _add_poly_arc(contour_segs, cx0 + nx * straight_d, cy0 + ny * straight_d, half_w, b1x, b1y, b2x, b2y, nx, ny, target.layer, target.color)
    elif sh.startswith("circ"):
        _add_poly_arc(contour_segs, cx0, cy0, max(half_w, depth * 0.5), p1x, p1y, p2x, p2y, nx, ny, target.layer, target.color)
    else:  # Triangle
        tip_x, tip_y = cx0 + nx * depth, cy0 + ny * depth
        contour_segs.append(DxfLineSeg(p1x, p1y, tip_x, tip_y, target.layer, target.color, is_notch=True))
        contour_segs.append(DxfLineSeg(tip_x, tip_y, p2x, p2y, target.layer, target.color, is_notch=True))

    return True


def _parse_line_entity(ent: List[Tuple[str, str]]) -> Optional[DxfLineSeg]:
    layer = "0"
    color = 7
    x1 = y1 = x2 = y2 = 0.0
    has10 = has11 = False
    for code, val in ent:
        if code == "8":
            layer = val
        elif code == "62":
            try:
                color = int(val)
            except ValueError:
                pass
        elif code == "10":
            try:
                x1 = float(val)
                has10 = True
            except ValueError:
                pass
        elif code == "20":
            try:
                y1 = float(val)
            except ValueError:
                pass
        elif code == "11":
            try:
                x2 = float(val)
                has11 = True
            except ValueError:
                pass
        elif code == "21":
            try:
                y2 = float(val)
            except ValueError:
                pass
    if not (has10 and has11):
        return None
    return DxfLineSeg(
        x1, y1, x2, y2,
        layer=layer,
        color=color,
        is_bend=is_bend_layer(layer),
        is_etch=("ETCH" in layer.upper()),
    )


def _rotate_seg_90(s: DxfLineSeg) -> None:
    s.x1, s.y1 = -s.y1, s.x1
    s.x2, s.y2 = -s.y2, s.x2


def _rotate_raw_entity_90(ent: List[Tuple[str, str]]) -> None:
    for cx_code, cy_code in (("10", "20"), ("11", "21")):
        ix = next((i for i, (c, _) in enumerate(ent) if c == cx_code), -1)
        iy = next((i for i, (c, _) in enumerate(ent) if c == cy_code), -1)
        if ix >= 0 and iy >= 0:
            try:
                x = float(ent[ix][1])
                y = float(ent[iy][1])
                ent[ix] = (cx_code, f"{-y:.4f}")
                ent[iy] = (cy_code, f"{x:.4f}")
            except ValueError:
                pass
    for acode in ("50", "51"):
        ia = next((i for i, (c, _) in enumerate(ent) if c == acode), -1)
        if ia >= 0:
            try:
                deg = float(ent[ia][1])
                ent[ia] = (acode, f"{(deg + 90.0) % 360.0:.4f}")
            except ValueError:
                pass


def process_dxf_content(
    dxf_content: str,
    thickness_mm: float,
    settings: SuiteSettings,
) -> Tuple[str, Dict[str, Any]]:
    stats: Dict[str, Any] = {
        "notches_inserted": 0,
        "duplicates_removed": 0,
        "rotated_horizontal": False,
        "bend_lines_processed": 0,
    }
    if not dxf_content:
        return dxf_content, stats

    raw_lines = dxf_content.replace("\r\n", "\n").split("\n")
    entities_start = -1
    entities_end = -1
    handseed_idx = -1
    max_handle = 0x500

    for i in range(0, len(raw_lines) - 1, 2):
        code = raw_lines[i].strip()
        val = raw_lines[i + 1].strip()
        if code == "9" and val == "$HANDSEED" and i + 3 < len(raw_lines):
            handseed_idx = i + 3
        if code == "5":
            try:
                h = int(val, 16)
                if h > max_handle:
                    max_handle = h
            except ValueError:
                pass
        if code == "2" and val.upper() == "ENTITIES":
            entities_start = i + 2
        elif entities_start >= 0 and code == "0" and val.upper() == "ENDSEC":
            entities_end = i
            break

    if entities_start < 0 or entities_end < entities_start:
        return dxf_content, stats

    entities: List[List[Tuple[str, str]]] = []
    cur: Optional[List[Tuple[str, str]]] = None
    for i in range(entities_start, entities_end - 1, 2):
        c = raw_lines[i].strip()
        v = raw_lines[i + 1].strip()
        if c == "0":
            cur = [(c, v)]
            entities.append(cur)
        elif cur is not None:
            cur.append((c, v))

    line_segs: List[DxfLineSeg] = []
    bend_segs: List[DxfLineSeg] = []
    other_ents: List[List[Tuple[str, str]]] = []

    for ent in entities:
        if ent[0][1].upper() == "LINE":
            seg = _parse_line_entity(ent)
            if seg is None or _dist(seg.x1, seg.y1, seg.x2, seg.y2) < 1e-4:
                continue
            if seg.is_bend:
                bend_segs.append(seg)
            else:
                line_segs.append(seg)
        else:
            other_ents.append(ent)

    if settings.remove_duplicate_edges and len(line_segs) > 1:
        unique: List[DxfLineSeg] = []
        for s in line_segs:
            is_dup = any(
                (_dist(u.x1, u.y1, s.x1, s.y1) < 0.05 and _dist(u.x2, u.y2, s.x2, s.y2) < 0.05)
                or (_dist(u.x1, u.y1, s.x2, s.y2) < 0.05 and _dist(u.x2, u.y2, s.x1, s.y1) < 0.05)
                for u in unique
            )
            if is_dup:
                stats["duplicates_removed"] += 1
            else:
                unique.append(s)
        line_segs = unique

    stats["bend_lines_processed"] = len(bend_segs)

    if settings.enable_notches and bend_segs and line_segs:
        notch_w, notch_d = settings.get_effective_notch_dimensions(thickness_mm)
        for bend in bend_segs:
            blen = _dist(bend.x1, bend.y1, bend.x2, bend.y2)
            if blen < 1.0:
                continue
            ux = (bend.x2 - bend.x1) / blen
            uy = (bend.y2 - bend.y1) / blen
            if _try_insert_notch(line_segs, bend.x1, bend.y1, ux, uy, notch_w, notch_d, settings.notch_shape):
                stats["notches_inserted"] += 1
            if _try_insert_notch(line_segs, bend.x2, bend.y2, -ux, -uy, notch_w, notch_d, settings.notch_shape):
                stats["notches_inserted"] += 1

    xs = [p for s in (line_segs + bend_segs) for p in (s.x1, s.x2)]
    ys = [p for s in (line_segs + bend_segs) for p in (s.y1, s.y2)]
    if settings.orient_longest_side_horizontal and xs and ys:
        if (max(ys) - min(ys)) > (max(xs) - min(xs)) + 0.5:
            stats["rotated_horizontal"] = True
            for s in line_segs:
                _rotate_seg_90(s)
            for s in bend_segs:
                _rotate_seg_90(s)
            for ent in other_ents:
                _rotate_raw_entity_90(ent)

    next_h = max_handle + 16
    emitted: List[str] = []

    def emit_line(s: DxfLineSeg) -> None:
        nonlocal next_h
        emitted.extend(["0", "LINE", "5", f"{next_h:X}", "8", s.layer or "0"])
        next_h += 1
        if s.color != 7:
            emitted.extend(["62", str(s.color)])
        emitted.extend([
            "10", f"{s.x1:.4f}", "20", f"{s.y1:.4f}", "30", "0.0",
            "11", f"{s.x2:.4f}", "21", f"{s.y2:.4f}", "31", "0.0",
        ])

    for s in line_segs:
        emit_line(s)
    if settings.include_bend_lines:
        for b in bend_segs:
            emit_line(b)
    for ent in other_ents:
        for code, val in ent:
            if code == "5":
                emitted.extend(["5", f"{next_h:X}"])
                next_h += 1
            else:
                emitted.extend([code, val])

    out_lines = raw_lines[:entities_start] + emitted + raw_lines[entities_end:]
    if 0 <= handseed_idx < len(out_lines):
        out_lines[handseed_idx] = f"{next_h + 32:X}"

    return "\r\n".join(out_lines), stats


def process_dxf_file(dxf_path: str, thickness_mm: float, settings: SuiteSettings) -> Dict[str, Any]:
    with open(dxf_path, "r", encoding="utf-8", errors="ignore") as f:
        content = f.read()
    updated, stats = process_dxf_content(content, thickness_mm, settings)
    with open(dxf_path, "w", encoding="utf-8") as f:
        f.write(updated)
    return stats
