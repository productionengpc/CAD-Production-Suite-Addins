"""Production BOM, Material Purchasing Rollup, Paint Area, and Fabrication Cost Estimator for Fusion."""
from __future__ import annotations
import csv
import html
import os
from dataclasses import dataclass, field
from datetime import datetime
from typing import Dict, List, Tuple

from core.fusion_scanner import ScannedComponent
from core.suite_core import SuiteSettings
from core.xlsx_writer import SimpleXlsxWorkbook


@dataclass
class BomLine:
    item_no: int
    comp: ScannedComponent
    total_qty: int
    total_mass_kg: float
    total_paint_sqm: float
    blank_area_sqm: float
    laser_cut_m: float
    total_pierces: int
    total_bends: int
    mat_cost: float
    laser_cost: float
    bend_cost: float
    finish_cost: float
    extended_cost: float


@dataclass
class BomReport:
    doc_name: str
    batch: int
    currency: str
    lines: List[BomLine] = field(default_factory=list)
    rollup: List[Tuple[str, str, int, int, float, float, float]] = field(default_factory=list)

    @property
    def total_mass_kg(self) -> float:
        return round(sum(l.total_mass_kg for l in self.lines), 2)

    @property
    def total_paint_sqm(self) -> float:
        return round(sum(l.total_paint_sqm for l in self.lines), 2)

    @property
    def total_laser_m(self) -> float:
        return round(sum(l.laser_cut_m for l in self.lines), 2)

    @property
    def total_bends(self) -> int:
        return sum(l.total_bends for l in self.lines)

    @property
    def grand_total_cost(self) -> float:
        return round(sum(l.extended_cost for l in self.lines), 2)


def build_bom_report(doc_name: str, components: List[ScannedComponent], settings: SuiteSettings, batch: int = 1) -> BomReport:
    mult = max(1, int(batch))
    rep = BomReport(doc_name=doc_name, batch=mult, currency=settings.currency or "$")

    for idx, c in enumerate(components, start=1):
        tqty = max(1, c.quantity) * mult
        tmass = round(max(0.0, c.mass_kg) * tqty, 3)
        tarea = round(max(0.0, c.surface_area_sqm) * tqty, 3)
        b_sqm = round(((c.blank_length_mm * c.blank_width_mm) / 1_000_000.0) * tqty, 3)
        cut_m = round((c.cut_perimeter_mm / 1000.0) * tqty, 2)
        pierces = c.pierce_count * tqty
        bends = c.bend_count * tqty

        mat_cost = laser_cost = bend_cost = finish_cost = 0.0
        if c.category in ("SheetMetal", "TubeOrFrame", "MachinedOrSolid"):
            rate = settings.get_material_price_per_kg(c.material)
            scrap = (1.0 + max(0.0, settings.scrap_overhead_pct) / 100.0) if c.category == "SheetMetal" else 1.08
            mat_cost = round(tmass * rate * scrap, 2)
            if c.category == "SheetMetal":
                laser_cost = round(cut_m * settings.laser_rate_per_m + pierces * settings.laser_pierce_cost, 2)
                bend_cost = round(bends * settings.bend_cost_per_bend, 2)
            if c.finish and not any(w in c.finish.lower() for w in ("none", "raw")):
                finish_cost = round(tarea * settings.powder_coat_per_sqm, 2)

        ext = round(mat_cost + laser_cost + bend_cost + finish_cost, 2)
        rep.lines.append(BomLine(idx, c, tqty, tmass, tarea, b_sqm, cut_m, pierces, bends, mat_cost, laser_cost, bend_cost, finish_cost, ext))

    groups: Dict[Tuple[str, str], List[BomLine]] = {}
    for l in rep.lines:
        if l.comp.category in ("SheetMetal", "TubeOrFrame", "MachinedOrSolid"):
            thk = f"{l.comp.thickness_mm:.2f} mm" if l.comp.category == "SheetMetal" else (l.comp.frame_profile if l.comp.category == "TubeOrFrame" else "Solid / Bar")
            groups.setdefault((l.comp.material or "Mild Steel", thk), []).append(l)

    for (mat, thk), grp in sorted(groups.items()):
        rep.rollup.append((
            mat, thk, len(grp), sum(x.total_qty for x in grp),
            round(sum(x.total_mass_kg for x in grp), 2),
            round(sum(x.blank_area_sqm for x in grp), 3),
            round(sum(x.mat_cost for x in grp), 2),
        ))
    return rep


