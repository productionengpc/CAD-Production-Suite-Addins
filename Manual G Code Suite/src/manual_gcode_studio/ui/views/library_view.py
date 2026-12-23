"""EV Motorcycle Production Program Library View (Section 8)."""

from __future__ import annotations

from typing import Callable

from PySide6.QtCore import Qt
from PySide6.QtWidgets import (
    QHBoxLayout,
    QLabel,
    QListWidget,
    QPlainTextEdit,
    QPushButton,
    QSplitter,
    QVBoxLayout,
    QWidget,
)

from manual_gcode_studio.core.models import MachineType
from manual_gcode_studio.curriculum.program_library import PRODUCTION_LIBRARY, ProductionProgram
from manual_gcode_studio.execution.engine import execute_program


class ProgramLibraryView(QWidget):
    def __init__(
        self,
        on_load_in_simulator: Callable[[str, MachineType], None],
        parent: QWidget | None = None,
    ) -> None:
        super().__init__(parent)
        self._on_load = on_load_in_simulator
        self._active: ProductionProgram = PRODUCTION_LIBRARY[0]
        self._build_ui()
        self._select(0)

    def _build_ui(self) -> None:
        outer = QVBoxLayout(self)
        outer.setContentsMargins(12, 10, 12, 10)

        split = QSplitter(Qt.Orientation.Horizontal)

        left = QWidget()
        ll = QVBoxLayout(left)
        ll.setContentsMargins(0, 0, 0, 0)
        hdr = QLabel("EV PRODUCTION PROGRAM LIBRARY")
        hdr.setObjectName("SectionHeading")
        ll.addWidget(hdr)

        self.prog_list = QListWidget()
        for p in PRODUCTION_LIBRARY:
            tag = "Mill" if p.machine == MachineType.MILL_3AXIS else "Lathe"
            self.prog_list.addItem(f"[{tag}] {p.title}")
        self.prog_list.currentRowChanged.connect(self._select)
        ll.addWidget(self.prog_list)
        split.addWidget(left)

        right = QWidget()
        rl = QVBoxLayout(right)
        rl.setContentsMargins(8, 0, 0, 0)

        top = QHBoxLayout()
        self.title_lbl = QLabel("")
        self.title_lbl.setObjectName("PageTitle")
        top.addWidget(self.title_lbl)
        top.addStretch()
        btn_load = QPushButton("Open in Editor & 2D/3D Simulator →")
        btn_load.setObjectName("PrimaryButton")
        btn_load.clicked.connect(lambda: self._on_load(self._active.code, self._active.machine))
        top.addWidget(btn_load)
        rl.addLayout(top)

        self.meta_lbl = QLabel("")
        self.meta_lbl.setWordWrap(True)
        self.meta_lbl.setStyleSheet(
            "background-color: #1A2330; border: 1px solid #283546; border-radius: 4px; padding: 10px;"
        )
        rl.addWidget(self.meta_lbl)

        self.code_view = QPlainTextEdit()
        self.code_view.setReadOnly(True)
        self.code_view.setStyleSheet("font-family: Consolas; font-size: 10pt;")
        rl.addWidget(self.code_view, 1)

        split.addWidget(right)
        split.setSizes([300, 880])
        outer.addWidget(split)

    def _select(self, row: int) -> None:
        if row < 0 or row >= len(PRODUCTION_LIBRARY):
            return
        p = PRODUCTION_LIBRARY[row]
        self._active = p
        self.title_lbl.setText(p.title)
        sim = execute_program(p.code, machine=p.machine)
        self.meta_lbl.setText(
            f"Machine: {p.machine.label}  |  Material: {p.material}  |  Stock: {p.stock}\n"
            f"WCS: {p.wcs}  |  Tools: {p.tools}\n"
            f"Sequence: {p.sequence}\n"
            f"Estimated Cycle Time (Simulated, NOT Measured): {sim.est_total_time_sec:.1f} s  "
            f"(Cut: {sim.cut_distance:.1f} mm, Rapid: {sim.rapid_distance:.1f} mm, Tool Changes: {sim.tool_changes})\n"
            f"⚠ Educational template — verify all offsets, speeds, feeds, and postprocessor on your machine."
        )
        self.code_view.setPlainText(p.code)
