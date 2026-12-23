"""All 14 Parametric Fanuc Custom Macro B Projects (Section 9)."""

from __future__ import annotations

from dataclasses import dataclass
from typing import Dict, List


@dataclass(frozen=True)
class MacroProject:
    number: int
    title: str
    manufacturing_use: str
    explanation: str
    defaults: Dict[str, float]  # e.g. {"#100": 50.0, ...}
    param_labels: Dict[str, str]
    code: str


MACRO_PROJECTS: List[MacroProject] = [
    MacroProject(
        1,
        "Bolt-Circle Drilling",
        "EV motor end-bell & hub flange bolt patterns with variable hole counts and PCD.",
        "Computes X = CX + R*COS(angle), Y = CY + R*SIN(angle) inside a WHILE [#106 LT #103] DO1 loop.",
        {"#100": 50.0, "#101": 50.0, "#102": 60.0, "#103": 6.0, "#104": -12.0},
        {"#100": "Center X", "#101": "Center Y", "#102": "PCD Diameter", "#103": "Hole Count", "#104": "Drill Depth Z"},
        """%
O9001 (MACRO 1 - BOLT CIRCLE DRILLING)
G90 G94 G17 G49 G40 G80 G21
#100 = 50.0 (CENTER X)
#101 = 50.0 (CENTER Y)
#102 = 60.0 (PCD DIAMETER)
#103 = 6.0  (HOLE COUNT)
#104 = -12.0 (DRILL DEPTH)
#105 = [#102 / 2.0] (RADIUS)
#106 = 0.0  (COUNTER)
T02 M06
S2200 M03
G54 G00 X#100 Y#101
G43 H02 Z50. M08
WHILE [#106 LT #103] DO1
  #107 = [#106 * [360.0 / #103]]
  #108 = [#100 + [#105 * COS[#107]]]
  #109 = [#101 + [#105 * SIN[#107]]]
  G98 G83 X#108 Y#109 Z#104 R2. Q4. F200.
  #106 = [#106 + 1.0]
END1
G80
G00 Z50. M09
M05
G28 G91 Z0.
G90
M30
%""",
    ),
    MacroProject(
        2,
        "Rectangular Hole Pattern",
        "Battery pack lid & controller heatsink grid mounting holes.",
        "Nested WHILE DO1 (rows) and DO2 (columns) iterating X and Y pitches.",
        {"#100": 10.0, "#101": 10.0, "#102": 20.0, "#103": 15.0, "#104": 4.0, "#105": 3.0},
        {"#100": "Start X", "#101": "Start Y", "#102": "X Pitch", "#103": "Y Pitch", "#104": "Cols", "#105": "Rows"},
        """%
O9002 (MACRO 2 - RECTANGULAR HOLE GRID)
G90 G94 G17 G49 G40 G80 G21
#100 = 10.0 (START X)
#101 = 10.0 (START Y)
#102 = 20.0 (X PITCH)
#103 = 15.0 (Y PITCH)
#104 = 4.0  (COLUMNS)
#105 = 3.0  (ROWS)
T02 M06
S2000 M03
G54 G00 X#100 Y#101
G43 H02 Z50. M08
#110 = 0.0
WHILE [#110 LT #105] DO1
  #111 = 0.0
  #113 = [#101 + [#110 * #103]]
  WHILE [#111 LT #104] DO2
    #112 = [#100 + [#111 * #102]]
    G98 G81 X#112 Y#113 Z-10. R2. F180.
    #111 = [#111 + 1.0]
  END2
  #110 = [#110 + 1.0]
END1
G80
G00 Z50. M09
M05
M30
%""",
    ),
    MacroProject(
        3,
        "Linear Hole Array",
        "Frame rail and busbar evenly spaced hole lines at any angle.",
        "Steps along vector (COS(angle), SIN(angle)) by pitch #103 for #104 holes.",
        {"#100": 10.0, "#101": 10.0, "#102": 25.0, "#103": 18.0, "#104": 5.0},
        {"#100": "Start X", "#101": "Start Y", "#102": "Angle deg", "#103": "Pitch", "#104": "Count"},
        """%
O9003 (MACRO 3 - ANGLED LINEAR HOLE ARRAY)
G90 G94 G17 G49 G40 G80 G21
#100 = 10.0 (START X)
#101 = 10.0 (START Y)
#102 = 25.0 (LINE ANGLE DEG)
#103 = 18.0 (PITCH)
#104 = 5.0  (COUNT)
T02 M06
S2200 M03
G54 G00 X#100 Y#101
G43 H02 Z50. M08
#105 = 0.0
WHILE [#105 LT #104] DO1
  #106 = [#100 + [#105 * #103 * COS[#102]]]
  #107 = [#101 + [#105 * #103 * SIN[#102]]]
  G98 G81 X#106 Y#107 Z-12. R2. F200.
  #105 = [#105 + 1.0]
END1
G80
G00 Z50. M09
M05
M30
%""",
    ),
    MacroProject(
        4,
        "Circular Pocket",
        "Bearing bore and motor stator pilot pocket roughing with concentric rings.",
        "Expands spiral rings from center out to pocket radius minus tool radius.",
        {"#100": 40.0, "#101": 40.0, "#102": 36.0, "#103": 10.0, "#104": 4.0},
        {"#100": "Center X", "#101": "Center Y", "#102": "Pocket Ø", "#103": "Tool Ø", "#104": "Stepover"},
        """%
O9004 (MACRO 4 - CIRCULAR POCKET)
G90 G94 G17 G49 G40 G80 G21
#100 = 40.0 (CENTER X)
#101 = 40.0 (CENTER Y)
#102 = 36.0 (POCKET DIA)
#103 = 10.0 (TOOL DIA)
#104 = 4.0  (RADIAL STEPOVER)
#105 = [[#102 - #103] / 2.0] (MAX PATH RADIUS)
T01 M06
S3500 M03
G54 G00 X#100 Y#101
G43 H01 Z50. M08
G00 Z2.
G01 Z-4. F150.
#106 = #104
WHILE [#106 LE #105] DO1
  #107 = [#100 + #106]
  G01 X#107 Y#101 F400.
  G03 X#107 Y#101 I[0.0 - #106] J0.
  #106 = [#106 + #104]
END1
G01 X[#100 + #105] Y#101 F350.
G03 X[#100 + #105] Y#101 I[0.0 - #105] J0.
G00 Z50. M09
M05
M30
%""",
    ),
    MacroProject(
        5,
        "Rectangular Pocket",
        "Controller enclosure pockets and weight-reduction pockets in EV swingarms.",
        "Steps inward-out rectangular passes at depth #104 with stepover #103.",
        {"#100": 60.0, "#101": 40.0, "#102": 10.0, "#103": 4.0, "#104": -5.0},
        {"#100": "Pocket W (X)", "#101": "Pocket H (Y)", "#102": "Tool Ø", "#103": "Stepover", "#104": "Depth Z"},
        """%
O9005 (MACRO 5 - RECTANGULAR POCKET)
G90 G94 G17 G49 G40 G80 G21
#100 = 60.0 (WIDTH X)
#101 = 40.0 (HEIGHT Y)
#102 = 10.0 (TOOL DIA)
#103 = 4.0  (STEPOVER)
#104 = -5.0 (DEPTH Z)
#105 = [#102 / 2.0] (TOOL RAD)
T01 M06
S3600 M03
G54 G00 X[#100 / 2.0] Y[#101 / 2.0]
G43 H01 Z50. M08
G00 Z2.
G01 Z#104 F150.
#106 = #103
WHILE [[#105 + #106] LT [#101 / 2.0]] DO1
  G01 X[#105 + #106] Y[#105 + #106] F450.
  G01 X[#100 - #105 - #106]
  G01 Y[#101 - #105 - #106]
  G01 X[#105 + #106]
  G01 Y[#105 + #106]
  #106 = [#106 + #103]
END1
G01 X#105 Y#105 F400.
G01 X[#100 - #105]
G01 Y[#101 - #105]
G01 X#105
G01 Y#105
G00 Z50. M09
M05
M30
%""",
    ),
    MacroProject(
        6,
        "Repeated Slots",
        "Cooling fin slots and adjustable chain-tensioner slots.",
        "Cuts #103 parallel slots of length #101 spaced by #102 in Y.",
        {"#100": 10.0, "#101": 50.0, "#102": 14.0, "#103": 4.0},
        {"#100": "Start X", "#101": "Slot Len", "#102": "Y Pitch", "#103": "Slot Count"},
        """%
O9006 (MACRO 6 - REPEATED SLOTS)
G90 G94 G17 G49 G40 G80 G21
#100 = 10.0 (START X)
#101 = 50.0 (SLOT LENGTH)
#102 = 14.0 (Y SPACING)
#103 = 4.0  (SLOT COUNT)
T01 M06
S3400 M03
G54 G00 X#100 Y10.
G43 H01 Z50. M08
#104 = 0.0
WHILE [#104 LT #103] DO1
  #105 = [10.0 + [#104 * #102]]
  G00 X#100 Y#105
  G00 Z2.
  G01 Z-4. F150.
  G01 X[#100 + #101] F450.
  G00 Z5.
  #104 = [#104 + 1.0]
END1
G00 Z50. M09
M05
M30
%""",
    ),
    MacroProject(
        7,
        "Multiple-Depth Drilling",
        "Custom variable-peck deep drilling in gummy 6061-T6 aluminum.",
        "Manual macro peck loop allowing custom chip-clear height and decreasing peck depth.",
        {"#100": 25.0, "#101": 25.0, "#102": -24.0, "#103": 4.0},
        {"#100": "Hole X", "#101": "Hole Y", "#102": "Final Z", "#103": "Peck Step"},
        """%
O9007 (MACRO 7 - CUSTOM MULTI-DEPTH DRILLING)
G90 G94 G17 G49 G40 G80 G21
#100 = 25.0 (HOLE X)
#101 = 25.0 (HOLE Y)
#102 = -24.0 (FINAL DEPTH)
#103 = 4.0   (PECK DEPTH)
T02 M06
S2200 M03
G54 G00 X#100 Y#101
G43 H02 Z50. M08
#104 = 0.0
WHILE [#104 GT #102] DO1
  #104 = [#104 - #103]
  IF [#104 LT #102] THEN #104 = #102
  G00 Z2.
  G01 Z#104 F180.
  G00 Z5.
END1
G00 Z50. M09
M05
M30
%""",
    ),
    MacroProject(
        8,
        "Parametric Facing",
        "Auto-adjusting face mill passes for any raw billet width and length.",
        "Zig-zags across X length #100 stepping in Y by #102 until Y exceeds #101.",
        {"#100": 100.0, "#101": 60.0, "#102": 18.0, "#103": -1.5},
        {"#100": "Stock X", "#101": "Stock Y", "#102": "Y Stepover", "#103": "Cut Depth Z"},
        """%
O9008 (MACRO 8 - PARAMETRIC FACING)
G90 G94 G17 G49 G40 G80 G21
#100 = 100.0 (STOCK LENGTH X)
#101 = 60.0  (STOCK WIDTH Y)
#102 = 18.0  (STEPOVER Y)
#103 = -1.5  (FACE DEPTH Z)
T01 M06 (50MM FACE MILL)
S1800 M03
G54 G00 X-30. Y0.
G43 H01 Z50. M08
G00 Z2.
G01 Z#103 F300.
#104 = 0.0
#105 = 1.0
WHILE [#104 LE #101] DO1
  G01 Y#104 F600.
  IF [#105 EQ 1.0] GOTO 10
  G01 X-30. F650.
  #105 = 1.0
  GOTO 20
N10 G01 X[#100 + 30.0] F650.
  #105 = 0.0
N20 #104 = [#104 + #102]
END1
G00 Z50. M09
M05
M30
%""",
    ),
    MacroProject(
        9,
        "Parametric Contouring",
        "Multi-depth outer profile milling for billet brackets of arbitrary thickness.",
        "Steps Z down by #103 until final depth #102, cutting an #100 x #101 contour.",
        {"#100": 70.0, "#101": 45.0, "#102": -9.0, "#103": 3.0},
        {"#100": "Part X", "#101": "Part Y", "#102": "Final Z", "#103": "Z Stepdown"},
        """%
O9009 (MACRO 9 - PARAMETRIC MULTI-DEPTH CONTOUR)
G90 G94 G17 G49 G40 G80 G21
#100 = 70.0 (WIDTH X)
#101 = 45.0 (HEIGHT Y)
#102 = -9.0 (FINAL DEPTH)
#103 = 3.0  (STEPDOWN)
T01 M06
S3600 M03
G54 G00 X0. Y0.
G43 H01 Z50. M08
G00 Z2.
#104 = 0.0
WHILE [#104 GT #102] DO1
  #104 = [#104 - #103]
  IF [#104 LT #102] THEN #104 = #102
  G01 Z#104 F150.
  G01 X#100 F500.
  G01 Y#101
  G01 X0.
  G01 Y0.
END1
G00 Z50. M09
M05
M30
%""",
    ),
    MacroProject(
        10,
        "Parametric Chamfering",
        "Deburring perimeter edges with a 90° spot drill / chamfer mill.",
        "Offsets toolpath inward/outward using chamfer size #102.",
        {"#100": 60.0, "#101": 40.0, "#102": 1.5},
        {"#100": "Part X", "#101": "Part Y", "#102": "Chamfer Size"},
        """%
O9010 (MACRO 10 - PARAMETRIC CHAMFER)
G90 G94 G17 G49 G40 G80 G21
#100 = 60.0 (PART X)
#101 = 40.0 (PART Y)
#102 = 1.5  (CHAMFER SIZE)
#103 = [0.0 - [#102 + 1.0]] (CHAMFER Z DEPTH)
T03 M06 (90 DEG CHAMFER MILL)
S4500 M03
G54 G00 X0. Y0.
G43 H03 Z50. M08
G00 Z2.
G01 Z#103 F200.
G01 X#100 F550.
G01 Y#101
G01 X0.
G01 Y0.
G00 Z50. M09
M05
M30
%""",
    ),
    MacroProject(
        11,
        "Thread Milling (Helical)",
        "Single-point helical thread milling for large M20+ bores in EV motor housings.",
        "Bottom-up helical G03 interpolation advancing +Z by thread pitch #103 per revolution.",
        {"#100": 30.0, "#101": 30.0, "#102": 5.0, "#103": 1.5, "#104": 4.0},
        {"#100": "Hole X", "#101": "Hole Y", "#102": "Helix Radius", "#103": "Pitch", "#104": "Turns"},
        """%
O9011 (MACRO 11 - HELICAL THREAD MILLING)
G90 G94 G17 G49 G40 G80 G21
#100 = 30.0 (HOLE CENTER X)
#101 = 30.0 (HOLE CENTER Y)
#102 = 5.0  (HELIX PATH RADIUS)
#103 = 1.5  (THREAD PITCH)
#104 = 4.0  (REVOLUTIONS)
#105 = [0.0 - [#103 * #104] - 2.0] (START Z)
T04 M06 (SINGLE-POINT THREAD MILL)
S4200 M03
G54 G00 X#100 Y#101
G43 H04 Z50. M08
G00 Z2.
G01 Z#105 F300.
G01 X[#100 + #102] F250.
#106 = 0.0
WHILE [#106 LT #104] DO1
  #105 = [#105 + #103]
  G03 X[#100 + #102] Y#101 Z#105 I[0.0 - #102] J0. F250.
  #106 = [#106 + 1.0]
END1
G01 X#100 Y#101 F400.
G00 Z50. M09
M05
M30
%""",
    ),
    MacroProject(
        12,
        "Repeated Components (Subprogram)",
        "Multi-station fixture plate machining identical EV brackets in one cycle.",
        "Calls G65 P9100 macro subprogram at 3 shifted X origins.",
        {"#100": 3.0, "#101": 45.0},
        {"#100": "Part Count", "#101": "X Fixture Pitch"},
        """%
O9012 (MACRO 12 - REPEATED COMPONENTS G65)
G90 G94 G17 G49 G40 G80 G21
#100 = 3.0  (PARTS ON FIXTURE)
#101 = 45.0 (X PITCH)
T01 M06
S3500 M03
G54 G00 X0. Y0.
G43 H01 Z50. M08
#102 = 0.0
WHILE [#102 LT #100] DO1
  #103 = [#102 * #101]
  G65 P9100 X#103 Y0. A30. B25.
  #102 = [#102 + 1.0]
END1
G00 Z50. M09
M05
M30

O9100
G00 X#24 Y#25
G00 Z2.
G01 Z-3. F150.
G01 X[#24 + #1] F450.
G01 Y[#25 + #2]
G01 X#24
G01 Y#25
G00 Z10.
M99
%""",
    ),
    MacroProject(
        13,
        "Variable-Based Polygon Toolpath",
        "Cutting hex flats or N-sided polygons on bosses without CAM.",
        "Computes N polygon vertices on radius #102 using COS/SIN.",
        {"#100": 40.0, "#101": 40.0, "#102": 22.0, "#103": 6.0},
        {"#100": "Center X", "#101": "Center Y", "#102": "Radius", "#103": "Sides (N)"},
        """%
O9013 (MACRO 13 - N-SIDED POLYGON)
G90 G94 G17 G49 G40 G80 G21
#100 = 40.0 (CENTER X)
#101 = 40.0 (CENTER Y)
#102 = 22.0 (OUTER RADIUS)
#103 = 6.0  (NUMBER OF SIDES)
T01 M06
S3600 M03
G54 G00 X[#100 + #102] Y#101
G43 H01 Z50. M08
G00 Z2.
G01 Z-3. F150.
#104 = 1.0
WHILE [#104 LE #103] DO1
  #105 = [#104 * [360.0 / #103]]
  #106 = [#100 + [#102 * COS[#105]]]
  #107 = [#101 + [#102 * SIN[#105]]]
  G01 X#106 Y#107 F450.
  #104 = [#104 + 1.0]
END1
G00 Z50. M09
M05
M30
%""",
    ),
    MacroProject(
        14,
        "Automatic Machining Cycle (Face + Drill)",
        "Parametric single-call production routine with input safety validation (#3000).",
        "Checks input bounds with IF/THEN alarm #3000 before executing facing + 4 corner holes.",
        {"#100": 80.0, "#101": 50.0, "#102": 10.0},
        {"#100": "Plate X", "#101": "Plate Y", "#102": "Hole Margin"},
        """%
O9014 (MACRO 14 - AUTO CYCLE WITH SAFETY CHECK)
G90 G94 G17 G49 G40 G80 G21
#100 = 80.0 (PLATE X)
#101 = 50.0 (PLATE Y)
#102 = 10.0 (EDGE MARGIN)
IF [#100 LE 20.0] GOTO 900
T01 M06
S3200 M03
G54 G00 X0. Y0.
G43 H01 Z50. M08
G00 Z2.
G01 Z-1. F200.
G01 X#100 F550.
G01 Y#101
G01 X0.
G01 Y0.
G00 Z20.
G98 G81 X#102 Y#102 Z-10. R2. F180.
X[#100 - #102] Y#102
X[#100 - #102] Y[#101 - #102]
X#102 Y[#101 - #102]
G80
G00 Z50. M09
M05
M30
N900 #3000 = 1 (PLATE TOO SMALL)
%""",
    ),
]
