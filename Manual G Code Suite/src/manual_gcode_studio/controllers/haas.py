"""Haas NGC (Next Generation Control) Profile (Secondary)."""

from manual_gcode_studio.core.models import MachineType
from .base import ControllerProfile

HAAS_NGC_PROFILE = ControllerProfile(
    id="haas_ngc",
    name="Haas NGC (VF Mill / ST Lathe)",
    vendor="Haas Automation",
    dialect_family="Haas Fanuc-Compatible ISO + Haas Extensions",
    role="Secondary",
    supported_machines=(MachineType.MILL_3AXIS, MachineType.LATHE_2AXIS),
    program_number_format="Oxxxxx (5-digit on NGC) wrapped in % delimiters",
    comment_syntax="Parentheses: (COMMENT TEXT)",
    decimal_point_rule=(
        "Haas defaults to standard Fanuc decimal behavior (no decimal = micron/0.0001 in), "
        "though Haas Setting 162 can alter this. Always write explicit decimal points."
    ),
    tool_change_behavior=(
        "Mill: Txx M06 executes tool change (side-mount ATC pre-staging optional). "
        "Lathe: Txxoo selects turret station and offset."
    ),
    work_offsets=("G54", "G55", "G56", "G57", "G58", "G59", "G154 P1–P99"),
    tool_offset_behavior=(
        "Mill: G43 Hxx (Setting 15 H & T Code Agreement alarms if H != T — recommended ON). "
        "Lathe: Txxoo with Setting 33 Fanuc/Yasnacs coordinate mode."
    ),
    supported_mill_gcodes=(
        "G00", "G01", "G02", "G03", "G04", "G12", "G13", "G17", "G18", "G19", "G20", "G21", "G28",
        "G40", "G41", "G42", "G43", "G49", "G53", "G54", "G55", "G56", "G57", "G58", "G59", "G154",
        "G65", "G73", "G74", "G76", "G80", "G81", "G82", "G83", "G84", "G85", "G86", "G89",
        "G90", "G91", "G94", "G95", "G98", "G99", "G187",
    ),
    supported_lathe_gcodes=(
        "G00", "G01", "G02", "G03", "G04", "G18", "G20", "G21", "G28",
        "G40", "G41", "G42", "G50", "G53", "G54", "G55", "G56", "G57", "G58", "G59",
        "G70", "G71", "G72", "G74", "G75", "G76", "G96", "G97", "G98", "G99",
    ),
    supported_mcodes=(
        "M00", "M01", "M02", "M03", "M04", "M05", "M06 (Mill)", "M08", "M09",
        "M30", "M88 (TSC optional)", "M97 (Local Subprogram)", "M98", "M99",
    ),
    unsupported_or_incompatible=(
        "PathPilot / LinuxCNC O-word subroutines (O100 sub) and #<named> variables are NOT supported.",
        "Fanuc G54.1 extended WCS syntax differs — Haas uses G154 P1–P99.",
        "Fanuc M29 rigid tap prelude is NOT required on Haas (Haas G84 is natively rigid when option enabled).",
    ),
    canned_cycles_notes=(
        "Mill: Supports standard G81–G89 plus Haas-specific G12/G13 circular pocket milling. "
        "G84 rigid tapping does not require M29 (uses J-multiplier for retract speed). "
        "Lathe: Single-line G71/G72 (Setting 72/73) differs from Fanuc two-line G71!"
    ),
    macro_dialect="Haas Macro (Fanuc Custom Macro B Compatible + Extended #10000+)",
    macro_capabilities=(
        "Local #1–#33, Common #100–#199, Persistent #500–#999, plus NGC #10000+ variables",
        "Supports G65 Pxxxx macro calls, M97 Pnnnn local subprograms, and M98 external subprograms",
        "Bracketed expressions, IF/THEN/GOTO, WHILE/DO1..DO3/END, SIN/COS/TAN/SQRT/ABS",
        "G187 P1/P2/P3 smoothness/accuracy control",
    ),
    macro_limitations=(
        "Macros require the Haas Macros option to be enabled on the control.",
        "Some system variable numbers differ from Fanuc (e.g., NGC extended tool/work offset ranges).",
    ),
    system_variables_map={
        "#3000": "User Macro Alarm",
        "#3026": "Current Tool in Spindle",
        "#4001": "Active Motion Mode (G00–G03)",
        "#4003": "Active Positioning Mode (G90/G91)",
        "#4109": "Active Feedrate (F)",
        "#4119": "Active Spindle Speed (S)",
        "#5041–#5043": "Current Work Coordinate Position (X, Y, Z)",
    },
    syntax_differences=(
        "M97 Pnnnn calls a local N-block inside the SAME file (Fanuc uses M98 external programs).",
        "G53 G00 Z0. is preferred over G28 G91 Z0. for safe Z home on Haas VMCs.",
        "Haas lathe G71 uses a single-line format with D (depth of cut) rather than Fanuc's two-line G71 U/R.",
    ),
    postprocessor_notes=(
        "Fusion 'Haas (pre-NGC)' and 'Haas Next Generation Control' posts use G187 smoothing and G53 Z0. retracts.",
        "Verify Haas Setting 15 (H & T Agreement) and Lathe G71 single-line vs Fanuc-compatible mode.",
    ),
)
