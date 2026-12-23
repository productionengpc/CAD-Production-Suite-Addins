"""Controller-Aware CNC Execution Engine, Modal State Machine & Safety Diagnostics (Phase 3 & 11)."""

from __future__ import annotations

import math
from dataclasses import dataclass, field
from enum import Enum
from typing import Dict, List, Optional, Tuple

from manual_gcode_studio.controllers.base import ControllerProfile
from manual_gcode_studio.controllers.registry import get_default_registry
from manual_gcode_studio.core.models import MachineType, UnitSystem
from manual_gcode_studio.core.tool_table import KeepOutZone, ToolEntry, default_keep_out_zones, default_tool_table
from manual_gcode_studio.macros.interpreter import MacroExecutionResult, execute_macros
from manual_gcode_studio.parser.gcode_parser import Diagnostic, ParsedBlock, parse_block


class MoveType(str, Enum):
    RAPID = "rapid"
    FEED = "feed"
    ARC_CW = "arc_cw"
    ARC_CCW = "arc_ccw"
    DRILL = "drill"
    THREAD = "thread"


@dataclass
class MoveSegment:
    line: int
    move_type: MoveType
    x0: float
    y0: float
    z0: float
    x1: float
    y1: float
    z1: float
    feed: float = 0.0
    rpm: float = 0.0
    tool: int = 0
    wcs: str = "G54"
    comp: str = "G40"
    points: List[Tuple[float, float, float]] = field(default_factory=list)
    compensated_points: List[Tuple[float, float, float]] = field(default_factory=list)
    note: str = ""

    def length(self) -> float:
        if len(self.points) >= 2:
            total = 0.0
            for i in range(len(self.points) - 1):
                dx = self.points[i + 1][0] - self.points[i][0]
                dy = self.points[i + 1][1] - self.points[i][1]
                dz = self.points[i + 1][2] - self.points[i][2]
                total += math.sqrt(dx * dx + dy * dy + dz * dz)
            return total
        return math.sqrt((self.x1 - self.x0) ** 2 + (self.y1 - self.y0) ** 2 + (self.z1 - self.z0) ** 2)


@dataclass
class ModalState:
    motion: str = "G00"
    plane: str = "G17"
    distance: str = "G90"
    units: str = "G21"
    feed_mode: str = "G94"
    spindle_mode: str = "G97"
    wcs: str = "G54"
    cutter_comp: str = "G40"
    tool_length_comp: bool = False
    h_offset: int = 0
    d_offset: int = 0
    canned_cycle: str = "G80"
    retract_mode: str = "G98"
    spindle_state: str = "M05"
    coolant: str = "M09"
    spindle_speed: float = 0.0
    max_rpm_clamp: Optional[float] = None
    feed_rate: float = 0.0
    tool: int = 0
    x: float = 0.0
    y: float = 0.0
    z: float = 50.0
    canned_z: float = 0.0
    canned_r: float = 2.0
    canned_q: float = 2.0
    canned_p: float = 0.0
    initial_z: float = 50.0


@dataclass
class ExecutionResult:
    machine: MachineType
    controller_id: str
    units: UnitSystem
    segments: List[MoveSegment] = field(default_factory=list)
    diagnostics: List[Diagnostic] = field(default_factory=list)
    line_states: Dict[int, ModalState] = field(default_factory=dict)
    macro_result: Optional[MacroExecutionResult] = None
    rapid_distance: float = 0.0
    cut_distance: float = 0.0
    est_rapid_time_sec: float = 0.0
    est_cut_time_sec: float = 0.0
    est_tool_change_time_sec: float = 0.0
    tool_changes: int = 0
    tools_used: List[int] = field(default_factory=list)
    used_codes: set = field(default_factory=set)
    bounds: Tuple[float, float, float, float, float, float] = (0.0, 0.0, 0.0, 0.0, 0.0, 0.0)
    program_ended: bool = False
    final_state: ModalState = field(default_factory=ModalState)

    @property
    def est_total_time_sec(self) -> float:
        return self.est_rapid_time_sec + self.est_cut_time_sec + self.est_tool_change_time_sec

    @property
    def error_count(self) -> int:
        return sum(1 for d in self.diagnostics if d.severity == "error")

    @property
    def warning_count(self) -> int:
        return sum(1 for d in self.diagnostics if d.severity == "warning")


def _clone(st: ModalState) -> ModalState:
    return ModalState(**st.__dict__)


