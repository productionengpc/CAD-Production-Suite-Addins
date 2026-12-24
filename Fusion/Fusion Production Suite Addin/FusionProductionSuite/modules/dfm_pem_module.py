"""DFM & Pre-Release Quality Auditor + PEM / Rivet-Nut / ISO Hole Validator for Fusion."""
from __future__ import annotations
import html
import os
from dataclasses import dataclass, field
from datetime import datetime
from typing import Dict, List, Tuple

from core.suite_core import SuiteSettings
from core.fusion_scanner import ScannedComponent
from core.xlsx_writer import SimpleXlsxWorkbook


@dataclass
class DfmIssue:
    rule: str
    severity: str  # ERROR, WARNING, INFO
    category: str
    part_name: str
    part_number: str
    title: str
    details: str
    recommendation: str


@dataclass
class DfmReport:
    doc_name: str
    total_checked: int = 0
    sm_checked: int = 0
    issues: List[DfmIssue] = field(default_factory=list)

    @property
    def error_count(self) -> int:
        return sum(1 for i in self.issues if i.severity == "ERROR")

    @property
    def warning_count(self) -> int:
        return sum(1 for i in self.issues if i.severity == "WARNING")


PEM_ISO_CHART: List[Tuple[str, str, float, float, float, str]] = [
    ("PEM Clinch Nut", "PEM S/CLS-M3", 4.22, 0.08, 4.8, "Min sheet 0.8mm; punch Ø4.22"),
    ("PEM Clinch Nut", "PEM S/CLS-M4", 5.41, 0.08, 5.6, "Min sheet 0.8mm; punch Ø5.41"),
    ("PEM Clinch Nut", "PEM S/CLS-M5", 6.35, 0.08, 6.4, "Min sheet 0.8mm; punch Ø6.35"),
    ("PEM Clinch Nut", "PEM S/CLS-M6", 8.75, 0.08, 7.9, "Min sheet 1.0mm; punch Ø8.75"),
    ("PEM Clinch Nut", "PEM S/CLS-M8", 10.50, 0.08, 9.7, "Min sheet 1.4mm; punch Ø10.50"),
    ("PEM Clinch Nut", "PEM S/CLS-M10", 14.00, 0.08, 13.5, "Min sheet 1.8mm; punch Ø14.00"),
    ("PEM Clinch Stud", "PEM FH-M3", 3.00, 0.08, 5.6, "Flush-head stud Ø3.00"),
    ("PEM Clinch Stud", "PEM FH-M4", 4.00, 0.08, 7.2, "Flush-head stud Ø4.00"),
    ("PEM Clinch Stud", "PEM FH-M5", 5.00, 0.08, 7.2, "Flush-head stud Ø5.00"),
    ("PEM Clinch Stud", "PEM FH-M6", 6.00, 0.08, 7.9, "Flush-head stud Ø6.00"),
    ("PEM Clinch Stud", "PEM FH-M8", 8.00, 0.08, 9.6, "Flush-head stud Ø8.00"),
    ("Rivet Nut", "RivNut M4", 6.00, 0.10, 6.5, "Round knurled M4 rivnut"),
    ("Rivet Nut", "RivNut M5", 7.00, 0.10, 7.5, "Round knurled M5 rivnut"),
    ("Rivet Nut", "RivNut M6", 9.00, 0.10, 9.0, "Round knurled M6 rivnut"),
    ("Rivet Nut", "RivNut M8", 11.00, 0.10, 11.0, "Round knurled M8 rivnut"),
    ("ISO Tap Drill", "M3x0.5 Tap", 2.50, 0.06, 4.0, "75% thread tap drill"),
    ("ISO Tap Drill", "M4x0.7 Tap", 3.30, 0.06, 5.0, "75% thread tap drill"),
    ("ISO Tap Drill", "M5x0.8 Tap", 4.20, 0.06, 6.0, "75% thread tap drill"),
    ("ISO Tap Drill", "M6x1.0 Tap", 5.00, 0.06, 7.0, "75% thread tap drill"),
    ("ISO Tap Drill", "M8x1.25 Tap", 6.80, 0.08, 9.0, "75% thread tap drill"),
    ("ISO Tap Drill", "M10x1.5 Tap", 8.50, 0.08, 11.0, "75% thread tap drill"),
    ("ISO Clearance", "M3 Clearance", 3.40, 0.12, 4.5, "ISO 273 medium fit"),
    ("ISO Clearance", "M4 Clearance", 4.50, 0.12, 5.5, "ISO 273 medium fit"),
    ("ISO Clearance", "M5 Clearance", 5.50, 0.12, 6.5, "ISO 273 medium fit"),
    ("ISO Clearance", "M6 Clearance", 6.60, 0.15, 7.5, "ISO 273 medium fit"),
    ("ISO Clearance", "M8 Clearance", 9.00, 0.15, 10.0, "ISO 273 medium fit"),
    ("ISO Clearance", "M10 Clearance", 11.00, 0.18, 12.0, "ISO 273 medium fit"),
    ("ISO Clearance", "M12 Clearance", 13.50, 0.20, 14.5, "ISO 273 medium fit"),
]


