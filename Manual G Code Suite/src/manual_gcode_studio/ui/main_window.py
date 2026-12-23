"""Main Application Window for Manual G-Code Studio (Complete 14-Module Suite)."""

from __future__ import annotations

from typing import Dict

from PySide6.QtCore import Qt
from PySide6.QtWidgets import (
    QApplication,
    QComboBox,
    QFrame,
    QHBoxLayout,
    QLabel,
    QListWidget,
    QListWidgetItem,
    QMainWindow,
    QSplitter,
    QStackedWidget,
    QStatusBar,
    QVBoxLayout,
    QWidget,
)

from manual_gcode_studio import __app_name__, __version__
from manual_gcode_studio.controllers.registry import ControllerRegistry, get_default_registry
from manual_gcode_studio.core.models import AppSettings, MachineType, NAV_SECTIONS, UnitSystem
from manual_gcode_studio.core.settings import SettingsManager
from manual_gcode_studio.ui.theme import apply_dark_theme
from manual_gcode_studio.ui.views.calculators_view import CalculatorsView
from manual_gcode_studio.ui.views.challenges_view import DrawingChallengesView
from manual_gcode_studio.ui.views.dashboard_view import DashboardView
from manual_gcode_studio.ui.views.editor_sim_view import EditorSimulatorView
from manual_gcode_studio.ui.views.fusion_view import FusionToManualView
from manual_gcode_studio.ui.views.learning_view import LearningCenterView
from manual_gcode_studio.ui.views.library_view import ProgramLibraryView
from manual_gcode_studio.ui.views.macro_view import MacroProgrammingView
from manual_gcode_studio.ui.views.operations_view import OperationsWorkbenchView
from manual_gcode_studio.ui.views.optimization_view import ProductionOptimizationView
from manual_gcode_studio.ui.views.reference_view import ReferenceView
from manual_gcode_studio.ui.views.settings_view import ControllerSettingsView


