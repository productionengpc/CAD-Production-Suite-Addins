"""Fusion CAM to Manual G-Code Bridge, 3-Way Comparison & NC File Decoder (Section 6)."""

from __future__ import annotations

from pathlib import Path
from typing import Callable

from PySide6.QtWidgets import (
    QComboBox,
    QFileDialog,
    QHBoxLayout,
    QLabel,
    QPlainTextEdit,
    QPushButton,
    QSplitter,
    QTableWidget,
    QTableWidgetItem,
    QTabWidget,
    QVBoxLayout,
    QWidget,
)
from PySide6.QtCore import Qt

from manual_gcode_studio.core.models import MachineType
from manual_gcode_studio.curriculum.fusion_bridge import FUSION_CASES, annotate_fusion_nc


class FusionToManualView(QWidget):
    def __init__(
        self,
        on_load_in_simulator: Callable[[str, MachineType], None],
        parent: QWidget | None = None,
    ) -> None:
        super().__init__(parent)
        self._on_load = on_load_in_simulator
        self._build_ui()
        self._load_case(0)

    def _build_ui(self) -> None:
        outer = QVBoxLayout(self)
        outer.setContentsMargins(12, 10, 12, 10)
        outer.setSpacing(8)

        hdr = QHBoxLayout()
        title = QLabel("Fusion CAM → Manual G-Code & Macro Translator")
        title.setObjectName("PageTitle")
        hdr.addWidget(title)
        hdr.addStretch()

        btn_import = QPushButton("Import Fusion .NC File & Decode")
        btn_import.setObjectName("PrimaryButton")
        btn_import.clicked.connect(self._import_fusion_nc)
        hdr.addWidget(btn_import)
        outer.addLayout(hdr)

        tabs = QTabWidget()

        # Tab 1: 3-Way Operation Comparison
        cmp_tab = QWidget()
        cl = QVBoxLayout(cmp_tab)
        bar = QHBoxLayout()
        bar.addWidget(QLabel("Fusion CAM Operation:"))
        self.case_combo = QComboBox()
        for c in FUSION_CASES:
            self.case_combo.addItem(c.operation)
        self.case_combo.currentIndexChanged.connect(self._load_case)
        bar.addWidget(self.case_combo)
        bar.addStretch()

        btn_sim_fusion = QPushButton("Simulate Fusion NC")
        btn_sim_manual = QPushButton("Simulate Manual")
        btn_sim_macro = QPushButton("Simulate Macro")
        btn_sim_fusion.clicked.connect(lambda: self._on_load(self.txt_fusion.toPlainText(), MachineType.MILL_3AXIS))
        btn_sim_manual.clicked.connect(lambda: self._on_load(self.txt_manual.toPlainText(), MachineType.MILL_3AXIS))
        btn_sim_macro.clicked.connect(lambda: self._on_load(self.txt_macro.toPlainText(), MachineType.MILL_3AXIS))
        for b in (btn_sim_fusion, btn_sim_manual, btn_sim_macro):
            bar.addWidget(b)
        cl.addLayout(bar)

        self.case_meta = QLabel("")
        self.case_meta.setObjectName("MutedLabel")
        self.case_meta.setWordWrap(True)
        cl.addWidget(self.case_meta)

        split3 = QSplitter(Qt.Orientation.Horizontal)
        self.txt_fusion = self._make_code_pane(split3, "FUSION CAM POST OUTPUT")
        self.txt_manual = self._make_code_pane(split3, "HAND-WRITTEN MANUAL G-CODE")
        self.txt_macro = self._make_code_pane(split3, "PARAMETRIC MACRO B VERSION")
        cl.addWidget(split3, 1)

        tabs.addTab(cmp_tab, "Fusion vs Manual vs Macro Comparison")

        # Tab 2: Line-by-Line Fusion NC Decoder
        dec_tab = QWidget()
        dl = QVBoxLayout(dec_tab)
        self.decode_table = QTableWidget(0, 3)
        self.decode_table.setHorizontalHeaderLabels(["Line", "Fusion NC Block", "Plain-English Engineering Explanation"])
        self.decode_table.verticalHeader().setVisible(False)
        self.decode_table.setColumnWidth(0, 60)
        self.decode_table.setColumnWidth(1, 280)
        self.decode_table.horizontalHeader().setStretchLastSection(True)
        dl.addWidget(self.decode_table)
        tabs.addTab(dec_tab, "Fusion NC Line-by-Line Decoder")
        self.tabs = tabs

        outer.addWidget(tabs, 1)

    def _make_code_pane(self, parent_splitter: QSplitter, label: str) -> QPlainTextEdit:
        box = QWidget()
        v = QVBoxLayout(box)
        v.setContentsMargins(2, 2, 2, 2)
        lbl = QLabel(label)
        lbl.setObjectName("SectionHeading")
        v.addWidget(lbl)
        ed = QPlainTextEdit()
        ed.setReadOnly(True)
        ed.setStyleSheet("font-family: Consolas; font-size: 9pt;")
        v.addWidget(ed)
        parent_splitter.addWidget(box)
        return ed

    def _load_case(self, idx: int) -> None:
        if idx < 0 or idx >= len(FUSION_CASES):
            return
        c = FUSION_CASES[idx]
        self.case_meta.setText(
            f"Tool: {c.tool_data}  |  Params: {c.cutting_params}\n"
            f"CAM vs Manual: {c.cam_differences}  |  Shop Modification: {c.how_to_modify}"
        )
        self.txt_fusion.setPlainText(c.fusion_output)
        self.txt_manual.setPlainText(c.manual_code)
        self.txt_macro.setPlainText(c.macro_code)
        self._populate_decoder(c.fusion_output)

    def _populate_decoder(self, code: str) -> None:
        rows = annotate_fusion_nc(code)
        self.decode_table.setRowCount(len(rows))
        for r, (ln, blk, exp) in enumerate(rows):
            self.decode_table.setItem(r, 0, QTableWidgetItem(str(ln)))
            self.decode_table.setItem(r, 1, QTableWidgetItem(blk))
            self.decode_table.setItem(r, 2, QTableWidgetItem(exp))

    def _import_fusion_nc(self) -> None:
        path, _ = QFileDialog.getOpenFileName(
            self, "Import Autodesk Fusion NC File", "", "NC Programs (*.nc *.tap *.txt *.ngc);;All Files (*.*)"
        )
        if not path:
            return
        code = Path(path).read_text(encoding="utf-8", errors="replace")
        self.txt_fusion.setPlainText(code)
        self._populate_decoder(code)
        self.tabs.setCurrentIndex(1)