def run_dfm_audit(doc_name: str, components: List[ScannedComponent], settings: SuiteSettings) -> DfmReport:
    report = DfmReport(doc_name=doc_name, total_checked=len(components))

    # ENG-01: Duplicate Part Numbers
    pn_groups: Dict[str, List[str]] = {}
    for c in components:
        pn = (c.part_number or "").strip()
        if pn:
            pn_groups.setdefault(pn.upper(), []).append(c.part_name)
    for pn, names in pn_groups.items():
        if len(names) > 1:
            report.issues.append(DfmIssue(
                "ENG-01", "ERROR", "Engineering Data", ", ".join(names), pn,
                f"Duplicate Part Number '{pn}' ({len(names)} components)",
                f"Shared by: {', '.join(names)}",
                "Assign unique Part Numbers using Bulk Properties Manager.",
            ))

    usable_w = max(100.0, settings.sheet_width_mm - 2 * settings.sheet_margin_mm)
    usable_h = max(100.0, settings.sheet_height_mm - 2 * settings.sheet_margin_mm)

    for c in components:
        if not c.material or c.material.lower() in ("generic", "default"):
            report.issues.append(DfmIssue(
                "ENG-02", "WARNING", "Engineering Data", c.part_name, c.part_number,
                "Generic / Unassigned Material",
                f"Material is '{c.material}'.",
                "Assign actual production material (Mild Steel, SS304, AL5052).",
            ))

        if c.category != "SheetMetal":
            continue
        report.sm_checked += 1

        if not c.has_flat_pattern:
            report.issues.append(DfmIssue(
                "SM-01", "ERROR", "Sheet Metal", c.part_name, c.part_number,
                "Missing Flat Pattern",
                "Sheet Metal component has no valid Flat Pattern.",
                "Run Create Flat Pattern in Fusion Sheet Metal workspace.",
            ))
            continue

        t = c.thickness_mm
        if t <= 0:
            continue

        # SM-06: Blank exceeds standard stock sheet
        if max(c.blank_length_mm, c.blank_width_mm) > max(usable_w, usable_h) or min(c.blank_length_mm, c.blank_width_mm) > min(usable_w, usable_h):
            report.issues.append(DfmIssue(
                "SM-06", "WARNING", "Laser / Stock Sheet", c.part_name, c.part_number,
                "Flat Blank Exceeds Standard Stock Sheet",
                f"Blank {c.blank_length_mm:.1f}x{c.blank_width_mm:.1f}mm > usable {usable_w:.0f}x{usable_h:.0f}mm.",
                "Split into weldable sub-panels or order oversized sheet stock.",
            ))

        # SM-02: Laser minimum hole diameter vs thickness
        min_dia = t * settings.min_hole_to_thickness_ratio
        tiny = [h.diameter_mm for h in c.holes if 0.05 < h.diameter_mm < min_dia]
        if tiny:
            smallest = min(tiny)
            sev = "ERROR" if smallest < t * 0.75 else "WARNING"
            report.issues.append(DfmIssue(
                "SM-02", sev, "Laser Cutting", c.part_name, c.part_number,
                f"{len(tiny)} Hole(s) Smaller Than Thickness Ratio",
                f"Smallest Ø{smallest:.2f}mm in {t:.2f}mm sheet (min Ø{min_dia:.2f}mm).",
                "Enlarge hole >= 1x thickness or mark for secondary drilling.",
            ))

        # SM-04: Short flange check
        v_die = max(6.0, t * settings.v_die_multiplier)
        min_flange = max(t * settings.min_flange_to_thickness_ratio, 0.67 * v_die)
        short_flanges = [b.flange_length_mm for b in c.bends if 0.1 < b.flange_length_mm < min_flange]
        if short_flanges:
            report.issues.append(DfmIssue(
                "SM-04", "WARNING", "Press Brake", c.part_name, c.part_number,
                f"{len(short_flanges)} Short Flange(s) Below V-Die Min",
                f"Shortest flange {min(short_flanges):.1f}mm < {min_flange:.1f}mm for V{v_die:.0f}.",
                "Extend flange or use narrower V-die.",
            ))

    return report


