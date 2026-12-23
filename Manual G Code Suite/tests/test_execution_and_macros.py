"""Comprehensive tests for G-code execution, Macro B / PathPilot interpreter, 3D stock, challenges & optimization."""

from __future__ import annotations

from manual_gcode_studio.challenges.evaluator import DRAWING_CHALLENGES, evaluate_drawing_challenge
from manual_gcode_studio.core.models import MachineType, UnitSystem
from manual_gcode_studio.curriculum.lessons import CURRICULUM_LESSONS
from manual_gcode_studio.curriculum.program_library import PRODUCTION_LIBRARY
from manual_gcode_studio.execution.engine import MoveType, execute_program
from manual_gcode_studio.macros.projects import MACRO_PROJECTS
from manual_gcode_studio.optimization.analyzer import analyze_program
from manual_gcode_studio.sim3d.stock_sim import compute_lathe_stock_profile, compute_mill_stock_heightfield


def test_all_14_macro_projects_execute_cleanly() -> None:
    for proj in MACRO_PROJECTS:
        res = execute_program(proj.code, machine=MachineType.MILL_3AXIS, controller_id="fanuc_iso")
        assert res.error_count == 0, f"Macro {proj.number} ({proj.title}) had errors: {res.diagnostics}"
        assert len(res.segments) >= 4, f"Macro {proj.number} generated too few segments"


def test_all_curriculum_lessons_and_library_programs_simulate_cleanly() -> None:
    for ls in CURRICULUM_LESSONS:
        res = execute_program(ls.sample_gcode, machine=ls.machine)
        assert res.error_count == 0, f"Lesson {ls.id} errors: {res.diagnostics}"
        assert len(res.segments) >= 2

    for prog in PRODUCTION_LIBRARY:
        res = execute_program(prog.code, machine=prog.machine)
        assert res.error_count == 0, f"Library {prog.id} errors: {res.diagnostics}"
        assert len(res.segments) >= 4


def test_macro_safety_guards_infinite_loop_and_pathpilot_mismatch() -> None:
    inf_loop = "#100 = 1.\nWHILE [#100 GT 0.] DO1\nG01 X10. F200.\nEND1\nM30\n"
    res = execute_program(inf_loop, machine=MachineType.MILL_3AXIS, controller_id="fanuc_iso")
    assert any(d.code == "INFINITE_LOOP" for d in res.diagnostics)

    # Fanuc WHILE/DO on PathPilot must flag incompatibility
    res_pp = execute_program(MACRO_PROJECTS[0].code, machine=MachineType.MILL_3AXIS, controller_id="tormach_1100mx_pathpilot")
    assert any(d.code == "FANUC_WHILE_ON_PATHPILOT" for d in res_pp.diagnostics)


def test_pathpilot_g04_seconds_warning_and_mill_rapid_crash() -> None:
    pp_dwell = "G90 G21 G17\nG04 P1000\nM30\n"
    res_pp = execute_program(pp_dwell, machine=MachineType.MILL_3AXIS, controller_id="tormach_1100mx_pathpilot")
    assert any(d.code == "PATHPILOT_G04_SECONDS" for d in res_pp.diagnostics)

    crash_code = "G90 G21 G17\nT01 M06\nS3000 M03\nG43 H01 Z50.\nG00 Z-5.\nM30\n"
    res_crash = execute_program(crash_code, machine=MachineType.MILL_3AXIS, controller_id="fanuc_iso")
    assert any(d.code == "RAPID_CRASH" for d in res_crash.diagnostics)


def test_3d_stock_removal_mill_and_lathe() -> None:
    mill_prog = PRODUCTION_LIBRARY[0]
    m_res = execute_program(mill_prog.code, machine=MachineType.MILL_3AXIS)
    _, _, _, m_sum = compute_mill_stock_heightfield(m_res, stock_x=100.0, stock_y=60.0, stock_z=20.0, tool_dia=10.0)
    assert m_sum.removed_pct > 1.0
    assert m_sum.min_z_cut < 0.0

    lathe_prog = next(p for p in PRODUCTION_LIBRARY if p.machine == MachineType.LATHE_2AXIS)
    l_res = execute_program(lathe_prog.code, machine=MachineType.LATHE_2AXIS)
    _, _, l_sum = compute_lathe_stock_profile(l_res, stock_od=52.0, stock_len=55.0)
    assert l_sum.removed_pct > 5.0


def test_drawing_challenges_grade_geometry_correctly() -> None:
    ch1 = DRAWING_CHALLENGES[0]
    starter_eval = evaluate_drawing_challenge(ch1, ch1.starter_code)
    assert not starter_eval.passed

    passing_code = (
        "%\nO7001\nG90 G94 G17 G49 G40 G80 G21\nT01 M06\nG54 G00 X0. Y0.\n"
        "S4000 M03\nG43 H01 Z50. M08\nG00 Z3.\nG01 Z-3. F180.\n"
        "G01 X80. F500.\nY50.\nX0.\nY0.\nG00 Z50. M09\nM05\nM30\n%"
    )
    pass_eval = evaluate_drawing_challenge(ch1, passing_code)
    assert pass_eval.passed
    assert pass_eval.score == 100


def test_optimization_detects_g99_cycle_time_improvement() -> None:
    from manual_gcode_studio.ui.views.optimization_view import SAMPLE_A, SAMPLE_B

    ra = analyze_program(SAMPLE_A, MachineType.MILL_3AXIS, "fanuc_iso", UnitSystem.METRIC)
    rb = analyze_program(SAMPLE_B, MachineType.MILL_3AXIS, "fanuc_iso", UnitSystem.METRIC)
    assert rb.est_total_sec < ra.est_total_sec
    assert ra.high_retracts > rb.high_retracts