def export_bom_outputs(rep: BomReport, xlsx_path: str, csv_path: str, html_path: str) -> None:
    wb = SimpleXlsxWorkbook()
    s1 = wb.add_sheet("Executive Summary")
    s1.set_headers("Production Metric", "Value")
    s1.add_row("Design", rep.doc_name)
    s1.add_row("Generated", datetime.now().strftime("%Y-%m-%d %H:%M"))
    s1.add_row("Batch Multiplier", rep.batch)
    s1.add_row("Unique Parts", len(rep.lines))
    s1.add_row("Total Net Mass (kg)", rep.total_mass_kg)
    s1.add_row("Total Paint Area (m²)", rep.total_paint_sqm)
    s1.add_row("Total Laser Cut (m)", rep.total_laser_m)
    s1.add_row("Total Bends", rep.total_bends)
    s1.add_total_row(f"EST. TOTAL FABRICATION COST ({rep.currency})", rep.grand_total_cost)

    s2 = wb.add_sheet("Production BOM")
    s2.set_headers("Item", "Part Number", "Part Name", "Category", "Material", "Thk (mm)", "Blank (mm)", "Qty", "Mass (kg)", "Paint (m²)", "Laser (m)", "Bends", "Route", f"Est. Cost ({rep.currency})")
    for l in rep.lines:
        c = l.comp
        blank = f"{c.blank_length_mm:.1f} x {c.blank_width_mm:.1f}" if c.category == "SheetMetal" and c.blank_length_mm > 0 else ""
        s2.add_row(l.item_no, c.part_number, c.part_name, c.category, c.material, c.thickness_mm or None, blank, l.total_qty, l.total_mass_kg, l.total_paint_sqm, l.laser_cut_m, l.total_bends, c.process_route, l.extended_cost)
    s2.add_total_row("", "TOTAL", f"{len(rep.lines)} items", "", "", "", "", sum(l.total_qty for l in rep.lines), rep.total_mass_kg, rep.total_paint_sqm, rep.total_laser_m, rep.total_bends, "", rep.grand_total_cost)

    s3 = wb.add_sheet("Material Rollup")
    s3.set_headers("Material", "Thickness / Profile", "Unique Parts", "Total Pieces", "Net Mass (kg)", "Blank Area (m²)", f"Est. Mat Cost ({rep.currency})")
    for row in rep.rollup:
        s3.add_row(*row)
    wb.save(xlsx_path)

    os.makedirs(os.path.dirname(csv_path) or ".", exist_ok=True)
    with open(csv_path, "w", newline="", encoding="utf-8") as cf:
        w = csv.writer(cf)
        w.writerow(["Item", "PartNumber", "PartName", "Category", "Material", "ThicknessMm", "BlankLengthMm", "BlankWidthMm", "TotalQty", "TotalMassKg", "PaintSqM", "LaserMeters", "TotalBends", "Route", "ExtendedCost"])
        for l in rep.lines:
            c = l.comp
            w.writerow([l.item_no, c.part_number, c.part_name, c.category, c.material, c.thickness_mm, c.blank_length_mm, c.blank_width_mm, l.total_qty, l.total_mass_kg, l.total_paint_sqm, l.laser_cut_m, l.total_bends, c.process_route, l.extended_cost])

    rows_html = "".join(
        f"<tr><td>{l.item_no}</td><td>{html.escape(l.comp.part_number)}</td><td>{html.escape(l.comp.part_name)}</td>"
        f"<td>{l.comp.category}</td><td>{html.escape(l.comp.material)}</td><td>{l.comp.thickness_mm:.2f}</td>"
        f"<td>{l.total_qty}</td><td>{l.total_mass_kg:.2f}</td><td>{l.total_bends}</td><td>{html.escape(rep.currency)}{l.extended_cost:,.2f}</td></tr>"
        for l in rep.lines
    )
    os.makedirs(os.path.dirname(html_path) or ".", exist_ok=True)
    with open(html_path, "w", encoding="utf-8") as hf:
        hf.write(
            f"<!DOCTYPE html><html><head><meta charset='utf-8'><title>Production BOM - {html.escape(rep.doc_name)}</title>"
            "<style>body{font-family:'Barlow',sans-serif;background:#f8fafc;margin:24px;}h1{color:#1b365d;}table{width:100%;border-collapse:collapse;background:#fff;font-size:13px;}th{background:#1b365d;color:#fff;padding:8px;text-align:left;}td{padding:7px 8px;border-bottom:1px solid #e2e8f0;}</style></head><body>"
            f"<h1>Production BOM &amp; Cost Sheet: {html.escape(rep.doc_name)} (Batch ×{rep.batch})</h1>"
            f"<p>Total Mass: <strong>{rep.total_mass_kg:.2f} kg</strong> | Paint Area: <strong>{rep.total_paint_sqm:.2f} m²</strong> | Laser: <strong>{rep.total_laser_m:.1f} m</strong> | Bends: <strong>{rep.total_bends}</strong> | Est. Cost: <strong>{html.escape(rep.currency)}{rep.grand_total_cost:,.2f}</strong></p>"
            f"<table><thead><tr><th>#</th><th>Part Number</th><th>Part Name</th><th>Category</th><th>Material</th><th>Thk</th><th>Qty</th><th>Mass(kg)</th><th>Bends</th><th>Est. Cost</th></tr></thead><tbody>{rows_html}</tbody></table></body></html>"
        )
