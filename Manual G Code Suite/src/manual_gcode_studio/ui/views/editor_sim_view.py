"""Unified Industrial G-Code Editor & Live 2D/3D Simulator View (Phases 2, 3, 4, 12)."""

from __future__ import annotations

import difflib
from pathlib import Path
from typing import Callable, Optional

from PySide6.QtCore import Qt, QTimer
from PySide6.QtWidgets import (
    QDialog,
    QFileDialog,
    QHBoxLayout,
    QLabel,
    QLineEdit,
    QMessageBox,
    QPlainTextEdit,
    QPushButton,
    QSplitter,
    QTableWidget,
    QTableWidgetItem,
    QTabWidget,
    QVBoxLayout,
    QWidget,
)

from manual_gcode_studio.controllers.registry import get_default_registry
from manual_gcode_studio.core.models import AppSettings, MachineType, UnitSystem
from manual_gcode_studio.core.setup_sheet import export_setup_sheet
from manual_gcode_studio.core.tool_table import KeepOutZone, ToolEntry, default_keep_out_zones, default_tool_table
from manual_gcode_studio.curriculum.fusion_bridge import annotate_fusion_nc
from manual_gcode_studio.execution.engine import ExecutionResult, execute_program
from manual_gcode_studio.sim2d.backplot_widget import ToolpathBackplotWidget
from manual_gcode_studio.sim3d.stock_sim import StockRemoval3DWidget
from manual_gcode_studio.ui.widgets.gcode_editor import GCodeCodeEdit

DEFAULT_MILL_SAMPLE = """%
O1001 (EV MOTOR MOUNTING PLATE - SAMPLE)
G90 G94 G17 G49 G40 G80 G21
G28 G91 Z0.
G90
T01 M06 (10MM FLAT ENDMILL)
G54 G00 X10. Y0.
S3600 M03
G43 H01 Z50. M08
G00 Z5.
G01 Z-3. F180.
G01 X70. F500.
G03 X80. Y10. R10.
G01 Y40.
G03 X70. Y50. R10.
G01 X10.
G03 X0. Y40. R10.
G01 Y10.
G03 X10. Y0. R10.
G00 Z50. M09
M05
G28 G91 Z0.
G90
M30
%"""


