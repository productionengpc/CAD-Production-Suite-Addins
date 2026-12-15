"""2D MaxRects Best-Short-Side-Fit Sheet Nesting & Purchasing Estimator with Visual SVG HTML output."""
from __future__ import annotations
import html
import os
from dataclasses import dataclass, field
from typing import Dict, List, Tuple

from core.fusion_scanner import ScannedComponent
from core.suite_core import SuiteSettings
from core.xlsx_writer import SimpleXlsxWorkbook


@dataclass
class PlacedBlank:
    part_name: str
    x: float
    y: float
    w: float
    h: float
    rotated: bool
    color_idx: int


@dataclass
class NestedSheet:
    sheet_num: int
    material: str
    thickness_mm: float
    sheet_w: float
    sheet_h: float
    margin: float
    placements: List[PlacedBlank] = field(default_factory=list)

    @property
    def used_area(self) -> float:
        return sum(p.w * p.h for p in self.placements)

    @property
    def util_pct(self) -> float:
        total = self.sheet_w * self.sheet_h
        return round(100.0 * self.used_area / total, 1) if total > 0 else 0.0


@dataclass
class MaterialNestGroup:
    material: str
    thickness_mm: float
    sheets: List[NestedSheet] = field(default_factory=list)
    oversized: List[str] = field(default_factory=list)

    @property
    def avg_util_pct(self) -> float:
        if not self.sheets:
            return 0.0
        tot = sum(s.sheet_w * s.sheet_h for s in self.sheets)
        used = sum(s.used_area for s in self.sheets)
        return round(100.0 * used / tot, 1) if tot > 0 else 0.0


@dataclass
class NestingReport:
    doc_name: str
    sheet_w: float
    sheet_h: float
    margin: float
    kerf: float
    batch: int
    groups: List[MaterialNestGroup] = field(default_factory=list)

    @property
    def total_sheets(self) -> int:
        return sum(len(g.sheets) for g in self.groups)

    @property
    def total_parts(self) -> int:
        return sum(len(s.placements) for g in self.groups for s in g.sheets)

    @property
    def overall_util_pct(self) -> float:
        all_sh = [s for g in self.groups for s in g.sheets]
        tot = sum(s.sheet_w * s.sheet_h for s in all_sh)
        used = sum(s.used_area for s in all_sh)
        return round(100.0 * used / tot, 1) if tot > 0 else 0.0


def _try_place(free_rects: List[Tuple[float, float, float, float]], pw: float, ph: float, kerf: float, allow_rot: bool):
    best_short = 1e18
    best_long = 1e18
    best_rect = None
    best_rot = False

    for fx, fy, fw, fh in free_rects:
        if pw <= fw + 1e-4 and ph <= fh + 1e-4:
            ss = min(abs(fw - pw), abs(fh - ph))
            ls = max(abs(fw - pw), abs(fh - ph))
            if ss < best_short or (abs(ss - best_short) < 1e-4 and ls < best_long):
                best_short, best_long, best_rect, best_rot = ss, ls, (fx, fy, pw, ph), False
        if allow_rot and abs(pw - ph) > 1e-3 and ph <= fw + 1e-4 and pw <= fh + 1e-4:
            ss = min(abs(fw - ph), abs(fh - pw))
            ls = max(abs(fw - ph), abs(fh - pw))
            if ss < best_short or (abs(ss - best_short) < 1e-4 and ls < best_long):
                best_short, best_long, best_rect, best_rot = ss, ls, (fx, fy, ph, pw), True

    if best_rect is None:
        return None, False

    ux, uy, uw, uh = best_rect[0], best_rect[1], best_rect[2] + kerf, best_rect[3] + kerf
    new_free: List[Tuple[float, float, float, float]] = []
    for fx, fy, fw, fh in free_rects:
        if ux >= fx + fw or ux + uw <= fx or uy >= fy + fh or uy + uh <= fy:
            new_free.append((fx, fy, fw, fh))
            continue
        if ux < fx + fw and ux + uw > fx:
            if uy > fy:
                new_free.append((fx, fy, fw, uy - fy))
            if uy + uh < fy + fh:
                new_free.append((fx, uy + uh, fw, (fy + fh) - (uy + uh)))
        if uy < fy + fh and uy + uh > fy:
            if ux > fx:
                new_free.append((fx, fy, ux - fx, fh))
            if ux + uw < fx + fw:
                new_free.append((ux + uw, fy, (fx + fw) - (ux + uw), fh))

    # Prune contained rectangles
    pruned: List[Tuple[float, float, float, float]] = []
    for i, a in enumerate(new_free):
        contained = False
        for j, b in enumerate(new_free):
            if i != j and a[0] >= b[0] - 1e-4 and a[1] >= b[1] - 1e-4 and a[0] + a[2] <= b[0] + b[2] + 1e-4 and a[1] + a[3] <= b[1] + b[3] + 1e-4:
                contained = True
                break
        if not contained:
            pruned.append(a)

    free_rects[:] = pruned
    return best_rect, best_rot


