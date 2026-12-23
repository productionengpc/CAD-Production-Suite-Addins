"""Controller-aware G-code tokenizer, parser, and syntax validator (Phase 3 & 11)."""

from __future__ import annotations

import re
from dataclasses import dataclass, field
from typing import Dict, List, Optional, Tuple

WORD_RE = re.compile(r"([A-Za-z])\s*([+-]?(?:\d+\.?\d*|\.\d+))")
COMMENT_PAREN_RE = re.compile(r"\(([^)]*)\)")


@dataclass
class Diagnostic:
    line: int
    severity: str  # "error" | "warning" | "info"
    code: str
    message: str
    cause: str = ""
    consequence: str = ""
    fix: str = ""


@dataclass
class ParsedBlock:
    line_no: int
    raw: str
    clean: str
    comments: List[str] = field(default_factory=list)
    n_number: Optional[int] = None
    g_codes: List[str] = field(default_factory=list)
    m_codes: List[str] = field(default_factory=list)
    params: Dict[str, float] = field(default_factory=dict)
    raw_params: Dict[str, str] = field(default_factory=dict)
    is_program_header: bool = False
    is_macro_line: bool = False


def strip_comments(line: str) -> Tuple[str, List[str]]:
    comments: List[str] = []

    def _collect(match: re.Match) -> str:
        comments.append(match.group(1).strip())
        return ""

    s = COMMENT_PAREN_RE.sub(_collect, line)
    if ";" in s:
        before, after = s.split(";", 1)
        comments.append(after.strip())
        s = before
    return s.strip(), comments


def fmt_gm_code(prefix: str, val: float) -> str:
    ival = int(round(val))
    if abs(val - ival) < 1e-6:
        return f"{prefix}{ival:02d}"
    return f"{prefix}{val:g}"


def is_macro_statement(clean: str) -> bool:
    u = clean.upper().strip()
    if not u:
        return False
    if "#" in u or "[" in u or "]" in u:
        return True
    for kw in ("IF", "WHILE", "END", "GOTO", "DO", "SUB", "ENDSUB", "CALL", "ENDIF", "ENDWHILE", "ELSE"):
        if re.search(rf"\b{kw}\b", u):
            return True
    if re.match(r"^O\d+\s+(SUB|ENDSUB|CALL|IF|ELSE|ENDIF|WHILE|ENDWHILE)", u):
        return True
    return False


def parse_block(line_no: int, raw_line: str) -> ParsedBlock:
    clean, comments = strip_comments(raw_line)
    block = ParsedBlock(line_no=line_no, raw=raw_line, clean=clean, comments=comments)
    if not clean or clean == "%":
        return block

    u = clean.upper()
    if is_macro_statement(clean):
        block.is_macro_line = True
        return block

    if re.match(r"^O\d+\b", u):
        block.is_program_header = True
        return block

    for m in WORD_RE.finditer(clean):
        letter = m.group(1).upper()
        raw_val = m.group(2)
        try:
            val = float(raw_val)
        except ValueError:
            continue
        if letter == "N" and block.n_number is None:
            block.n_number = int(round(val))
        elif letter == "G":
            block.g_codes.append(fmt_gm_code("G", val))
        elif letter == "M":
            block.m_codes.append(fmt_gm_code("M", val))
        else:
            block.params[letter] = val
            block.raw_params[letter] = raw_val
    return block


def parse_program(code: str) -> List[ParsedBlock]:
    return [parse_block(i, line) for i, line in enumerate(code.splitlines(), start=1)]
