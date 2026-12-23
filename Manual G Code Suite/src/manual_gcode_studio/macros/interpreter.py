"""Fanuc Custom Macro B, Haas, and PathPilot O-Word Macro Interpreter & Debugger Engine."""

from __future__ import annotations

import math
import re
from dataclasses import dataclass, field
from typing import Dict, List, Optional, Tuple

from manual_gcode_studio.controllers.base import ControllerProfile
from manual_gcode_studio.parser.gcode_parser import Diagnostic, strip_comments

# Fanuc G65 argument letter -> local variable number (#1..#33)
G65_ARG_MAP: Dict[str, int] = {
    "A": 1, "B": 2, "C": 3, "I": 4, "J": 5, "K": 6,
    "D": 7, "E": 8, "F": 9, "H": 11, "M": 13,
    "Q": 17, "R": 18, "S": 19, "T": 20, "U": 21,
    "V": 22, "W": 23, "X": 24, "Y": 25, "Z": 26,
}

MAX_MACRO_STEPS = 4000


@dataclass
class MacroTraceEntry:
    step: int
    line_no: int
    source: str
    expanded: str
    event: str  # "exec" | "assign" | "branch" | "loop" | "call" | "return" | "alarm"
    variables_snapshot: Dict[str, float] = field(default_factory=dict)


@dataclass
class MacroExecutionResult:
    expanded_lines: List[Tuple[int, str]] = field(default_factory=list)  # (orig_line_no, gcode_line)
    trace: List[MacroTraceEntry] = field(default_factory=list)
    final_variables: Dict[str, float] = field(default_factory=dict)
    diagnostics: List[Diagnostic] = field(default_factory=list)
    halted_by_alarm: bool = False


class MacroEvalError(Exception):
    pass


def _safe_div(a: float, b: float) -> float:
    if abs(b) < 1e-12:
        raise MacroEvalError("Division by zero in macro expression.")
    return a / b


def _eval_math_func(name: str, arg: float) -> float:
    fn = name.upper()
    if fn == "SIN":
        return math.sin(math.radians(arg))
    if fn == "COS":
        return math.cos(math.radians(arg))
    if fn == "TAN":
        return math.tan(math.radians(arg))
    if fn == "ASIN":
        return math.degrees(math.asin(max(-1.0, min(1.0, arg))))
    if fn == "ACOS":
        return math.degrees(math.acos(max(-1.0, min(1.0, arg))))
    if fn == "ATAN":
        return math.degrees(math.atan(arg))
    if fn == "SQRT":
        if arg < 0:
            raise MacroEvalError(f"SQRT of negative value ({arg}).")
        return math.sqrt(arg)
    if fn == "ABS":
        return abs(arg)
    if fn == "ROUND":
        return float(round(arg))
    if fn == "FIX":
        return float(math.trunc(arg))
    if fn == "FUP":
        return float(math.ceil(arg) if arg >= 0 else math.floor(arg))
    if fn == "LN":
        if arg <= 0:
            raise MacroEvalError(f"LN of non-positive value ({arg}).")
        return math.log(arg)
    if fn == "EXP":
        return math.exp(min(arg, 50.0))
    raise MacroEvalError(f"Unsupported macro function '{name}'.")


