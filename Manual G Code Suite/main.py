"""Entry point for Manual G-Code Studio (PySide6 Windows Desktop Application)."""

from __future__ import annotations

import sys
from pathlib import Path

SRC_DIR = Path(__file__).resolve().parent / "src"
if str(SRC_DIR) not in sys.path:
    sys.path.insert(0, str(SRC_DIR))

from PySide6.QtWidgets import QApplication

from manual_gcode_studio import __app_name__
from manual_gcode_studio.core.settings import SettingsManager
from manual_gcode_studio.ui.main_window import MainWindow
from manual_gcode_studio.ui.theme import apply_dark_theme


def main() -> int:
    app = QApplication(sys.argv)
    app.setApplicationName(__app_name__)

    settings_mgr = SettingsManager()
    settings = settings_mgr.load()
    apply_dark_theme(app, base_pt=settings.ui_font_size)

    window = MainWindow(settings_manager=settings_mgr)
    window.show()
    return app.exec()


if __name__ == "__main__":
    raise SystemExit(main())
