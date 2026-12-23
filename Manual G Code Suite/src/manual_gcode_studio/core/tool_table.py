"""Tool Table & Fixture/Chuck Keep-Out Zone Models (v1.1.0)."""

from __future__ import annotations

from dataclasses import dataclass, field
from typing import Dict, List, Optional


@dataclass
class ToolEntry:
    number: int
    name: str
    diameter: float = 10.0      # Mill cutter diameter (mm or in)
    length_offset: float = 0.0  # H length reference
    nose_radius: float = 0.8    # Lathe insert nose radius (mm or in)
    wear_radius: float = 0.0    # Fine wear adjustment (+/-)

    @property
    def effective_mill_radius(self) -> float:
        return max(0.0, self.diameter * 0.5 + self.wear_radius)

    @property
    def effective_lathe_nose_radius(self) -> float:
        return max(0.0, self.nose_radius + self.wear_radius)


@dataclass
class KeepOutZone:
    name: str
    kind: str  # "mill_clamp" | "lathe_chuck"
    # Mill clamp bounding box (in WCS): x_min..x_max, y_min..y_max, z <= z_max
    x_min: float = 0.0
    x_max: float = 0.0
    y_min: float = 0.0
    y_max: float = 0.0
    z_max: float = 0.0
    # Lathe chuck jaw boundary: any move with z <= z_max_chuck and x <= od_max_chuck
    z_max_chuck: float = -55.0
    od_max_chuck: float = 120.0

    def point_collides(self, x: float, y: float, z: float, is_lathe: bool) -> bool:
        if is_lathe and self.kind == "lathe_chuck":
            return z <= self.z_max_chuck and abs(x) <= self.od_max_chuck
        if not is_lathe and self.kind == "mill_clamp":
            return (
                self.x_min <= x <= self.x_max
                and self.y_min <= y <= self.y_max
                and z <= self.z_max
            )
        return False


def default_tool_table() -> Dict[int, ToolEntry]:
    return {
        1: ToolEntry(1, "10mm 3FL Carbide Endmill / CNMG Rough", diameter=10.0, nose_radius=0.8),
        2: ToolEntry(2, "8mm Carbide Drill / VNMG Finish", diameter=8.0, nose_radius=0.4),
        3: ToolEntry(3, "12mm 3FL Endmill / Center Drill", diameter=12.0, nose_radius=0.4),
        4: ToolEntry(4, "Thread Mill / 60° OD Thread Insert", diameter=10.0, nose_radius=0.2),
    }


def default_keep_out_zones() -> List[KeepOutZone]:
    return [
        KeepOutZone(
            name="Lathe Chuck Jaws (Z <= -55)",
            kind="lathe_chuck",
            z_max_chuck=-55.0,
            od_max_chuck=120.0,
        ),
    ]
