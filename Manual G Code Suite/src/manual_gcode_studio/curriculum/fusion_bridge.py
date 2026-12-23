"""Fusion CAM to Manual G-Code Knowledge Bridge & NC File Analyzer (Section 6)."""

from __future__ import annotations

import re
from dataclasses import dataclass
from typing import List, Tuple


@dataclass(frozen=True)
class FusionComparisonCase:
    operation: str
    tool_data: str
    cutting_params: str
    cam_differences: str
    how_to_modify: str
    fusion_output: str
    manual_code: str
    macro_code: str


FUSION_CASES: List[FusionComparisonCase] = [
    FusionComparisonCase(
        "2D Facing",
        "T01 — 50 mm 5-Flute Indexable Face Mill (H01)",
        "S2200 M03 (Vc=345 m/min in 6061-T6), F900 mm/min, DOC 1.5 mm",
        "Fusion inserts long arc lead-ins/lead-outs, extra G17/G90 repeats, and rapid linking lines. Manual code uses clean zig-zag passes.",
        "Adjust final Z depth (G01 Z-1.5) or Y stepover directly at the machine.",
        "%\nO1001\n(2D FACE1)\nG90 G94 G17 G49 G40 G80\nG21\nG28 G91 Z0.\nG90\nT01 M06\nS2200 M03\nG54\nM08\nG00 X-30. Y15.\nG43 Z15. H01\nG00 Z5.\nG01 Z-1.5 F300.\nG01 X130. F900.\nG02 X130. Y45. I0. J15.\nG01 X-30.\nG00 Z15.\nM09\nG28 G91 Z0.\nG90\nM30\n%",
        "%\nO1001 (MANUAL FACING)\nG90 G94 G17 G49 G40 G80 G21\nT01 M06\nG54 G00 X-30. Y15.\nS2200 M03\nG43 H01 Z50. M08\nG00 Z3.\nG01 Z-1.5 F300.\nG01 X130. F900.\nG01 Y45.\nG01 X-30.\nG00 Z50. M09\nM05\nG28 G91 Z0.\nG90\nM30\n%",
        "%\nO9008 (MACRO FACING)\nG90 G94 G17 G49 G40 G80 G21\n#100=100. #101=60. #102=25.\nT01 M06\nS2200 M03\nG54 G00 X-30. Y15.\nG43 H01 Z50. M08\nG01 Z-1.5 F300.\n#104=15.\nWHILE [#104 LE #101] DO1\n  G01 Y#104 F900.\n  G01 X[#100+30.]\n  #104=[#104+#102]\nEND1\nG00 Z50. M09\nM05\nM30\n%",
    ),
    FusionComparisonCase(
        "2D Contour (with Cutter Comp)",
        "T01 — 10 mm 3-Flute Carbide Endmill (H01, D01)",
        "S5500 M03, F850 mm/min, Climb Mill (G41)",
        "Fusion 'In Computer' bakes tool radius into every XY coordinate (hard to tweak size on floor). Manual G41 uses blueprint XY + D01 wear offset.",
        "Adjust part dimension by ±0.02 mm directly in the controller D01 Wear Offset register.",
        "%\nO1002\n(2D CONTOUR1 - IN COMPUTER)\nG90 G94 G17 G49 G40 G80 G21\nT01 M06\nS5500 M03\nG54 G00 X-10. Y-10.\nG43 H01 Z15. M08\nG01 Z-5. F250.\nG01 X-5. Y-5. F850.\nG01 Y65.\nG01 X85.\nG01 Y-5.\nG01 X-5.\nG00 Z15. M09\nM30\n%",
        "%\nO1002 (MANUAL G41 CONTOUR)\nG90 G94 G17 G49 G40 G80 G21\nT01 M06\nS5500 M03\nG54 G00 X-15. Y-15.\nG43 H01 Z50. M08\nG00 Z3.\nG01 Z-5. F250.\nG41 D01 G01 X0. Y0. F850.\nG01 Y60.\nG01 X80.\nG01 Y0.\nG01 X-5.\nG40 G01 X-15. Y-15.\nG00 Z50. M09\nM05\nM30\n%",
        "%\nO9009 (MACRO MULTI-Z CONTOUR)\nG90 G94 G17 G49 G40 G80 G21\n#100=80. #101=60. #102=-5.\nT01 M06\nS5500 M03\nG54 G00 X0. Y0.\nG43 H01 Z50. M08\nG01 Z#102 F250.\nG01 X#100 F850.\nG01 Y#101\nG01 X0.\nG01 Y0.\nG00 Z50. M09\nM05\nM30\n%",
    ),
    FusionComparisonCase(
        "Drilling & Peck Drilling (G81/G83)",
        "T02 — 8.0 mm Solid Carbide Drill (H02)",
        "S2800 M03, F260 mm/min, Peck Q4.0 mm, Depth Z-18.0 mm",
        "Fusion outputs G98 G83 with R-plane and full retract; manual code is nearly identical and very fast to hand-edit for extra holes.",
        "Add/remove hole XY lines before G80 or tweak Q peck depth for chip breaking.",
        "%\nO1003\n(DRILL1)\nG90 G94 G17 G49 G40 G80 G21\nT02 M06\nS2800 M03\nG54 G00 X20. Y20.\nG43 H02 Z15. M08\nG98 G83 X20. Y20. Z-18. R2. Q4. F260.\nX60. Y20.\nX60. Y40.\nX20. Y40.\nG80\nG00 Z15. M09\nM30\n%",
        "%\nO1003 (MANUAL G83 PATTERN)\nG90 G94 G17 G49 G40 G80 G21\nT02 M06\nG54 G00 X20. Y20.\nS2800 M03\nG43 H02 Z50. M08\nG98 G83 Z-18. R2. Q4. F260.\nX60. Y20.\nX60. Y40.\nX20. Y40.\nG80\nG00 Z50. M09\nM05\nM30\n%",
        "%\nO9001 (MACRO BOLT CIRCLE)\nG90 G94 G17 G49 G40 G80 G21\n#100=40. #101=30. #102=40. #103=4.\nT02 M06\nS2800 M03\nG54 G00 X#100 Y#101\nG43 H02 Z50. M08\n#106=0.\nWHILE [#106 LT #103] DO1\n  #107=[#106*90.]\n  G98 G83 X[#100+[20.*COS[#107]]] Y[#101+[20.*SIN[#107]]] Z-18. R2. Q4. F260.\n  #106=[#106+1.]\nEND1\nG80\nG00 Z50. M09\nM05\nM30\n%",
    ),
]


