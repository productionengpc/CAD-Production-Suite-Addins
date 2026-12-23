"""Unit conversion and formatting utilities (G21 Metric / G20 Imperial)."""

from __future__ import annotations

from .models import UnitSystem

INCH_TO_MM = 25.4
MM_TO_INCH = 1.0 / INCH_TO_MM
SFM_TO_MPM = 0.3048
MPM_TO_SFM = 1.0 / SFM_TO_MPM


def to_metric_length(value: float, from_units: UnitSystem) -> float:
    return value if from_units == UnitSystem.METRIC else value * INCH_TO_MM


def to_imperial_length(value: float, from_units: UnitSystem) -> float:
    return value if from_units == UnitSystem.IMPERIAL else value * MM_TO_INCH


def convert_length(value: float, from_units: UnitSystem, to_units: UnitSystem) -> float:
    if from_units == to_units:
        return value
    return value * MM_TO_INCH if to_units == UnitSystem.IMPERIAL else value * INCH_TO_MM


def convert_surface_speed(value: float, from_units: UnitSystem, to_units: UnitSystem) -> float:
    if from_units == to_units:
        return value
    return value * MPM_TO_SFM if to_units == UnitSystem.IMPERIAL else value * SFM_TO_MPM


def format_length(value: float, units: UnitSystem, decimals: int | None = None) -> str:
    dec = decimals if decimals is not None else (3 if units == UnitSystem.METRIC else 4)
    return f"{value:.{dec}f} {units.length_unit}"


def format_feed(value: float, units: UnitSystem, per_rev: bool = False) -> str:
    if per_rev:
        dec = 3 if units == UnitSystem.METRIC else 4
        return f"{value:.{dec}f} {units.feed_per_rev_unit}"
    dec = 1 if units == UnitSystem.METRIC else 2
    return f"{value:.{dec}f} {units.feed_per_min_unit}"


def format_surface_speed(value: float, units: UnitSystem) -> str:
    return f"{value:.1f} {units.surface_speed_unit}"