def _interpolate_arc_2d(
    u0: float, v0: float, u1: float, v1: float, cu: float, cv: float, cw: bool
) -> List[Tuple[float, float]]:
    r0 = math.hypot(u0 - cu, v0 - cv)
    r1 = math.hypot(u1 - cu, v1 - cv)
    if r0 < 1e-6:
        return [(u0, v0), (u1, v1)]
    a0 = math.atan2(v0 - cv, u0 - cu)
    a1 = math.atan2(v1 - cv, u1 - cu)
    full_circle = math.hypot(u1 - u0, v1 - v0) < 1e-4

    if cw:
        sweep = a0 - a1
        if sweep <= 1e-6 or full_circle:
            sweep += 2.0 * math.pi
        if sweep > 2.0 * math.pi + 1e-6:
            sweep -= 2.0 * math.pi
        sign = -1.0
    else:
        sweep = a1 - a0
        if sweep <= 1e-6 or full_circle:
            sweep += 2.0 * math.pi
        if sweep > 2.0 * math.pi + 1e-6:
            sweep -= 2.0 * math.pi
        sign = 1.0

    steps = max(10, min(96, int(math.ceil(sweep * 18.0))))
    pts: List[Tuple[float, float]] = []
    for i in range(steps + 1):
        t = i / steps
        ang = a0 + sign * sweep * t
        r = r0 + (r1 - r0) * t
        pts.append((cu + r * math.cos(ang), cv + r * math.sin(ang)))
    pts[0] = (u0, v0)
    pts[-1] = (u1, v1)
    return pts


def _center_from_r(u0: float, v0: float, u1: float, v1: float, radius: float, cw: bool) -> Optional[Tuple[float, float]]:
    du, dv = u1 - u0, v1 - v0
    d = math.hypot(du, dv)
    if d < 1e-6 or d > 2.0 * abs(radius) + 1e-4:
        return None
    h = math.sqrt(max(0.0, radius * radius - (d * 0.5) ** 2))
    mu, mv = 0.5 * (u0 + u1), 0.5 * (v0 + v1)
    nu, nv = -dv / d, du / d
    side = (-1.0 if radius > 0 else 1.0) if cw else (1.0 if radius > 0 else -1.0)
    return (mu + side * h * nu, mv + side * h * nv)


