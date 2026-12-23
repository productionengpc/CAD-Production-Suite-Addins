"""Dedicated 3-Axis Milling & 2-Axis Turning Operations Template Workbench Views (Section 1 & 11)."""

from __future__ import annotations

from typing import Callable, List, Tuple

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
from PySide6.QtCore import Qt

from manual_gcode_studio.core.models import MachineType

MILL_OPS: List[Tuple[str, str, str]] = [
    ("2D Facing (Zig-Zag)", "Face a 100×60 mm billet to Z0 with Ø50 mm face mill.", "%\nO1101 (MILL FACING)\nG90 G94 G17 G49 G40 G80 G21\nT01 M06\nG54 G00 X-30. Y15.\nS2200 M03\nG43 H01 Z50. M08\nG00 Z3.\nG01 Z0. F300.\nG01 X130. F900.\nG01 Y45.\nG01 X-30.\nG00 Z50. M09\nM05\nM30\n%"),
    ("2D Contour w/ G41 Comp", "Climb-mill 80×50 mm perimeter with G41 D01 wear offset.", "%\nO1102 (MILL G41 CONTOUR)\nG90 G94 G17 G49 G40 G80 G21\nT01 M06\nG54 G00 X-15. Y-15.\nS4000 M03\nG43 H01 Z50. M08\nG00 Z3.\nG01 Z-4. F200.\nG41 D01 G01 X0. Y0. F600.\nG01 Y50.\nG01 X80.\nG01 Y0.\nG01 X-5.\nG40 G01 X-15. Y-15.\nG00 Z50. M09\nM05\nM30\n%"),
    ("Helical Bore Interpolation", "Helically interpolate Ø40 mm bore to Z-10 mm using G03 Z ramp.", "%\nO1103 (HELICAL BORE)\nG90 G94 G17 G49 G40 G80 G21\nT01 M06 (10MM ENDMILL)\nG54 G00 X40. Y40.\nS4500 M03\nG43 H01 Z50. M08\nG00 Z2.\nG01 Z0. F250.\nG01 X55. F500.\nG03 X55. Y40. Z-5. I-15. J0. F650.\nG03 X55. Y40. Z-10. I-15. J0.\nG03 X55. Y40. I-15. J0.\nG01 X40. Y40.\nG00 Z50. M09\nM05\nM30\n%"),
    ("Peck Drill & Rigid Tap (G83 + G84)", "Two-tool hole making: Ø6.8 mm G83 peck drill + M8×1.25 G84 tap.", "%\nO1104 (DRILL + RIGID TAP M8X1.25)\nG90 G94 G17 G49 G40 G80 G21\nT02 M06 (6.8MM DRILL)\nG54 G00 X20. Y20.\nS2800 M03\nG43 H02 Z50. M08\nG98 G83 Z-18. R2. Q4. F260.\nX60. Y20.\nG80\nG00 Z50. M09\nM05\nT03 M06 (M8X1.25 TAP)\nG54 G00 X20. Y20.\nS800 M03\nG43 H03 Z50. M08\nG98 G84 Z-14. R3. F1000.\nX60. Y20.\nG80\nG00 Z50. M09\nM05\nM30\n%"),
]