def export_dfm_reports(report: DfmReport, xlsx_path: str, html_path: str) -> None:
    wb = SimpleXlsxWorkbook()
    s1 = wb.add_sheet("DFM Summary")
    s1.set_headers("Metric", "Value")
    s1.add_row("Design", report.doc_name)
    s1.add_row("Generated", datetime.now().strftime("%Y-%m-%d %H:%M"))
    s1.add_row("Total Components Checked", report.total_checked)
    s1.add_row("Sheet Metal Parts Checked", report.sm_checked)
    s1.add_styled_row("error" if report.error_count else "success", "Errors (Must Fix)", report.error_count)
    s1.add_styled_row("warning" if report.warning_count else "success", "Warnings (Review)", report.warning_count)

    s2 = wb.add_sheet("DFM Findings")
    s2.set_headers("Severity", "Rule", "Category", "Part Name", "Part Number", "Finding", "Details", "Recommendation")
    for i in sorted(report.issues, key=lambda x: 0 if x.severity == "ERROR" else 1):
        kind = "error" if i.severity == "ERROR" else ("warning" if i.severity == "WARNING" else "normal")
        s2.add_styled_row(kind, i.severity, i.rule, i.category, i.part_name, i.part_number, i.title, i.details, i.recommendation)
    wb.save(xlsx_path)

    rows = "".join(
        f"<tr class='{'err' if i.severity=='ERROR' else 'warn'}'><td><strong>{i.severity}</strong></td>"
        f"<td>{html.escape(i.rule)}</td><td>{html.escape(i.part_name)}</td><td><strong>{html.escape(i.title)}</strong></td>"
        f"<td>{html.escape(i.details)}</td><td>{html.escape(i.recommendation)}</td></tr>"
        for i in report.issues
    ) or "<tr><td colspan='6'><strong>All DFM checks passed with 0 errors and 0 warnings!</strong></td></tr>"

    os.makedirs(os.path.dirname(html_path) or ".", exist_ok=True)
    with open(html_path, "w", encoding="utf-8") as f:
        f.write(
            f"<!DOCTYPE html><html><head><meta charset='utf-8'><title>DFM Audit - {html.escape(report.doc_name)}</title>"
            "<style>body{font-family:'Barlow',sans-serif;background:#f8fafc;margin:24px;}h1{color:#1b365d;}table{width:100%;border-collapse:collapse;background:#fff;font-size:13px;}th{background:#1b365d;color:#fff;padding:8px 10px;text-align:left;}td{padding:8px 10px;border-bottom:1px solid #e2e8f0;}.err{background:#fee2e2;}.warn{background:#fef9c3;}</style></head><body>"
            f"<h1>Fusion DFM &amp; Pre-Release Audit: {html.escape(report.doc_name)}</h1>"
            f"<p>Checked: <strong>{report.total_checked}</strong> ({report.sm_checked} Sheet Metal) | Errors: <strong>{report.error_count}</strong> | Warnings: <strong>{report.warning_count}</strong></p>"
            f"<table><thead><tr><th>Severity</th><th>Rule</th><th>Part</th><th>Finding</th><th>Details</th><th>Recommendation</th></tr></thead><tbody>{rows}</tbody></table></body></html>"
        )


