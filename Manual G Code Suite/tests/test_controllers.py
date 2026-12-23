"""Unit tests for Fanuc ISO, Haas NGC, and Tormach 1100MX PathPilot controller profiles."""

from __future__ import annotations

from manual_gcode_studio.controllers.base import ControllerProfile
from manual_gcode_studio.controllers.registry import ControllerRegistry, get_default_registry
from manual_gcode_studio.core.models import MachineType


def test_default_registry_contains_three_required_controllers() -> None:
    reg = get_default_registry()
    ids = reg.ids()
    assert "fanuc_iso" in ids
    assert "haas_ngc" in ids
    assert "tormach_1100mx_pathpilot" in ids


def test_fanuc_is_primary_and_supports_mill_and_lathe() -> None:
    reg = get_default_registry()
    fanuc = reg.get("fanuc_iso")
    assert fanuc.role == "Primary"
    assert fanuc.supports_machine(MachineType.MILL_3AXIS)
    assert fanuc.supports_machine(MachineType.LATHE_2AXIS)
    assert "G65" in fanuc.supported_mill_gcodes
    assert "G71" in fanuc.supported_lathe_gcodes
    assert "#3000" in fanuc.system_variables_map


def test_haas_profile_documents_haas_specific_codes() -> None:
    reg = get_default_registry()
    haas = reg.get("haas_ngc")
    assert haas.role == "Secondary"
    assert "G154" in haas.supported_mill_gcodes
    assert "M97 (Local Subprogram)" in haas.supported_mcodes


def test_tormach_1100mx_pathpilot_is_distinct_from_fanuc() -> None:
    reg = get_default_registry()
    pp = reg.get("tormach_1100mx_pathpilot")
    assert pp.vendor == "Tormach"
    assert pp.supports_machine(MachineType.MILL_3AXIS)
    assert not pp.supports_machine(MachineType.LATHE_2AXIS)
    assert "G30" in pp.supported_mill_gcodes
    assert "G64" in pp.supported_mill_gcodes
    assert "G65" not in pp.supported_mill_gcodes
    assert any("NOT Fanuc" in w or "NOT" in w for w in pp.unsupported_or_incompatible)


def test_registry_is_extensible_without_rewrite() -> None:
    reg = ControllerRegistry()
    custom = ControllerProfile(
        id="siemens_828d",
        name="Siemens Sinumerik 828D",
        vendor="Siemens",
        dialect_family="Sinumerik",
        role="Secondary",
        supported_machines=(MachineType.MILL_3AXIS,),
        program_number_format="MPF",
        comment_syntax="; comment",
        decimal_point_rule="Calculator decimals",
        tool_change_behavior="T=\"TOOL\" M6",
        work_offsets=("G54", "G55"),
        tool_offset_behavior="D1",
        supported_mill_gcodes=("G00", "G01"),
        supported_lathe_gcodes=(),
        supported_mcodes=("M03", "M30"),
        unsupported_or_incompatible=("Fanuc G65",),
        canned_cycles_notes="CYCLE81-CYCLE84",
        macro_dialect="Sinumerik R-parameters",
        macro_capabilities=("R0-R99",),
        macro_limitations=("Different syntax",),
    )
    reg.register(custom)
    assert reg.get("siemens_828d").vendor == "Siemens"