def execute_program(
    code: str,
    machine: MachineType = MachineType.MILL_3AXIS,
    controller_id: str = "fanuc_iso",
    default_units: UnitSystem = UnitSystem.METRIC,
    initial_vars: Optional[Dict[str, float]] = None,
    tool_table: Optional[Dict[int, ToolEntry]] = None,
    keep_out_zones: Optional[List[KeepOutZone]] = None,
) -> ExecutionResult:
    """Expand macros, validate against controller profile, and simulate Mill or Lathe G-code."""
    profile: ControllerProfile = get_default_registry().get(controller_id)
    macro_res = execute_macros(code, profile, initial_vars=initial_vars)
    active_tools = tool_table if tool_table is not None else default_tool_table()
    active_zones = keep_out_zones if keep_out_zones is not None else default_keep_out_zones()
    collided_zone_lines: set = set()

    state = ModalState(
        plane="G17" if machine == MachineType.MILL_3AXIS else "G18",
        units=default_units.value,
        feed_mode="G94" if machine == MachineType.MILL_3AXIS else "G99",
        x=0.0 if machine == MachineType.MILL_3AXIS else (100.0 if default_units == UnitSystem.METRIC else 4.0),
        y=0.0,
        z=50.0 if default_units == UnitSystem.METRIC else 2.0,
    )

    result = ExecutionResult(
        machine=machine,
        controller_id=profile.id,
        units=default_units,
        macro_result=macro_res,
        diagnostics=list(macro_res.diagnostics),
    )

    if not profile.supports_machine(machine):
        result.diagnostics.append(
            Diagnostic(
                line=1,
                severity="warning",
                code="MACHINE_PROFILE_MISMATCH",
                message=f"{profile.name} does not natively support {machine.label}.",
                cause="Selected machine type is outside this controller profile's supported machines.",
                consequence="Controller-specific commands or cycles may be invalid on real hardware.",
                fix="Switch controller profile in Controller Settings or change Machine Mode.",
            )
        )

    blocks: List[ParsedBlock] = [parse_block(ln, text) for ln, text in macro_res.expanded_lines]
    n_index: Dict[int, int] = {}
    for idx, b in enumerate(blocks):
        if b.n_number is not None and b.n_number not in n_index:
            n_index[b.n_number] = idx

    supported_g = set(
        profile.supported_mill_gcodes if machine == MachineType.MILL_3AXIS else profile.supported_lathe_gcodes
    )
    has_g50_clamp = False
    has_safety_line = False
    warned_feed = False
    pending_g71_u: Optional[float] = None
    pending_g71_r: Optional[float] = None

    def diag(ln: int, sev: str, code_id: str, msg: str, cause: str, conseq: str, fix: str) -> None:
        result.diagnostics.append(Diagnostic(ln, sev, code_id, msg, cause, conseq, fix))

    def add_seg(
        ln: int,
        mtype: MoveType,
        x0: float, y0: float, z0: float,
        x1: float, y1: float, z1: float,
        pts: Optional[List[Tuple[float, float, float]]] = None,
        note: str = "",
    ) -> None:
        seg_pts = pts or [(x0, y0, z0), (x1, y1, z1)]
        comp_pts: List[Tuple[float, float, float]] = []
        if state.cutter_comp in ("G41", "G42") and mtype != MoveType.RAPID and len(seg_pts) >= 2:
            t_key = state.d_offset if (machine == MachineType.MILL_3AXIS and state.d_offset > 0) else (state.tool // 100 if state.tool >= 100 else state.tool)
            t_entry = active_tools.get(t_key) or active_tools.get(1)
            offset_r = (
                t_entry.effective_mill_radius if machine == MachineType.MILL_3AXIS else t_entry.effective_lathe_nose_radius
            ) if t_entry else (5.0 if machine == MachineType.MILL_3AXIS else 0.8)
            if offset_r > 1e-6:
                comp_pts = _offset_polyline(seg_pts, offset_r, left=(state.cutter_comp == "G41"), is_lathe=(machine == MachineType.LATHE_2AXIS))

        # Check Fixture / Chuck Jaw Keep-Out Collisions
        if active_zones:
            is_lathe = machine == MachineType.LATHE_2AXIS
            for zone in active_zones:
                if (ln, zone.name) in collided_zone_lines:
                    continue
                for px, py, pz in seg_pts:
                    if zone.point_collides(px, py, pz, is_lathe=is_lathe):
                        collided_zone_lines.add((ln, zone.name))
                        code_id = "CHUCK_COLLISION" if is_lathe else "FIXTURE_COLLISION"
                        diag(
                            ln,
                            "error",
                            code_id,
                            f"COLLISION RISK: Toolpath enters keep-out zone '{zone.name}' at X{px:.2f} Y{py:.2f} Z{pz:.2f}.",
                            "Programmed motion or retract intersects a configured fixture clamp or chuck jaw boundary.",
                            "Severe tool/workholding/chuck collision on real machine.",
                            "Raise retract height (G98), adjust Z depth/travel limit, or reposition workholding.",
                        )
                        break

        seg = MoveSegment(
            line=ln,
            move_type=mtype,
            x0=x0, y0=y0, z0=z0,
            x1=x1, y1=y1, z1=z1,
            feed=state.feed_rate,
            rpm=state.spindle_speed,
            tool=state.tool,
            wcs=state.wcs,
            comp=state.cutter_comp,
            points=seg_pts,
            compensated_points=comp_pts,
            note=note,
        )
        result.segments.append(seg)
        dist = seg.length()
        if mtype == MoveType.RAPID:
            result.rapid_distance += dist
            rapid_rate = 15000.0 if state.units == "G21" else 600.0
            result.est_rapid_time_sec += (dist / rapid_rate) * 60.0
        else:
            result.cut_distance += dist
            eff_f = state.feed_rate
            if ((machine == MachineType.LATHE_2AXIS and state.feed_mode == "G99") or (machine == MachineType.MILL_3AXIS and state.feed_mode == "G95")) and state.spindle_speed > 0:
                eff_f = state.feed_rate * state.spindle_speed
            if eff_f > 1e-6:
                result.est_cut_time_sec += (dist / eff_f) * 60.0

    for idx, b in enumerate(blocks):
        ln = b.line_no
        if not b.clean or b.is_program_header:
            if b.is_program_header:
                result.used_codes.add("O-PROG")
            result.line_states[ln] = _clone(state)
            continue

        if ln <= 14 and len(b.g_codes) >= 3:
            has_safety_line = True

        # Check unsupported G-codes on active controller
        for gc in b.g_codes:
            result.used_codes.add(gc)
            if supported_g and gc not in supported_g:
                diag(
                    ln,
                    "warning",
                    "UNSUPPORTED_GCODE",
                    f"{gc} is not listed as supported on {profile.name} ({machine.label}).",
                    f"Command {gc} differs or is absent in the {profile.dialect_family} dialect.",
                    "Machine controller may alarm or interpret the block unexpectedly.",
                    f"Verify {gc} in Controller Settings or replace with a {profile.vendor}-supported equivalent.",
                )

        # Fanuc missing decimal point warning on X/Y/Z
        if profile.id == "fanuc_iso":
            for axis in ("X", "Y", "Z"):
                if axis in b.raw_params and "." not in b.raw_params[axis] and abs(b.params[axis]) >= 1.0:
                    diag(
                        ln,
                        "info",
                        "FANUC_DECIMAL",
                        f"Fanuc decimal check: '{axis}{b.raw_params[axis]}' has no decimal point.",
                        "Fanuc reads integer coordinates as least-input increments (0.001 mm) unless calculator mode is set.",
                        "Tool may move 1000x shorter than intended.",
                        f"Write '{axis}{b.raw_params[axis]}.' with an explicit decimal point.",
                    )

        # Process T, S, F, H, D
        if "T" in b.params:
            t_num = int(round(b.params["T"]))
            if t_num != state.tool:
                state.tool = t_num
                if t_num not in result.tools_used:
                    result.tools_used.append(t_num)
                if machine == MachineType.LATHE_2AXIS:
                    result.tool_changes += 1
                    result.est_tool_change_time_sec += 3.5
            result.used_codes.add("T")
        if "S" in b.params:
            if "G50" in b.g_codes and machine == MachineType.LATHE_2AXIS:
                state.max_rpm_clamp = b.params["S"]
                has_g50_clamp = True
            else:
                state.spindle_speed = b.params["S"]
        if "F" in b.params:
            state.feed_rate = b.params["F"]
        if "H" in b.params:
            state.h_offset = int(round(b.params["H"]))
            if state.tool > 0 and state.h_offset != state.tool and machine == MachineType.MILL_3AXIS:
                diag(
                    ln,
                    "warning",
                    "H_T_MISMATCH",
                    f"Tool length offset H{state.h_offset:02d} does not match active tool T{state.tool:02d}.",
                    "Mismatched H and T registers apply the wrong tool length.",
                    "High risk of Z-axis crash into workpiece or fixture.",
                    f"Use G43 H{state.tool:02d} to match T{state.tool:02d}.",
                )
        if "D" in b.params:
            state.d_offset = int(round(b.params["D"]))

        # M-codes
        for mc in b.m_codes:
            result.used_codes.add(mc)
            if mc == "M06" and machine == MachineType.MILL_3AXIS:
                result.tool_changes += 1
                result.est_tool_change_time_sec += 6.0
            elif mc in ("M03", "M04", "M05"):
                state.spindle_state = mc
                if mc in ("M03", "M04") and state.spindle_speed <= 0:
                    diag(ln, "warning", "NO_RPM", f"{mc} commanded with S0.", "No S speed active.", "Spindle will not rotate.", "Add Sxxxx (e.g., S3000 M03).")
            elif mc in ("M08", "M09", "M07"):
                state.coolant = mc
            elif mc in ("M30", "M02"):
                result.program_ended = True
                if state.cutter_comp != "G40":
                    diag(ln, "error", "COMP_ACTIVE", f"{mc} reached with {state.cutter_comp} active.", "Cutter comp was not cancelled.", "Next run may start with offset shifted.", "Add G40 on a linear lead-out move before M30.")
                if state.canned_cycle != "G80":
                    diag(ln, "warning", "CYCLE_ACTIVE", f"{mc} reached without G80 cycle cancel.", "Canned cycle left active.", "Unexpected drill motion if coordinates follow.", "Add G80 after last hole.")

        # Modal G-codes
        is_home = False
        is_dwell = False
        is_g71 = is_g70 = is_g74 = is_g76 = is_g50 = False

        for gc in b.g_codes:
            if gc in ("G00", "G01", "G02", "G03"):
                state.motion = gc
                if state.canned_cycle != "G80":
                    state.canned_cycle = "G80"
            elif gc in ("G17", "G18", "G19"):
                state.plane = gc
            elif gc in ("G90", "G91"):
                state.distance = gc
            elif gc in ("G20", "G21"):
                state.units = gc
                result.units = UnitSystem(gc)
            elif gc in ("G94", "G95") and machine == MachineType.MILL_3AXIS:
                state.feed_mode = gc
            elif gc in ("G98", "G99") and machine == MachineType.LATHE_2AXIS:
                state.feed_mode = gc
            elif gc in ("G98", "G99") and machine == MachineType.MILL_3AXIS:
                state.retract_mode = gc
            elif gc in ("G96", "G97"):
                state.spindle_mode = gc
                if gc == "G96" and machine == MachineType.LATHE_2AXIS and not has_g50_clamp:
                    diag(
                        ln,
                        "warning",
                        "NO_G50",
                        "G96 Constant Surface Speed active without prior G50 Sxxxx max RPM clamp.",
                        "As X approaches 0, RPM climbs toward machine maximum.",
                        "Risk of chuck/workpiece overspeed ejection.",
                        "Add G50 S2500 (or machine-safe max RPM) before G96.",
                    )
            elif gc.startswith("G5") and gc in ("G54", "G55", "G56", "G57", "G58", "G59", "G59.1", "G59.2", "G59.3"):
                state.wcs = gc
            elif gc in ("G40", "G41", "G42"):
                state.cutter_comp = gc
            elif gc == "G43":
                state.tool_length_comp = True
                if "H" not in b.params:
                    diag(ln, "error", "NO_H_OFFSET", "G43 commanded without H offset.", "Missing H word.", "Z height uncompensated.", "Write G43 Hxx Z50.")
            elif gc == "G49":
                state.tool_length_comp = False
            elif gc == "G80":
                state.canned_cycle = "G80"
            elif gc in ("G73", "G81", "G82", "G83", "G84", "G85", "G86", "G89") and machine == MachineType.MILL_3AXIS:
                state.canned_cycle = gc
                state.initial_z = state.z
            elif gc in ("G28", "G30", "G53"):
                is_home = True
            elif gc == "G04":
                is_dwell = True
            elif gc == "G50":
                is_g50 = True
            elif gc == "G71":
                is_g71 = True
            elif gc == "G70":
                is_g70 = True
            elif gc == "G74" and machine == MachineType.LATHE_2AXIS:
                is_g74 = True
            elif gc == "G76" and machine == MachineType.LATHE_2AXIS:
                is_g76 = True

        if is_dwell:
            p_val = b.params.get("P", b.params.get("X", 0.0))
            if profile.id == "tormach_1100mx_pathpilot" and "P" in b.params and p_val > 30.0:
                diag(
                    ln,
                    "warning",
                    "PATHPILOT_G04_SECONDS",
                    f"G04 P{p_val:g} on PathPilot pauses for {p_val:g} SECONDS (not milliseconds!).",
                    "Fanuc uses milliseconds (P1000 = 1s), whereas PathPilot/LinuxCNC uses seconds.",
                    "Machine will stall for minutes during dwell.",
                    "Use G04 P0.5 or P1.0 on PathPilot.",
                )
            dwell_sec = p_val / 1000.0 if (profile.id != "tormach_1100mx_pathpilot" and "P" in b.params and p_val > 20.0) else p_val
            result.est_cut_time_sec += max(0.0, min(dwell_sec, 60.0))
            result.line_states[ln] = _clone(state)
            continue

        if is_g50 and machine == MachineType.LATHE_2AXIS:
            result.line_states[ln] = _clone(state)
            continue

        if is_home:
            hx = 0.0 if machine == MachineType.MILL_3AXIS else (120.0 if state.units == "G21" else 5.0)
            hy = 0.0
            hz = 80.0 if state.units == "G21" else 3.0
            nx = hx if ("X" in b.params or "U" in b.params) else state.x
            ny = hy if ("Y" in b.params or "V" in b.params) else state.y
            nz = hz if ("Z" in b.params or "W" in b.params or "G30" in b.g_codes) else state.z
            if (nx, ny, nz) != (state.x, state.y, state.z):
                add_seg(ln, MoveType.RAPID, state.x, state.y, state.z, nx, ny, nz, note="Home / Safe Retract")
                state.x, state.y, state.z = nx, ny, nz
            result.line_states[ln] = _clone(state)
            continue

        # Lathe G71 / G70 / G74 / G76
        if is_g71 and machine == MachineType.LATHE_2AXIS:
            if "P" not in b.params:
                pending_g71_u = abs(b.params.get("U", 2.0))
                pending_g71_r = abs(b.params.get("R", 1.0))
            else:
                doc = pending_g71_u if pending_g71_u else abs(b.params.get("D", 2.0))
                ret = pending_g71_r if pending_g71_r is not None else 1.0
                p_n, q_n = int(round(b.params["P"])), int(round(b.params.get("Q", b.params["P"])))
                if p_n in n_index and q_n in n_index:
                    _sim_g71(blocks, n_index[p_n], n_index[q_n], state, doc, ret, b.params.get("U", 0.5), b.params.get("W", 0.1), ln, add_seg)
                else:
                    diag(ln, "error", "G71_PQ", f"G71 profile N{p_n}..N{q_n} not found.", "Missing N-blocks.", "Cycle cannot expand.", f"Add N{p_n} and N{q_n} labels around the finished profile.")
            result.line_states[ln] = _clone(state)
            continue

        if is_g70 and machine == MachineType.LATHE_2AXIS:
            p_n, q_n = int(round(b.params.get("P", -1))), int(round(b.params.get("Q", -1)))
            if p_n in n_index and q_n in n_index:
                _sim_g70(blocks, n_index[p_n], n_index[q_n], state, ln, add_seg)
            else:
                diag(ln, "error", "G70_PQ", f"G70 profile N{p_n}..N{q_n} not found.", "Missing N-blocks.", "Finish pass skipped.", "Verify P and Q match the profile N-numbers.")
            result.line_states[ln] = _clone(state)
            continue

        if is_g74 and machine == MachineType.LATHE_2AXIS and "Z" in b.params:
            tz = b.params["Z"]
            q_raw = b.params.get("Q", 5.0)
            peck = q_raw / 1000.0 if q_raw > 100 else q_raw
            sz = state.z
            cz = sz
            while cz > tz + 1e-6:
                nz = max(tz, cz - max(0.5, peck))
                add_seg(ln, MoveType.DRILL, state.x, 0.0, cz, state.x, 0.0, nz, note="G74 Peck")
                add_seg(ln, MoveType.RAPID, state.x, 0.0, nz, state.x, 0.0, sz, note="G74 Retract")
                cz = nz
            result.line_states[ln] = _clone(state)
            continue

        if is_g76 and machine == MachineType.LATHE_2AXIS and "X" in b.params and "Z" in b.params:
            tx, tz = b.params["X"], b.params["Z"]
            sx, sz = state.x, state.z
            for p_i in range(1, 5):
                px = sx + (tx - sx) * (p_i / 4.0)
                add_seg(ln, MoveType.RAPID, sx, 0.0, sz, px, 0.0, sz, note="G76 Infeed")
                add_seg(ln, MoveType.THREAD, px, 0.0, sz, px, 0.0, tz, note="G76 Thread Pass")
                add_seg(ln, MoveType.RAPID, px, 0.0, tz, sx, 0.0, tz, note="G76 Pullout")
                add_seg(ln, MoveType.RAPID, sx, 0.0, tz, sx, 0.0, sz, note="G76 Return")
            result.line_states[ln] = _clone(state)
            continue

        if not any(k in b.params for k in ("X", "Y", "Z", "U", "V", "W")):
            result.line_states[ln] = _clone(state)
            continue

        # Mill canned cycles G73 / G81..G89
        if machine == MachineType.MILL_3AXIS and state.canned_cycle != "G80":
            if "Z" in b.params:
                state.canned_z = b.params["Z"] if state.distance == "G90" else state.z + b.params["Z"]
            if "R" in b.params:
                state.canned_r = b.params["R"] if state.distance == "G90" else state.z + b.params["R"]
            if "Q" in b.params:
                state.canned_q = abs(b.params["Q"])
            tx = (b.params["X"] if state.distance == "G90" else state.x + b.params["X"]) if "X" in b.params else state.x
            ty = (b.params["Y"] if state.distance == "G90" else state.y + b.params["Y"]) if "Y" in b.params else state.y
            ret_z = state.initial_z if state.retract_mode == "G98" else state.canned_r

            if abs(tx - state.x) > 1e-6 or abs(ty - state.y) > 1e-6:
                add_seg(ln, MoveType.RAPID, state.x, state.y, state.z, tx, ty, state.z, note="Hole Rapid")
            if abs(state.canned_r - state.z) > 1e-6:
                add_seg(ln, MoveType.RAPID, tx, ty, state.z, tx, ty, state.canned_r, note="To R-Plane")

            if state.canned_cycle in ("G83", "G73") and state.canned_q > 1e-4:
                cz = state.canned_r
                while cz > state.canned_z + 1e-6:
                    nz = max(state.canned_z, cz - state.canned_q)
                    add_seg(ln, MoveType.DRILL, tx, ty, cz, tx, ty, nz, note=f"{state.canned_cycle} Peck")
                    retract_pt = state.canned_r if state.canned_cycle == "G83" else min(state.canned_r, nz + 1.0)
                    add_seg(ln, MoveType.RAPID, tx, ty, nz, tx, ty, retract_pt, note="Chip Clear")
                    cz = nz
            else:
                add_seg(ln, MoveType.DRILL, tx, ty, state.canned_r, tx, ty, state.canned_z, note=f"{state.canned_cycle} Cycle")

            add_seg(ln, MoveType.RAPID, tx, ty, state.canned_z, tx, ty, ret_z, note=f"{state.retract_mode} Retract")
            state.x, state.y, state.z = tx, ty, ret_z
            result.line_states[ln] = _clone(state)
            continue

        # Standard Motion: G00, G01, G02, G03 (including helical Z on G02/G03)
        x0, y0, z0 = state.x, state.y, state.z
        if machine == MachineType.LATHE_2AXIS:
            x1 = (b.params["X"] if state.distance == "G90" else x0 + b.params["X"]) if "X" in b.params else (x0 + b.params["U"] if "U" in b.params else x0)
            y1 = 0.0
            z1 = (b.params["Z"] if state.distance == "G90" else z0 + b.params["Z"]) if "Z" in b.params else (z0 + b.params["W"] if "W" in b.params else z0)
        else:
            x1 = (b.params["X"] if state.distance == "G90" else x0 + b.params["X"]) if "X" in b.params else x0
            y1 = (b.params["Y"] if state.distance == "G90" else y0 + b.params["Y"]) if "Y" in b.params else y0
            z1 = (b.params["Z"] if state.distance == "G90" else z0 + b.params["Z"]) if "Z" in b.params else z0

        if state.motion == "G00":
            if machine == MachineType.MILL_3AXIS and z1 < -0.01 and z1 < z0:
                diag(
                    ln,
                    "error",
                    "RAPID_CRASH",
                    f"CRASH RISK: G00 rapid plunge below Z0 (to Z{z1:.3f}).",
                    "Rapid G00 commanded directly into workpiece stock.",
                    "Severe tool breakage, part scrap, or spindle damage.",
                    "Rapid to clearance Z (e.g. G00 Z2.) then plunge with G01 and feedrate F.",
                )
            add_seg(ln, MoveType.RAPID, x0, y0, z0, x1, y1, z1)
        elif state.motion == "G01":
            if state.feed_rate <= 0 and not warned_feed:
                diag(ln, "error", "NO_FEED", "G01 feed move with F0.", "No feedrate active.", "Controller will alarm or stall.", "Add Fxxx (e.g. F400. or F0.2).")
                warned_feed = True
            if state.spindle_state == "M05":
                diag(ln, "warning", "SPINDLE_OFF", "G01 cutting move while spindle is OFF.", "Missing M03/M04.", "Tool will snap on contact.", "Start spindle with Sxxxx M03 before cutting.")
            add_seg(ln, MoveType.FEED, x0, y0, z0, x1, y1, z1)
        elif state.motion in ("G02", "G03"):
            cw = state.motion == "G02"
            mtype = MoveType.ARC_CW if cw else MoveType.ARC_CCW
            pts = _compute_arc(machine, x0, y0, z0, x1, y1, z1, b.params, cw, ln, diag)
            add_seg(ln, mtype, x0, y0, z0, x1, y1, z1, pts=pts)

        state.x, state.y, state.z = x1, y1, z1
        result.line_states[ln] = _clone(state)

    if not has_safety_line and result.segments:
        diag(1, "info", "NO_SAFETY_LINE", "No multi-code safety startup line detected.", "Modal states from prior runs may remain active.", "Unexpected motion on cycle start.", "Add a safety block (e.g. G90 G94 G17 G49 G40 G80 G21).")
    if not result.program_ended and result.segments:
        diag(max(1, len(blocks)), "warning", "NO_M30", "Program missing M30 end-of-program.", "No M30/M02 found.", "Controller will not rewind cleanly.", "Add M30 at program end.")

    if result.segments:
        xs = [p[0] for s in result.segments for p in s.points]
        ys = [p[1] for s in result.segments for p in s.points]
        zs = [p[2] for s in result.segments for p in s.points]
        result.bounds = (min(xs), max(xs), min(ys), max(ys), min(zs), max(zs))

    result.final_state = state
    return result


def _compute_arc(
    machine: MachineType,
    x0: float, y0: float, z0: float,
    x1: float, y1: float, z1: float,
    params: Dict[str, float],
    cw: bool,
    ln: int,
    diag,
) -> List[Tuple[float, float, float]]:
    if machine == MachineType.LATHE_2AXIS:
        r0, r1 = x0 * 0.5, x1 * 0.5
        if "R" in params:
            c = _center_from_r(z0, r0, z1, r1, params["R"], cw)
            if c is None:
                diag(ln, "error", "BAD_ARC_R", f"Lathe arc R{params['R']} too small for endpoints.", "Chord > 2R.", "Controller arc alarm.", "Increase R or check X/Z endpoints.")
                return [(x0, 0.0, z0), (x1, 0.0, z1)]
            cz, cr = c
        else:
            cr = r0 + params.get("I", 0.0)
            cz = z0 + params.get("K", 0.0)
        pts2 = _interpolate_arc_2d(z0, r0, z1, r1, cz, cr, cw)
        return [(vr * 2.0, 0.0, uz) for uz, vr in pts2]

    if "R" in params:
        c = _center_from_r(x0, y0, x1, y1, params["R"], cw)
        if c is None:
            diag(ln, "error", "BAD_ARC_R", f"Arc R{params['R']} too small for endpoints.", "Chord > 2R.", "Controller arc alarm.", "Increase R or verify XY endpoints.")
            return [(x0, y0, z0), (x1, y1, z1)]
        cx, cy = c
    else:
        cx = x0 + params.get("I", 0.0)
        cy = y0 + params.get("J", 0.0)
    pts2 = _interpolate_arc_2d(x0, y0, x1, y1, cx, cy, cw)
    n = max(1, len(pts2) - 1)
    return [(px, py, z0 + (z1 - z0) * (i / n)) for i, (px, py) in enumerate(pts2)]


def _extract_profile(blocks: List[ParsedBlock], i0: int, i1: int) -> List[Tuple[str, float, float, Dict[str, float]]]:
    pts: List[Tuple[str, float, float, Dict[str, float]]] = []
    cur_m, cx, cz = "G01", None, None
    for b in blocks[i0 : i1 + 1]:
        for g in b.g_codes:
            if g in ("G00", "G01", "G02", "G03"):
                cur_m = g
        if "X" in b.params:
            cx = b.params["X"]
        if "Z" in b.params:
            cz = b.params["Z"]
        if cx is not None:
            pts.append((cur_m, cx, cz if cz is not None else 0.0, b.params))
    return pts


def _sim_g71(blocks, i0, i1, state, doc, ret, u_allow, w_allow, ln, add_seg) -> None:
    prof = _extract_profile(blocks, i0, i1)
    if len(prof) < 2:
        return
    sx, sz = state.x, state.z
    min_x = min(p[1] for p in prof) + u_allow
    step_d = max(0.5, doc * 2.0)

    def z_lim(xc: float) -> float:
        zl = sz
        for i in range(len(prof) - 1):
            _, xa, za, _ = prof[i]
            _, xb, zb, _ = prof[i + 1]
            xa_a, xb_a, za_a, zb_a = xa + u_allow, xb + u_allow, za + w_allow, zb + w_allow
            if xa_a <= xc and xb_a <= xc:
                zl = min(zl, za_a, zb_a)
            elif xa_a <= xc < xb_a:
                t = (xc - xa_a) / max(1e-6, xb_a - xa_a)
                zl = min(zl, za_a + t * (zb_a - za_a))
                break
            elif xa_a > xc:
                break
        return zl

    cur_x = sx - step_d
    for _ in range(45):
        cut_x = max(min_x, cur_x)
        ze = z_lim(cut_x)
        if ze < sz - 1e-4:
            add_seg(ln, MoveType.RAPID, state.x, 0.0, state.z, cut_x, 0.0, sz, note="G71 Infeed")
            add_seg(ln, MoveType.FEED, cut_x, 0.0, sz, cut_x, 0.0, ze, note="G71 Rough Cut")
            rx, rz = cut_x + ret * 2.0, ze + ret
            add_seg(ln, MoveType.RAPID, cut_x, 0.0, ze, rx, 0.0, rz, note="G71 Retract")
            add_seg(ln, MoveType.RAPID, rx, 0.0, rz, rx, 0.0, sz, note="G71 Return")
            state.x, state.z = rx, sz
        if cut_x <= min_x + 1e-4:
            break
        cur_x -= step_d
    add_seg(ln, MoveType.RAPID, state.x, 0.0, state.z, sx, 0.0, sz, note="G71 End")
    state.x, state.z = sx, sz


def _sim_g70(blocks, i0, i1, state, ln, add_seg) -> None:
    prof = _extract_profile(blocks, i0, i1)
    if not prof:
        return
    sx, sz = state.x, state.z
    for idx, (m, tx, tz, params) in enumerate(prof):
        if idx == 0:
            add_seg(ln, MoveType.RAPID, state.x, 0.0, state.z, tx, 0.0, state.z, note="G70 Start")
            add_seg(ln, MoveType.FEED, tx, 0.0, state.z, tx, 0.0, tz, note="G70 Finish")
        elif m in ("G02", "G03"):
            cw = m == "G02"
            pts = _compute_arc(MachineType.LATHE_2AXIS, state.x, 0.0, state.z, tx, 0.0, tz, params, cw, ln, lambda *a: None)
            add_seg(ln, MoveType.ARC_CW if cw else MoveType.ARC_CCW, state.x, 0.0, state.z, tx, 0.0, tz, pts=pts, note="G70 Finish Arc")
        else:
            add_seg(ln, MoveType.FEED, state.x, 0.0, state.z, tx, 0.0, tz, note="G70 Finish")
        state.x, state.z = tx, tz
    add_seg(ln, MoveType.RAPID, state.x, 0.0, state.z, sx, 0.0, sz, note="G70 Return")
    state.x, state.z = sx, sz


def _offset_polyline(
    pts: List[Tuple[float, float, float]],
    radius: float,
    left: bool,
    is_lathe: bool,
) -> List[Tuple[float, float, float]]:
    """Compute perpendicular offset polyline for G41 (left) / G42 (right) cutter/TNRC preview."""
    if len(pts) < 2:
        return []
    sign = 1.0 if left else -1.0
    out: List[Tuple[float, float, float]] = []
    n = len(pts)
    for i in range(n):
        p_prev = pts[max(0, i - 1)]
        p_next = pts[min(n - 1, i + 1)]
        if is_lathe:
            # Plane XZ where X is diameter (radius = X/2), Z is axial
            du = p_next[2] - p_prev[2]
            dv = (p_next[0] - p_prev[0]) * 0.5
            mag = math.hypot(du, dv)
            if mag < 1e-6:
                out.append(pts[i])
            else:
                nu, nv = -dv / mag * sign, du / mag * sign
                out.append((pts[i][0] + nv * radius * 2.0, 0.0, pts[i][2] + nu * radius))
        else:
            # Plane XY
            dx = p_next[0] - p_prev[0]
            dy = p_next[1] - p_prev[1]
            mag = math.hypot(dx, dy)
            if mag < 1e-6:
                out.append(pts[i])
            else:
                nx, ny = -dy / mag * sign, dx / mag * sign
                out.append((pts[i][0] + nx * radius, pts[i][1] + ny * radius, pts[i][2]))
    return out

