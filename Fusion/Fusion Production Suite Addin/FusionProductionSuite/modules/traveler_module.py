"""Printable A4 Shop-Floor Job Travelers with Pure-SVG Code-128B Barcodes."""
from __future__ import annotations
import html
import os
from datetime import datetime
from typing import List

from core.fusion_scanner import ScannedComponent

CODE128_PATTERNS = [
    "212222","222122","222221","121223","121322","131222","122213","122312","132212","221213",
    "221312","231212","112232","122132","122231","113222","123122","123221","223211","221132",
    "221231","213212","223112","312131","311222","321122","321221","312212","322112","322211",
    "212123","212321","232121","111323","131123","131321","112313","132113","132311","211313",
    "231113","231311","112133","112331","132131","113123","113321","133121","313121","211331",
    "231131","213113","213311","213131","311123","311321","331121","312113","312311","332111",
    "314111","221411","431111","111224","111422","121124","121421","141122","141221","112214",
    "112412","122114","122411","142112","142211","241211","221114","413111","241112","134111",
    "111242","121142","121241","114212","124112","124211","411212","421112","421211","212141",
    "214121","412121","111143","111341","131141","114113","114311","411113","411311","113141",
    "114131","311141","411131","211412","211214","211232","2331112",
]


def render_code128_svg(payload: str, height_px: int = 34, mod_w: float = 1.3) -> str:
    clean = "".join(ch for ch in (payload or "").strip() if 32 <= ord(ch) <= 126)[:36] or "NO-ID"
    codes = [104]
    checksum = 104
    for idx, ch in enumerate(clean, start=1):
        val = ord(ch) - 32
        codes.append(val)
        checksum += val * idx
    codes.append(checksum % 103)
    codes.append(106)

    quiet = 10
    total_mods = quiet * 2 + sum(int(d) for c in codes for d in CODE128_PATTERNS[c])
    total_w = round(total_mods * mod_w, 1)

    rects: List[str] = []
    x = quiet * mod_w
    for c in codes:
        is_bar = True
        for d in CODE128_PATTERNS[c]:
            w = int(d) * mod_w
            if is_bar:
                rects.append(f"<rect x='{x:.2f}' y='2' width='{w:.2f}' height='{height_px}' fill='#000'/>")
            x += w
            is_bar = not is_bar

    return (
        f"<svg xmlns='http://www.w3.org/2000/svg' width='{total_w:.1f}' height='{height_px+14}' "
        f"viewBox='0 0 {total_w:.1f} {height_px+14}'><rect width='100%' height='100%' fill='#fff'/>"
        f"{''.join(rects)}<text x='{total_w/2:.1f}' y='{height_px+12}' text-anchor='middle' "
        f"font-family=''Barlow',sans-serif' font-size='10'>{html.escape(clean)}</text></svg>"
    )


def export_shop_travelers_html(
    doc_name: str,
    components: List[ScannedComponent],
    html_path: str,
    wo_number: str = "",
    rev: str = "REV A",
    batch: int = 1,
) -> int:
    wo = wo_number or f"WO-{datetime.now().strftime('%Y%m%d')}"
    mult = max(1, int(batch))
    fab_parts = [c for c in components if c.category in ("SheetMetal", "TubeOrFrame", "MachinedOrSolid")]

    cards = []
    for c in fab_parts:
        qty = max(1, c.quantity) * mult
        bc = render_code128_svg(f"{wo}-{c.part_number}")
        steps = [s.strip() for s in (c.process_route or "Laser -> Bend -> Weld -> QC").replace("→", "->").split("->") if s.strip()]
        op_rows = "".join(f"<tr><td>{(i+1)*10}</td><td><b>{html.escape(st)}</b></td><td></td><td></td><td></td><td></td></tr>" for i, st in enumerate(steps))
        blank = f"{c.blank_length_mm:.1f}×{c.blank_width_mm:.1f}mm (t={c.thickness_mm:.2f}mm)" if c.category == "SheetMetal" else f"{c.folded_length_mm:.0f}×{c.folded_width_mm:.0f}×{c.folded_height_mm:.0f}mm"
        cards.append(
            f"<div class='card'><div class='top'><div><div class='title'>{html.escape(c.part_number)} — {html.escape(c.part_name)}</div>"
            f"<div class='sub'>WO: <b>{html.escape(wo)}</b> | Parent: {html.escape(doc_name)} | Rev: {html.escape(c.revision or rev)}</div></div>"
            f"<div>{bc}</div></div>"
            f"<div class='specs'><div><b>Qty</b>{qty} pcs</div><div><b>Material</b>{html.escape(c.material)}</div>"
            f"<div><b>Stock/Blank</b>{html.escape(blank)}</div><div><b>Bends/Finish</b>{c.bend_count} | {html.escape(c.finish or 'Raw')}</div></div>"
            f"<table><thead><tr><th>Op</th><th>Operation</th><th>Operator</th><th>Date</th><th>Qty OK</th><th>QC</th></tr></thead><tbody>{op_rows}</tbody></table></div>"
        )

    os.makedirs(os.path.dirname(html_path) or ".", exist_ok=True)
    with open(html_path, "w", encoding="utf-8") as f:
        f.write(
            f"<!DOCTYPE html><html><head><meta charset='utf-8'><title>Job Travelers - {html.escape(doc_name)}</title>"
            "<style>@page{size:A4 portrait;margin:10mm;}body{font-family:'Barlow',sans-serif;background:#e2e8f0;margin:16px;}"
            ".card{background:#fff;border:2px solid #1b365d;border-radius:6px;padding:12px 16px;margin:0 auto 14px;max-width:780px;page-break-inside:avoid;}"
            ".top{display:flex;justify-content:space-between;align-items:center;border-bottom:2px solid #1b365d;padding-bottom:6px;margin-bottom:8px;}"
            ".title{font-size:15px;font-weight:800;color:#1b365d;}.sub{font-size:12px;color:#475569;}"
            ".specs{display:grid;grid-template-columns:repeat(4,1fr);gap:8px;margin-bottom:8px;font-size:12px;}"
            ".specs div{background:#f8fafc;border:1px solid #cbd5e1;padding:5px 8px;border-radius:4px;}.specs b{display:block;font-size:10px;color:#64748b;}"
            "table{width:100%;border-collapse:collapse;font-size:12px;}th{background:#1b365d;color:#fff;padding:5px 8px;text-align:left;}td{border:1px solid #cbd5e1;padding:6px 8px;height:18px;}"
            "@media print{body{background:#fff;margin:0;}}</style></head><body>"
            f"{''.join(cards) or '<p>No fabricated parts found.</p>'}</body></html>"
        )
    return len(cards)
