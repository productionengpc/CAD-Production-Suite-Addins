"""Phase 1 Functional Dashboard View."""

from __future__ import annotations

from typing import Callable

from PySide6.QtCore import Qt
from PySide6.QtWidgets import (
    QFrame,
    QGridLayout,
    QHBoxLayout,
    QLabel,
    QPushButton,
    QScrollArea,
    QTableWidget,
    QTableWidgetItem,
    QVBoxLayout,
    QWidget,
)

from manual_gcode_studio.controllers.base import ControllerProfile
from manual_gcode_studio.core.models import AppSettings, MachineType, UnitSystem

PHASE_ROADMAP = [
    (1, "Foundation", "Complete", "PySide6 architecture, dark Barlow UI, navigation, Dashboard, persistent settings, Fanuc/Haas/PathPilot profiles"),
    (2, "G-code Editor", "Complete", "Syntax highlighting, line numbers, find/replace, auto-indent, .NC/.TAP/.TXT I/O, program comparison"),
    (3, "Interpreter", "Complete", "Milling & Turning G/M parser, modal machine state machine, controller-aware validation & safety diagnostics"),
    (4, "Live 2D Simulator", "Complete", "Real-time 2D QPainter backplot (rapid/linear/circular), stepping, play/pause/stop/reset, coordinate & modal HUD"),
    (5, "Learning Center", "Complete", "6-level structured curriculum, annotated examples, exercises, assessments, G/M reference"),
    (6, "Fusion to Manual", "Complete", "Import Fusion NC files, decode CAM post lines, side-by-side Fusion vs manual vs macro comparison"),
    (7, "Drawing Challenges", "Complete", "Dimensioned drawings with blueprint renderer graded on actual simulated geometry & safety"),
    (8, "Program Library", "Complete", "EV-manufacturing milling & turning production programs (aluminum & steel) with cycle-time estimates"),
    (9, "Macro Programming", "Complete", "Fanuc Custom Macro B, Haas & PathPilot macro IDE, variable watch, execution trace, 14 parametric projects"),
    (10, "Optimization & Calculators", "Complete", "Cycle-time breakdown, Program A vs B comparison, manual cycle-time & machining calculators"),
    (11, "Advanced Mill & Turn", "Complete", "Full lathe cycles (G70–G76), milling canned cycles (G73/G81–G89), helical interpolation & compatibility checks"),
    (12, "3D Stock Removal", "Complete", "Interpreted 3D milling heightfield & turning revolved stock removal driven directly from parsed G-code"),
    (13, "Packaging & Profiles", "Complete", "Fanuc/Haas/Tormach 1100MX PathPilot profiles, Windows launcher, full pytest suite & documentation"),
]


