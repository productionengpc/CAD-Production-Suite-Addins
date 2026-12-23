"""Dimensioned Drawing Challenges & Geometry-Based Automated Evaluator (Section 7)."""

from __future__ import annotations

from dataclasses import dataclass, field
from typing import Callable, List, Tuple

from manual_gcode_studio.core.models import MachineType, UnitSystem
from manual_gcode_studio.execution.engine import ExecutionResult, MoveType, execute_program


@dataclass
class CheckResult:
    criterion: str
    passed: bool
    detail: str = ""


@dataclass
class ChallengeEvaluation:
    passed: bool
    score: int
    checks: List[CheckResult] = field(default_factory=list)
    execution: ExecutionResult | None = None


@dataclass(frozen=True)
class DrawingChallenge:
    id: str
    difficulty: str  # Beginner | Intermediate | Advanced
    machine: MachineType
    title: str
    material: str
    stock_spec: str
    datum: str
    tools: str
    requirements: str
    # Simple blueprint geometry primitives for visual drawing widget
    # Mill: ("rect", x, y, w, h) | ("circle", cx, cy, dia) | ("dim", text, x, y)
    # Lathe: ("profile", [(z, diam), ...])
    drawing_primitives: Tuple[tuple, ...]
    starter_code: str
    hint: str
    evaluator: Callable[[ExecutionResult], List[CheckResult]]


def _cut_hits(res: ExecutionResult, x=None, y=None, z=None, tol: float = 0.8) -> bool:
    for s in res.segments:
        if s.move_type == MoveType.RAPID:
            continue
        for px, py, pz in s.points:
            ok = True
            if x is not None and abs(px - x) > tol:
                ok = False
            if y is not None and abs(py - y) > tol:
                ok = False
            if z is not None and abs(pz - z) > tol:
                ok = False
            if ok:
                return True
    return False


def _eval_ch1(res: ExecutionResult) -> List[CheckResult]:
    return [
        CheckResult("Zero safety/collision errors", res.error_count == 0, f"{res.error_count} error(s)"),
        CheckResult("Reaches cutting depth Z-3.0", _cut_hits(res, z=-3.0)),
        CheckResult("Cuts all 4 corners of 80×50 mm perimeter", all(_cut_hits(res, x=cx, y=cy, z=-3.0) for cx, cy in ((0, 0), (80, 0), (80, 50), (0, 50)))),
        CheckResult("Uses safe retract & ends with M30", res.program_ended),
    ]


def _eval_ch2(res: ExecutionResult) -> List[CheckResult]:
    has_arc = any(s.move_type in (MoveType.ARC_CW, MoveType.ARC_CCW) for s in res.segments)
    drill_pts = {(round(s.x1), round(s.y1)) for s in res.segments if s.move_type == MoveType.DRILL}
    holes_ok = {(15, 25), (65, 25)}.issubset(drill_pts)
    return [
        CheckResult("Zero safety/collision errors", res.error_count == 0, f"{res.error_count} error(s)"),
        CheckResult("Interpolates corner fillets (G02 or G03)", has_arc),
        CheckResult("Cuts 80×50 mm contour at Z-4.0", _cut_hits(res, x=80, z=-4.0) and _cut_hits(res, y=50, z=-4.0)),
        CheckResult("Drills both Ø8 mounting holes at (15,25) and (65,25) to Z-12", holes_ok and _cut_hits(res, z=-12.0), f"Drilled: {sorted(drill_pts)}"),
        CheckResult("Program ends cleanly (M30)", res.program_ended),
    ]


def _eval_ch3(res: ExecutionResult) -> List[CheckResult]:
    return [
        CheckResult("Zero safety/collision errors", res.error_count == 0, f"{res.error_count} error(s)"),
        CheckResult("Sets G50 Max RPM clamp before G96 CSS", "G50" in res.used_codes and "G96" in res.used_codes and not any(d.code == "NO_G50" for d in res.diagnostics)),
        CheckResult("Turns Ø24 mm front step to Z-20", _cut_hits(res, x=24.0, z=-20.0, tol=0.8)),
        CheckResult("Turns Ø38 mm rear shoulder to Z-40", _cut_hits(res, x=38.0, z=-40.0, tol=0.8)),
        CheckResult("Program ends cleanly (M30)", res.program_ended),
    ]


