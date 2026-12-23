"""EV Motorcycle Production Program Library — Milling & Turning (Section 8).

Every program is clearly labeled as educational and requiring machine-specific verification.
"""

from __future__ import annotations

from dataclasses import dataclass
from typing import List

from manual_gcode_studio.core.models import MachineType


@dataclass(frozen=True)
class ProductionProgram:
    id: str
    title: str
    machine: MachineType
    material: str
    stock: str
    wcs: str
    tools: str
    sequence: str
    code: str


PRODUCTION_LIBRARY: List[ProductionProgram] = [
    ProductionProgram(
        "MILL_EV_BRACKET",
        "Aluminum Mounting Bracket (6061-T6)",
        MachineType.MILL_3AXIS,
        "6061-T6 Aluminum",
        "100 × 60 × 15 mm Billet",
        "G54 — Front-Left Top Corner (Z0 = Top Face)",
        "T01: Ø10 mm 3FL Carbide Endmill | T02: Ø6.8 mm Drill",
        "1) Outer profile contour w/ R6 fillets  2) 2× M8 clearance holes (G83)",
        """%
O8001 (EV MOUNTING BRACKET - 6061-T6 AL)
(EDUCATIONAL PROGRAM - VERIFY ON MACHINE BEFORE RUNNING)
G90 G94 G17 G49 G40 G80 G21
G28 G91 Z0.
G90
T01 M06 (10MM 3FL AL ENDMILL)
G54 G00 X6. Y0.
S6000 M03
G43 H01 Z50. M08
G00 Z3.
G01 Z-4. F350.
G01 X94. F1100.
G03 X100. Y6. R6.
G01 Y54.
G03 X94. Y60. R6.
G01 X6.
G03 X0. Y54. R6.
G01 Y6.
G03 X6. Y0. R6.
G00 Z50. M09
M05
T02 M06 (6.8MM CARBIDE DRILL)
G54 G00 X20. Y30.
S3600 M03
G43 H02 Z50. M08
G98 G83 Z-16. R2. Q4. F360.
X80. Y30.
G80
G00 Z50. M09
M05
G28 G91 Z0.
G90
M30
%""",
    ),
    ProductionProgram(
        "MILL_MOTOR_PLATE",
        "EV Motor Mounting Plate (7075-T6)",
        MachineType.MILL_3AXIS,
        "7075-T6 Aluminum",
        "120 × 120 × 12 mm Plate",
        "G54 — Center of Stator Bore (X0 Y0), Z0 = Top",
        "T01: Ø12 mm Carbide Endmill | T02: Ø8.5 mm Drill",
        "1) Helical Ø50 mm central motor pilot bore  2) 6-hole PCD 84 mm bolt circle",
        """%
O8002 (EV MOTOR MOUNTING PLATE - 7075-T6)
(EDUCATIONAL PROGRAM - VERIFY ON MACHINE BEFORE RUNNING)
G90 G94 G17 G49 G40 G80 G21
T01 M06 (12MM 3FL ENDMILL)
G54 G00 X0. Y0.
S5500 M03
G43 H01 Z50. M08
G00 Z3.
G01 Z0. F300.
G01 X19. F600.
G03 X19. Y0. Z-3. I-19. J0. F750.
G03 X19. Y0. Z-6. I-19. J0.
G03 X19. Y0. I-19. J0.
G01 X0. Y0.
G00 Z50. M09
M05
T02 M06 (8.5MM DRILL)
G54 G00 X42. Y0.
S3000 M03
G43 H02 Z50. M08
#100 = 0.0
WHILE [#100 LT 6.0] DO1
  #101 = [#100 * 60.0]
  G98 G83 X[42.0 * COS[#101]] Y[42.0 * SIN[#101]] Z-14. R2. Q4. F300.
  #100 = [#100 + 1.0]
END1
G80
G00 Z50. M09
M05
G28 G91 Z0.
G90
M30
%""",
    ),
    ProductionProgram(
        "MILL_BEARING_HOUSING",
        "Bearing Housing Pocket (4140 Steel)",
        MachineType.MILL_3AXIS,
        "4140 Alloy Steel",
        "80 × 80 × 25 mm Block",
        "G54 — Center of Bore (X0 Y0), Z0 = Top",
        "T01: Ø10 mm 5FL TiAlN Carbide Endmill",
        "1) Rough concentric bearing pocket Ø42 mm to Z-12 mm (2 depths)",
        """%
O8003 (BEARING HOUSING - 4140 STEEL)
(EDUCATIONAL PROGRAM - VERIFY ON MACHINE BEFORE RUNNING)
G90 G94 G17 G49 G40 G80 G21
T01 M06 (10MM 5FL TIALN ENDMILL)
G54 G00 X0. Y0.
S2400 M03
G43 H01 Z50. M08
G00 Z2.
G01 Z-6. F120.
G01 X8. F320.
G03 X8. Y0. I-8. J0.
G01 X16.
G03 X16. Y0. I-16. J0.
G01 X0. Y0.
G01 Z-12. F120.
G01 X16. F300.
G03 X16. Y0. I-16. J0.
G01 X0. Y0.
G00 Z50. M09
M05
G28 G91 Z0.
G90
M30
%""",
    ),
    ProductionProgram(
        "TURN_AXLE_SHAFT",
        "EV Stepped Wheel Axle Shaft (4140 Steel)",
        MachineType.LATHE_2AXIS,
        "4140 Pre-Hardened Steel",
        "Ø50 × 70 mm Bar Stock",
        "G54 — Finished Front Face (Z0), Spindle Centerline (X0)",
        "T0101: CNMG 120408 Rough | T0202: VNMG 160404 Finish",
        "1) G71 OD Roughing (2 mm DOC)  2) G70 OD Finishing w/ chamfer & R3 fillet",
        """%
O8101 (EV STEPPED AXLE SHAFT - 4140 STEEL)
(EDUCATIONAL PROGRAM - VERIFY ON MACHINE BEFORE RUNNING)
G18 G40 G99 G21
G28 U0. W0.
T0101 (CNMG ROUGH)
G50 S2200
G96 S150 M03
G00 X52. Z2. M08
G71 U2.0 R0.5
G71 P100 Q200 U0.6 W0.1 F0.22
N100 G00 X20.
G01 Z0. F0.10
G01 X24. Z-2.
G01 Z-22.
G02 X30. Z-25. R3.
G01 X36.
G01 Z-48.
N200 G01 X52.
G00 X80. Z50. M09
T0202 (VNMG FINISH)
G50 S2600
G96 S190 M03
G00 X52. Z2. M08
G70 P100 Q200 F0.10
G00 X80. Z50. M09
M05
G28 U0. W0.
M30
%""",
    ),
    ProductionProgram(
        "TURN_BEARING_SPACER",
        "Aluminum Bearing Sleeve / Spacer (6061-T6)",
        MachineType.LATHE_2AXIS,
        "6061-T6 Aluminum",
        "Ø40 × 35 mm Bar Stock",
        "G54 — Front Face (Z0)",
        "T0101: OD Turn | T0303: Ø16 mm Center Drill",
        "1) Face Z0  2) Turn Ø34 mm OD  3) G74 Peck Drill Ø16 mm through-bore",
        """%
O8102 (ALUMINUM BEARING SPACER - 6061-T6)
(EDUCATIONAL PROGRAM - VERIFY ON MACHINE BEFORE RUNNING)
G18 G40 G99 G21
T0101 (OD AL INSERT)
G50 S3000
G96 S260 M03
G00 X42. Z0. M08
G01 X-1.6 F0.18
G00 X34. Z2.
G01 Z-25. F0.20
G01 X42.
G00 X80. Z50. M09
T0303 (16MM DRILL)
G97 S1400 M03
G00 X0. Z3. M08
G74 R1.
G74 Z-28. Q5000 F0.15
G00 Z50. M09
M05
G28 U0. W0.
M30
%""",
    ),
    ProductionProgram(
        "TURN_THREAD_ADAPTER",
        "Threaded Suspension Adapter (M24×1.5, 4140)",
        MachineType.LATHE_2AXIS,
        "4140 Steel",
        "Ø35 × 45 mm Bar Stock",
        "G54 — Front Face (Z0)",
        "T0101: OD Turn | T0404: 60° OD Threading Insert",
        "1) Turn Ø24 mm thread blank  2) G76 M24×1.5 single-point OD thread (G97)",
        """%
O8103 (THREADED ADAPTER M24X1.5 - 4140 STEEL)
(EDUCATIONAL PROGRAM - VERIFY ON MACHINE BEFORE RUNNING)
G18 G40 G99 G21
T0101 (OD TURN)
G50 S2200
G96 S150 M03
G00 X36. Z2. M08
G01 Z0. F0.20
G01 X-1.6
G00 X24. Z2.
G01 Z-22. F0.18
G01 X36.
G00 X70. Z50. M09
T0404 (60 DEG OD THREAD)
G97 S850 M03
G00 X28. Z4. M08
G76 X22.05 Z-18. F1.5
G00 X70. Z50. M09
M05
G28 U0. W0.
M30
%""",
    ),
]