def run_2d_nesting(doc_name: str, components: List[ScannedComponent], settings: SuiteSettings, batch: int = 1) -> NestingReport:
    mult = max(1, int(batch))
    sw, sh, margin, kerf = settings.sheet_width_mm, settings.sheet_height_mm, settings.sheet_margin_mm, settings.part_kerf_mm
    usable_w = max(10.0, sw - 2 * margin)
    usable_h = max(10.0, sh - 2 * margin)

    rep = NestingReport(doc_name, sw, sh, margin, kerf, mult)
    groups: Dict[Tuple[str, float], List[ScannedComponent]] = {}
    for c in components:
        if c.category == "SheetMetal" and c.blank_length_mm > 0.5 and c.blank_width_mm > 0.5:
            groups.setdefault((c.material or "Mild Steel", round(c.thickness_mm, 2)), []).append(c)

    for (mat, thk), parts in sorted(groups.items()):
        mg = MaterialNestGroup(mat, thk)
        instances: List[Tuple[str, float, float, int]] = []
        color_map: Dict[str, int] = {}
        for c in parts:
            cidx = color_map.setdefault(c.part_name, len(color_map))
            pw, ph = max(c.blank_length_mm, c.blank_width_mm), min(c.blank_length_mm, c.blank_width_mm)
            fits = (pw <= usable_w + 0.01 and ph <= usable_h + 0.01) or (settings.allow_90_rotation and ph <= usable_w + 0.01 and pw <= usable_h + 0.01)
            if not fits:
                mg.oversized.append(f"{c.part_name} ({pw:.0f}x{ph:.0f}mm)")
                continue
            for _ in range(max(1, c.quantity) * mult):
                instances.append((c.part_name, pw, ph, cidx))

        instances.sort(key=lambda x: (x[1] * x[2], max(x[1], x[2])), reverse=True)
        bins: List[Tuple[NestedSheet, List[Tuple[float, float, float, float]]]] = []

        for pname, pw, ph, cidx in instances:
            placed = False
            for sheet_obj, free_rects in bins:
                rect, rot = _try_place(free_rects, pw, ph, kerf, settings.allow_90_rotation)
                if rect is not None:
                    sheet_obj.placements.append(PlacedBlank(pname, margin + rect[0], margin + rect[1], rect[2], rect[3], rot, cidx))
                    placed = True
                    break
            if not placed:
                new_sh = NestedSheet(len(bins) + 1, mat, thk, sw, sh, margin)
                free_r = [(0.0, 0.0, usable_w, usable_h)]
                bins.append((new_sh, free_r))
                rect, rot = _try_place(free_r, pw, ph, kerf, settings.allow_90_rotation)
                if rect is not None:
                    new_sh.placements.append(PlacedBlank(pname, margin + rect[0], margin + rect[1], rect[2], rect[3], rot, cidx))

        mg.sheets = [b[0] for b in bins]
        rep.groups.append(mg)
    return rep