def evaluate_expression(expr: str, variables: Dict[str, float]) -> float:
    """Evaluate a Fanuc/Haas/PathPilot bracketed arithmetic or boolean expression."""
    s = expr.strip()
    if not s:
        raise MacroEvalError("Empty macro expression.")

    # Resolve named variables #<name> first, then numbered #100
    def _sub_named(m: re.Match) -> str:
        key = f"#<{m.group(1).lower()}>"
        if key not in variables:
            raise MacroEvalError(f"Undefined macro variable {key}.")
        return f"({variables[key]:.10g})"

    s = re.sub(r"#<([A-Za-z0-9_]+)>", _sub_named, s)

    def _sub_num(m: re.Match) -> str:
        key = f"#{int(m.group(1))}"
        if key not in variables:
            raise MacroEvalError(f"Undefined macro variable {key}.")
        return f"({variables[key]:.10g})"

    s = re.sub(r"#(\d+)", _sub_num, s)

    # Convert Fanuc square brackets to parentheses
    s = s.replace("[", "(").replace("]", ")")

    # Replace comparison / logical keywords
    replacements = [
        (r"\bEQ\b", "=="),
        (r"\bNE\b", "!="),
        (r"\bGE\b", ">="),
        (r"\bLE\b", "<="),
        (r"\bGT\b", ">"),
        (r"\bLT\b", "<"),
        (r"\bAND\b", " and "),
        (r"\bOR\b", " or "),
        (r"\bXOR\b", " != "),
        (r"\bMOD\b", "%"),
    ]
    for pat, rep in replacements:
        s = re.sub(pat, rep, s, flags=re.IGNORECASE)

    # Replace math function names with safe helper calls
    func_names = ("ASIN", "ACOS", "ATAN", "SQRT", "ROUND", "SIN", "COS", "TAN", "ABS", "FIX", "FUP", "LN", "EXP")
    for fn in func_names:
        s = re.sub(rf"\b{fn}\s*\(", f"_fn('{fn}',", s, flags=re.IGNORECASE)

    # Guard against unsafe tokens
    if re.search(r"[^0-9A-Za-z_+\-*/%().,<>=!' \t]", s):
        raise MacroEvalError(f"Invalid characters in expression: '{expr}'.")

    env = {"__builtins__": {}, "_fn": _eval_math_func}
    try:
        val = eval(s, env, {})  # noqa: S307 - sandboxed arithmetic only
    except ZeroDivisionError as exc:
        raise MacroEvalError("Division by zero in macro expression.") from exc
    except Exception as exc:
        raise MacroEvalError(f"Invalid expression '{expr}': {exc}") from exc

    if isinstance(val, bool):
        return 1.0 if val else 0.0
    return float(val)


def _expand_inline_expressions(line: str, variables: Dict[str, float]) -> str:
    """Substitute top-level balanced [expr], #<var>, and #100 inside a G-code block."""
    # Resolve top-level balanced [...] expressions so nested COS[#107] stays intact
    result_chars: List[str] = []
    i = 0
    n = len(line)
    while i < n:
        if line[i] == "[":
            depth = 1
            j = i + 1
            while j < n and depth > 0:
                if line[j] == "[":
                    depth += 1
                elif line[j] == "]":
                    depth -= 1
                j += 1
            if depth == 0:
                inner = line[i + 1 : j - 1]
                val = evaluate_expression(inner, variables)
                result_chars.append(f"{val:.4f}")
                i = j
                continue
        result_chars.append(line[i])
        i += 1
    out = "".join(result_chars)

    # Replace remaining #<name>
    def _rep_named(m: re.Match) -> str:
        key = f"#<{m.group(1).lower()}>"
        if key not in variables:
            raise MacroEvalError(f"Undefined variable {key}.")
        return f"{variables[key]:.4f}"

    out = re.sub(r"#<([A-Za-z0-9_]+)>", _rep_named, out)

    # Replace remaining #123
    def _rep_num(m: re.Match) -> str:
        key = f"#{int(m.group(1))}"
        if key not in variables:
            raise MacroEvalError(f"Undefined variable {key}.")
        return f"{variables[key]:.4f}"

    out = re.sub(r"#(\d+)", _rep_num, out)
    return out


