"""Interpreted 3D Stock-Removal Simulation Engine & Qt Widget (Phase 12).

Driven strictly from interpreted ExecutionResult G-code segments (never canned animations):
- Milling: 2.5D/3D numpy heightfield stock removal across rectangular stock with tool diameter.
- Turning: 3D revolved cylindrical stock removal profile across OD/ID/facing/grooving/parting.
"""

from __future__ import annotations

import math
from dataclasses import dataclass
from typing import Optional

import numpy as np
from matplotlib.backends.backend_qtagg import FigureCanvasQTAgg
from matplotlib.figure import Figure
from PySide6.QtWidgets import (
    QDoubleSpinBox,
    QHBoxLayout,
    QLabel,
    QPushButton,
    QVBoxLayout,
    QWidget,
)

from manual_gcode_studio.core.models import MachineType
from manual_gcode_studio.execution.engine import ExecutionResult, MoveType


@dataclass
class StockRemovalSummary:
    initial_volume: float
    remaining_volume: float
    removed_pct: float
    min_z_cut: float


def compute_mill_stock_heightfield(
    result: ExecutionResult,
    stock_x: float = 100.0,
    stock_y: float = 80.0,
    stock_z: float = 20.0,
    tool_dia: float = 10.0,
    grid_n: int = 64,
) -> tuple[np.ndarray, np.ndarray, np.ndarray, StockRemovalSummary]:
    """Compute a rectangular stock heightfield carved by all interpreted cutting moves."""
    xs = np.linspace(0.0, stock_x, grid_n)
    ys = np.linspace(0.0, stock_y, grid_n)
    xx, yy = np.meshgrid(xs, ys)
    zz = np.zeros_like(xx)  # Top surface at Z = 0, bottom at Z = -stock_z

    radius = max(0.5, tool_dia * 0.5)
    r2 = radius * radius
    min_z = 0.0

    for seg in result.segments:
        if seg.move_type == MoveType.RAPID:
            continue
        pts = seg.points if len(seg.points) >= 2 else [(seg.x0, seg.y0, seg.z0), (seg.x1, seg.y1, seg.z1)]
        for i in range(len(pts) - 1):
            x0, y0, z0 = pts[i]
            x1, y1, z1 = pts[i + 1]
            dist = math.hypot(x1 - x0, y1 - y0)
            steps = max(1, int(math.ceil(dist / max(0.5, radius * 0.45))))
            for s in range(steps + 1):
                t = s / steps
                cx = x0 + (x1 - x0) * t
                cy = y0 + (y1 - y0) * t
                cz = z0 + (z1 - z0) * t
                if cz < 0.0:
                    min_z = min(min_z, cz)
                    mask = ((xx - cx) ** 2 + (yy - cy) ** 2) <= r2
                    zz[mask] = np.minimum(zz[mask], max(-stock_z, cz))

    dx = stock_x / max(1, grid_n - 1)
    dy = stock_y / max(1, grid_n - 1)
    init_vol = stock_x * stock_y * stock_z
    rem_heights = np.clip(zz + stock_z, 0.0, stock_z)
    rem_vol = float(np.sum(rem_heights) * dx * dy)
    removed_pct = max(0.0, min(100.0, (1.0 - rem_vol / max(1e-6, init_vol)) * 100.0))
    return xx, yy, zz, StockRemovalSummary(init_vol, rem_vol, removed_pct, min_z)


def compute_lathe_stock_profile(
    result: ExecutionResult,
    stock_od: float = 52.0,
    stock_len: float = 60.0,
    z_bins: int = 80,
) -> tuple[np.ndarray, np.ndarray, StockRemovalSummary]:
    """Compute cylindrical OD radius vs Z profile carved by interpreted lathe cutting moves."""
    z_grid = np.linspace(-stock_len, 0.0, z_bins)
    r_init = stock_od * 0.5
    radii = np.full_like(z_grid, r_init)
    min_r = r_init

    for seg in result.segments:
        if seg.move_type == MoveType.RAPID:
            continue
        pts = seg.points if len(seg.points) >= 2 else [(seg.x0, 0.0, seg.z0), (seg.x1, 0.0, seg.z1)]
        for i in range(len(pts) - 1):
            x0, _, z0 = pts[i]
            x1, _, z1 = pts[i + 1]
            r0, r1 = max(0.0, x0 * 0.5), max(0.0, x1 * 0.5)
            steps = max(2, int(math.ceil(abs(z1 - z0) / 0.6)))
            for s in range(steps + 1):
                t = s / steps
                cz = z0 + (z1 - z0) * t
                cr = r0 + (r1 - r0) * t
                if -stock_len <= cz <= 0.5:
                    idx = int(round(((cz + stock_len) / stock_len) * (z_bins - 1)))
                    idx = max(0, min(z_bins - 1, idx))
                    if cr < radii[idx]:
                        radii[idx] = cr
                        min_r = min(min_r, cr)

    dz = stock_len / max(1, z_bins - 1)
    init_vol = math.pi * (r_init ** 2) * stock_len
    rem_vol = float(np.sum(math.pi * (radii ** 2) * dz))
    removed_pct = max(0.0, min(100.0, (1.0 - rem_vol / max(1e-6, init_vol)) * 100.0))
    return z_grid, radii, StockRemovalSummary(init_vol, rem_vol, removed_pct, min_r * 2.0)