class MainWindow(QMainWindow):
    """Complete Industrial PySide6 Desktop Shell hosting all 14 live CNC modules."""

    def __init__(
        self,
        settings_manager: SettingsManager | None = None,
        controller_registry: ControllerRegistry | None = None,
        parent: QWidget | None = None,
    ) -> None:
        super().__init__(parent)
        self.settings_manager = settings_manager or SettingsManager()
        self.registry = controller_registry or get_default_registry()
        self.settings: AppSettings = self.settings_manager.load()
        self._syncing_topbar = False

        self.setWindowTitle(f"{__app_name__} — v{__version__}")
        self.resize(self.settings.window_width, self.settings.window_height)
        self.setMinimumSize(1080, 680)

        self._nav_index_by_key: Dict[str, int] = {}
        self._build_ui()
        self._apply_current_state()
        self.navigate_to("dashboard")

    def _build_ui(self) -> None:
        root = QWidget()
        root_layout = QVBoxLayout(root)
        root_layout.setContentsMargins(0, 0, 0, 0)
        root_layout.setSpacing(0)

        # ---- Top Bar ----
        topbar = QFrame()
        topbar.setObjectName("TopBar")
        topbar.setFixedHeight(52)
        tb = QHBoxLayout(topbar)
        tb.setContentsMargins(14, 6, 14, 6)
        tb.setSpacing(10)

        brand = QLabel("MANUAL G-CODE STUDIO")
        brand.setObjectName("AppTitle")
        ver_lbl = QLabel(f"v{__version__}")
        ver_lbl.setObjectName("MutedLabel")
        tb.addWidget(brand)
        tb.addWidget(ver_lbl)
        tb.addStretch()

        tb.addWidget(QLabel("Controller:"))
        self.top_controller_combo = QComboBox()
        self.top_controller_combo.setMinimumWidth(220)
        for prof in self.registry.list_all():
            self.top_controller_combo.addItem(prof.name, prof.id)
        self.top_controller_combo.currentIndexChanged.connect(self._on_topbar_changed)
        tb.addWidget(self.top_controller_combo)

        tb.addWidget(QLabel("Machine:"))
        self.top_machine_combo = QComboBox()
        self.top_machine_combo.setMinimumWidth(165)
        for mt in MachineType:
            self.top_machine_combo.addItem(mt.label, mt.value)
        self.top_machine_combo.currentIndexChanged.connect(self._on_topbar_changed)
        tb.addWidget(self.top_machine_combo)

        tb.addWidget(QLabel("Units:"))
        self.top_units_combo = QComboBox()
        self.top_units_combo.setMinimumWidth(145)
        for us in UnitSystem:
            self.top_units_combo.addItem(us.label, us.value)
        self.top_units_combo.currentIndexChanged.connect(self._on_topbar_changed)
        tb.addWidget(self.top_units_combo)

        root_layout.addWidget(topbar)

        # ---- Main Resizable Splitter ----
        self.splitter = QSplitter(Qt.Orientation.Horizontal)

        sidebar = QFrame()
        sidebar.setObjectName("Sidebar")
        sidebar.setMinimumWidth(205)
        sidebar.setMaximumWidth(300)
        sb_layout = QVBoxLayout(sidebar)
        sb_layout.setContentsMargins(6, 10, 6, 10)
        sb_layout.setSpacing(6)

        nav_hdr = QLabel("  NAVIGATION")
        nav_hdr.setObjectName("SectionHeading")
        sb_layout.addWidget(nav_hdr)

        self.nav_list = QListWidget()
        self.nav_list.setObjectName("NavList")
        self.nav_list.currentRowChanged.connect(self._on_nav_row_changed)
        sb_layout.addWidget(self.nav_list)

        self.stack = QStackedWidget()

        # Instantiate all live module views
        self.dashboard_view = DashboardView(on_open_settings=lambda: self.navigate_to("controller_settings"))
        self.editor_sim_view = EditorSimulatorView(get_settings=lambda: self.settings)
        self.learning_view = LearningCenterView(on_load_in_simulator=self.open_code_in_editor)
        self.milling_view = OperationsWorkbenchView(MachineType.MILL_3AXIS, on_load_in_simulator=self.open_code_in_editor)
        self.turning_view = OperationsWorkbenchView(MachineType.LATHE_2AXIS, on_load_in_simulator=self.open_code_in_editor)
        self.macro_view = MacroProgrammingView(
            get_settings=lambda: self.settings,
            on_send_to_editor=lambda code: self.open_code_in_editor(code, MachineType.MILL_3AXIS),
        )
        self.fusion_view = FusionToManualView(on_load_in_simulator=self.open_code_in_editor)
        self.challenges_view = DrawingChallengesView(get_settings=lambda: self.settings)
        self.library_view = ProgramLibraryView(on_load_in_simulator=self.open_code_in_editor)
        self.optimization_view = ProductionOptimizationView(
            get_settings=lambda: self.settings,
            get_editor_code=self.editor_sim_view.get_code,
        )
        self.calculators_view = CalculatorsView(get_settings=lambda: self.settings)
        self.reference_view = ReferenceView(get_settings=lambda: self.settings)
        self.settings_view = ControllerSettingsView(
            registry=self.registry,
            on_settings_changed=self.update_settings,
            on_reset_defaults=self.reset_settings,
        )

        # Map all 14 navigation sections to their live widgets
        view_map: Dict[str, QWidget] = {
            "dashboard": self.dashboard_view,
            "learning_center": self.learning_view,
            "milling": self.milling_view,
            "turning": self.turning_view,
            "editor": self.editor_sim_view,
            "simulator": self.editor_sim_view,
            "macros": self.macro_view,
            "fusion_to_manual": self.fusion_view,
            "drawing_challenges": self.challenges_view,
            "program_library": self.library_view,
            "optimization": self.optimization_view,
            "calculators": self.calculators_view,
            "reference": self.reference_view,
            "controller_settings": self.settings_view,
        }

        self._widget_by_row: Dict[int, QWidget] = {}
        self._key_by_row: Dict[int, str] = {}
        added_widgets: Dict[int, int] = {}

        for idx, section in enumerate(NAV_SECTIONS):
            item = QListWidgetItem(section.title)
            item.setData(Qt.ItemDataRole.UserRole, section.key)
            self.nav_list.addItem(item)
            self._nav_index_by_key[section.key] = idx
            w = view_map[section.key]
            self._widget_by_row[idx] = w
            self._key_by_row[idx] = section.key
            if id(w) not in added_widgets:
                added_widgets[id(w)] = self.stack.addWidget(w)

        self.splitter.addWidget(sidebar)
        self.splitter.addWidget(self.stack)
        self.splitter.setStretchFactor(0, 0)
        self.splitter.setStretchFactor(1, 1)
        self.splitter.setSizes([225, 1155])

        root_layout.addWidget(self.splitter, 1)
        self.setCentralWidget(root)

        self.status_bar = QStatusBar()
        self.setStatusBar(self.status_bar)

    def navigate_to(self, section_key: str) -> None:
        idx = self._nav_index_by_key.get(section_key)
        if idx is not None:
            self.nav_list.setCurrentRow(idx)

    def open_code_in_editor(self, code: str, machine: MachineType) -> None:
        if self.settings.machine_type != machine.value:
            self.settings.machine_type = machine.value
            self.settings_manager.save(self.settings)
            self._apply_current_state()
        self.editor_sim_view.load_code(code)
        self.navigate_to("editor")

    def _on_nav_row_changed(self, row: int) -> None:
        w = self._widget_by_row.get(row)
        if w is not None:
            self.stack.setCurrentWidget(w)
            if self._key_by_row.get(row) == "simulator":
                self.editor_sim_view.sim_tabs.setCurrentWidget(self.editor_sim_view.stock3d)
                self.editor_sim_view.run_simulation()

    def _on_topbar_changed(self) -> None:
        if self._syncing_topbar:
            return
        updated = AppSettings(
            controller_id=str(self.top_controller_combo.currentData()),
            machine_type=str(self.top_machine_combo.currentData()),
            unit_system=str(self.top_units_combo.currentData()),
            ui_font_size=self.settings.ui_font_size,
            editor_font_size=self.settings.editor_font_size,
            show_safety_banner=self.settings.show_safety_banner,
            window_width=self.width(),
            window_height=self.height(),
        )
        self.update_settings(updated)

    def update_settings(self, new_settings: AppSettings) -> None:
        old_font = self.settings.ui_font_size
        self.settings = new_settings
        self.settings_manager.save(self.settings)
        if new_settings.ui_font_size != old_font:
            app = QApplication.instance()
            if isinstance(app, QApplication):
                apply_dark_theme(app, base_pt=new_settings.ui_font_size)
        self._apply_current_state()

    def reset_settings(self) -> None:
        self.settings = self.settings_manager.reset_defaults()
        app = QApplication.instance()
        if isinstance(app, QApplication):
            apply_dark_theme(app, base_pt=self.settings.ui_font_size)
        self._apply_current_state()

    def _apply_current_state(self) -> None:
        profile = self.registry.get(self.settings.controller_id)
        machine = MachineType(self.settings.machine_type)
        units = UnitSystem(self.settings.unit_system)

        self._syncing_topbar = True
        idx_c = self.top_controller_combo.findData(profile.id)
        if idx_c >= 0:
            self.top_controller_combo.setCurrentIndex(idx_c)
        idx_m = self.top_machine_combo.findData(machine.value)
        if idx_m >= 0:
            self.top_machine_combo.setCurrentIndex(idx_m)
        idx_u = self.top_units_combo.findData(units.value)
        if idx_u >= 0:
            self.top_units_combo.setCurrentIndex(idx_u)
        self._syncing_topbar = False

        self.dashboard_view.refresh_state(self.settings, profile)
        self.settings_view.load_settings(self.settings, profile)
        self.editor_sim_view.apply_font_size(self.settings.editor_font_size)
        self.editor_sim_view.run_simulation()
        self.calculators_view.recalculate_all()
        self.reference_view.refresh_table()

        self.status_bar.showMessage(
            f"Controller: {profile.name}  |  Dialect: {profile.macro_dialect}  |  "
            f"Machine: {machine.label}  |  Units: {units.label}  |  "
            f"Educational & Simulation Tool — Verify on Machine Before Cutting"
        )

    def closeEvent(self, event) -> None:  # type: ignore[override]
        self.settings.window_width = self.width()
        self.settings.window_height = self.height()
        self.settings_manager.save(self.settings)
        super().closeEvent(event)
