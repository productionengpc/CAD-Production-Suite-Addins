"""Production Optimization View — Program A vs B Comparison & Suggestions (Section 10)."""

from __future__ import annotations

from typing import Callable

from PySide6.QtCore import Qt
from PySide6.QtWidgets import (
    QHBoxLayout,
    QLabel,
    QPlainTextEdit,
    QPushButton,
    QSplitter,
    QTableWidget,
    QTableWidgetItem,
    QTextBrowser,
    QVBoxLayout,
    QWidget,
)

from manual_gcode_studio.core.models import AppSettings, MachineType, UnitSystem
from manual_gcode_studio.optimization.analyzer import analyze_program

SAMPLE_A = """%
O6101 (BASELINE - G98 HIGH RETRACT)
G90 G94 G17 G49 G40 G80 G21
T02 M06
G54 G00 X15. Y15.
S2400 M03
G43 H02 Z50. M08
G98 G83 Z-18. R2. Q3. F200.
X65. Y15.
X65. Y45.
X15. Y45.
G80
G00 Z50. M09
M05
M30
%"""

SAMPLE_B = """%
O6102 (OPTIMIZED - G99 R-PLANE + FASTER FEED)
G90 G94 G17 G49 G40 G80 G21
T02 M06
G54 G00 X15. Y15.
S3000 M03
G43 H02 Z50. M08
G99 G83 Z-18. R2. Q5. F300.
X65. Y15.
X65. Y45.
X15. Y45.
G80
G00 Z50. M09
M05
M30
%"""


class ProductionOptimizationView(QWidget):
    def __init__(
        self,
        get_settings: Callable[[], AppSettings],
        get_editor_code: Callable[[], str],
        parent: QWidget | None = None,
    ) -> None:
        super().__init__(parent)
        self._get_settings = get_settings
        self._get_editor_code = get_editor_code
        self._build_ui()
        self.ed_a.setPlainText(SAMPLE_A)
        self.ed_b.setPlainText(SAMPLE_B)
        self.compare_programs()

    def _build_ui(self) -> None:
        outer = QVBoxLayout(self)
        outer.setContentsMargins(12, 10, 12, 10)
        outer.setSpacing(8)

        hdr = QHBoxLayout()
        title = QLabel("Production Cycle-Time & Program A vs B Optimizer")
        title.setObjectName("PageTitle")
        hdr.addWidget(title)
        hdr.addStretch()

        btn_pull = QPushButton("Pull Active Editor → Program A")
        btn_pull.clicked.connect(self._pull_from_editor)
        btn_run = QPushButton("▶ Analyze & Compare A vs B")
        btn_run.setObjectName("PrimaryButton")
        btn_run.clicked.connect(self.compare_programs)
        hdr.addWidget(btn_pull)
        hdr.addWidget(btn_run)
        outer.addLayout(hdr)

        note = QLabel(
            "Note: All times below are ESTIMATED SIMULATED TIMES (kinematic approximation, excluding machine acceleration/deceleration). "
            "Always benchmark against MEASURED MACHINE TIME on the shop floor."
        )
        note.setObjectName("MutedLabel")
        outer.addWidget(note)

        split = QSplitter(Qt.Orientation.Horizontal)
        self.ed_a = self._make_ed(split, "PROGRAM A (BASELINE)")
        self.ed_b = self._make_ed(split, "PROGRAM B (OPTIMIZED)")
        outer.addWidget(split, 2)

        res_split = QSplitter(Qt.Orientation.Horizontal)
        self.table = QTableWidget(6, 4)
        self.table.setHorizontalHeaderLabels(["Metric", "Program A", "Program B", "Delta (B - A)"])
        self.table.verticalHeader().setVisible(False)
        self.table.horizontalHeader().setStretchLastSection(True)
        res_split.addWidget(self.table)

        self.suggestions = QTextBrowser()
        res_split.addWidget(self.suggestions)
        res_split.setSizes([580, 500])
        outer.addWidget(res_split, 1)

    def _make_ed(self, parent_s: QSplitter, label: str) -> QPlainTextEdit:
        w = QWidget()
        v = QVBoxLayout(w)
        v.setContentsMargins(2, 2, 2, 2)
        lbl = QLabel(label)
        lbl.setObjectName("SectionHeading")
        v.addWidget(lbl)
        ed = QPlainTextEdit()
        ed.setStyleSheet("font-family: Consolas; font-size: 9pt;")
        v.addWidget(ed)
        parent_s.addWidget(w)
        return ed

    def _pull_from_editor(self) -> None:
        self.ed_a.setPlainText(self._get_editor_code())
        self.compare_programs()

    def compare_programs(self) -> None:
        s = self._get_settings()
        m = MachineType(s.machine_type)
        u = UnitSystem(s.unit_system)
        ra = analyze_program(self.ed_a.toPlainText(), m, s.controller_id, u)
        rb = analyze_program(self.ed_b.toPlainText(), m, s.controller_id, u)
        ul = u.length_unit

        rows = [
            ("Estimated Total Time (s)", f"{ra.est_total_sec:.2f} s", f"{rb.est_total_sec:.2f} s", f"{rb.est_total_sec - ra.est_total_sec:+.2f} s"),
            ("Estimated Cutting Time (s)", f"{ra.est_cut_sec:.2f} s", f"{rb.est_cut_sec:.2f} s", f"{rb.est_cut_sec - ra.est_cut_sec:+.2f} s"),
            ("Estimated Rapid Time (s)", f"{ra.est_rapid_sec:.2f} s", f"{rb.est_rapid_sec:.2f} s", f"{rb.est_rapid_sec - ra.est_rapid_sec:+.2f} s"),
            (f"Cutting Distance ({ul})", f"{ra.cut_distance:.1f}", f"{rb.cut_distance:.1f}", f"{rb.cut_distance - ra.cut_distance:+.1f}"),
            (f"Rapid Distance ({ul})", f"{ra.rapid_distance:.1f}", f"{rb.rapid_distance:.1f}", f"{rb.rapid_distance - ra.rapid_distance:+.1f}"),
            ("High-Z Retracts / Tool Changes", f"{ra.high_retracts} / {ra.tool_changes}", f"{rb.high_retracts} / {rb.tool_changes}", f"{rb.high_retracts - ra.high_retracts:+d} / {rb.tool_changes - ra.tool_changes:+d}"),
        ]
        for r, vals in enumerate(rows):
            for c, val in enumerate(vals):
                self.table.setItem(r, c, QTableWidgetItem(val))

        sug_a = "".join(f"<li>{x}</li>" for x in ra.suggestions)
        sug_b = "".join(f"<li>{x}</li>" for x in rb.suggestions)
        saved = ra.est_total_sec - rb.est_total_sec
        pct = (saved / max(1e-6, ra.est_total_sec)) * 100.0
        self.suggestions.setHtml(
            f"<h4 style='color:#10B981;'>Cycle Time Delta: {saved:+.2f} s ({pct:+.1f}%)</h4>"
            f"<h4 style='color:#22D3EE;'>Program A Findings</h4><ul>{sug_a}</ul>"
            f"<h4 style='color:#22D3EE;'>Program B Findings</h4><ul>{sug_b}</ul>"
        )