class StockRemoval3DWidget(QWidget):
    """Interactive 3D Milling & Turning Stock Removal Viewer driven from interpreted G-code."""

    def __init__(self, parent: QWidget | None = None) -> None:
        super().__init__(parent)
        self._result: Optional[ExecutionResult] = None
        self._build_ui()

    def _build_ui(self) -> None:
        layout = QVBoxLayout(self)
        layout.setContentsMargins(0, 0, 0, 0)
        layout.setSpacing(6)

        bar = QHBoxLayout()
        hdr = QLabel("3D STOCK REMOVAL (INTERPRETED)")
        hdr.setObjectName("SectionHeading")
        bar.addWidget(hdr)
        bar.addStretch()

        bar.addWidget(QLabel("Stock X/OD:"))
        self.spin_x = QDoubleSpinBox()
        self.spin_x.setRange(5.0, 500.0)
        self.spin_x.setValue(100.0)
        bar.addWidget(self.spin_x)

        bar.addWidget(QLabel("Y / Len:"))
        self.spin_y = QDoubleSpinBox()
        self.spin_y.setRange(5.0, 500.0)
        self.spin_y.setValue(60.0)
        bar.addWidget(self.spin_y)

        bar.addWidget(QLabel("Tool Ø:"))
        self.spin_tool = QDoubleSpinBox()
        self.spin_tool.setRange(1.0, 100.0)
        self.spin_tool.setValue(10.0)
        bar.addWidget(self.spin_tool)

        btn_rebuild = QPushButton("Rebuild 3D Stock")
        btn_rebuild.setObjectName("PrimaryButton")
        btn_rebuild.clicked.connect(self.rebuild)
        bar.addWidget(btn_rebuild)
        layout.addLayout(bar)

        self.fig = Figure(figsize=(5, 4), facecolor="#090D12")
        self.canvas = FigureCanvasQTAgg(self.fig)
        layout.addWidget(self.canvas, 1)

        self.info_lbl = QLabel(
            "Scope & Limitations: 2.5D heightfield (mill) and revolved OD profile (lathe) driven by interpreted G-code. "
            "Does not model undercuts, chuck jaws, vise clamps, or toolholder collisions."
        )
        self.info_lbl.setObjectName("MutedLabel")
        self.info_lbl.setWordWrap(True)
        layout.addWidget(self.info_lbl)

    def set_execution_result(self, result: ExecutionResult) -> None:
        self._result = result
        if result.machine == MachineType.LATHE_2AXIS:
            self.spin_x.setValue(54.0)
            self.spin_y.setValue(55.0)
        self.rebuild()

    def rebuild(self) -> None:
        self.fig.clear()
        ax = self.fig.add_subplot(111, projection="3d")
        ax.set_facecolor("#090D12")
        ax.tick_params(colors="#94A3B8", labelsize=8)

        if not self._result or not self._result.segments:
            ax.set_title("No G-code segments to simulate", color="#94A3B8")
            self.canvas.draw()
            return

        if self._result.machine == MachineType.MILL_3AXIS:
            xx, yy, zz, summary = compute_mill_stock_heightfield(
                self._result,
                stock_x=self.spin_x.value(),
                stock_y=self.spin_y.value(),
                stock_z=20.0,
                tool_dia=self.spin_tool.value(),
            )
            ax.plot_surface(xx, yy, zz, cmap="viridis", edgecolor="none", alpha=0.92)
            ax.set_xlabel("X", color="#E6EDF3")
            ax.set_ylabel("Y", color="#E6EDF3")
            ax.set_zlabel("Z", color="#E6EDF3")
            ax.set_title(
                f"3-Axis Mill Stock | Removed: {summary.removed_pct:.1f}% | Min Z: {summary.min_z_cut:.2f}",
                color="#22D3EE",
                fontsize=9,
            )
        else:
            z_grid, radii, summary = compute_lathe_stock_profile(
                self._result,
                stock_od=self.spin_x.value(),
                stock_len=self.spin_y.value(),
            )
            theta = np.linspace(0, 2 * np.pi, 36)
            zz, tt = np.meshgrid(z_grid, theta)
            rr = np.tile(radii, (len(theta), 1))
            yy = rr * np.cos(tt)
            xx = rr * np.sin(tt)
            ax.plot_surface(zz, xx, yy, cmap="plasma", edgecolor="none", alpha=0.92)
            ax.set_xlabel("Z (Axial)", color="#E6EDF3")
            ax.set_ylabel("X", color="#E6EDF3")
            ax.set_zlabel("Y", color="#E6EDF3")
            ax.set_title(
                f"2-Axis Lathe Stock | Removed: {summary.removed_pct:.1f}% | Min Ø: {summary.min_z_cut:.2f}",
                color="#22D3EE",
                fontsize=9,
            )

        self.canvas.draw()
