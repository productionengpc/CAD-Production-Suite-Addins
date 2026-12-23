"""Fanuc ISO G-Code Controller Profile (Primary)."""

from manual_gcode_studio.core.models import MachineType
from .base import ControllerProfile

FANUC_ISO_PROFILE = ControllerProfile(
    id="fanuc_iso",
    name="Fanuc ISO (0i-MF / 0i-TF / 31i)",
    vendor="FANUC",
    dialect_family="Fanuc ISO / Custom Macro B",
    role="Primary",
    supported_machines=(MachineType.MILL_3AXIS, MachineType.LATHE_2AXIS),
    program_number_format="Oxxxx (4-digit, or Oxxxxx on 31i) wrapped in % delimiters",
    comment_syntax="Parentheses only: (COMMENT TEXT) — nested parentheses are invalid",
    decimal_point_rule=(
        "CRITICAL: Fanuc interprets integer coordinates without a decimal point as least-input "
        "increments (e.g., X10 = 0.010 mm in G21 unless calculator-format parameter 3401#0 is enabled). "
        "Always include decimal points (X10.)."
    ),
    tool_change_behavior=(
        "Mill: Txx M06 executes ATC (many VMCs support pre-staging next tool Tyy on a later line). "
        "Lathe: 4-digit Txxoo (station xx + geometry/wear offset oo, e.g., T0101); M06 is typically NOT used."
    ),
    work_offsets=("G54", "G55", "G56", "G57", "G58", "G59", "G54.1 P1–P48 (optional)"),
    tool_offset_behavior=(
        "Mill: G43 Hxx activates tool length comp (match H to T); G49 cancels; G41/G42 Dxx for cutter radius comp. "
        "Lathe: Txxoo activates tool offset; Txx00 cancels; G41/G42 for tool nose radius comp (TNRC)."
    ),
    supported_mill_gcodes=(
        "G00", "G01", "G02", "G03", "G04", "G17", "G18", "G19", "G20", "G21", "G28",
        "G40", "G41", "G42", "G43", "G49", "G53", "G54", "G55", "G56", "G57", "G58", "G59",
        "G65", "G73", "G74", "G76", "G80", "G81", "G82", "G83", "G84", "G85", "G86", "G87", "G88", "G89",
        "G90", "G91", "G94", "G95", "G98", "G99",
    ),
    supported_lathe_gcodes=(
        "G00", "G01", "G02", "G03", "G04", "G18", "G20", "G21", "G28",
        "G40", "G41", "G42", "G50", "G54", "G55", "G56", "G57", "G58", "G59",
        "G70", "G71", "G72", "G73", "G74", "G75", "G76", "G96", "G97", "G98", "G99",
    ),
    supported_mcodes=(
        "M00", "M01", "M02", "M03", "M04", "M05", "M06 (Mill)", "M08", "M09",
        "M29 (Rigid Tap)", "M30", "M98", "M99",
    ),
    unsupported_or_incompatible=(
        "LinuxCNC / PathPilot O-word subroutines (O100 sub / endsub) are NOT supported.",
        "Named macro variables (#<var>) are NOT supported on standard Fanuc Custom Macro B.",
        "Haas-specific G13/G12 circular pocket cycles and M97 local subprograms are NOT native Fanuc.",
        "Semicolon ';' comments are not standard Fanuc tape comments (use parentheses).",
    ),
    canned_cycles_notes=(
        "Mill: G81–G89 with G98 (initial-Z retract) / G99 (R-plane retract), cancel with G80. "
        "Rigid tapping often requires M29 Sxxxx before G84 depending on machine builder. "
        "Lathe: Two-line G71/G72/G74/G75/G76 (Type I/II) + G70 finishing cycle."
    ),
    macro_dialect="Fanuc Custom Macro B",
    macro_capabilities=(
        "Local variables #1–#33 (passed via G65 Pxxxx A.. Z..)",
        "Common volatile variables #100–#199; non-volatile #500–#999",
        "Bracketed arithmetic expressions: #1 = [#2 * COS[#3]] + 10.",
        "Control flow: IF [cond] GOTO n, IF [cond] THEN ..., WHILE [cond] DO1 .. END1 (up to 3 nested DO levels)",
        "Functions: SIN, COS, TAN, ATAN, SQRT, ABS, ROUND, FIX, FUP, LN, EXP",
        "Operators: EQ, NE, GT, GE, LT, LE, AND, OR, XOR",
        "Macro alarms via #3000 = n (ALARM MESSAGE)",
    ),
    macro_limitations=(
        "WHILE/DO nesting limited to DO1, DO2, DO3.",
        "Custom Macro B is a paid controller option on some Fanuc 0i machines — verify machine option list.",
    ),
    system_variables_map={
        "#3000": "User Macro Alarm (halts execution with message)",
        "#4001": "Active Motion Modal Group 01 (G00/G01/G02/G03)",
        "#4003": "Active Distance Mode Group 03 (G90/G91)",
        "#4006": "Active Units Group 06 (G20/G21)",
        "#4014": "Active Work Coordinate System (G54–G59)",
        "#4109": "Active Feedrate (F)",
        "#4119": "Active Spindle Speed (S)",
        "#4120": "Active Tool Number (T)",
        "#5001–#5003": "Previous Block End Position (X, Y, Z)",
        "#5041–#5043": "Current Work Coordinate Position (X, Y, Z)",
    },
    syntax_differences=(
        "G28 home return requires incremental mode (Mill: G28 G91 Z0.; Lathe: G28 U0. W0.).",
        "Subprograms called with M98 Pxxxx Lnn; return with M99.",
        "G04 dwell P1000 = 1.0 second (milliseconds) or X1.0 (seconds).",
    ),
    postprocessor_notes=(
        "Fusion 'FANUC' generic post outputs G90 G94 G17 G49 G40 G80 safe header and G28 G91 Z0. retracts.",
        "Confirm whether your specific VMC uses M29 for rigid tapping and whether G54.1 extended WCS is enabled.",
    ),
)