DRAWING_CHALLENGES: List[DrawingChallenge] = [
    DrawingChallenge(
        "CH_01", "Beginner", MachineType.MILL_3AXIS,
        "Drawing 1: 80×50 mm EV Controller Baseplate Perimeter",
        "6061-T6 Aluminum", "90 × 60 × 15 mm", "G54 = Front-Left Top Corner (X0 Y0 Z0)",
        "T01: Ø10 mm Flat Endmill (H01)",
        "Machine a closed 80 × 50 mm rectangular perimeter at Z-3.0 mm (any direction CW or CCW, absolute or incremental). Must have zero rapid crashes and end with M30.",
        (("rect", 0, 0, 80, 50), ("dim", "80.0 mm", 40, -8), ("dim", "50.0 mm", 86, 25), ("dim", "DEPTH: Z-3.0", 40, 25)),
        "%\nO7001 (DRAWING 1)\nG90 G94 G17 G49 G40 G80 G21\nT01 M06\nG54 G00 X0. Y0.\nS4000 M03\nG43 H01 Z50. M08\nG00 Z3.\n(--- WRITE YOUR 80x50 Z-3.0 PERIMETER CUT ---)\n\nG00 Z50. M09\nM05\nM30\n%",
        "Use G01 Z-3. F180. to plunge, then G01 X80. F500., Y50., X0., Y0.",
        _eval_ch1,
    ),
    DrawingChallenge(
        "CH_02", "Intermediate", MachineType.MILL_3AXIS,
        "Drawing 2: 80×50 mm Rounded Bracket (R8) + 2× Ø8 Holes",
        "6061-T6 Aluminum", "85 × 55 × 12 mm", "G54 = Front-Left Top Corner (X0 Y0 Z0)",
        "T01: Ø10 mm Endmill | T02: Ø8 mm Carbide Drill",
        "1) Cut an 80×50 mm contour at Z-4.0 with R8 corner fillets (G02 or G03).\n2) Drill 2 holes at (X15, Y25) and (X65, Y25) to Z-12.0 using G81 or G83 + G80.",
        (("rect", 0, 0, 80, 50), ("circle", 15, 25, 8), ("circle", 65, 25, 8), ("dim", "80.0 x 50.0 (4x R8)", 40, -8), ("dim", "2x Ø8 @ (15,25) & (65,25)", 40, 56)),
        "%\nO7002 (DRAWING 2)\nG90 G94 G17 G49 G40 G80 G21\nT01 M06\nG54 G00 X8. Y0.\nS4000 M03\nG43 H01 Z50. M08\nG00 Z3.\nG01 Z-4. F180.\n(--- ADD R8 CONTOUR + T02 DRILL CYCLE ---)\n\nG00 Z50. M09\nM05\nM30\n%",
        "Contour: X72 -> G03 X80 Y8 R8 -> Y42 -> G03 X72 Y50 R8 -> X8 -> G03 X0 Y42 R8 -> Y8 -> G03 X8 Y0 R8. Then T02 M06 + G98 G83 X15. Y25. Z-12. R2. Q4. F220. and X65. Y25. + G80.",
        _eval_ch2,
    ),
    DrawingChallenge(
        "CH_03", "Advanced", MachineType.LATHE_2AXIS,
        "Drawing 3: Two-Step EV Axle Spacer (Ø24×20 & Ø38×40)",
        "4140 Steel", "Ø50 × 55 mm Bar Stock", "G54 = Front Face Z0, Centerline X0",
        "T0101: CNMG OD Turning Insert",
        "Turn a 2-step shaft from Ø50 bar using safe G50 + G96 CSS (single passes or G71/G70):\n• Step 1: Ø24.0 mm from Z0 to Z-20.0\n• Step 2: Ø38.0 mm from Z-20.0 to Z-40.0",
        (("profile", [(0, 24), (-20, 24), (-20, 38), (-40, 38), (-40, 50), (-50, 50)]),),
        "%\nO7003 (DRAWING 3 - LATHE STEPPED SHAFT)\nG18 G40 G99 G21\nT0101\n(--- ADD G50, G96, AND STEPPED PROFILE ---)\n\nG00 X70. Z50. M09\nM05\nG28 U0. W0.\nM30\n%",
        "Use G50 S2400, G96 S160 M03, G00 X52. Z2., then G71/G70 (or step passes) reaching X24. Z-20. and X38. Z-40.",
        _eval_ch3,
    ),
]


def evaluate_drawing_challenge(
    challenge: DrawingChallenge, code: str, controller_id: str = "fanuc_iso"
) -> ChallengeEvaluation:
    res = execute_program(code, machine=challenge.machine, controller_id=controller_id, default_units=UnitSystem.METRIC)
    checks = challenge.evaluator(res)
    passed_cnt = sum(1 for c in checks if c.passed)
    score = int(round((passed_cnt / max(1, len(checks))) * 100))
    return ChallengeEvaluation(passed=(passed_cnt == len(checks)), score=score, checks=checks, execution=res)
