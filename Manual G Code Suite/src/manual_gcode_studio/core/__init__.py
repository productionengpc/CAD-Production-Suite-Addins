"""Core domain models, settings persistence, and unit conversion utilities."""

from .models import AppSettings, MachineType, NavSection, UnitSystem
from .settings import SettingsManager
from .units import (
    INCH_TO_MM,
    MM_TO_INCH,
    format_feed,
    format_length,
    format_surface_speed,
    to_imperial_length,
    to_metric_length,
)

__all__ = [
    "AppSettings",
    "MachineType",
    "NavSection",
    "UnitSystem",
    "SettingsManager",
    "INCH_TO_MM",
    "MM_TO_INCH",
    "format_feed",
    "format_length",
    "format_surface_speed",
    "to_imperial_length",
    "to_metric_length",
]
