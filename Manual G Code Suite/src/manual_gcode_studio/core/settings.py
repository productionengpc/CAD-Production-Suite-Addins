"""Local-first JSON persistence for Manual G-Code Studio settings."""

from __future__ import annotations

import json
from pathlib import Path
from typing import Optional

from .models import AppSettings, MachineType, UnitSystem


DEFAULT_CONFIG_DIR = Path.home() / ".manual_gcode_studio"
DEFAULT_SETTINGS_PATH = DEFAULT_CONFIG_DIR / "settings.json"


class SettingsManager:
    """Loads, validates, and atomically saves AppSettings to local disk."""

    def __init__(self, path: Optional[Path] = None) -> None:
        self.path = path or DEFAULT_SETTINGS_PATH
        self._settings = AppSettings()

    @property
    def settings(self) -> AppSettings:
        return self._settings

    def load(self) -> AppSettings:
        if not self.path.exists():
            self._settings = AppSettings()
            return self._settings
        try:
            raw = json.loads(self.path.read_text(encoding="utf-8"))
            if not isinstance(raw, dict):
                self._settings = AppSettings()
                return self._settings
            loaded = AppSettings.from_dict(raw)
            self._settings = self._sanitize(loaded)
        except (OSError, json.JSONDecodeError, TypeError, ValueError):
            self._settings = AppSettings()
        return self._settings

    def save(self, settings: Optional[AppSettings] = None) -> None:
        if settings is not None:
            self._settings = self._sanitize(settings)
        self.path.parent.mkdir(parents=True, exist_ok=True)
        tmp_path = self.path.with_suffix(".json.tmp")
        tmp_path.write_text(
            json.dumps(self._settings.to_dict(), indent=2),
            encoding="utf-8",
        )
        tmp_path.replace(self.path)

    def reset_defaults(self) -> AppSettings:
        self._settings = AppSettings()
        self.save()
        return self._settings

    @staticmethod
    def _sanitize(s: AppSettings) -> AppSettings:
        valid_machines = {m.value for m in MachineType}
        valid_units = {u.value for u in UnitSystem}
        if s.machine_type not in valid_machines:
            s.machine_type = MachineType.MILL_3AXIS.value
        if s.unit_system not in valid_units:
            s.unit_system = UnitSystem.METRIC.value
        s.ui_font_size = max(8, min(16, int(s.ui_font_size)))
        s.editor_font_size = max(8, min(20, int(s.editor_font_size)))
        s.window_width = max(1024, int(s.window_width))
        s.window_height = max(640, int(s.window_height))
        return s