def export_nesting_outputs(rep: NestingReport, xlsx_path: str, html_path: str) -> None:
    wb = SimpleXlsxWorkbook()
    s1 = wb.add_sheet("Sheet Purchasing Plan")
    s1.set_headers("Material", "Thickness (mm)", "Stock Sheet (mm)", "Sheets Needed", "Parts Nested", "Utilization (%)", "Scrap (%)", "Oversized")
    for g in rep.groups:
        s1.add_row(g.material, g.thickness_mm, f"{rep.sheet_w:.0f} x {rep.sheet_h:.0f}", len(g.sheets), sum(len(s.placements) for s in g.sheets), g.avg_util_pct, round(100.0 - g.avg_util_pct, 1), "; ".join(g.oversized) or "None")
    s1.add_total_row("TOTAL", "", f"{rep.sheet_w:.0f} x {rep.sheet_h:.0f}", rep.total_sheets, rep.total_parts, rep.overall_util_pct, round(100.0 - rep.overall_util_pct, 1), "")
    wb.save(xlsx_path)

    palette = ["#3b82f6", "#10b981", "#f59e0b", "#8b5cf6", "#ec4899", "#06b6d4", "#84cc16", "#f97316"]
    body = [f"<h1>2D Sheet Nesting &amp; Purchasing Estimate: {html.escape(rep.doc_name)}</h1>",
            f"<p>Stock: <strong>{rep.sheet_w:.0f}×{rep.sheet_h:.0f}mm</strong> | Batch: ×{rep.batch} | Sheets Needed: <strong>{rep.total_sheets}</strong> | Overall Util: <strong>{rep.overall_util_pct:.1f}%</strong></p>"]
    for g in rep.groups:
        body.append(f"<h2>{html.escape(g.material)} — {g.thickness_mm:.2f} mm ({len(g.sheets)} sheet(s), Avg Util {g.avg_util_pct:.1f}%)</h2>")
        for sh in g.sheets:
            rects = []
            for p in sh.placements:
                col = palette[p.color_idx % len(palette)]
                fs = max(18.0, min(42.0, min(p.w, p.h) * 0.16))
                rects.append(
                    f"<rect x='{p.x:.1f}' y='{p.y:.1f}' width='{p.w:.1f}' height='{p.h:.1f}' fill='{col}' fill-opacity='0.82' stroke='#0f172a' stroke-width='2.5'/>"
                    f"<text x='{p.x + p.w/2:.1f}' y='{p.y + p.h/2:.1f}' fill='#fff' font-size='{fs:.0f}' font-weight='bold' text-anchor='middle' dominant-baseline='middle'>{html.escape(p.part_name)}</text>"
                )
            body.append(
                f"<div style='background:#fff;border:1px solid #cbd5e1;border-radius:8px;padding:14px;margin-bottom:18px;'>"
                f"<strong>Sheet #{sh.sheet_num}</strong> — {len(sh.placements)} parts | Util: <strong>{sh.util_pct:.1f}%</strong><br><br>"
                f"<svg viewBox='0 0 {sh.sheet_w:.0f} {sh.sheet_h:.0f}' width='840' style='max-width:100%;background:#e2e8f0;border:1px solid #334155;'>{''.join(rects)}</svg></div>"
            )
    os.makedirs(os.path.dirname(html_path) or ".", exist_ok=True)
    with open(html_path, "w", encoding="utf-8") as f:
        f.write("<!DOCTYPE html><html><head><meta charset='utf-8'><style>body{font-family:'Barlow',sans-serif;background:#f8fafc;margin:24px;}h1,h2{color:#1b365d;}</style></head><body>" + "".join(body) + "</body></html>")
