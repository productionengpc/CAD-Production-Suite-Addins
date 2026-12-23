"""Base data schema for CNC Controller Profiles.

Each controller profile is self-contained so new controllers can be registered
without modifying the parser, simulator, or UI.
"""

from __future__ import annotations

from dataclasses import dataclass, field
from typing import Dict, Tuple

from manual_gcode_studio.core.models import MachineType


@dataclass(frozen=True)
class ControllerProfile:
    id: str
    name: str
    vendor: str
    dialect_family: str
    role: str  # "Primary" | "Secondary"
    supported_machines: Tuple[MachineType, ...]
    program_number_format: str
    comment_syntax: str
    decimal_point_rule: str
    tool_change_behavior: str
    work_offsets: Tuple[str, ...]
    tool_offset_behavior: str
    supported_mill_gcodes: Tuple[str, ...]
    supported_lathe_gcodes: Tuple[str, ...]
    supported_mcodes: Tuple[str, ...]
    unsupported_or_incompatible: Tuple[str, ...]
    canned_cycles_notes: str
    macro_dialect: str
    macro_capabilities: Tuple[str, ...]
    macro_limitations: Tuple[str, ...]
    system_variables_map: Dict[str, str] = field(default_factory=dict)
    syntax_differences: Tuple[str, ...] = ()
    postprocessor_notes: Tuple[str, ...] = ()
    verification_warning: str = (
        "Educational profile only. Always verify against the exact machine manual, "
        "controller parameter configuration, approved postprocessor, and dry-run procedures."
    )

    def supports_machine(self, machine: MachineType) -> bool:
        return machine in self.supported_machines