def annotate_fusion_nc(code: str) -> List[Tuple[int, str, str]]:
    """Decode an imported Fusion NC file line-by-line, explaining CAM header/safety/motion lines."""
    rows: List[Tuple[int, str, str]] = []
    for idx, raw in enumerate(code.splitlines(), start=1):
        s = raw.strip()
        u = s.upper()
        if not s:
            continue
        if s == "%":
            exp = "Tape delimiter (required by Fanuc/Haas serial/USB loaders)."
        elif u.startswith("("):
            exp = "CAM Operation / Tool comment inserted by Fusion postprocessor."
        elif re.match(r"^O\d+", u):
            exp = "Program Number (from Fusion Post Process > Program Name/Number)."
        elif "G90" in u and "G40" in u:
            exp = "Postprocessor Safety Line: resets positioning, plane, cutter comp, and canned cycles."
        elif "G28" in u or "G53" in u or "G30" in u:
            exp = "Safe machine-home retract inserted by Fusion 'Safe Retracts' post property."
        elif "M06" in u or "M6" in u:
            exp = "Automatic Tool Change (matches Tool # in Fusion Tool Library)."
        elif "G43" in u:
            exp = "Tool Length Compensation ON (applies H-offset from controller tool table)."
        elif "G54" in u or "G55" in u or "G154" in u:
            exp = "Work Coordinate System selection (matches Fusion Setup > WCS Offset)."
        elif "G83" in u or "G81" in u or "G84" in u:
            exp = "Canned drilling/tapping cycle generated from Fusion Drilling operation."
        elif "G80" in u:
            exp = "Cancel active canned drilling cycle."
        elif "G00" in u or "G0 " in u:
            exp = "Rapid positioning move (Fusion yellow linking move — non-cutting)."
        elif "G02" in u or "G03" in u:
            exp = "Circular arc interpolation (fillet, lead-in arc, or helical ramp)."
        elif "G01" in u or "G1 " in u:
            exp = "Linear cutting feed move (Fusion blue cutting toolpath)."
        elif "M30" in u:
            exp = "Program End & Rewind."
        else:
            exp = "Modal continuation block or auxiliary machine command."
        rows.append((idx, s, exp))
    return rows
