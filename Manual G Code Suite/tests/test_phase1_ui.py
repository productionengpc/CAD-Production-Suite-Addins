"""PySide6 UI tests for Phase 1 Foundation (MainWindow, Navigation, Dashboard, Controller Settings)."""

from __future__ import annotations

from pathlib import Path

import pytest
from PySide6.QtWidgets import QApplication

from manual_gcode_studio.core.models import MachineType, NAV_SECTIONS, UnitSystem
from manual_gcode_studio.core.settings import SettingsManager
from manual_gcode_studio.ui.main_window import MainWindow
from manual_gcode_studio.ui.theme import apply_dark_theme


@pytest.fixture(scope="module")
def qapp() -> QApplication:
    app = QApplication.instance()
    if app is None:
        app = QApplication([])
    apply_dark_theme(app, base_pt=10)
    return app


def test_main_window_launches_with_all_14_nav_sections(qapp: QApplication, tmp_path: Path) -> None:
    mgr = SettingsManager(path=tmp_path / "ui_settings.json")
    win = MainWindow(settings_manager=mgr)
    assert win.nav_list.count() == len(NAV_SECTIONS) == 14
    assert win.stack.count() >= 13
    assert win.stack.currentWidget() is win.dashboard_view
    win.close()


def test_navigation_and_controller_switching_persists(qapp: QApplication, tmp_path: Path) -> None:
    cfg_path = tmp_path / "persist.json"
    mgr = SettingsManager(path=cfg_path)
    win = MainWindow(settings_manager=mgr)

    # Navigate to Controller Settings
    win.navigate_to("controller_settings")
    assert win.stack.currentWidget() is win.settings_view

    # Switch to Tormach 1100MX PathPilot & Imperial units from top bar
    idx_pp = win.top_controller_combo.findData("tormach_1100mx_pathpilot")
    assert idx_pp >= 0
    win.top_controller_combo.setCurrentIndex(idx_pp)

    idx_imp = win.top_units_combo.findData(UnitSystem.IMPERIAL.value)
    assert idx_imp >= 0
    win.top_units_combo.setCurrentIndex(idx_imp)

    assert win.settings.controller_id == "tormach_1100mx_pathpilot"
    assert win.settings.unit_system == UnitSystem.IMPERIAL.value
    assert "Tormach 1100MX" in win.dashboard_view.card_controller_val.text()
    assert "G20" in win.dashboard_view.card_units_val.text()

    # Check machine compatibility notice when Lathe selected with Tormach 1100MX
    idx_lathe = win.top_machine_combo.findData(MachineType.LATHE_2AXIS.value)
    win.top_machine_combo.setCurrentIndex(idx_lathe)
    assert "NOT supported" in win.dashboard_view.compat_body.text()

    win.close()

    # Verify persistence on disk
    reloaded = SettingsManager(path=cfg_path).load()
    assert reloaded.controller_id == "tormach_1100mx_pathpilot"
    assert reloaded.unit_system == UnitSystem.IMPERIAL.value


def test_upcoming_phase_section_shows_roadmap_and_returns_to_dashboard(qapp: QApplication, tmp_path: Path) -> None:
    mgr = SettingsManager(path=tmp_path / "nav.json")
    win = MainWindow(settings_manager=mgr)
    win.navigate_to("macros")
    assert win.stack.currentWidget() is not win.dashboard_view
    win.navigate_to("dashboard")
    assert win.stack.currentWidget() is win.dashboard_view
    win.close()
