"""Tormach 1100MX (PathPilot / LinuxCNC RS274NGC) Controller Profile (Section 13)."""

from manual_gcode_studio.core.models import MachineType
from .base import ControllerProfile

TORMACH_1100MX_PROFILE = ControllerProfile(
    id="tormach_1100mx_pathpilot",
    name="Tormach 1100MX (PathPilot)",
    vendor="Tormach",
    dialect_family="PathPilot (LinuxCNC RS274/NGC Dialect)",
    role="Secondary",
    supported_machines=(MachineType.MILL_3AXIS,),
    program_number_format="No O-number required at top of file (optional % delimiters; file name identifies program)",
    comment_syntax="Parentheses (COMMENT) or semicolon ; COMMENT to end of line",
    decimal_point_rule=(
        "PathPilot (LinuxCNC) uses calculator-style decimals: X10 and X10. are both 10.0 units. "
        "Still write explicit decimals for cross-controller clarity."
    ),
    tool_change_behavior=(
        "Uses Txx M6 G43 Hxx (e.g., T5 M6 G43 H5). On 1100MX with ATC, M6 triggers ATC tool change "
        "(or manual pause prompt if tool is not in ATC rack). G30 moves to the user-configured tool-change "
        "safe Z height stored in PathPilot."
    ),
    work_offsets=("G54", "G55", "G56", "G57", "G58", "G59", "G59.1", "G59.2", "G59.3"),
    tool_offset_behavior=(
        "Tool table stores length (H) and diameter (D) per tool number. Always apply G43 Hxx right after Txx M6; "
        "cancel with G49. Never assume PathPilot auto-applies G43 unless explicitly configured."
    ),
    supported_mill_gcodes=(
        "G00", "G01", "G02", "G03", "G04", "G17", "G18", "G19", "G20", "G21", "G28", "G30",
        "G40", "G41", "G42", "G43", "G49", "G53",
        "G54", "G55", "G56", "G57", "G58", "G59", "G59.1", "G59.2", "G59.3",
        "G64", "G73", "G80", "G81", "G82", "G83", "G84", "G85", "G89",
        "G90", "G91", "G94", "G95", "G98", "G99",
    ),
    supported_lathe_gcodes=(),
    supported_mcodes=(
        "M00", "M01", "M02", "M03", "M04", "M05", "M06", "M07 (Mist/Air)", "M08 (Flood)", "M09",
        "M30", "M98 (Limited Fanuc sub-call in newer PathPilot — verify version)", "M99",
    ),
    unsupported_or_incompatible=(
        "DO NOT assume Fanuc Custom Macro B compatibility! Fanuc G65 Pxxxx macro calls are NOT native LinuxCNC/PathPilot.",
        "Fanuc WHILE [...] DO1 / END1 and IF [...] GOTO n syntax is NOT supported — PathPilot uses O-word control flow.",
        "Fanuc M29 rigid tap prelude is NOT used; 1100MX rigid tapping uses G84 (or G33.1 depending on post/version).",
        "Fanuc G54.1 Pxx extended work offsets are NOT supported — PathPilot uses G59.1, G59.2, G59.3.",
        "2-Axis Lathe cycles (G70/G71/G76) are NOT applicable to the 1100MX mill (Tormach 15L/8L lathe uses PathPilot Turning).",
    ),
    canned_cycles_notes=(
        "Supports G73 (chip-break), G81 (drill), G82 (dwell), G83 (peck drill with Q), G84 (rigid tap on 1100MX "
        "with encoder spindle), G85/G89 (boring), G98/G99 retract, G80 cancel. Verify G84 vs G33.1 on your PathPilot version."
    ),
    macro_dialect="LinuxCNC / PathPilot O-Word Subroutines & Named Parameters",
    macro_capabilities=(
        "Numbered parameters (#1–#30 local, #31–#5000 global) and named variables (#<diameter>, #<_global_z>)",
        "O-word subroutines: o100 sub ... o100 endsub, called with o100 call [arg1] [arg2]",
        "O-word control flow: o101 if [#1 GT 0] ... o101 else ... o101 endif; o102 while [...] ... o102 endwhile",
        "Math functions: SIN, COS, TAN, ASIN, ACOS, ATAN, SQRT, ABS, ROUND, FIX, FUP",
        "Path-blending tolerance control via G64 P<tolerance> Q<naive_cam_tolerance>",
    ),
    macro_limitations=(
        "Completely different control-flow syntax from Fanuc Custom Macro B (o-words instead of DO/END/GOTO).",
        "Fanuc G65 argument letters (A, B, C...) do not map directly — PathPilot uses positional call args [1] [2].",
        "Always check exact PathPilot release notes on your 1100MX before running custom O-word macros.",
    ),
    system_variables_map={
        "#5221–#5223": "G54 Work Coordinate Offset (X, Y, Z)",
        "#5399": "Result of M66 digital/analog input read",
        "#5400": "Current Tool Number in Spindle",
        "#5403": "Current Tool Z Length Offset",
        "#5410": "Current Tool Diameter",
        "#5420–#5422": "Current Relative Position (X, Y, Z)",
    },
    syntax_differences=(
        "G30 is standard for moving to the safe tool-change position (configured in PathPilot UI).",
        "G64 P0.05 (mm) / P0.002 (in) controls corner blending — without P, PathPilot may round corners aggressively.",
        "G04 P<seconds> is in SECONDS on PathPilot (NOT milliseconds like Fanuc!). G04 P1000 pauses for 1000 seconds!",
        "Tormach 1100MX has a 10,000 RPM BT30 spindle with rigid tapping capability — verify spindle range & ATC table.",
    ),
    postprocessor_notes=(
        "Use the official Autodesk Fusion 'Tormach PathPilot' postprocessor (NOT generic Fanuc).",
        "Verify G30 position, ATC tool pocket assignments, G64 P tolerance, and G04 dwell units (seconds!) before first run.",
    ),
    verification_warning=(
        "Tormach 1100MX PathPilot is LinuxCNC-based and NOT Fanuc-compatible. "
        "Verify every program against Tormach PathPilot documentation, your 1100MX ATC/tool table, "
        "G30 height, and G04 dwell units (seconds) before cutting metal."
    ),
)