def execute_macros(
    code: str,
    profile: ControllerProfile,
    initial_vars: Optional[Dict[str, float]] = None,
    max_steps: int = MAX_MACRO_STEPS,
) -> MacroExecutionResult:
    """Interpret Fanuc Custom Macro B / Haas / PathPilot O-word statements into flat G-code + trace."""
    lines = code.splitlines()
    res = MacroExecutionResult()
    variables: Dict[str, float] = dict(initial_vars or {})

    # Pre-index N-labels, O-subprograms (Fanuc/Haas), and O-word labels (PathPilot)
    n_labels: Dict[int, int] = {}
    o_progs: Dict[int, int] = {}
    pp_subs: Dict[str, Tuple[int, int]] = {}  # o100 -> (sub_line_idx, endsub_line_idx)

    # Track matching DO/END and PathPilot O-word while/endwhile/if/endif
    do_stack: Dict[int, int] = {}  # while_idx -> end_idx
    end_to_while: Dict[int, int] = {}
    pp_while_end: Dict[int, int] = {}
    pp_end_while: Dict[int, int] = {}

    open_do: Dict[int, int] = {}
    open_pp_sub: Dict[str, int] = {}
    open_pp_while: Dict[str, int] = {}

    for i, raw in enumerate(lines):
        clean, _ = strip_comments(raw)
        u = clean.upper().strip()
        if not u:
            continue

        m_n = re.match(r"^N(\d+)\b", u)
        if m_n:
            n_labels[int(m_n.group(1))] = i

        m_o_prog = re.match(r"^O(\d+)\s*$", u)
        if m_o_prog and i > 0:
            o_progs[int(m_o_prog.group(1))] = i

        m_while = re.search(r"\bWHILE\b.*\bDO(\d+)\b", u)
        if m_while:
            open_do[int(m_while.group(1))] = i
        m_end = re.match(r"^(?:N\d+\s+)?END(\d+)\b", u)
        if m_end:
            lvl = int(m_end.group(1))
            if lvl in open_do:
                w_idx = open_do.pop(lvl)
                do_stack[w_idx] = i
                end_to_while[i] = w_idx

        # PathPilot O-word sub / while
        m_pp_sub = re.match(r"^(O\d+)\s+SUB\b", u)
        if m_pp_sub:
            open_pp_sub[m_pp_sub.group(1)] = i
        m_pp_endsub = re.match(r"^(O\d+)\s+ENDSUB\b", u)
        if m_pp_endsub and m_pp_endsub.group(1) in open_pp_sub:
            s_idx = open_pp_sub.pop(m_pp_endsub.group(1))
            pp_subs[m_pp_endsub.group(1)] = (s_idx, i)

        m_pp_w = re.match(r"^(O\d+)\s+WHILE\b", u)
        if m_pp_w:
            open_pp_while[m_pp_w.group(1)] = i
        m_pp_ew = re.match(r"^(O\d+)\s+ENDWHILE\b", u)
        if m_pp_ew and m_pp_ew.group(1) in open_pp_while:
            w_idx = open_pp_while.pop(m_pp_ew.group(1))
            pp_while_end[w_idx] = i
            pp_end_while[i] = w_idx

    # Call stack: list of (return_ip, saved_locals_dict, remaining_repeats)
    call_stack: List[Tuple[int, Dict[str, float], int, int]] = []
    ip = 0
    step = 0
    is_pathpilot = profile.id == "tormach_1100mx_pathpilot"

    def record_trace(line_no: int, src: str, expanded: str, event: str) -> None:
        res.trace.append(
            MacroTraceEntry(
                step=step,
                line_no=line_no,
                source=src,
                expanded=expanded,
                event=event,
                variables_snapshot=dict(variables),
            )
        )

    while 0 <= ip < len(lines):
        step += 1
        if step > max_steps:
            res.diagnostics.append(
                Diagnostic(
                    line=ip + 1,
                    severity="error",
                    code="INFINITE_LOOP",
                    message=f"Macro execution exceeded {max_steps} steps — possible infinite loop.",
                    cause="A WHILE/DO or GOTO loop condition never became false.",
                    consequence="Controller will hang indefinitely or repeat cuts endlessly.",
                    fix="Ensure the loop counter variable increments/decrements toward the exit condition.",
                )
            )
            break

        raw = lines[ip]
        line_no = ip + 1
        clean, _ = strip_comments(raw)
        u = clean.upper().strip()

        # Skip empty or pure comment lines cleanly
        if not u:
            res.expanded_lines.append((line_no, raw))
            ip += 1
            continue

        # Skip PathPilot sub definition body during normal top-level flow
        m_pp_sub_def = re.match(r"^(O\d+)\s+SUB\b", u)
        if m_pp_sub_def:
            if not is_pathpilot:
                res.diagnostics.append(
                    Diagnostic(
                        line=line_no,
                        severity="warning",
                        code="DIALECT_MISMATCH",
                        message=f"PathPilot O-word '{m_pp_sub_def.group(1)} SUB' used on {profile.name}.",
                        cause="O-word subroutines belong to LinuxCNC/PathPilot, not Fanuc/Haas.",
                        consequence="Fanuc/Haas controller will alarm with syntax error.",
                        fix="Use M98/G65 subprograms on Fanuc/Haas, or switch controller to Tormach 1100MX PathPilot.",
                    )
                )
            _, end_idx = pp_subs.get(m_pp_sub_def.group(1), (ip, ip))
            ip = end_idx + 1
            continue

        # Stop before trailing subprogram Oxxxx definitions when top-level reaches M30/M02
        if re.search(r"\bM(30|02)\b", u) and not call_stack:
            res.expanded_lines.append((line_no, raw))
            record_trace(line_no, raw, raw, "exec")
            break

        try:
            # 1. Macro Alarm #3000 = n (MSG)
            m_alarm = re.match(r"^(?:N\d+\s+)?#3000\s*=\s*(.+)$", u)
            if m_alarm:
                res.halted_by_alarm = True
                res.diagnostics.append(
                    Diagnostic(
                        line=line_no,
                        severity="error",
                        code="MACRO_ALARM",
                        message=f"User Macro Alarm triggered: {raw.strip()}",
                        cause="Macro safety check detected an out-of-range input or invalid state.",
                        consequence="Program halted intentionally to protect machine and workpiece.",
                        fix="Inspect macro input parameters before re-running.",
                    )
                )
                record_trace(line_no, raw, "", "alarm")
                break

            # 2. Variable Assignment: #100 = expr  OR  #<var> = expr
            m_assign = re.match(r"^(?:N\d+\s+)?(#\d+|#<[A-Za-z0-9_]+>)\s*=\s*(.+)$", clean, flags=re.IGNORECASE)
            if m_assign:
                var_key = m_assign.group(1).lower() if m_assign.group(1).startswith("#<") else f"#{int(m_assign.group(1)[1:])}"
                if var_key.startswith("#<") and not is_pathpilot:
                    res.diagnostics.append(
                        Diagnostic(
                            line=line_no,
                            severity="warning",
                            code="NAMED_VAR_DIALECT",
                            message=f"Named variable {var_key} is PathPilot/LinuxCNC syntax (not supported on {profile.name}).",
                            cause="Fanuc/Haas require numbered variables (#100, #500).",
                            consequence="Controller syntax alarm on Fanuc/Haas.",
                            fix="Use numbered variables (#100–#199) for Fanuc/Haas or switch to PathPilot profile.",
                        )
                    )
                val = evaluate_expression(m_assign.group(2), variables)
                variables[var_key] = val
                record_trace(line_no, raw, f"{var_key} = {val:.4f}", "assign")
                ip += 1
                continue

            # 3. Fanuc/Haas WHILE [cond] DOx
            m_while = re.match(r"^(?:N\d+\s+)?WHILE\s*\[(.+)\]\s*DO(\d+)\b", clean, flags=re.IGNORECASE)
            if m_while:
                if is_pathpilot:
                    res.diagnostics.append(
                        Diagnostic(
                            line=line_no,
                            severity="error",
                            code="FANUC_WHILE_ON_PATHPILOT",
                            message="Fanuc WHILE [...] DO syntax is NOT supported on Tormach PathPilot.",
                            cause="PathPilot uses LinuxCNC O-word loops (O100 while [...] ... O100 endwhile).",
                            consequence="PathPilot will reject the program on load.",
                            fix="Rewrite using O100 while [...] / O100 endwhile or switch profile to Fanuc/Haas.",
                        )
                    )
                cond_val = evaluate_expression(m_while.group(1), variables)
                record_trace(line_no, raw, f"WHILE -> {bool(cond_val)}", "loop")
                if abs(cond_val) > 1e-9:
                    ip += 1
                else:
                    end_idx = do_stack.get(ip)
                    if end_idx is None:
                        raise MacroEvalError(f"Matching END{m_while.group(2)} not found for WHILE.")
                    ip = end_idx + 1
                continue

            # 4. Fanuc/Haas ENDx
            m_end = re.match(r"^(?:N\d+\s+)?END(\d+)\b", u)
            if m_end:
                w_idx = end_to_while.get(ip)
                if w_idx is None:
                    raise MacroEvalError(f"Unmatched END{m_end.group(1)}.")
                record_trace(line_no, raw, f"LOOP BACK -> Line {w_idx + 1}", "loop")
                ip = w_idx
                continue

            # 5. PathPilot O100 WHILE [cond] / ENDWHILE
            m_pp_w = re.match(r"^(O\d+)\s+WHILE\s*\[(.+)\]", clean, flags=re.IGNORECASE)
            if m_pp_w:
                cond_val = evaluate_expression(m_pp_w.group(2), variables)
                record_trace(line_no, raw, f"{m_pp_w.group(1)} WHILE -> {bool(cond_val)}", "loop")
                if abs(cond_val) > 1e-9:
                    ip += 1
                else:
                    ip = pp_while_end.get(ip, ip) + 1
                continue

            m_pp_ew = re.match(r"^(O\d+)\s+ENDWHILE\b", u)
            if m_pp_ew:
                ip = pp_end_while.get(ip, ip)
                continue

            # 6. IF [cond] GOTO n  OR  IF [cond] THEN <statement>
            m_if_goto = re.match(r"^(?:N\d+\s+)?IF\s*\[(.+)\]\s*GOTO\s*(\d+)\b", clean, flags=re.IGNORECASE)
            if m_if_goto:
                cond_val = evaluate_expression(m_if_goto.group(1), variables)
                target_n = int(m_if_goto.group(2))
                record_trace(line_no, raw, f"IF -> {bool(cond_val)} GOTO N{target_n}", "branch")
                if abs(cond_val) > 1e-9:
                    if target_n not in n_labels:
                        raise MacroEvalError(f"GOTO target N{target_n} not found.")
                    ip = n_labels[target_n]
                else:
                    ip += 1
                continue

            m_if_then = re.match(r"^(?:N\d+\s+)?IF\s*\[(.+)\]\s*THEN\s+(.+)$", clean, flags=re.IGNORECASE)
            if m_if_then:
                cond_val = evaluate_expression(m_if_then.group(1), variables)
                then_stmt = m_if_then.group(2).strip()
                record_trace(line_no, raw, f"IF -> {bool(cond_val)} THEN {then_stmt}", "branch")
                if abs(cond_val) > 1e-9:
                    m_ta = re.match(r"^(#\d+|#<[A-Za-z0-9_]+>)\s*=\s*(.+)$", then_stmt, flags=re.IGNORECASE)
                    if m_ta:
                        vk = m_ta.group(1).lower() if m_ta.group(1).startswith("#<") else f"#{int(m_ta.group(1)[1:])}"
                        variables[vk] = evaluate_expression(m_ta.group(2), variables)
                ip += 1
                continue

            # 7. Unconditional GOTO n
            m_goto = re.match(r"^(?:N\d+\s+)?GOTO\s*(\d+)\b", u)
            if m_goto:
                target_n = int(m_goto.group(1))
                if target_n not in n_labels:
                    raise MacroEvalError(f"GOTO target N{target_n} not found.")
                record_trace(line_no, raw, f"GOTO N{target_n}", "branch")
                ip = n_labels[target_n]
                continue

            # 8. Fanuc/Haas G65 Pxxxx [args] Macro Call
            m_g65 = re.match(r"^(?:N\d+\s+)?G65\s+P(\d+)(.*)$", clean, flags=re.IGNORECASE)
            if m_g65:
                if is_pathpilot:
                    res.diagnostics.append(
                        Diagnostic(
                            line=line_no,
                            severity="error",
                            code="G65_ON_PATHPILOT",
                            message="G65 Fanuc macro call is NOT supported on Tormach 1100MX PathPilot.",
                            cause="PathPilot uses O-word subroutine calls (o100 call [arg1] [arg2]).",
                            consequence="Controller alarm on load.",
                            fix="Use O-word subroutines on PathPilot or switch profile to Fanuc/Haas.",
                        )
                    )
                prog_num = int(m_g65.group(1))
                if prog_num not in o_progs:
                    raise MacroEvalError(f"G65 target subprogram O{prog_num} not found in file.")
                args_str = _expand_inline_expressions(m_g65.group(2), variables)
                saved_locals = {f"#{k}": variables[f"#{k}"] for k in range(1, 34) if f"#{k}" in variables}
                for am in re.finditer(r"([A-Za-z])\s*([+-]?(?:\d+\.?\d*|\.\d+))", args_str):
                    letter = am.group(1).upper()
                    if letter in G65_ARG_MAP:
                        variables[f"#{G65_ARG_MAP[letter]}"] = float(am.group(2))
                call_stack.append((ip + 1, saved_locals, 1, o_progs[prog_num] + 1))
                record_trace(line_no, raw, f"CALL O{prog_num}", "call")
                ip = o_progs[prog_num] + 1
                continue

            # 9. M98 / M97 Subprogram Call
            m_sub = re.match(r"^(?:N\d+\s+)?M(98|97)\s+P(\d+)(?:\s+L(\d+))?", u)
            if m_sub:
                mcode = m_sub.group(1)
                target = int(m_sub.group(2))
                repeats = int(m_sub.group(3)) if m_sub.group(3) else 1
                if mcode == "97":
                    if target not in n_labels:
                        raise MacroEvalError(f"M97 local subprogram N{target} not found.")
                    start_ip = n_labels[target]
                else:
                    if target not in o_progs:
                        raise MacroEvalError(f"M98 subprogram O{target} not found in file.")
                    start_ip = o_progs[target] + 1
                call_stack.append((ip + 1, {}, repeats, start_ip))
                record_trace(line_no, raw, f"M{mcode} P{target} L{repeats}", "call")
                ip = start_ip
                continue

            # 10. M99 Return from Subprogram / Macro
            if re.match(r"^(?:N\d+\s+)?M99\b", u):
                if call_stack:
                    ret_ip, saved_locals, rem, start_ip = call_stack.pop()
                    if rem > 1:
                        call_stack.append((ret_ip, saved_locals, rem - 1, start_ip))
                        ip = start_ip
                    else:
                        if saved_locals:
                            for k in range(1, 34):
                                variables.pop(f"#{k}", None)
                            variables.update(saved_locals)
                        record_trace(line_no, raw, f"RETURN -> Line {ret_ip + 1}", "return")
                        ip = ret_ip
                else:
                    ip += 1
                continue

            # 11. PathPilot O100 CALL [arg1] [arg2]
            m_pp_call = re.match(r"^(O\d+)\s+CALL(.*)$", clean, flags=re.IGNORECASE)
            if m_pp_call:
                okey = m_pp_call.group(1).upper()
                if okey not in pp_subs:
                    raise MacroEvalError(f"PathPilot subroutine {okey} not defined.")
                saved_locals = {f"#{k}": variables[f"#{k}"] for k in range(1, 31) if f"#{k}" in variables}
                arg_idx = 1
                for am in re.finditer(r"\[([^\]]+)\]", m_pp_call.group(2)):
                    variables[f"#{arg_idx}"] = evaluate_expression(am.group(1), variables)
                    arg_idx += 1
                s_idx, _ = pp_subs[okey]
                call_stack.append((ip + 1, saved_locals, 1, s_idx + 1))
                record_trace(line_no, raw, f"CALL {okey}", "call")
                ip = s_idx + 1
                continue

            if re.match(r"^(O\d+)\s+ENDSUB\b", u):
                if call_stack:
                    ret_ip, saved_locals, _, _ = call_stack.pop()
                    for k in range(1, 31):
                        variables.pop(f"#{k}", None)
                    variables.update(saved_locals)
                    ip = ret_ip
                else:
                    ip += 1
                continue

            # 12. Standard G-code block (expand any inline #vars or [expressions])
            expanded = _expand_inline_expressions(clean, variables) if ("#" in clean or "[" in clean) else raw
            res.expanded_lines.append((line_no, expanded))
            if "#" in clean or "[" in clean:
                record_trace(line_no, raw, expanded, "exec")
            ip += 1

        except MacroEvalError as exc:
            res.diagnostics.append(
                Diagnostic(
                    line=line_no,
                    severity="error",
                    code="MACRO_EVAL_ERROR",
                    message=str(exc),
                    cause=f"Error evaluating macro statement: '{raw.strip()}'.",
                    consequence="Macro expansion stopped on this line.",
                    fix="Verify all referenced variables are initialized, brackets match, and divisors are non-zero.",
                )
            )
            ip += 1

    res.final_variables = variables
    return res
