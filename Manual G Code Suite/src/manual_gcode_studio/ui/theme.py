"""Dark Industrial Theme and Barlow Font Configuration for PySide6."""

from __future__ import annotations

from PySide6.QtGui import QFont, QFontDatabase
from PySide6.QtWidgets import QApplication

# Industrial CAD / CNC Dark Palette
BG_BASE = "#0D1117"
BG_SURFACE = "#141B24"
BG_CARD = "#1A2330"
BG_ELEVATED = "#222E3E"
BORDER_SUBTLE = "#283546"
BORDER_FOCUS = "#38BDF8"

TEXT_PRIMARY = "#E6EDF3"
TEXT_SECONDARY = "#94A3B8"
TEXT_MUTED = "#64748B"

ACCENT_CYAN = "#22D3EE"
ACCENT_BLUE = "#38BDF8"
ACCENT_GREEN = "#10B981"
ACCENT_AMBER = "#F59E0B"
ACCENT_RED = "#EF4444"


def resolve_barlow_family() -> str:
    """Select Barlow if installed on Windows, falling back cleanly to Segoe UI."""
    families = set(QFontDatabase.families())
    for candidate in ("Barlow", "Barlow Medium", "Segoe UI"):
        if candidate in families:
            return candidate
    return "Segoe UI"


def build_stylesheet(font_family: str, base_pt: int = 10) -> str:
    return f"""
    QWidget {{
        background-color: {BG_BASE};
        color: {TEXT_PRIMARY};
        font-family: "{font_family}";
        font-size: {base_pt}pt;
    }}

    QMainWindow {{
        background-color: {BG_BASE};
    }}

    QFrame#TopBar {{
        background-color: {BG_SURFACE};
        border-bottom: 1px solid {BORDER_SUBTLE};
    }}

    QFrame#Sidebar {{
        background-color: {BG_SURFACE};
        border-right: 1px solid {BORDER_SUBTLE};
    }}

    QFrame#Card {{
        background-color: {BG_CARD};
        border: 1px solid {BORDER_SUBTLE};
        border-radius: 6px;
    }}

    QFrame#SafetyBanner {{
        background-color: #241A0E;
        border: 1px solid #92400E;
        border-radius: 6px;
    }}

    QLabel {{
        background: transparent;
    }}

    QLabel#AppTitle {{
        color: {ACCENT_CYAN};
        font-size: {base_pt + 4}pt;
        font-weight: 700;
        letter-spacing: 0.5px;
    }}

    QLabel#PageTitle {{
        color: {TEXT_PRIMARY};
        font-size: {base_pt + 5}pt;
        font-weight: 700;
    }}

    QLabel#SectionHeading {{
        color: {ACCENT_CYAN};
        font-size: {base_pt + 1}pt;
        font-weight: 700;
        letter-spacing: 0.4px;
    }}

    QLabel#MutedLabel {{
        color: {TEXT_SECONDARY};
        font-size: {base_pt - 1}pt;
    }}

    QLabel#WarningText {{
        color: #FCD34D;
        font-size: {base_pt - 1}pt;
    }}

    QListWidget#NavList {{
        background-color: {BG_SURFACE};
        border: none;
        outline: none;
        padding: 6px;
    }}

    QListWidget#NavList::item {{
        color: {TEXT_SECONDARY};
        padding: 7px 10px;
        border-radius: 4px;
        margin: 1px 0px;
    }}

    QListWidget#NavList::item:hover {{
        background-color: {BG_CARD};
        color: {TEXT_PRIMARY};
    }}

    QListWidget#NavList::item:selected {{
        background-color: #16324A;
        color: {ACCENT_CYAN};
        font-weight: 700;
        border-left: 3px solid {ACCENT_CYAN};
    }}

    QPushButton {{
        background-color: {BG_ELEVATED};
        color: {TEXT_PRIMARY};
        border: 1px solid {BORDER_SUBTLE};
        border-radius: 4px;
        padding: 6px 12px;
        font-weight: 600;
    }}

    QPushButton:hover {{
        background-color: #2C3B4F;
        border-color: {BORDER_FOCUS};
    }}

    QPushButton#PrimaryButton {{
        background-color: #0284C7;
        color: #FFFFFF;
        border: 1px solid #0EA5E9;
    }}

    QPushButton#PrimaryButton:hover {{
        background-color: #0EA5E9;
    }}

    QComboBox, QSpinBox {{
        background-color: {BG_BASE};
        color: {TEXT_PRIMARY};
        border: 1px solid {BORDER_SUBTLE};
        border-radius: 4px;
        padding: 4px 8px;
        min-height: 24px;
    }}

    QComboBox:focus, QSpinBox:focus {{
        border-color: {BORDER_FOCUS};
    }}

    QComboBox QAbstractItemView {{
        background-color: {BG_CARD};
        color: {TEXT_PRIMARY};
        selection-background-color: #16324A;
        selection-color: {ACCENT_CYAN};
        border: 1px solid {BORDER_SUBTLE};
    }}

    QCheckBox {{
        background: transparent;
        spacing: 6px;
    }}

    QTableWidget {{
        background-color: {BG_BASE};
        alternate-background-color: {BG_SURFACE};
        gridline-color: {BORDER_SUBTLE};
        border: 1px solid {BORDER_SUBTLE};
        border-radius: 4px;
    }}

    QHeaderView::section {{
        background-color: {BG_ELEVATED};
        color: {ACCENT_CYAN};
        padding: 6px 8px;
        border: none;
        border-bottom: 1px solid {BORDER_SUBTLE};
        font-weight: 700;
    }}

    QTextBrowser, QPlainTextEdit {{
        background-color: {BG_BASE};
        color: {TEXT_PRIMARY};
        border: 1px solid {BORDER_SUBTLE};
        border-radius: 4px;
        padding: 8px;
    }}

    QTabWidget::pane {{
        border: 1px solid {BORDER_SUBTLE};
        background-color: {BG_CARD};
        border-radius: 4px;
    }}

    QTabBar::tab {{
        background-color: {BG_SURFACE};
        color: {TEXT_SECONDARY};
        padding: 7px 14px;
        border: 1px solid {BORDER_SUBTLE};
        border-bottom: none;
        border-top-left-radius: 4px;
        border-top-right-radius: 4px;
        margin-right: 2px;
        font-weight: 600;
    }}

    QTabBar::tab:selected {{
        background-color: {BG_CARD};
        color: {ACCENT_CYAN};
    }}

    QStatusBar {{
        background-color: {BG_SURFACE};
        color: {TEXT_SECONDARY};
        border-top: 1px solid {BORDER_SUBTLE};
        font-size: {base_pt - 1}pt;
    }}

    QSplitter::handle {{
        background-color: {BORDER_SUBTLE};
        width: 2px;
        height: 2px;
    }}

    QScrollArea {{
        border: none;
        background: transparent;
    }}
    """


def apply_dark_theme(app: QApplication, base_pt: int = 10) -> str:
    family = resolve_barlow_family()
    app.setFont(QFont(family, base_pt))
    app.setStyleSheet(build_stylesheet(family, base_pt))
    return family
