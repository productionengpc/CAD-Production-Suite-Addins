"""End-to-end PySide6 GUI smoke tests visiting all 14 navigation views."""

from __future__ import annotations

from pathlib import Path

import pytest
from PySide6.QtWidgets import QApplication

from manual_gcode_studio.core.models import NAV_SECTIONS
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


def test_all_14_views_navigate_and_interact_cleanly(qapp: QApplication, tmp_path: Path) -> None:
    mgr = SettingsManager(path=tmp_path / "full_ui.json")
    win = MainWindow(settings_manager=mgr)

    for sec in NAV_SECTIONS:
        win.navigate_to(sec.key)
        qapp.processEvents()

    # Verify Macro Studio ran Project 1 and populated watch table
    win.navigate_to("macros")
    assert win.macro_view.watch_table.rowCount() >= 4
    assert win.macro_view.trace_table.rowCount() >= 4

    # Verify Optimization table populated
    win.navigate_to("optimization")
    assert win.optimization_view.table.item(0, 1) is not None

    # Verify Reference search filters rows
    win.navigate_to("reference")
    total_rows = win.reference_view.table.rowCount()
    win.reference_view.search.setText("G71")
    assert 0 < win.reference_view.table.rowCount() < total_rows

    win.close()
