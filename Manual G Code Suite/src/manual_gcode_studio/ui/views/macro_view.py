"""Standalone Macro Programming IDE, Debugger & 14-Project Parametric Workshop (Section 9)."""

from __future__ import annotations

import re
from typing import Callable, Dict

from PySide6.QtCore import Qt
from PySide6.QtWidgets import (
    QDoubleSpinBox,
    QFormLayout,
    QFrame,
    QHBoxLayout,
    QLabel,
    QListWidget,
    QPushButton,
    QSpinBox,
    QSplitter,
    QTableWidget,
    QTableWidgetItem,
    QTabWidget,
    QPlainTextEdit,
    QVBoxLayout,
    QWidget,
)

from manual_gcode_studio.core.models import AppSettings, MachineType, UnitSystem
from manual_gcode_studio.execution.engine import execute_program
from manual_gcode_studio.macros.projects import MACRO_PROJECTS, MacroProject
from manual_gcode_studio.sim2d.backplot_widget import ToolpathBackplotWidget
from manual_gcode_studio.ui.widgets.gcode_editor import GCodeCodeEdit


class MacroProgrammingView(QWidget):
    """Macro B / Haas / PathPilot IDE with Variable Watch, Execution Trace, and Parametric Workshop."""

    def __init__(
        self,
        get_settings: Callable[[], AppSettings],
        on_send_to_editor: Callable[[str], None],
        parent: QWidget | None = None,
    ) -> None:
        super().__init__(parent)
        self._get_settings = get_settings
        self._on_send_to_editor = on_send_to_editor
        self._active_project: MacroProject = MACRO_PROJECTS[0]
        self._param_spins: Dict[str, QDoubleSpinBox] = {}
        self._trace_entries = []
        self._debug_idx: int = -1
        self._build_ui()
        self._load_project(0)

    def _build_ui(self) -> None:
        outer = QVBoxLayout(self)
        outer.setContentsMargins(10, 8, 10, 8)
        outer.setSpacing(6)

        # Header & actions
        hdr = QHBoxLayout()
        title = QLabel("Macro Programming Studio & Parametric Workshop")
        title.setObjectName("PageTitle")
        hdr.addWidget(title)
        hdr.addStretch()

        btn_run = QPushButton("▶ Run Macro")
        btn_run.setObjectName("PrimaryButton")
        btn_run.clicked.connect(self.run_macro)

        hdr.addWidget(QLabel("Breakpoint Line:"))
        self.bp_spin = QSpinBox()
        self.bp_spin.setRange(0, 500)
        self.bp_spin.setSpecialValueText("Off")
        self.bp_spin.setValue(0)
        hdr.addWidget(self.bp_spin)

        btn_dbg_reset = QPushButton("⏮ Reset")
        btn_dbg_step = QPushButton("Step ▶")
        btn_dbg_cont = QPushButton("▶ To Breakpoint")
        btn_dbg_reset.clicked.connect(self.debug_reset)
        btn_dbg_step.clicked.connect(self.debug_step)
        btn_dbg_cont.clicked.connect(self.debug_continue_to_breakpoint)

        btn_send = QPushButton("Send Expanded → Editor")
        btn_send.clicked.connect(self._send_expanded)

        for b in (btn_run, btn_dbg_reset, btn_dbg_step, btn_dbg_cont, btn_send):
            hdr.addWidget(b)
        outer.addLayout(hdr)

        main_split = QSplitter(Qt.Orientation.Horizontal)

        # Left: 14 Projects list + Parametric Inputs
        left_panel = QWidget()
        ll = QVBoxLayout(left_panel)
        ll.setContentsMargins(0, 0, 0, 0)
        ll.setSpacing(6)

        p_hdr = QLabel("14 PARAMETRIC MACRO PROJECTS")
        p_hdr.setObjectName("SectionHeading")
        ll.addWidget(p_hdr)

        self.proj_list = QListWidget()
        for proj in MACRO_PROJECTS:
            self.proj_list.addItem(f"{proj.number:02d}. {proj.title}")
        self.proj_list.currentRowChanged.connect(self._load_project)
        ll.addWidget(self.proj_list, 2)

        # Live Parametric Inputs Card
        self.param_card = QFrame()
        self.param_card.setObjectName("Card")
        self.param_layout = QFormLayout(self.param_card)
        self.param_layout.setContentsMargins(10, 8, 10, 8)
        ll.addWidget(QLabel("LIVE PARAMETRIC INPUTS"))
        ll.addWidget(self.param_card, 1)

        main_split.addWidget(left_panel)

        # Center: Macro Editor + Project Info
        center_panel = QWidget()
        cl = QVBoxLayout(center_panel)
        cl.setContentsMargins(0, 0, 0, 0)
        cl.setSpacing(6)

        self.proj_info = QLabel("")
        self.proj_info.setObjectName("MutedLabel")
        self.proj_info.setWordWrap(True)
        cl.addWidget(self.proj_info)

        self.editor = GCodeCodeEdit(font_size=10)
        cl.addWidget(self.editor, 1)
        main_split.addWidget(center_panel)

        # Right: 2D Backplot + Debugger Tabs (Watch, Trace, Expanded G-Code)
        right_split = QSplitter(Qt.Orientation.Vertical)
        self.backplot = ToolpathBackplotWidget(on_line_focus=self.editor.set_active_execution_line)
        right_split.addWidget(self.backplot)

        dbg_tabs = QTabWidget()
        self.watch_table = QTableWidget(0, 2)
        self.watch_table.setHorizontalHeaderLabels(["Variable", "Live Value"])
        self.watch_table.verticalHeader().setVisible(False)
        self.watch_table.horizontalHeader().setStretchLastSection(True)

        self.trace_table = QTableWidget(0, 4)
        self.trace_table.setHorizontalHeaderLabels(["Step", "Line", "Event", "Evaluated / Action"])
        self.trace_table.verticalHeader().setVisible(False)
        self.trace_table.setColumnWidth(0, 50)
        self.trace_table.setColumnWidth(1, 50)
        self.trace_table.setColumnWidth(2, 70)
        self.trace_table.horizontalHeader().setStretchLastSection(True)

        self.expanded_view = QPlainTextEdit()
        self.expanded_view.setReadOnly(True)
        self.expanded_view.setStyleSheet("font-family: Consolas; font-size: 9pt;")

        dbg_tabs.addTab(self.watch_table, "Variable Watch")
        dbg_tabs.addTab(self.trace_table, "Execution Trace")
        dbg_tabs.addTab(self.expanded_view, "Expanded G-Code")
        right_split.addWidget(dbg_tabs)
        right_split.setSizes([340, 240])

        main_split.addWidget(right_split)
        main_split.setSizes([250, 430, 520])
        outer.addWidget(main_split, 1)

    def _load_project(self, row: int) -> None:
        if row < 0 or row >= len(MACRO_PROJECTS):
            return
        proj = MACRO_PROJECTS[row]
        self._active_project = proj
        self.proj_info.setText(f"Use: {proj.manufacturing_use}  |  Logic: {proj.explanation}")

        # Rebuild parametric spinboxes
        while self.param_layout.rowCount():
            self.param_layout.removeRow(0)
        self._param_spins.clear()

        for var, default_val in proj.defaults.items():
            spin = QDoubleSpinBox()
            spin.setRange(-500.0, 5000.0)
            spin.setDecimals(2)
            spin.setValue(default_val)
            spin.valueChanged.connect(self._apply_param_overrides)
            self._param_spins[var] = spin
            self.param_layout.addRow(f"{var} ({proj.param_labels.get(var, '')}):", spin)

        self.editor.setPlainText(proj.code)
        self.run_macro()

    def _apply_param_overrides(self) -> None:
        code = self.editor.toPlainText()
        for var, spin in self._param_spins.items():
            pat = re.compile(rf"^({re.escape(var)}\s*=\s*)[+-]?(?:\d+\.?\d*|\.\d+)", re.MULTILINE)
            code = pat.sub(rf"\g<1>{spin.value():.2f}", code, count=1)
        self.editor.blockSignals(True)
        self.editor.setPlainText(code)
        self.editor.blockSignals(False)
        self.run_macro()

    def run_macro(self) -> None:
        s = self._get_settings()
        res = execute_program(
            self.editor.toPlainText(),
            machine=MachineType.MILL_3AXIS,
            controller_id=s.controller_id,
            default_units=UnitSystem(s.unit_system),
        )
        self.backplot.set_execution_result(res)
        err_lines = [d.line for d in res.diagnostics if d.severity == "error"]
        self.editor.set_error_lines(err_lines)

        if res.macro_result:
            self._trace_entries = list(res.macro_result.trace)
            self._debug_idx = len(self._trace_entries) - 1 if self._trace_entries else -1
            self._render_watch(res.macro_result.final_variables)

            # Populate Trace Table (cap visual rows at 200 for speed)
            trace = self._trace_entries[:200]
            self.trace_table.setRowCount(len(trace))
            for r, t in enumerate(trace):
                self.trace_table.setItem(r, 0, QTableWidgetItem(str(t.step)))
                self.trace_table.setItem(r, 1, QTableWidgetItem(str(t.line_no)))
                self.trace_table.setItem(r, 2, QTableWidgetItem(t.event))
                self.trace_table.setItem(r, 3, QTableWidgetItem(t.expanded))

            self.expanded_view.setPlainText("\n".join(txt for _, txt in res.macro_result.expanded_lines))

    def _render_watch(self, variables: Dict[str, float]) -> None:
        items = sorted(variables.items())
        self.watch_table.setRowCount(len(items))
        for r, (k, v) in enumerate(items):
            self.watch_table.setItem(r, 0, QTableWidgetItem(k))
            self.watch_table.setItem(r, 1, QTableWidgetItem(f"{v:.4f}"))

    def debug_reset(self) -> None:
        self._debug_idx = -1
        self.editor.set_active_execution_line(None)
        self._render_watch({})

    def debug_step(self) -> None:
        if not self._trace_entries:
            self.run_macro()
            self._debug_idx = -1
        if self._debug_idx + 1 < len(self._trace_entries):
            self._debug_idx += 1
            entry = self._trace_entries[self._debug_idx]
            self.editor.set_active_execution_line(entry.line_no)
            self._render_watch(entry.variables_snapshot)
            if self._debug_idx < self.trace_table.rowCount():
                self.trace_table.selectRow(self._debug_idx)

    def debug_continue_to_breakpoint(self) -> None:
        if not self._trace_entries:
            self.run_macro()
            self._debug_idx = -1
        bp_line = self.bp_spin.value()
        start = self._debug_idx + 1
        for idx in range(start, len(self._trace_entries)):
            entry = self._trace_entries[idx]
            if bp_line > 0 and entry.line_no == bp_line:
                self._debug_idx = idx
                self.editor.set_active_execution_line(entry.line_no)
                self._render_watch(entry.variables_snapshot)
                if idx < self.trace_table.rowCount():
                    self.trace_table.selectRow(idx)
                return
        # If no breakpoint hit, run to end
        if self._trace_entries:
            self._debug_idx = len(self._trace_entries) - 1
            last = self._trace_entries[-1]
            self.editor.set_active_execution_line(last.line_no)
            self._render_watch(last.variables_snapshot)

    def _send_expanded(self) -> None:
        expanded = self.expanded_view.toPlainText().strip()
        if expanded:
            self._on_send_to_editor(expanded)
