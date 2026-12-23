"""Automated tests for v1.1.0 upgrades: G41/G42 offset preview, collision zones, setup sheet, and macro breakpoints."""

from __future__ import annotations

from pathlib import Path

import pytest
from PySide6.QtWidgets import QApplication

from manual_gcode_studio.controllers.registry import get_default_registry
from manual_gcode_studio.core.models import MachineType
from manual_gcode_studio.core.settings import SettingsManager
from manual_gcode_studio.core.setup_sheet import export_setup_sheet
from manual_gcode_studio.core.tool_table import KeepOutZone, ToolEntry
from manual_gcode_studio.execution.engine import execute_program
from manual_gcode_studio.ui.main_window import MainWindow
from manual_gcode_studio.ui.theme import apply_dark_theme


def test_g41_generates_true_compensated_offset_path() -> None:
    code = (
        "G90 G94 G17 G40 G80 G21\n"
        "T01 M06\n"
        "S3000 M03\n"
        "G54 G00 X0. Y0.\n"
        "G43 H01 Z50.\n"
        "G00 Z2.\n"
        "G01 Z-2. F150.\n"
        "G41 D01 G01 X50. Y0. F400.\n"
        "G40 G01 X60. Y0.\n"
        "M30\n"
    )
    tt = {1: ToolEntry(1, "10mm Endmill", diameter=10.0, wear_radius=0.0)}
    res = execute_program(code, machine=MachineType.MILL_3AXIS, tool_table=tt)
    comp_segs = [s for s in res.segments if s.compensated_points]
    assert len(comp_segs) >= 1
    # Moving +X from (0,0) to (50,0) with G41 (left) and R=5mm offsets Y to +5.0mm
    cx, cy, _ = comp_segs[0].compensated_points[0]
    assert abs(cy - 5.0) < 1e-4


def test_mill_fixture_clamp_and_lathe_chuck_collisions() -> None:
    mill_code = (
        "G90 G94 G17 G40 G80 G21\n"
        "T01 M06\nS3000 M03\nG54 G00 X0. Y25.\nG43 H01 Z50.\n"
        "G00 Z5.\nG01 X40. Y25. F400.\nM30\n"
    )
    clamp = [KeepOutZone("Center Clamp", "mill_clamp", x_min=30.0, x_max=50.0, y_min=15.0, y_max=35.0, z_max=15.0)]
    m_res = execute_program(mill_code, machine=MachineType.MILL_3AXIS, keep_out_zones=clamp)
    assert any(d.code == "FIXTURE_COLLISION" for d in m_res.diagnostics)

    lathe_code = (
        "G18 G40 G99 G21\nT0101\nG50 S2400\nG96 S180 M03\n"
        "G00 X40. Z2.\nG01 Z-60. F0.2\nM30\n"
    )
    chuck = [KeepOutZone("3-Jaw Chuck", "lathe_chuck", z_max_chuck=-55.0, od_max_chuck=120.0)]
    l_res = execute_program(lathe_code, machine=MachineType.LATHE_2AXIS, keep_out_zones=chuck)
    assert any(d.code == "CHUCK_COLLISION" for d in l_res.diagnostics)


def test_setup_sheet_html_export(tmp_path: Path) -> None:
    code = "G90 G21 G17\nT01 M06\nS3000 M03\nG54 G00 X0. Y0.\nG43 H01 Z50.\nG01 Z-2. F200.\nG01 X40. F500.\nM30\n"
    res = execute_program(code, machine=MachineType.MILL_3AXIS)
    prof = get_default_registry().get("fanuc_iso")
    out_file = export_setup_sheet(tmp_path / "sheet.html", "EV Motor Bracket", code, res, prof)
    assert out_file.exists()
    content = out_file.read_text(encoding="utf-8")
    assert "Barlow" in content
    assert "EV Motor Bracket" in content
    assert "MANDATORY PRE-MACHINE SAFETY CHECKLIST" in content


def test_macro_breakpoint_stepping_ui(tmp_path: Path) -> None:
    app = QApplication.instance() or QApplication([])
    apply_dark_theme(app, base_pt=10)
    win = MainWindow(settings_manager=SettingsManager(path=tmp_path / "bp.json"))
    win.navigate_to("macros")
    mv = win.macro_view
    mv.debug_reset()
    assert mv.watch_table.rowCount() == 0
    mv.debug_step()
    assert mv.watch_table.rowCount() >= 1
    mv.bp_spin.setValue(14)  # WHILE loop line in Project 1
    mv.debug_continue_to_breakpoint()
    assert mv._debug_idx >= 1
    win.close()


def test_interactive_explainer_snippets_and_segment_click(tmp_path: Path) -> None:
    app = QApplication.instance() or QApplication([])
    apply_dark_theme(app, base_pt=10)
    win = MainWindow(settings_manager=SettingsManager(path=tmp_path / "inter.json"))
    win.navigate_to("editor")
    ev = win.editor_sim_view

    # Trigger snippet insert
    before_len = len(ev.get_code())
    ev._insert_snippet("G01 X50. F400.\n")
    assert len(ev.get_code()) > before_len

    # Trigger live line explainer
    ev._update_line_explainer()
    assert "Line" in ev.line_explainer.text()

    # Trigger backplot segment click -> updates playback step & highlights line
    ev.backplot._on_segment_clicked(0)
    assert ev.backplot.canvas.current_step == 1
    win.close()
