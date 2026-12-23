"""Production Cycle-Time & Toolpath Optimization Analyzer (Section 10)."""

from __future__ import annotations

from dataclasses import dataclass, field
from typing import List

from manual_gcode_studio.core.models import MachineType, UnitSystem
from manual_gcode_studio.execution.engine import ExecutionResult, MoveType, execute_program


@dataclass
class OptimizationReport:
    est_total_sec: float
    est_cut_sec: float
    est_rapid_sec: float
    est_tc_sec: float
    cut_distance: float
    rapid_distance: float
    rapid_ratio_pct: float
    tool_changes: int
    high_retracts: int
    suggestions: List[str] = field(default_factory=list)


def analyze_program(
    code: str,
    machine: MachineType = MachineType.MILL_3AXIS,
    controller_id: str = "fanuc_iso",
    units: UnitSystem = UnitSystem.METRIC,
) -> OptimizationReport:
    res: ExecutionResult = execute_program(code, machine=machine, controller_id=controller_id, default_units=units)
    total_dist = max(1e-6, res.cut_distance + res.rapid_distance)
    rapid_pct = (res.rapid_distance / total_dist) * 100.0
    high_z_thresh = 25.0 if units == UnitSystem.METRIC else 1.0
    high_retracts = sum(
        1 for s in res.segments if s.move_type == MoveType.RAPID and s.z1 >= high_z_thresh and s.z0 < high_z_thresh
    )

    suggestions: List[str] = []
    if "G98" in res.used_codes and high_retracts >= 3:
        suggestions.append(
            f"Detected {high_retracts} high-Z retracts with G98 active. If no clamps lie between holes, "
            "switching to G99 (R-plane retract) reduces non-cutting air time."
        )
    if rapid_pct > 45.0:
        suggestions.append(
            f"Rapid travel accounts for {rapid_pct:.1f}% of total toolpath distance. "
            "Reorder features by nearest-neighbor and tighten clearance planes (e.g. Z2–Z3 mm)."
        )
    if res.tool_changes > len(set(res.tools_used)) and res.tool_changes > 1:
        suggestions.append(
            f"Program performs {res.tool_changes} tool changes for {len(set(res.tools_used))} unique tool(s). "
            "Group operations by tool to eliminate redundant ATC swaps."
        )
    if res.error_count > 0:
        suggestions.append(f"Fix {res.error_count} safety/syntax error(s) before optimizing cycle time.")
    if not suggestions:
        suggestions.append("Toolpath efficiency looks clean: low rapid waste and minimal redundant tool changes.")

    return OptimizationReport(
        est_total_sec=res.est_total_time_sec,
        est_cut_sec=res.est_cut_time_sec,
        est_rapid_sec=res.est_rapid_time_sec,
        est_tc_sec=res.est_tool_change_time_sec,
        cut_distance=res.cut_distance,
        rapid_distance=res.rapid_distance,
        rapid_ratio_pct=rapid_pct,
        tool_changes=res.tool_changes,
        high_retracts=high_retracts,
        suggestions=suggestions,
    )
