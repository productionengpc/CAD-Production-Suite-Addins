"""Core application domain models for Manual G-Code Studio."""

from __future__ import annotations

from dataclasses import asdict, dataclass
from enum import Enum
from typing import Any, Dict


class MachineType(str, Enum):
    MILL_3AXIS = "mill_3axis"
    LATHE_2AXIS = "lathe_2axis"

    @property
    def label(self) -> str:
        return "3-Axis Milling (VMC)" if self == MachineType.MILL_3AXIS else "2-Axis Turning (Lathe)"


class UnitSystem(str, Enum):
    METRIC = "G21"
    IMPERIAL = "G20"

    @property
    def label(self) -> str:
        return "Metric (G21 - mm)" if self == UnitSystem.METRIC else "Imperial (G20 - in)"

    @property
    def length_unit(self) -> str:
        return "mm" if self == UnitSystem.METRIC else "in"

    @property
    def feed_per_min_unit(self) -> str:
        return "mm/min" if self == UnitSystem.METRIC else "in/min"

    @property
    def feed_per_rev_unit(self) -> str:
        return "mm/rev" if self == UnitSystem.METRIC else "in/rev"

    @property
    def surface_speed_unit(self) -> str:
        return "m/min" if self == UnitSystem.METRIC else "SFM"


@dataclass(frozen=True)
class NavSection:
    key: str
    title: str
    group: str
    phase: int
    summary: str


NAV_SECTIONS: tuple[NavSection, ...] = (
    NavSection("dashboard", "Dashboard", "Workspace", 1, "System status, active machine/controller profile, 13-phase roadmap, and pre-machine safety notice."),
    NavSection("learning_center", "Learning Center", "Training", 5, "6-level structured curriculum with annotated examples, exercises, and assessments."),
    NavSection("milling", "Milling", "Operations", 11, "3-axis milling cycles, contouring, pocketing, drilling, tapping, boring, and helical interpolation."),
    NavSection("turning", "Turning", "Operations", 11, "2-axis lathe operations: facing, OD/ID/taper turning, grooving, parting, threading, and TNRC."),
    NavSection("editor", "G-code Editor", "Development", 2, "Industrial G-code IDE with syntax highlighting, line numbers, find/replace, validation, and .NC/.TAP/.TXT I/O."),
    NavSection("simulator", "CNC Simulator", "Verification", 4, "Live 2D toolpath backplot (Phase 4) and interpreted 3D stock removal (Phase 12)."),
    NavSection("macros", "Macro Programming", "Development", 9, "Fanuc Custom Macro B & Haas macro IDE, variable watch, stepping debugger, and 14 parametric projects."),
    NavSection("fusion_to_manual", "Fusion to Manual", "Training", 6, "Import Fusion NC files, compare Fusion vs hand-written vs macro code, and decode CAM post headers."),
    NavSection("drawing_challenges", "Drawing Challenges", "Practice", 7, "Dimensioned part drawings graded on actual simulated geometry, datums, and machining goals."),
    NavSection("program_library", "Program Library", "Reference", 8, "Annotated EV-manufacturing milling and turning production programs (aluminum & steel)."),
    NavSection("optimization", "Production Optimization", "Production", 10, "Cycle-time breakdown, rapid/cut distance analysis, Program A vs B comparison, and optimization hints."),
    NavSection("calculators", "Calculators", "Tools", 10, "RPM, cutting speed, chip load, feed/rev, tapping, drilling, DOC/WOC, threads, and manual cycle time."),
    NavSection("reference", "G-code Reference", "Reference", 5, "Controller-specific G/M/macro command reference, system variables, offsets, and compensation rules."),
    NavSection("controller_settings", "Controller Settings", "System", 1, "Select and inspect Fanuc ISO, Haas NGC, and Tormach 1100MX PathPilot profiles, units, and app preferences."),
)


@dataclass
class AppSettings:
    controller_id: str = "fanuc_iso"
    machine_type: str = MachineType.MILL_3AXIS.value
    unit_system: str = UnitSystem.METRIC.value
    ui_font_size: int = 10
    editor_font_size: int = 11
    show_safety_banner: bool = True
    window_width: int = 1380
    window_height: int = 860

    def to_dict(self) -> Dict[str, Any]:
        return asdict(self)

    @classmethod
    def from_dict(cls, data: Dict[str, Any]) -> "AppSettings":
        valid_fields = {f.name for f in cls.__dataclass_fields__.values()}
        filtered = {k: v for k, v in data.items() if k in valid_fields}
        return cls(**filtered)
