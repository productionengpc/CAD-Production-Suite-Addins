"""6-Level Structured CNC Curriculum with Assessments (Section 2)."""

from __future__ import annotations

from dataclasses import dataclass
from typing import List, Tuple

from manual_gcode_studio.core.models import MachineType


@dataclass(frozen=True)
class LessonModule:
    id: str
    level: int
    level_name: str
    title: str
    machine: MachineType
    concept: str
    syntax: str
    manufacturing_use: str
    common_mistakes: str
    exercise: str
    quiz_question: str
    quiz_options: Tuple[str, str, str, str]
    quiz_answer_index: int
    sample_gcode: str


CURRICULUM_LESSONS: List[LessonModule] = [
    LessonModule(
        "L1_01", 1, "1. Fundamentals", "Coordinates, Safety Line & Modal States", MachineType.MILL_3AXIS,
        "Machine coordinates (G53) belong to the machine axes; Work Coordinates (G54–G59) set part datum zero. "
        "Modal commands (G00, G01, G90, G54) stay active until another code in the same group cancels them.",
        "G90 G94 G17 G49 G40 G80 G21  |  G54 G00 X0. Y0.  |  G43 H01 Z50.",
        "Every EV bracket or housing program starts with a deterministic safe state so prior aborted cycles cannot cause crashes.",
        "Omitting decimal points on Fanuc (X10 = 0.010 mm) or forgetting G43 H01 tool length compensation.",
        "Load the example, change the cutting depth to Z-3.0 and feedrate to F450., and verify zero diagnostics.",
        "Why is a multi-code safety line (G90 G94 G17 G49 G40 G80 G21) placed at the top of a manual program?",
        ("To increase spindle RPM", "To reset any modal states left active from a previous or aborted cycle", "To replace G54 work offsets", "To skip tool length compensation"),
        1,
        """%\nO1001 (L1 - SAFETY HEADER & BASIC MOVE)\nG90 G94 G17 G49 G40 G80 G21\nG28 G91 Z0.\nG90\nT01 M06 (10MM ENDMILL)\nG54 G00 X0. Y0.\nS3200 M03\nG43 H01 Z50. M08\nG00 Z5.\nG01 Z-2. F150.\nG01 X60. F400.\nG00 Z50. M09\nM05\nG28 G91 Z0.\nG90\nM30\n%""",
    ),
    LessonModule(
        "L2_01", 2, "2. Basic Milling", "Facing, Rectangular Contours & Multiple Depths", MachineType.MILL_3AXIS,
        "Combine G00 safe positioning with G01 linear cutting across multiple Z stepdowns. Always approach XY at safe Z first, rapid to clearance (Z2–Z5), then plunge with G01.",
        "G00 Z2.  ->  G01 Z-2. F150.  ->  G01 X80. F500.  ->  Y50.  ->  X0.  ->  Y0.",
        "Facing raw 6061-T6 billet stock to datum Z0 and roughing outer motor-plate profiles.",
        "Using G00 to plunge directly below Z0 (rapid crash into stock) or forgetting to step Z down.",
        "Add a second pass at Z-4.0 around the 80x50 contour and inspect the 3D Stock Removal tab.",
        "Which move should NEVER be commanded below Z0 into solid workpiece material?",
        ("G01 with feedrate F", "G00 rapid positioning", "G02 clockwise arc", "G81 drill cycle"),
        1,
        """%\nO1002 (L2 - MULTI-DEPTH CONTOUR)\nG90 G94 G17 G49 G40 G80 G21\nT01 M06 (12MM ENDMILL)\nG54 G00 X0. Y0.\nS3600 M03\nG43 H01 Z50. M08\nG00 Z5.\nG01 Z-2. F180.\nG01 X80. F550.\nY50.\nX0.\nY0.\nG01 Z-4. F180.\nG01 X80. F550.\nY50.\nX0.\nY0.\nG00 Z50. M09\nM05\nM30\n%""",
    ),
    LessonModule(
        "L3_01", 3, "3. Intermediate Milling", "Arcs (G02/G03), Cutter Comp (G41/G42) & Canned Cycles (G83)", MachineType.MILL_3AXIS,
        "G02 (CW) and G03 (CCW) interpolate fillets and circles using R or incremental center I/J. G41/G42 shifts the tool by the D-offset radius on a straight lead-in. G83 peck-drills deep holes cleanly.",
        "G41 D01 G01 X0. Y0. F400.  |  G03 X80. Y10. R10.  |  G98 G83 Z-18. R2. Q4. F200. ... G80",
        "Finish-contouring EV bearing housings to H7 tolerance (adjusting D wear offset) and drilling deep cooling/mounting holes.",
        "Turning G41/G42 on or off during an arc move, or forgetting G80 after the last hole.",
        "Switch G98 to G99 in the sample and observe the retract height change in Front (XZ) view.",
        "When activating G41/G42 cutter compensation on Fanuc/Haas, what kind of move must it occur on?",
        ("A G02/G03 arc move", "A straight linear (G01/G00) lead-in move longer than cutter radius", "Inside a G83 canned cycle", "At M30 program end"),
        1,
        """%\nO1003 (L3 - COMP CONTOUR + G83 DRILL)\nG90 G94 G17 G49 G40 G80 G21\nT01 M06 (10MM ENDMILL)\nG54 G00 X-15. Y-15.\nS3500 M03\nG43 H01 Z50. M08\nG00 Z5.\nG01 Z-4. F150.\nG41 D01 G01 X10. Y0. F450.\nG01 X70.\nG03 X80. Y10. R10.\nG01 Y40.\nG03 X70. Y50. R10.\nG01 X10.\nG03 X0. Y40. R10.\nG01 Y10.\nG03 X10. Y0. R10.\nG40 G01 X-15. Y-15.\nG00 Z50. M09\nT02 M06 (8MM DRILL)\nG54 G00 X20. Y25.\nS2200 M03\nG43 H02 Z50. M08\nG98 G83 Z-16. R2. Q4. F200.\nX60. Y25.\nG80\nG00 Z50. M09\nM05\nM30\n%""",
    ),
    LessonModule(
        "L4_01", 4, "4. Advanced Milling", "Parametric Macros, Helical Interpolation & Patterns", MachineType.MILL_3AXIS,
        "Fanuc Custom Macro B uses numbered variables (#1–#33 local, #100–#199 common), trig functions (SIN/COS), and WHILE/DO loops to drive reusable family-of-parts programs.",
        "#105 = [#102 / 2.]  |  WHILE [#106 LT #103] DO1 ... END1  |  G03 X.. Y.. Z-2. I-10. J0.",
        "Machining a family of EV stator/sprocket bolt circles or helical bearing bores without re-posting CAM.",
        "Infinite WHILE loops (forgetting to increment the counter) or running Fanuc WHILE/DO on Tormach PathPilot.",
        "Change #103 (hole count) from 6 to 8 and watch the bolt circle update automatically.",
        "Which variable range in Fanuc Custom Macro B is passed as local arguments by a G65 macro call?",
        ("#1 to #33", "#100 to #199", "#500 to #999", "#3000 to #3006"),
        0,
        """%\nO1004 (L4 - PARAMETRIC BOLT CIRCLE MACRO)\nG90 G94 G17 G49 G40 G80 G21\n#100 = 40.0\n#101 = 40.0\n#102 = 50.0\n#103 = 6.0\n#105 = [#102 / 2.0]\nT02 M06\nS2200 M03\nG54 G00 X#100 Y#101\nG43 H02 Z50. M08\n#106 = 0.0\nWHILE [#106 LT #103] DO1\n  #107 = [#106 * [360.0 / #103]]\n  G98 G81 X[#100 + [#105 * COS[#107]]] Y[#101 + [#105 * SIN[#107]]] Z-12. R2. F180.\n  #106 = [#106 + 1.0]\nEND1\nG80\nG00 Z50. M09\nM05\nM30\n%""",
    ),
    LessonModule(
        "L5_01", 5, "5. Turning (Lathe)", "Diameter Mode, CSS (G50/G96), G71 Roughing & G70 Finishing", MachineType.LATHE_2AXIS,
        "On a 2-axis lathe, X is programmed in DIAMETER and Z runs along the spindle (-Z toward chuck). G50 Sxxxx clamps max RPM before G96 CSS. G71 auto-roughs a profile N100..N200; G70 finishes it.",
        "G18 G40 G99 G21  |  T0101  |  G50 S2500  |  G96 S180 M03  |  G71 U2. R0.5 / G71 P100 Q200 U0.5 W0.1 F0.25",
        "Turning EV wheel axles, bearing spacers, stepped shafts, and threaded suspension adapters from bar stock.",
        "Commanding G28 X0. Z0. instead of G28 U0. W0., or running G96 CSS without a G50 RPM clamp.",
        "Switch Machine Mode to 2-Axis Turning (Lathe), load this sample, and inspect both 2D XZ and 3D Revolved Stock.",
        "Why is G50 S2500 mandatory before commanding G96 S180 M03 on a CNC lathe?",
        ("To set feed per revolution", "To clamp maximum spindle RPM as X approaches centerline X0", "To cancel tool nose radius compensation", "To home the turret"),
        1,
        """%\nO2001 (L5 - LATHE G71 ROUGH + G70 FINISH)\nG18 G40 G99 G21\nT0101 (CNMG OD ROUGH)\nG50 S2500\nG96 S180 M03\nG00 X52. Z2. M08\nG71 U2.0 R0.5\nG71 P100 Q200 U0.6 W0.1 F0.25\nN100 G00 X20.\nG01 Z0. F0.12\nG01 X24. Z-2.\nG01 Z-18.\nG02 X30. Z-21. R3.\nG01 X38.\nG01 Z-40.\nN200 G01 X52.\nG00 X80. Z50. M09\nT0202 (VNMG FINISH)\nG50 S3000\nG96 S220 M03\nG00 X52. Z2. M08\nG70 P100 Q200 F0.10\nG00 X80. Z50. M09\nM05\nG28 U0. W0.\nM30\n%""",
    ),
    LessonModule(
        "L6_01", 6, "6. Production", "Multi-Tool Process Sequence, Cycle Time & Shop Safety", MachineType.MILL_3AXIS,
        "Production programs minimize tool changes, keep retract heights tight (G99 between unobstructed holes), separate roughing from finishing tools, and include clear setup comments.",
        "Op10 Face -> Op20 Rough Contour -> Op30 Finish Contour (G41) -> Op40 Spot/Drill/Tap -> Safe Home",
        "High-volume EV motorcycle aluminum chassis mounts and motor plates where saving 8 seconds/part saves hours per batch.",
        "Unnecessary full-Z retracts between adjacent features, unverified fixture clamps, or skipping single-block dry run.",
        "Send this multi-tool program to Production Optimization and compare cycle time after changing G98 to G99.",
        "Which strategy typically saves the most cycle time in multi-hole batch production when no clamps lie between holes?",
        ("Changing G21 to G20", "Using G99 (R-plane retract) instead of G98 (initial-Z retract) between unobstructed holes", "Adding extra M01 stops", "Removing the safety header"),
        1,
        """%\nO6001 (L6 - PRODUCTION MULTI-TOOL PLATE)\n(MATERIAL: 6061-T6 AL | STOCK: 100x60x15 | WCS: G54 TOP-LEFT)\nG90 G94 G17 G49 G40 G80 G21\nT01 M06 (12MM 3FL AL ENDMILL)\nG54 G00 X0. Y0.\nS6000 M03\nG43 H01 Z50. M08\nG00 Z3.\nG01 Z-3. F400.\nG01 X90. F1200.\nY50.\nX0.\nY0.\nG00 Z50. M09\nM05\nT02 M06 (8MM CARBIDE DRILL)\nG54 G00 X15. Y15.\nS3500 M03\nG43 H02 Z50. M08\nG99 G81 Z-12. R2. F350.\nX75. Y15.\nX75. Y35.\nX15. Y35.\nG80\nG00 Z50. M09\nM05\nG28 G91 Z0.\nG90\nM30\n%""",
    ),
]