LATHE_OPS: List[Tuple[str, str, str]] = [
    ("Facing & OD Taper Turning", "Face Z0 and turn Ø25 to Ø40 mm taper with G50/G96 CSS.", "%\nO2101 (LATHE FACE + TAPER)\nG18 G40 G99 G21\nT0101\nG50 S2400\nG96 S180 M03\nG00 X44. Z0. M08\nG01 X-1.6 F0.20\nG00 X25. Z2.\nG01 Z0. F0.18\nG01 X40. Z-30.\nG01 X44.\nG00 X70. Z50. M09\nM05\nG28 U0. W0.\nM30\n%"),
    ("G71 OD Rough + G70 Finish", "Multi-pass OD roughing and finishing with chamfer & R3 fillet.", "%\nO2102 (LATHE G71 + G70)\nG18 G40 G99 G21\nT0101\nG50 S2500\nG96 S180 M03\nG00 X52. Z2. M08\nG71 U2.0 R0.5\nG71 P100 Q200 U0.5 W0.1 F0.25\nN100 G00 X20.\nG01 Z0. F0.10\nG01 X24. Z-2.\nG01 Z-18.\nG02 X30. Z-21. R3.\nG01 X40.\nG01 Z-42.\nN200 G01 X52.\nG70 P100 Q200 F0.10\nG00 X80. Z50. M09\nM05\nG28 U0. W0.\nM30\n%"),
    ("Center Peck Drill (G74) & Threading (G76)", "Constant-RPM (G97) centerline drilling + M24×1.5 OD threading.", "%\nO2103 (LATHE G74 DRILL + G76 THREAD)\nG18 G40 G99 G21\nT0303 (12MM DRILL)\nG97 S1200 M03\nG00 X0. Z3. M08\nG74 R1.\nG74 Z-28. Q5000 F0.14\nG00 Z50. M09\nT0404 (60 DEG THREAD)\nG97 S800 M03\nG00 X28. Z4. M08\nG76 X22.05 Z-18. F1.5\nG00 X65. Z50. M09\nM05\nG28 U0. W0.\nM30\n%"),
]


class OperationsWorkbenchView(QWidget):
    def __init__(
        self,
        machine: MachineType,
        on_load_in_simulator: Callable[[str, MachineType], None],
        parent: QWidget | None = None,
    ) -> None:
        super().__init__(parent)
        self._machine = machine
        self._on_load = on_load_in_simulator
        self._ops = MILL_OPS if machine == MachineType.MILL_3AXIS else LATHE_OPS
        self._active_idx = 0
        self._build_ui()
        self._select(0)

    def _build_ui(self) -> None:
        outer = QVBoxLayout(self)
        outer.setContentsMargins(12, 10, 12, 10)
        split = QSplitter(Qt.Orientation.Horizontal)

        left = QWidget()
        ll = QVBoxLayout(left)
        ll.setContentsMargins(0, 0, 0, 0)
        hdr = QLabel("3-AXIS MILLING OPERATIONS" if self._machine == MachineType.MILL_3AXIS else "2-AXIS TURNING OPERATIONS")
        hdr.setObjectName("SectionHeading")
        ll.addWidget(hdr)

        self.op_list = QListWidget()
        for name, _, _ in self._ops:
            self.op_list.addItem(name)
        self.op_list.currentRowChanged.connect(self._select)
        ll.addWidget(self.op_list)
        split.addWidget(left)

        right = QWidget()
        rl = QVBoxLayout(right)
        rl.setContentsMargins(8, 0, 0, 0)
        top = QHBoxLayout()
        self.title_lbl = QLabel("")
        self.title_lbl.setObjectName("PageTitle")
        top.addWidget(self.title_lbl)
        top.addStretch()
        btn_send = QPushButton("Load in Editor & 2D/3D Simulator →")
        btn_send.setObjectName("PrimaryButton")
        btn_send.clicked.connect(lambda: self._on_load(self.code_ed.toPlainText(), self._machine))
        top.addWidget(btn_send)
        rl.addLayout(top)

        self.desc_lbl = QLabel("")
        self.desc_lbl.setObjectName("MutedLabel")
        rl.addWidget(self.desc_lbl)

        self.code_ed = QPlainTextEdit()
        self.code_ed.setStyleSheet("font-family: Consolas; font-size: 10pt;")
        rl.addWidget(self.code_ed, 1)
        split.addWidget(right)
        split.setSizes([280, 880])
        outer.addWidget(split)

    def _select(self, row: int) -> None:
        if row < 0 or row >= len(self._ops):
            return
        self._active_idx = row
        name, desc, code = self._ops[row]
        self.title_lbl.setText(name)
        self.desc_lbl.setText(desc)
        self.code_ed.setPlainText(code)
