"""Phase 1 Functional Controller Settings & Profile Inspector View."""

from __future__ import annotations

from typing import Callable

from PySide6.QtWidgets import (
    QCheckBox,
    QComboBox,
    QFormLayout,
    QFrame,
    QHBoxLayout,
    QLabel,
    QPushButton,
    QScrollArea,
    QSpinBox,
    QTabWidget,
    QTableWidget,
    QTableWidgetItem,
    QTextBrowser,
    QVBoxLayout,
    QWidget,
)

from manual_gcode_studio.controllers.base import ControllerProfile
from manual_gcode_studio.controllers.registry import ControllerRegistry
from manual_gcode_studio.core.models import AppSettings, MachineType, UnitSystem


class ControllerSettingsView(QWidget):
    """Lets the user choose Fanuc / Haas / Tormach 1100MX PathPilot and inspect exact capabilities."""

    def __init__(
        self,
        registry: ControllerRegistry,
        on_settings_changed: Callable[[AppSettings], None],
        on_reset_defaults: Callable[[], None],
        parent: QWidget | None = None,
    ) -> None:
        super().__init__(parent)
        self._registry = registry
        self._on_settings_changed = on_settings_changed
        self._on_reset_defaults = on_reset_defaults
        self._current_settings = AppSettings()
        self._loading = False
        self._build_ui()

    def _build_ui(self) -> None:
        scroll = QScrollArea(self)
        scroll.setWidgetResizable(True)

        content = QWidget()
        layout = QVBoxLayout(content)
        layout.setContentsMargins(20, 18, 20, 20)
        layout.setSpacing(14)

        # Header
        hdr = QHBoxLayout()
        title_box = QVBoxLayout()
        title = QLabel("Controller Settings & Dialect Inspector")
        title.setObjectName("PageTitle")
        sub = QLabel(
            "Select your target CNC controller before writing or simulating code. "
            "Never assume a program runs unchanged across Fanuc, Haas, and Tormach PathPilot."
        )
        sub.setObjectName("MutedLabel")
        title_box.addWidget(title)
        title_box.addWidget(sub)
        hdr.addLayout(title_box)
        hdr.addStretch()

        btn_reset = QPushButton("Reset Defaults")
        btn_reset.clicked.connect(self._on_reset_defaults)
        hdr.addWidget(btn_reset)
        layout.addLayout(hdr)

        # Active Machine / Controller / Unit Controls Card
        cfg_card = QFrame()
        cfg_card.setObjectName("Card")
        form = QFormLayout(cfg_card)
        form.setContentsMargins(16, 14, 16, 14)
        form.setSpacing(10)

        self.controller_combo = QComboBox()
        for prof in self._registry.list_all():
            self.controller_combo.addItem(f"{prof.name} [{prof.role}]", prof.id)
        self.controller_combo.currentIndexChanged.connect(self._emit_changes)

        self.machine_combo = QComboBox()
        for mt in MachineType:
            self.machine_combo.addItem(mt.label, mt.value)
        self.machine_combo.currentIndexChanged.connect(self._emit_changes)

        self.units_combo = QComboBox()
        for us in UnitSystem:
            self.units_combo.addItem(us.label, us.value)
        self.units_combo.currentIndexChanged.connect(self._emit_changes)

        self.ui_font_spin = QSpinBox()
        self.ui_font_spin.setRange(8, 15)
        self.ui_font_spin.setSuffix(" pt")
        self.ui_font_spin.valueChanged.connect(self._emit_changes)

        self.editor_font_spin = QSpinBox()
        self.editor_font_spin.setRange(9, 18)
        self.editor_font_spin.setSuffix(" pt")
        self.editor_font_spin.valueChanged.connect(self._emit_changes)

        self.safety_chk = QCheckBox("Show mandatory pre-machine safety verification banner on Dashboard")
        self.safety_chk.toggled.connect(self._emit_changes)

        form.addRow("Target CNC Controller:", self.controller_combo)
        form.addRow("Machine Configuration:", self.machine_combo)
        form.addRow("Default Units:", self.units_combo)
        form.addRow("UI Font Size (Barlow):", self.ui_font_spin)
        form.addRow("Editor Font Size (Consolas):", self.editor_font_spin)
        form.addRow("", self.safety_chk)
        layout.addWidget(cfg_card)

        # Profile Inspector Tabs
        self.tabs = QTabWidget()
        self.tab_overview = QTextBrowser()
        self.tab_commands = QTextBrowser()
        self.tab_macros = QTextBrowser()
        self.tab_sysvars = QTableWidget(0, 2)
        self.tab_sysvars.setHorizontalHeaderLabels(["System Variable", "Description"])
        self.tab_sysvars.verticalHeader().setVisible(False)
        self.tab_sysvars.setEditTriggers(QTableWidget.EditTrigger.NoEditTriggers)
        self.tab_sysvars.horizontalHeader().setStretchLastSection(True)
        self.tab_sysvars.setColumnWidth(0, 180)

        self.tabs.addTab(self.tab_overview, "Profile Overview & Post Notes")
        self.tabs.addTab(self.tab_commands, "Supported / Unsupported Commands")
        self.tabs.addTab(self.tab_macros, "Macro Dialect & Compatibility")
        self.tabs.addTab(self.tab_sysvars, "System Variables Map")
        self.tabs.setMinimumHeight(340)
        layout.addWidget(self.tabs)

        scroll.setWidget(content)
        outer = QVBoxLayout(self)
        outer.setContentsMargins(0, 0, 0, 0)
        outer.addWidget(scroll)

    def load_settings(self, settings: AppSettings, profile: ControllerProfile) -> None:
        self._loading = True
        self._current_settings = AppSettings(**settings.to_dict())

        idx_c = self.controller_combo.findData(settings.controller_id)
        if idx_c >= 0:
            self.controller_combo.setCurrentIndex(idx_c)
        idx_m = self.machine_combo.findData(settings.machine_type)
        if idx_m >= 0:
            self.machine_combo.setCurrentIndex(idx_m)
        idx_u = self.units_combo.findData(settings.unit_system)
        if idx_u >= 0:
            self.units_combo.setCurrentIndex(idx_u)

        self.ui_font_spin.setValue(settings.ui_font_size)
        self.editor_font_spin.setValue(settings.editor_font_size)
        self.safety_chk.setChecked(settings.show_safety_banner)

        self._render_profile_details(profile)
        self._loading = False

    def _emit_changes(self) -> None:
        if self._loading:
            return
        updated = AppSettings(
            controller_id=str(self.controller_combo.currentData()),
            machine_type=str(self.machine_combo.currentData()),
            unit_system=str(self.units_combo.currentData()),
            ui_font_size=int(self.ui_font_spin.value()),
            editor_font_size=int(self.editor_font_spin.value()),
            show_safety_banner=bool(self.safety_chk.isChecked()),
            window_width=self._current_settings.window_width,
            window_height=self._current_settings.window_height,
        )
        self._current_settings = updated
        self._on_settings_changed(updated)

    def _render_profile_details(self, p: ControllerProfile) -> None:
        machines_str = ", ".join(m.label for m in p.supported_machines)
        syntax_li = "".join(f"<li>{s}</li>" for s in p.syntax_differences)
        post_li = "".join(f"<li>{s}</li>" for s in p.postprocessor_notes)
        self.tab_overview.setHtml(
            f"<h3 style='color:#22D3EE;'>{p.name} — {p.dialect_family}</h3>"
            f"<p><b>Vendor:</b> {p.vendor} &nbsp;|&nbsp; <b>Role:</b> {p.role} &nbsp;|&nbsp; <b>Machines:</b> {machines_str}</p>"
            f"<p><b>Program Format:</b> {p.program_number_format}</p>"
            f"<p><b>Comment Syntax:</b> {p.comment_syntax}</p>"
            f"<p><b>Decimal Rule:</b> {p.decimal_point_rule}</p>"
            f"<p><b>Tool Change Behavior:</b> {p.tool_change_behavior}</p>"
            f"<p><b>Work Offsets:</b> {', '.join(p.work_offsets)}</p>"
            f"<p><b>Tool Offset Behavior:</b> {p.tool_offset_behavior}</p>"
            f"<p><b>Canned Cycles:</b> {p.canned_cycles_notes}</p>"
            f"<h4 style='color:#38BDF8;'>Key Syntax Differences</h4><ul>{syntax_li}</ul>"
            f"<h4 style='color:#38BDF8;'>Postprocessor & Setup Notes</h4><ul>{post_li}</ul>"
            f"<p style='color:#F59E0B;'><b>Verification Requirement:</b> {p.verification_warning}</p>"
        )

        mill_codes = ", ".join(p.supported_mill_gcodes) if p.supported_mill_gcodes else "None"
        lathe_codes = ", ".join(p.supported_lathe_gcodes) if p.supported_lathe_gcodes else "Not applicable to this machine profile"
        mcodes = ", ".join(p.supported_mcodes)
        unsup_li = "".join(f"<li>{u}</li>" for u in p.unsupported_or_incompatible)
        self.tab_commands.setHtml(
            f"<h4 style='color:#10B981;'>Supported Milling G-Codes</h4><p>{mill_codes}</p>"
            f"<h4 style='color:#10B981;'>Supported Turning G-Codes</h4><p>{lathe_codes}</p>"
            f"<h4 style='color:#10B981;'>Supported M-Codes</h4><p>{mcodes}</p>"
            f"<h4 style='color:#EF4444;'>Unsupported / Incompatible Behavior</h4><ul>{unsup_li}</ul>"
        )

        cap_li = "".join(f"<li>{c}</li>" for c in p.macro_capabilities)
        lim_li = "".join(f"<li>{l}</li>" for l in p.macro_limitations)
        self.tab_macros.setHtml(
            f"<h3 style='color:#22D3EE;'>{p.macro_dialect}</h3>"
            f"<h4 style='color:#10B981;'>Supported Macro Capabilities</h4><ul>{cap_li}</ul>"
            f"<h4 style='color:#F59E0B;'>Limitations & Controller Warnings</h4><ul>{lim_li}</ul>"
        )

        self.tab_sysvars.setRowCount(len(p.system_variables_map))
        for row, (var, desc) in enumerate(p.system_variables_map.items()):
            self.tab_sysvars.setItem(row, 0, QTableWidgetItem(var))
            self.tab_sysvars.setItem(row, 1, QTableWidgetItem(desc))