class DashboardView(QWidget):
    """Displays active machine/controller setup, safety notice, and 13-phase build tracker."""

    def __init__(
        self,
        on_open_settings: Callable[[], None],
        parent: QWidget | None = None,
    ) -> None:
        super().__init__(parent)
        self._on_open_settings = on_open_settings
        self._build_ui()

    def _build_ui(self) -> None:
        scroll = QScrollArea(self)
        scroll.setWidgetResizable(True)

        content = QWidget()
        layout = QVBoxLayout(content)
        layout.setContentsMargins(20, 18, 20, 20)
        layout.setSpacing(14)

        # Header row
        hdr = QHBoxLayout()
        title_box = QVBoxLayout()
        title = QLabel("Production Engineering Dashboard")
        title.setObjectName("PageTitle")
        subtitle = QLabel("Manual G-Code Studio — Complete 13-Phase Suite (Local-First PySide6 Architecture)")
        subtitle.setObjectName("MutedLabel")
        title_box.addWidget(title)
        title_box.addWidget(subtitle)
        hdr.addLayout(title_box)
        hdr.addStretch()

        btn_settings = QPushButton("Open Controller Settings")
        btn_settings.setObjectName("PrimaryButton")
        btn_settings.clicked.connect(self._on_open_settings)
        hdr.addWidget(btn_settings)
        layout.addLayout(hdr)

        # Safety Banner (Section 16)
        self.safety_banner = QFrame()
        self.safety_banner.setObjectName("SafetyBanner")
        sb_layout = QVBoxLayout(self.safety_banner)
        sb_layout.setContentsMargins(14, 10, 14, 10)
        sb_title = QLabel("MANDATORY PRE-MACHINE SAFETY VERIFICATION")
        sb_title.setStyleSheet("color: #F59E0B; font-weight: 700;")
        sb_text = QLabel(
            "Simulation and educational profiles NEVER guarantee real-machine safety. Before running any program on a CNC machine, "
            "verify against the machine manual, controller parameters, approved postprocessor, work/tool offsets, workholding, "
            "tool specs, machine travel limits, and dry-run/single-block setup procedures."
        )
        sb_text.setObjectName("WarningText")
        sb_text.setWordWrap(True)
        sb_layout.addWidget(sb_title)
        sb_layout.addWidget(sb_text)
        layout.addWidget(self.safety_banner)

        # Active Configuration Summary Cards
        cards_grid = QGridLayout()
        cards_grid.setSpacing(12)

        self.card_controller_val = self._add_stat_card(cards_grid, 0, 0, "ACTIVE CONTROLLER PROFILE", "—")
        self.card_dialect_val = self._add_stat_card(cards_grid, 0, 1, "MACRO / G-CODE DIALECT", "—")
        self.card_machine_val = self._add_stat_card(cards_grid, 0, 2, "ACTIVE MACHINE MODE", "—")
        self.card_units_val = self._add_stat_card(cards_grid, 0, 3, "ACTIVE UNITS", "—")
        layout.addLayout(cards_grid)

        # Controller Warning & Compatibility Note
        self.compat_card = QFrame()
        self.compat_card.setObjectName("Card")
        cc_layout = QVBoxLayout(self.compat_card)
        cc_layout.setContentsMargins(14, 12, 14, 12)
        cc_hdr = QLabel("ACTIVE CONTROLLER NOTES & COMPATIBILITY")
        cc_hdr.setObjectName("SectionHeading")
        self.compat_body = QLabel("")
        self.compat_body.setWordWrap(True)
        cc_layout.addWidget(cc_hdr)
        cc_layout.addWidget(self.compat_body)
        layout.addWidget(self.compat_card)

        # 13-Phase Engineering Roadmap Table
        roadmap_card = QFrame()
        roadmap_card.setObjectName("Card")
        rm_layout = QVBoxLayout(roadmap_card)
        rm_layout.setContentsMargins(14, 12, 14, 12)
        rm_hdr = QLabel("13-PHASE IMPLEMENTATION ROADMAP")
        rm_hdr.setObjectName("SectionHeading")
        rm_layout.addWidget(rm_hdr)

        table = QTableWidget(len(PHASE_ROADMAP), 4)
        table.setHorizontalHeaderLabels(["Phase", "Module", "Status", "Scope"])
        table.verticalHeader().setVisible(False)
        table.setEditTriggers(QTableWidget.EditTrigger.NoEditTriggers)
        table.setSelectionMode(QTableWidget.SelectionMode.NoSelection)
        table.setAlternatingRowColors(True)
        table.setMinimumHeight(340)

        for row, (num, mod, status, scope) in enumerate(PHASE_ROADMAP):
            table.setItem(row, 0, QTableWidgetItem(f"Phase {num:02d}"))
            table.setItem(row, 1, QTableWidgetItem(mod))
            status_item = QTableWidgetItem(status)
            status_item.setForeground(Qt.GlobalColor.green)
            table.setItem(row, 2, status_item)
            table.setItem(row, 3, QTableWidgetItem(scope))

        table.setColumnWidth(0, 80)
        table.setColumnWidth(1, 180)
        table.setColumnWidth(2, 130)
        table.horizontalHeader().setStretchLastSection(True)
        rm_layout.addWidget(table)
        layout.addWidget(roadmap_card)

        layout.addStretch()
        scroll.setWidget(content)

        outer = QVBoxLayout(self)
        outer.setContentsMargins(0, 0, 0, 0)
        outer.addWidget(scroll)

    def _add_stat_card(self, grid: QGridLayout, row: int, col: int, label: str, value: str) -> QLabel:
        card = QFrame()
        card.setObjectName("Card")
        v = QVBoxLayout(card)
        v.setContentsMargins(12, 10, 12, 10)
        v.setSpacing(4)
        lbl = QLabel(label)
        lbl.setObjectName("MutedLabel")
        val = QLabel(value)
        val.setStyleSheet("font-size: 12pt; font-weight: 700; color: #E6EDF3;")
        val.setWordWrap(True)
        v.addWidget(lbl)
        v.addWidget(val)
        grid.addWidget(card, row, col)
        return val

    def refresh_state(self, settings: AppSettings, profile: ControllerProfile) -> None:
        machine = MachineType(settings.machine_type)
        units = UnitSystem(settings.unit_system)
        self.safety_banner.setVisible(settings.show_safety_banner)

        self.card_controller_val.setText(f"{profile.name} ({profile.role})")
        self.card_dialect_val.setText(profile.macro_dialect)
        self.card_machine_val.setText(machine.label)
        self.card_units_val.setText(units.label)

        compat_msg = (
            f"• Decimal Rule: {profile.decimal_point_rule}\n"
            f"• Tool Change: {profile.tool_change_behavior}\n"
            f"• Verification: {profile.verification_warning}"
        )
        if not profile.supports_machine(machine):
            compat_msg = (
                f"⚠ NOTICE: {profile.name} is configured for "
                f"{', '.join(m.label for m in profile.supported_machines)}. "
                f"{machine.label} is NOT supported on this profile.\n\n" + compat_msg
            )
        self.compat_body.setText(compat_msg)