def run_pem_hole_audit(doc_name: str, components: List[ScannedComponent], xlsx_path: str, html_path: str) -> Tuple[int, int]:
    wb = SimpleXlsxWorkbook()
    s1 = wb.add_sheet("PEM & Hole Audit")
    s1.set_headers("Status", "Part Number", "Part Name", "Thk (mm)", "Hole Ø (mm)", "Count", "Matched PEM / ISO Standard", "Shop Notes")
    total_holes = 0
    flagged = 0
    html_rows: List[str] = []

    for c in components:
        if c.category != "SheetMetal":
            continue
        by_dia: Dict[float, int] = {}
        for h in c.holes:
            if h.diameter_mm <= 22.0:
                d = round(h.diameter_mm * 20.0) / 20.0
                by_dia[d] = by_dia.get(d, 0) + 1
                total_holes += 1

        for dia, cnt in sorted(by_dia.items()):
            matches = [sp for sp in PEM_ISO_CHART if abs(sp[2] - dia) <= sp[3]]
            if matches:
                status = "OK"
                std_lbl = " / ".join(m[1] for m in matches)
                note = matches[0][5]
                kind = "success"
            else:
                nearest = min(PEM_ISO_CHART, key=lambda sp: abs(sp[2] - dia))
                diff = abs(nearest[2] - dia)
                status = "NON-STANDARD" if diff <= 0.6 else "INFO"
                if status == "NON-STANDARD":
                    flagged += 1
                std_lbl = f"Near {nearest[1]} (Ø{nearest[2]:.2f})" if diff <= 0.6 else "Custom Hole"
                note = f"Check Ø{dia:.2f}mm — did you intend {nearest[1]} (Ø{nearest[2]:.2f}mm)?" if diff <= 0.6 else "Custom feature"
                kind = "error" if status == "NON-STANDARD" else "normal"

            s1.add_styled_row(kind, status, c.part_number, c.part_name, c.thickness_mm, dia, cnt, std_lbl, note)
            html_rows.append(
                f"<tr class='{'err' if status=='NON-STANDARD' else ''}'><td><strong>{status}</strong></td><td>{html.escape(c.part_name)}</td><td>Ø{dia:.2f}mm</td><td>{cnt}</td><td>{html.escape(std_lbl)}</td><td>{html.escape(note)}</td></tr>"
            )

    s2 = wb.add_sheet("PEM & ISO Chart")
    s2.set_headers("Category", "Hardware / Size", "Hole Ø (mm)", "Tol (±mm)", "Min C/L to Edge (mm)", "Notes")
    for sp in PEM_ISO_CHART:
        s2.add_row(*sp)
    wb.save(xlsx_path)

    os.makedirs(os.path.dirname(html_path) or ".", exist_ok=True)
    with open(html_path, "w", encoding="utf-8") as f:
        f.write(
            f"<!DOCTYPE html><html><head><meta charset='utf-8'><title>PEM Hole Audit - {html.escape(doc_name)}</title>"
            "<style>body{font-family:'Barlow',sans-serif;background:#f8fafc;margin:24px;}h1{color:#1b365d;}table{width:100%;border-collapse:collapse;background:#fff;font-size:13px;}th{background:#1b365d;color:#fff;padding:8px 10px;text-align:left;}td{padding:8px 10px;border-bottom:1px solid #e2e8f0;}.err{background:#fee2e2;}</style></head><body>"
            f"<h1>PEM &amp; ISO Hole Map: {html.escape(doc_name)}</h1><p>Holes Checked: <strong>{total_holes}</strong> | Non-Standard Near-Misses: <strong>{flagged}</strong></p>"
            f"<table><thead><tr><th>Status</th><th>Part</th><th>Hole Ø</th><th>Qty</th><th>Matched Standard</th><th>Notes</th></tr></thead><tbody>{''.join(html_rows) or '<tr><td colspan=6>No sheet-metal fastener holes found.</td></tr>'}</tbody></table></body></html>"
        )
    return total_holes, flagged
