"""Searchable Controller-Aware G-Code, M-Code & Macro Reference View (Section 12)."""

from __future__ import annotations

from typing import Callable

from PySide6.QtWidgets import (
    QHBoxLayout,
    QLabel,
    QLineEdit,
    QTableWidget,
    QTableWidgetItem,
    QVBoxLayout,
    QWidget,
)

from manual_gcode_studio.controllers.registry import get_default_registry
from manual_gcode_studio.core.models import AppSettings

REF_DATA = [
    ("G00", "Motion", "Rapid Positioning", "G00 X.. Y.. Z..", "Non-cutting max-speed move in air."),
    ("G01", "Motion", "Linear Interpolation", "G01 X.. Y.. Z.. F..", "Straight-line cutting at feedrate F."),
    ("G02 / G03", "Motion", "Circular / Helical Arc CW / CCW", "G02/G03 X.. Y.. R.. (or I.. J..)", "Full 360° circle requires I/J (Mill) or I/K (Lathe)."),
    ("G04", "Dwell", "Dwell / Pause", "Fanuc: G04 P1000 (1s) | PathPilot: G04 P1.0 (1s)", "WARNING: Milliseconds on Fanuc vs Seconds on PathPilot!"),
    ("G17 / G18", "Plane", "XY Mill / XZ Lathe Plane", "G17 (Mill) | G18 (Lathe)", "Selects active arc interpolation plane."),
    ("G20 / G21", "Units", "Imperial (in) / Metric (mm)", "G21 (mm default) | G20 (in)", "Sets coordinate and feed units."),
    ("G28 / G30 / G53", "Home", "Machine Home / Safe Tool Change", "Mill: G28 G91 Z0. | Lathe: G28 U0. W0. | PathPilot: G30", "Always use incremental with G28!"),
    ("G40 / G41 / G42", "Comp", "Cutter / Tool Nose Radius Comp", "G41 D01 G01 X.. Y.. ... G40 G01 X.. Y..", "Turn ON/OFF only on straight linear moves."),
    ("G43 / G49", "Offset", "Tool Length Comp ON / Cancel", "G43 H01 Z50. ... G49", "Always match H number to T number."),
    ("G50", "Lathe", "Max Spindle Speed Clamp", "G50 S2500", "Mandatory before G96 CSS on CNC lathes."),
    ("G54–G59", "WCS", "Work Coordinate Systems", "G54 (Haas: G154 P1–99 | PathPilot: G59.1–59.3)", "Sets part datum zero."),
    ("G65", "Macro", "Fanuc/Haas Macro Subprogram Call", "G65 P9100 X10. Y20. A30.", "Passes local args #1–#33. NOT supported on PathPilot."),
    ("G70 / G71", "Lathe", "Lathe OD Finish / Rough Cycle", "G71 U2. R0.5 / G71 P100 Q200 U0.5 W0.1 F0.25", "Fanuc uses 2-line G71; Haas supports single-line."),
    ("G74 / G76", "Lathe", "Lathe Peck Drill / OD Threading", "G74 Z-25. Q5000 F0.12 | G76 X.. Z.. F<pitch>", "Always use G97 constant RPM."),
    ("G80–G84", "Mill", "Canned Cycles (Cancel/Drill/Spot/Peck/Tap)", "G98 G83 Z-18. R2. Q4. F200. ... G80", "Always cancel with G80 after last hole."),
    ("G90 / G91", "Coords", "Absolute / Incremental Mode", "G90 | G91", "Return to G90 immediately after G28 G91 Z0."),
    ("G96 / G97", "Spindle", "Constant Surface Speed / Constant RPM", "G96 S180 M03 | G97 S1200 M03", "Use G97 for drilling, tapping, threading, and milling."),
    ("G98 / G99", "Mode", "Mill: Init-Z/R-Plane | Lathe: Feed/min / Feed/rev", "G98 | G99", "Context-dependent between Mill and Lathe!"),
    ("M03 / M04 / M05", "Spindle", "Spindle CW / CCW / Stop", "S3000 M03 | M05", "Verify spindle speed before cutting."),
    ("M06", "Tool", "Automatic Tool Change (Mill)", "T01 M06", "Lathes normally use T0101 without M06."),
    ("M08 / M09", "Coolant", "Flood Coolant ON / OFF", "M08 | M09", "Turn off before tool change or M30."),
    ("M30", "Program", "Program End & Rewind", "M30", "Ends program and rewinds to start."),
    ("WHILE / DO / END", "Macro", "Fanuc/Haas Loop", "WHILE [#100 LT 6] DO1 ... END1", "PathPilot uses O100 while [...] ... O100 endwhile."),
    ("#1–#33 / #100–#199", "Macro", "Local & Common Macro Variables", "#100 = [50.0 * COS[45.]]", "PathPilot also supports named #<var> variables."),
]


class ReferenceView(QWidget):
    def __init__(self, get_settings: Callable[[], AppSettings], parent: QWidget | None = None) -> None:
        super().__init__(parent)
        self._get_settings = get_settings
        self._build_ui()
        self.refresh_table()

    def _build_ui(self) -> None:
        outer = QVBoxLayout(self)
        outer.setContentsMargins(14, 12, 14, 12)
        outer.setSpacing(8)

        hdr = QHBoxLayout()
        title = QLabel("G-Code, M-Code & Macro Engineering Reference")
        title.setObjectName("PageTitle")
        hdr.addWidget(title)
        hdr.addStretch()

        self.search = QLineEdit()
        self.search.setPlaceholderText("Filter by code, name, macro, or controller...")
        self.search.setMinimumWidth(280)
        self.search.textChanged.connect(self.refresh_table)
        hdr.addWidget(self.search)
        outer.addLayout(hdr)

        self.active_prof_lbl = QLabel("")
        self.active_prof_lbl.setObjectName("MutedLabel")
        outer.addWidget(self.active_prof_lbl)

        self.table = QTableWidget(0, 5)
        self.table.setHorizontalHeaderLabels(["Code / Keyword", "Category", "Name", "Syntax", "Shop-Floor & Controller Notes"])
        self.table.verticalHeader().setVisible(False)
        self.table.setEditTriggers(QTableWidget.EditTrigger.NoEditTriggers)
        self.table.setAlternatingRowColors(True)
        self.table.setColumnWidth(0, 140)
        self.table.setColumnWidth(1, 90)
        self.table.setColumnWidth(2, 220)
        self.table.setColumnWidth(3, 280)
        self.table.horizontalHeader().setStretchLastSection(True)
        outer.addWidget(self.table, 1)

    def refresh_table(self) -> None:
        prof = get_default_registry().get(self._get_settings().controller_id)
        self.active_prof_lbl.setText(f"Active Controller Profile: {prof.name}  |  Macro Dialect: {prof.macro_dialect}")
        q = self.search.text().strip().lower()
        rows = [r for r in REF_DATA if not q or q in " ".join(r).lower()]
        self.table.setRowCount(len(rows))
        for i, row in enumerate(rows):
            for c, val in enumerate(row):
                self.table.setItem(i, c, QTableWidgetItem(val))
