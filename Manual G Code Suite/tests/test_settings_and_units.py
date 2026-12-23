"""Unit tests for core SettingsManager and Metric/Imperial unit conversions."""

from __future__ import annotations

from pathlib import Path

from manual_gcode_studio.core.models import AppSettings, MachineType, UnitSystem
from manual_gcode_studio.core.settings import SettingsManager
from manual_gcode_studio.core.units import (
    convert_length,
    convert_surface_speed,
    format_feed,
    format_length,
    format_surface_speed,
    to_imperial_length,
    to_metric_length,
)


def test_settings_default_and_roundtrip(tmp_path: Path) -> None:
    cfg_path = tmp_path / "settings.json"
    mgr = SettingsManager(path=cfg_path)
    default = mgr.load()
    assert default.controller_id == "fanuc_iso"
    assert default.machine_type == MachineType.MILL_3AXIS.value
    assert default.unit_system == UnitSystem.METRIC.value

    updated = AppSettings(
        controller_id="tormach_1100mx_pathpilot",
        machine_type=MachineType.MILL_3AXIS.value,
        unit_system=UnitSystem.IMPERIAL.value,
        ui_font_size=12,
        editor_font_size=13,
        show_safety_banner=False,
    )
    mgr.save(updated)
    assert cfg_path.exists()

    mgr2 = SettingsManager(path=cfg_path)
    reloaded = mgr2.load()
    assert reloaded.controller_id == "tormach_1100mx_pathpilot"
    assert reloaded.unit_system == UnitSystem.IMPERIAL.value
    assert reloaded.ui_font_size == 12
    assert reloaded.show_safety_banner is False


def test_settings_handles_corrupt_json(tmp_path: Path) -> None:
    cfg_path = tmp_path / "bad.json"
    cfg_path.write_text("{not valid json", encoding="utf-8")
    mgr = SettingsManager(path=cfg_path)
    loaded = mgr.load()
    assert loaded.controller_id == "fanuc_iso"
    assert loaded.unit_system == UnitSystem.METRIC.value


def test_settings_reset_defaults(tmp_path: Path) -> None:
    cfg_path = tmp_path / "reset.json"
    mgr = SettingsManager(path=cfg_path)
    mgr.save(AppSettings(controller_id="haas_ngc", unit_system=UnitSystem.IMPERIAL.value))
    reset = mgr.reset_defaults()
    assert reset.controller_id == "fanuc_iso"
    assert reset.unit_system == UnitSystem.METRIC.value


def test_unit_conversions_and_formatting() -> None:
    assert abs(to_metric_length(1.0, UnitSystem.IMPERIAL) - 25.4) < 1e-6
    assert abs(to_imperial_length(25.4, UnitSystem.METRIC) - 1.0) < 1e-6
    assert abs(convert_length(50.8, UnitSystem.METRIC, UnitSystem.IMPERIAL) - 2.0) < 1e-6
    assert abs(convert_surface_speed(100.0, UnitSystem.IMPERIAL, UnitSystem.METRIC) - 30.48) < 1e-6

    assert format_length(12.5, UnitSystem.METRIC) == "12.500 mm"
    assert format_length(0.5, UnitSystem.IMPERIAL) == "0.5000 in"
    assert format_feed(450.0, UnitSystem.METRIC) == "450.0 mm/min"
    assert format_feed(0.2, UnitSystem.METRIC, per_rev=True) == "0.200 mm/rev"
    assert format_surface_speed(180.0, UnitSystem.METRIC) == "180.0 m/min"
    assert format_surface_speed(600.0, UnitSystem.IMPERIAL) == "600.0 SFM"