class EditorSimulatorView(QWidget):
    """Resizable CNC IDE: Editor Left | 2D & 3D Simulator Right | Diagnostics Below."""

    def __init__(
        self,
        get_settings: Callable[[], AppSettings],
        parent: QWidget | None = None,
    ) -> None:
        super().__init__(parent)
        self._get_settings = get_settings
        self.current_file: Optional[Path] = None
        self.last_result: Optional[ExecutionResult] = None
        self.tool_table: dict[int, ToolEntry] = default_tool_table()
        self.keep_out_zones: list[KeepOutZone] = default_keep_out_zones()
        self._debounce = QTimer(self)
        self._debounce.setSingleShot(True)
        self._debounce.setInterval(240)
        self._debounce.timeout.connect(self.run_simulation)

        self._build_ui()
        self.editor.setPlainText(DEFAULT_MILL_SAMPLE)
        self.run_simulation()

    def _build_ui(self) -> None:
        outer = QVBoxLayout(self)
        outer.setContentsMargins(10, 8, 10, 8)
        outer.setSpacing(6)

        # Toolbar
        bar = QHBoxLayout()
        btn_open = QPushButton("Open .NC/.TAP/.TXT")
        btn_save = QPushButton("Save File")
        btn_comment = QPushButton("Toggle Comment")
        btn_compare = QPushButton("Compare File...")
        btn_sheet = QPushButton("Export Setup Sheet")
        btn_sim = QPushButton("▶ Interpret & Simulate")
        btn_sim.setObjectName("PrimaryButton")

        btn_open.clicked.connect(self.open_file)
        btn_save.clicked.connect(self.save_file)
        btn_comment.clicked.connect(lambda: self.editor.toggle_comment_current_line())
        btn_compare.clicked.connect(self.compare_with_file)
        btn_sheet.clicked.connect(self.export_setup_sheet_dialog)
        btn_sim.clicked.connect(self.run_simulation)

        for b in (btn_open, btn_save, btn_comment, btn_compare, btn_sheet):
            bar.addWidget(b)
        bar.addStretch()

        # Find / Replace inline controls
        self.find_input = QLineEdit()
        self.find_input.setPlaceholderText("Find...")
        self.find_input.setFixedWidth(120)
        self.replace_input = QLineEdit()
        self.replace_input.setPlaceholderText("Replace...")
        self.replace_input.setFixedWidth(120)
        btn_replace = QPushButton("Replace All")
        btn_replace.clicked.connect(self._replace_all)

        bar.addWidget(self.find_input)
        bar.addWidget(self.replace_input)
        bar.addWidget(btn_replace)
        bar.addWidget(btn_sim)
        outer.addLayout(bar)

        # Interactive Quick-Insert G-Code Snippet Bar
        snip_bar = QHBoxLayout()
        snip_lbl = QLabel("Quick Insert:")
        snip_lbl.setObjectName("MutedLabel")
        snip_bar.addWidget(snip_lbl)
        snippets = [
            ("+ Safety Line", "G90 G94 G17 G49 G40 G80 G21\n"),
            ("+ Tool & H-Offset", "T01 M06\nG54 G00 X0. Y0.\nS3500 M03\nG43 H01 Z50. M08\n"),
            ("+ G03 Fillet Arc", "G03 X80. Y10. R10. F450.\n"),
            ("+ G83 Peck Drill", "G98 G83 X20. Y20. Z-15. R2. Q4. F200.\nG80\n"),
            ("+ G41 Comp", "G41 D01 G01 X0. Y0. F400.\n(CUT PATH)\nG40 G01 X-10. Y-10.\n"),
            ("+ Lathe G71/G70", "G71 U2.0 R0.5\nG71 P100 Q200 U0.5 W0.1 F0.25\nN100 G00 X20.\nG01 Z-20.\nN200 G01 X50.\nG70 P100 Q200 F0.10\n"),
        ]
        for label, text in snippets:
            b = QPushButton(label)
            b.clicked.connect(lambda _checked=False, s=text: self._insert_snippet(s))
            snip_bar.addWidget(b)
        snip_bar.addStretch()
        outer.addLayout(snip_bar)

        # Main vertical splitter: top workspace (editor + sim) / bottom diagnostics
        vsplit = QSplitter(Qt.Orientation.Vertical)

        hsplit = QSplitter(Qt.Orientation.Horizontal)
        ed_col = QWidget()
        ed_v = QVBoxLayout(ed_col)
        ed_v.setContentsMargins(0, 0, 0, 0)
        ed_v.setSpacing(4)
        self.editor = GCodeCodeEdit(font_size=self._get_settings().editor_font_size)
        self.editor.textChanged.connect(lambda: self._debounce.start())
        self.editor.cursorPositionChanged.connect(self._update_line_explainer)
        ed_v.addWidget(self.editor, 1)

        self.line_explainer = QLabel("Move cursor to any G-code line for an instant plain-English explanation.")
        self.line_explainer.setStyleSheet(
            "background-color: #141B24; color: #38BDF8; border: 1px solid #283546; "
            "border-radius: 4px; padding: 5px 8px; font-size: 9pt;"
        )
        self.line_explainer.setWordWrap(True)
        ed_v.addWidget(self.line_explainer)
        hsplit.addWidget(ed_col)

        # Right tabbed simulator (2D Backplot + 3D Stock Removal + Tool Table & Keep-Out Zones)
        self.sim_tabs = QTabWidget()
        self.backplot = ToolpathBackplotWidget(on_line_focus=self.editor.set_active_execution_line)
        self.stock3d = StockRemoval3DWidget()
        self.tool_zone_tab = self._build_tool_zone_tab()
        self.sim_tabs.addTab(self.backplot, "2D Backplot")
        self.sim_tabs.addTab(self.stock3d, "3D Stock Removal")
        self.sim_tabs.addTab(self.tool_zone_tab, "Tool Table & Keep-Out Zones")
        hsplit.addWidget(self.sim_tabs)
        hsplit.setSizes([520, 620])

        vsplit.addWidget(hsplit)

        # Diagnostics / Troubleshooting Table
        diag_panel = QWidget()
        dl = QVBoxLayout(diag_panel)
        dl.setContentsMargins(0, 4, 0, 0)
        dl.setSpacing(4)
        self.diag_hdr = QLabel("INTERPRETER DIAGNOSTICS & SAFETY CHECKS")
        self.diag_hdr.setObjectName("SectionHeading")
        dl.addWidget(self.diag_hdr)

        self.diag_table = QTableWidget(0, 5)
        self.diag_table.setHorizontalHeaderLabels(["Line", "Severity", "Message", "Consequence", "Recommended Fix"])
        self.diag_table.verticalHeader().setVisible(False)
        self.diag_table.setEditTriggers(QTableWidget.EditTrigger.NoEditTriggers)
        self.diag_table.setAlternatingRowColors(True)
        self.diag_table.setColumnWidth(0, 55)
        self.diag_table.setColumnWidth(1, 75)
        self.diag_table.setColumnWidth(2, 320)
        self.diag_table.setColumnWidth(3, 240)
        self.diag_table.horizontalHeader().setStretchLastSection(True)
        self.diag_table.cellDoubleClicked.connect(self._on_diag_double_clicked)
        dl.addWidget(self.diag_table)

        vsplit.addWidget(diag_panel)
        vsplit.setSizes([520, 170])
        outer.addWidget(vsplit, 1)

    def load_code(self, code: str, focus_3d: bool = False) -> None:
        self.editor.setPlainText(code)
        self.run_simulation()
        if focus_3d:
            self.sim_tabs.setCurrentWidget(self.stock3d)
        else:
            self.sim_tabs.setCurrentWidget(self.backplot)

    def get_code(self) -> str:
        return self.editor.toPlainText()

    def apply_font_size(self, pt: int) -> None:
        self.editor.set_editor_font_size(pt)

    def run_simulation(self) -> ExecutionResult:
        s = self._get_settings()
        res = execute_program(
            self.editor.toPlainText(),
            machine=MachineType(s.machine_type),
            controller_id=s.controller_id,
            default_units=UnitSystem(s.unit_system),
            tool_table=self.tool_table,
            keep_out_zones=self.keep_out_zones,
        )
        self.last_result = res
        self.backplot.canvas.keep_out_zones = self.keep_out_zones
        self.backplot.set_execution_result(res)
        self.stock3d.set_execution_result(res)
        self._render_diagnostics(res)
        return res

    def _build_tool_zone_tab(self) -> QWidget:
        tab = QWidget()
        v = QVBoxLayout(tab)
        v.setContentsMargins(8, 8, 8, 8)
        v.setSpacing(6)

        hdr = QLabel("TOOL TABLE (DRIVES G41/G42 OFFSET PREVIEW & SETUP SHEET)")
        hdr.setObjectName("SectionHeading")
        v.addWidget(hdr)

        self.tool_table_widget = QTableWidget(len(self.tool_table), 5)
        self.tool_table_widget.setHorizontalHeaderLabels(["Tool #", "Description", "Mill Ø", "Lathe Nose R", "Wear ±"])
        self.tool_table_widget.verticalHeader().setVisible(False)
        for r, (_, t) in enumerate(sorted(self.tool_table.items())):
            self.tool_table_widget.setItem(r, 0, QTableWidgetItem(str(t.number)))
            self.tool_table_widget.setItem(r, 1, QTableWidgetItem(t.name))
            self.tool_table_widget.setItem(r, 2, QTableWidgetItem(f"{t.diameter:.2f}"))
            self.tool_table_widget.setItem(r, 3, QTableWidgetItem(f"{t.nose_radius:.2f}"))
            self.tool_table_widget.setItem(r, 4, QTableWidgetItem(f"{t.wear_radius:.3f}"))
        self.tool_table_widget.horizontalHeader().setStretchLastSection(True)
        v.addWidget(self.tool_table_widget, 2)

        btn_apply_tools = QPushButton("Apply Tool Table & Re-Simulate")
        btn_apply_tools.setObjectName("PrimaryButton")
        btn_apply_tools.clicked.connect(self._apply_tool_table_edits)
        v.addWidget(btn_apply_tools)

        zhdr = QLabel("FIXTURE CLAMP / CHUCK JAW KEEP-OUT ZONES")
        zhdr.setObjectName("SectionHeading")
        v.addWidget(zhdr)

        zrow = QHBoxLayout()
        btn_add_clamp = QPushButton("+ Add Sample Mill Clamp (X30..50, Y15..35, Z<=15)")
        btn_clear_zones = QPushButton("Reset to Lathe Chuck Default")
        btn_add_clamp.clicked.connect(self._add_sample_mill_clamp)
        btn_clear_zones.clicked.connect(self._reset_zones)
        zrow.addWidget(btn_add_clamp)
        zrow.addWidget(btn_clear_zones)
        v.addLayout(zrow)

        self.zone_summary = QLabel("")
        self.zone_summary.setObjectName("MutedLabel")
        self.zone_summary.setWordWrap(True)
        v.addWidget(self.zone_summary)
        self._refresh_zone_label()
        return tab

    def _apply_tool_table_edits(self) -> None:
        new_table: dict[int, ToolEntry] = {}
        for r in range(self.tool_table_widget.rowCount()):
            try:
                num = int(self.tool_table_widget.item(r, 0).text())
                name = self.tool_table_widget.item(r, 1).text()
                dia = float(self.tool_table_widget.item(r, 2).text())
                nr = float(self.tool_table_widget.item(r, 3).text())
                wear = float(self.tool_table_widget.item(r, 4).text())
                new_table[num] = ToolEntry(num, name, diameter=dia, nose_radius=nr, wear_radius=wear)
            except Exception:
                continue
        if new_table:
            self.tool_table = new_table
        self.run_simulation()

    def _add_sample_mill_clamp(self) -> None:
        self.keep_out_zones.append(
            KeepOutZone("Center Toe Clamp", "mill_clamp", x_min=30.0, x_max=50.0, y_min=15.0, y_max=35.0, z_max=15.0)
        )
        self._refresh_zone_label()
        self.run_simulation()

    def _reset_zones(self) -> None:
        self.keep_out_zones = default_keep_out_zones()
        self._refresh_zone_label()
        self.run_simulation()

    def _refresh_zone_label(self) -> None:
        names = ", ".join(z.name for z in self.keep_out_zones) or "None"
        self.zone_summary.setText(f"Active Keep-Out Zones: {names}")

    def export_setup_sheet_dialog(self) -> None:
        res = self.last_result or self.run_simulation()
        path, _ = QFileDialog.getSaveFileName(
            self, "Export Shop-Floor Setup Sheet", "setup_sheet.html", "HTML Setup Sheet (*.html)"
        )
        if not path:
            return
        prof = get_default_registry().get(self._get_settings().controller_id)
        title = self.current_file.stem if self.current_file else "Manual CNC Program"
        export_setup_sheet(Path(path), title, self.editor.toPlainText(), res, prof, tool_table=self.tool_table)
        QMessageBox.information(self, "Setup Sheet Exported", f"Saved Barlow setup sheet to:\n{path}")

    def _render_diagnostics(self, res: ExecutionResult) -> None:
        self.diag_table.setRowCount(len(res.diagnostics))
        err_lines = []
        for r, d in enumerate(res.diagnostics):
            self.diag_table.setItem(r, 0, QTableWidgetItem(str(d.line)))
            sev_item = QTableWidgetItem(d.severity.upper())
            if d.severity == "error":
                sev_item.setForeground(Qt.GlobalColor.red)
                err_lines.append(d.line)
            elif d.severity == "warning":
                sev_item.setForeground(Qt.GlobalColor.yellow)
            else:
                sev_item.setForeground(Qt.GlobalColor.cyan)
            self.diag_table.setItem(r, 1, sev_item)
            self.diag_table.setItem(r, 2, QTableWidgetItem(d.message))
            self.diag_table.setItem(r, 3, QTableWidgetItem(d.consequence))
            self.diag_table.setItem(r, 4, QTableWidgetItem(d.fix))
        self.editor.set_error_lines(err_lines)
        self.diag_hdr.setText(
            f"INTERPRETER DIAGNOSTICS — {res.error_count} Error(s), {res.warning_count} Warning(s), {len(res.segments)} Moves"
        )

    def _replace_all(self) -> None:
        needle = self.find_input.text()
        if not needle:
            return
        updated = self.editor.toPlainText().replace(needle, self.replace_input.text())
        self.editor.setPlainText(updated)
        self.run_simulation()

    def _insert_snippet(self, snippet: str) -> None:
        self.editor.insertPlainText(snippet)
        self.editor.setFocus()
        self.run_simulation()

    def _update_line_explainer(self) -> None:
        cur = self.editor.textCursor()
        ln = cur.blockNumber() + 1
        txt = cur.block().text().strip()
        if not txt:
            self.line_explainer.setText(f"Line {ln}: Empty block.")
            return
        decoded = annotate_fusion_nc(txt)
        exp = decoded[0][2] if decoded else "Standard G-code block."
        self.line_explainer.setText(f"Line {ln} ({txt}):  {exp}")

    def _on_diag_double_clicked(self, row: int, _col: int) -> None:
        item = self.diag_table.item(row, 0)
        if item:
            try:
                self.editor.set_active_execution_line(int(item.text()))
                self.editor.setFocus()
            except ValueError:
                pass

    def open_file(self) -> None:
        path, _ = QFileDialog.getOpenFileName(
            self, "Open G-Code Program", "", "CNC Programs (*.nc *.tap *.txt *.ngc);;All Files (*.*)"
        )
        if path:
            self.current_file = Path(path)
            self.editor.setPlainText(self.current_file.read_text(encoding="utf-8", errors="replace"))
            self.run_simulation()

    def save_file(self) -> None:
        path, _ = QFileDialog.getSaveFileName(
            self, "Save G-Code Program", str(self.current_file or "program.nc"),
            "NC File (*.nc);;TAP File (*.tap);;Text File (*.txt)",
        )
        if path:
            self.current_file = Path(path)
            self.current_file.write_text(self.editor.toPlainText(), encoding="utf-8")
            QMessageBox.information(self, "Saved", f"Saved program to:\n{path}")

    def compare_with_file(self) -> None:
        path, _ = QFileDialog.getOpenFileName(
            self, "Select Second Program to Compare", "", "CNC Programs (*.nc *.tap *.txt *.ngc);;All Files (*.*)"
        )
        if not path:
            return
        other = Path(path).read_text(encoding="utf-8", errors="replace").splitlines()
        cur = self.editor.toPlainText().splitlines()
        diff = "\n".join(difflib.unified_diff(cur, other, fromfile="Current Editor", tofile=Path(path).name, lineterm=""))
        dlg = QDialog(self)
        dlg.setWindowTitle(f"Program Comparison — vs {Path(path).name}")
        dlg.resize(760, 520)
        v = QVBoxLayout(dlg)
        txt = QPlainTextEdit(diff or "Programs are identical.")
        txt.setReadOnly(True)
        v.addWidget(txt)
        dlg.exec()
