"""Weldment 1D Stock Bar Saw Nesting, Hardware Pick-List, and Press-Brake Capacity Planner."""
from __future__ import annotations
import html
import os
from dataclasses import dataclass, field
from typing import Dict, List, Tuple

from core.fusion_scanner import ScannedComponent
from core.suite_core import SuiteSettings
from core.xlsx_writer import SimpleXlsxWorkbook
from modules.bend_setup_module import estimate_air_bend_tonnage


@dataclass
class BarPlan:
    bar_num: int
    profile: str
    material: str
    stock_len: float
    used_len: float
    cuts: List[Tuple[str, float]] = field(default_factory=list)

    @property
    def drop_mm(self) -> float:
        return round(max(0.0, self.stock_len - self.used_len), 1)

    @property
    def util_pct(self) -> float:
        return round(100.0 * self.used_len / self.stock_len, 1) if self.stock_len > 0 else 0.0


def build_weldment_kitting(
    doc_name: str,
    components: List[ScannedComponent],
    settings: SuiteSettings,
    batch: int,
    xlsx_path: str,
    html_path: str,
) -> Tuple[int, int]:
    mult = max(1, int(batch))
    bar_len = max(500.0, settings.bar_length_mm)
    usable = max(100.0, bar_len - 2 * settings.bar_end_trim_mm)
    kerf = max(0.0, settings.saw_kerf_mm)

    tubes = [c for c in components if c.category == "TubeOrFrame"]
    hardware = [c for c in components if c.category in ("HardwareFastener", "PurchasedComponent")]

    groups: Dict[Tuple[str, str], List[Tuple[str, float]]] = {}
    for t in tubes:
        if t.frame_cut_length_mm > 0:
            prof = t.frame_profile or t.part_name
            for _ in range(max(1, t.quantity) * mult):
                groups.setdefault((prof, t.material), []).append((t.part_name, t.frame_cut_length_mm))

    bars: List[BarPlan] = []
    for (prof, mat), cuts in sorted(groups.items()):
        cuts.sort(key=lambda x: x[1], reverse=True)
        local: List[BarPlan] = []
        for pname, clen in cuts:
            fit = None
            for b in local:
                need = clen if not b.cuts else clen + kerf
                if b.used_len + need <= usable + 0.01:
                    fit = b
                    break
            if fit is None:
                fit = BarPlan(len(local) + 1, prof, mat, bar_len, 2 * settings.bar_end_trim_mm)
                local.append(fit)
            fit.used_len = round(fit.used_len + (clen if not fit.cuts else clen + kerf), 1)
            fit.cuts.append((pname, clen))
        bars.extend(local)

    wb = SimpleXlsxWorkbook()
    s1 = wb.add_sheet("1D Stock Bar Nesting")
    s1.set_headers("Profile", "Material", "Bar #", "Stock (mm)", "Used (mm)", "Drop (mm)", "Util %", "Cuts on Bar")
    for b in bars:
        seq = " + ".join(f"{ln:.0f} ({pn})" for pn, ln in b.cuts)
        s1.add_row(b.profile, b.material, b.bar_num, b.stock_len, b.used_len, b.drop_mm, b.util_pct, seq)

    s2 = wb.add_sheet("Hardware Pick-List")
    s2.set_headers("Picked", "Part Number", "Part Name", "Description", "Unit Qty", "Total Pick Qty")
    total_hw_pcs = 0
    for h in hardware:
        tqty = max(1, h.quantity) * mult
        total_hw_pcs += tqty
        s2.add_row("[  ]", h.part_number, h.part_name, h.description, h.quantity, tqty)
    wb.save(xlsx_path)

    bar_rows = "".join(
        f"<tr><td>{html.escape(b.profile)}</td><td>#{b.bar_num}</td><td>{b.used_len:.0f}/{b.stock_len:.0f}</td><td>{b.drop_mm:.0f}mm</td><td>{b.util_pct:.1f}%</td><td>{' + '.join(f'<b>{ln:.0f}</b> ({html.escape(pn)})' for pn, ln in b.cuts)}</td></tr>"
        for b in bars
    ) or "<tr><td colspan='6'>No tube/frame members found.</td></tr>"

    hw_rows = "".join(
        f"<tr><td>&#9744;</td><td>{html.escape(h.part_number)}</td><td>{html.escape(h.part_name)}</td><td>{html.escape(h.description)}</td><td><strong>{max(1, h.quantity)*mult}</strong></td></tr>"
        for h in hardware
    ) or "<tr><td colspan='5'>No fastener/hardware components found.</td></tr>"

    os.makedirs(os.path.dirname(html_path) or ".", exist_ok=True)
    with open(html_path, "w", encoding="utf-8") as f:
        f.write(
            "<!DOCTYPE html><html><head><meta charset='utf-8'><style>body{font-family:'Barlow',sans-serif;background:#f8fafc;margin:24px;}h1,h2{color:#1b365d;}table{width:100%;border-collapse:collapse;background:#fff;margin-bottom:20px;font-size:13px;}th{background:#1b365d;color:#fff;padding:7px 10px;text-align:left;}td{padding:7px 10px;border-bottom:1px solid #e2e8f0;}</style></head><body>"
            f"<h1>Weldment Saw Nesting &amp; Hardware Pick-List: {html.escape(doc_name)}</h1>"
            f"<h2>1D Bar Saw Plan ({len(bars)} stock bars @ {bar_len:.0f}mm)</h2><table><thead><tr><th>Profile</th><th>Bar</th><th>Used/Stock</th><th>Drop</th><th>Util</th><th>Cuts</th></tr></thead><tbody>{bar_rows}</tbody></table>"
            f"<h2>Hardware Kitting Pick-List ({total_hw_pcs} total pieces)</h2><table><thead><tr><th>Pick</th><th>Part Number</th><th>Name</th><th>Description</th><th>Qty</th></tr></thead><tbody>{hw_rows}</tbody></table></body></html>"
        )
    return len(bars), total_hw_pcs


def build_press_brake_plan(
    doc_name: str,
    components: List[ScannedComponent],
    settings: SuiteSettings,
    batch: int,
    xlsx_path: str,
    html_path: str,
) -> Tuple[int, float, int]:
    mult = max(1, int(batch))
    fleet = sorted(settings.get_press_brakes(), key=lambda m: (m.max_tonnage_tons, m.max_bed_length_mm))
    bent_parts = [c for c in components if c.category == "SheetMetal" and c.bend_count > 0]

    assignments = []
    over_cap = 0
    for c in bent_parts:
        qty = max(1, c.quantity) * mult
        max_len = max([b.length_mm for b in c.bends], default=max(c.blank_length_mm, c.blank_width_mm) * 0.75)
        ideal_v = max(6.0, round(c.thickness_mm * settings.v_die_multiplier, 0))
        tons = estimate_air_bend_tonnage(c.material, c.thickness_mm, max_len, ideal_v)

        chosen = None
        sel_v = ideal_v
        for m in fleet:
            if tons <= m.max_tonnage_tons * 0.92 and max_len <= m.max_bed_length_mm - 50.0:
                chosen = m
                vdies = m.parse_vdies()
                if vdies:
                    sel_v = min(vdies, key=lambda d: abs(d - ideal_v))
                break

        sec_per_bend = 28.0 if (max_len > 1200 or c.thickness_mm >= 4.0) else 14.0
        run_min = round((c.bend_count * qty * sec_per_bend) / 60.0, 2)
        if chosen is None:
            over_cap += 1
            assignments.append(("OVER CAPACITY / OUTSOURCE", sel_v, c, qty, max_len, tons, 100.0, run_min, True))
        else:
            load_pct = round(100.0 * tons / max(1.0, chosen.max_tonnage_tons), 1)
            assignments.append((chosen.name, sel_v, c, qty, max_len, tons, load_pct, run_min, False))

    assignments.sort(key=lambda a: (a[0], a[1], a[2].part_name))

    wb = SimpleXlsxWorkbook()
    s1 = wb.add_sheet("Machine Summary")
    s1.set_headers("Press Brake", "Capacity", "Parts", "V-Die Setups", "Setup Hrs", "Run Hrs", "Total Hrs", f"Est. Labor ({settings.currency})")
    total_hrs = 0.0
    for m in fleet:
        mj = [a for a in assignments if a[0] == m.name]
        if not mj:
            continue
        dies = sorted({a[1] for a in mj})
        setup_h = round(len(dies) * m.setup_minutes / 60.0, 2)
        run_h = round(sum(a[7] for a in mj) / 60.0, 2)
        tot_h = round(setup_h + run_h, 2)
        total_hrs += tot_h
        s1.add_row(m.name, f"{m.max_tonnage_tons:.0f}T / {m.max_bed_length_mm:.0f}mm", len(mj), len(dies), setup_h, run_h, tot_h, round(tot_h * m.hourly_rate, 2))

    s2 = wb.add_sheet("Operator Setup Queue")
    s2.set_headers("Machine", "V-Die", "Part Number", "Part Name", "Material", "Thk", "Qty", "Bends", "Max Len", "Force (t)", "Load %", "Run Min")
    rows_html = []
    for mach, vd, c, qty, mlen, tons, lpct, rmin, over in assignments:
        s2.add_styled_row("error" if over else "normal", mach, f"V{vd:.0f}", c.part_number, c.part_name, c.material, c.thickness_mm, qty, c.bend_count, mlen, tons, lpct, rmin)
        rows_html.append(f"<tr class='{'err' if over else ''}'><td>{html.escape(mach)}</td><td><b>V{vd:.0f}</b></td><td>{html.escape(c.part_name)}</td><td>{c.thickness_mm:.2f}mm</td><td>{qty}</td><td>{c.bend_count}</td><td>{mlen:.0f}mm</td><td>{tons:.1f}t ({lpct:.0f}%)</td></tr>")
    wb.save(xlsx_path)

    os.makedirs(os.path.dirname(html_path) or ".", exist_ok=True)
    with open(html_path, "w", encoding="utf-8") as f:
        f.write(
            "<!DOCTYPE html><html><head><meta charset='utf-8'><style>body{font-family:'Barlow',sans-serif;background:#f8fafc;margin:24px;}h1{color:#1b365d;}table{width:100%;border-collapse:collapse;background:#fff;font-size:13px;}th{background:#1b365d;color:#fff;padding:8px;text-align:left;}td{padding:7px 8px;border-bottom:1px solid #e2e8f0;}.err{background:#fee2e2;}</style></head><body>"
            f"<h1>Press-Brake Capacity &amp; V-Die Setup Plan: {html.escape(doc_name)}</h1>"
            f"<p>Bent Parts: <strong>{len(assignments)}</strong> | Total Shop Load: <strong>{total_hrs:.2f} hrs</strong> | Over-Capacity Alerts: <strong>{over_cap}</strong></p>"
            f"<table><thead><tr><th>Machine</th><th>V-Die</th><th>Part</th><th>Thk</th><th>Qty</th><th>Bends</th><th>Max Len</th><th>Force</th></tr></thead><tbody>{''.join(rows_html) or '<tr><td colspan=8>No bent parts found.</td></tr>'}</tbody></table></body></html>"
        )
    return len(assignments), round(total_hrs, 2), over_cap
