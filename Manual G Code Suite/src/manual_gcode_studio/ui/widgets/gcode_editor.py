"""Industrial G-Code & Macro Syntax-Highlighted Editor Widget (Phase 2 & 9)."""

from __future__ import annotations

import re
from typing import List, Optional, Tuple

from PySide6.QtCore import QRect, QSize, Qt
from PySide6.QtGui import (
    QColor,
    QFont,
    QPainter,
    QSyntaxHighlighter,
    QTextCharFormat,
    QTextCursor,
    QTextDocument,
    QTextFormat,
)
from PySide6.QtWidgets import QPlainTextEdit, QTextEdit, QWidget


class GCodeHighlighter(QSyntaxHighlighter):
    """Syntax highlighter for Fanuc, Haas, and PathPilot G-code + Macro B / O-word."""

    def __init__(self, doc: QTextDocument) -> None:
        super().__init__(doc)
        self.rules: List[Tuple[re.Pattern, QTextCharFormat]] = []

        def fmt(color: str, bold: bool = False, italic: bool = False) -> QTextCharFormat:
            f = QTextCharFormat()
            f.setForeground(QColor(color))
            if bold:
                f.setFontWeight(QFont.Weight.Bold)
            if italic:
                f.setFontItalic(True)
            return f

        self.rules.append((re.compile(r"\bO\d+\b", re.IGNORECASE), fmt("#FB923C", bold=True)))
        self.rules.append((re.compile(r"\bN\d+\b", re.IGNORECASE), fmt("#94A3B8")))
        self.rules.append((re.compile(r"\bG\d+(?:\.\d+)?\b", re.IGNORECASE), fmt("#38BDF8", bold=True)))
        self.rules.append((re.compile(r"\bM\d+\b", re.IGNORECASE), fmt("#F472B6", bold=True)))
        self.rules.append((re.compile(r"\b[XYZUVW][+-]?(?:\d+\.?\d*|\.\d+)\b", re.IGNORECASE), fmt("#34D399")))
        self.rules.append((re.compile(r"\b[IJKR][+-]?(?:\d+\.?\d*|\.\d+)\b", re.IGNORECASE), fmt("#A78BFA")))
        self.rules.append((re.compile(r"\b[FSTHDPQ][+-]?(?:\d+\.?\d*|\.\d+)\b", re.IGNORECASE), fmt("#FBBF24")))
        self.rules.append((re.compile(r"#<[A-Za-z0-9_]+>|#\d+"), fmt("#22D3EE", bold=True)))
        self.rules.append(
            (
                re.compile(
                    r"\b(IF|THEN|GOTO|WHILE|DO\d*|END\d*|SUB|ENDSUB|CALL|ENDIF|ENDWHILE|ELSE|"
                    r"SIN|COS|TAN|SQRT|ABS|ROUND|FIX|FUP|EQ|NE|GT|GE|LT|LE|AND|OR|XOR)\b",
                    re.IGNORECASE,
                ),
                fmt("#C084FC", bold=True),
            )
        )
        self.comment_re = re.compile(r"\([^)]*\)|;.*$")
        self.comment_fmt = fmt("#64748B", italic=True)

    def highlightBlock(self, text: str) -> None:  # type: ignore[override]
        for pattern, f in self.rules:
            for m in pattern.finditer(text):
                self.setFormat(m.start(), m.end() - m.start(), f)
        for m in self.comment_re.finditer(text):
            self.setFormat(m.start(), m.end() - m.start(), self.comment_fmt)


class _LineNumberArea(QWidget):
    def __init__(self, editor: "GCodeCodeEdit") -> None:
        super().__init__(editor)
        self._editor = editor

    def sizeHint(self) -> QSize:  # type: ignore[override]
        return QSize(self._editor.line_number_area_width(), 0)

    def paintEvent(self, event) -> None:  # type: ignore[override]
        self._editor.line_number_area_paint(event)


class GCodeCodeEdit(QPlainTextEdit):
    """Lightweight industrial code editor with line numbers, active-line & error highlighting."""

    def __init__(self, font_size: int = 11, parent: QWidget | None = None) -> None:
        super().__init__(parent)
        self.setFont(QFont("Consolas", font_size))
        self.setLineWrapMode(QPlainTextEdit.LineWrapMode.NoWrap)
        self.setTabStopDistance(28.0)

        self._highlighter = GCodeHighlighter(self.document())
        self._line_area = _LineNumberArea(self)
        self._active_line: Optional[int] = None
        self._error_lines: List[int] = []

        self.blockCountChanged.connect(self._update_area_width)
        self.updateRequest.connect(self._update_area)
        self.cursorPositionChanged.connect(self._refresh_extra_selections)
        self._update_area_width(0)

    def set_editor_font_size(self, pt: int) -> None:
        self.setFont(QFont("Consolas", pt))
        self._update_area_width(0)

    def line_number_area_width(self) -> int:
        digits = max(3, len(str(max(1, self.blockCount()))))
        return 14 + self.fontMetrics().horizontalAdvance("9") * digits

    def _update_area_width(self, _count: int) -> None:
        self.setViewportMargins(self.line_number_area_width(), 0, 0, 0)

    def _update_area(self, rect: QRect, dy: int) -> None:
        if dy:
            self._line_area.scroll(0, dy)
        else:
            self._line_area.update(0, rect.y(), self._line_area.width(), rect.height())
        if rect.contains(self.viewport().rect()):
            self._update_area_width(0)

    def resizeEvent(self, event) -> None:  # type: ignore[override]
        super().resizeEvent(event)
        cr = self.contentsRect()
        self._line_area.setGeometry(QRect(cr.left(), cr.top(), self.line_number_area_width(), cr.height()))

    def line_number_area_paint(self, event) -> None:
        painter = QPainter(self._line_area)
        painter.fillRect(event.rect(), QColor("#0B0F15"))

        block = self.firstVisibleBlock()
        block_num = block.blockNumber()
        top = round(self.blockBoundingGeometry(block).translated(self.contentOffset()).top())
        bottom = top + round(self.blockBoundingRect(block).height())

        while block.isValid() and top <= event.rect().bottom():
            if block.isVisible() and bottom >= event.rect().top():
                ln = block_num + 1
                color = QColor("#EF4444") if ln in self._error_lines else QColor("#64748B")
                painter.setPen(color)
                painter.drawText(
                    0, top, self._line_area.width() - 6, self.fontMetrics().height(),
                    Qt.AlignmentFlag.AlignRight, str(ln),
                )
            block = block.next()
            top = bottom
            bottom = top + round(self.blockBoundingRect(block).height())
            block_num += 1

    def set_active_execution_line(self, line_no: Optional[int]) -> None:
        self._active_line = line_no
        self._refresh_extra_selections()
        if line_no and line_no >= 1:
            block = self.document().findBlockByNumber(line_no - 1)
            if block.isValid():
                cur = QTextCursor(block)
                self.setTextCursor(cur)
                self.centerCursor()

    def set_error_lines(self, lines: List[int]) -> None:
        self._error_lines = list(lines)
        self._refresh_extra_selections()
        self._line_area.update()

    def _refresh_extra_selections(self) -> None:
        selections: List[QTextEdit.ExtraSelection] = []

        # Current cursor line subtle highlight
        cur_sel = QTextEdit.ExtraSelection()
        cur_sel.format.setBackground(QColor("#16202C"))
        cur_sel.format.setProperty(QTextFormat.Property.FullWidthSelection, True)
        cur_sel.cursor = self.textCursor()
        cur_sel.cursor.clearSelection()
        selections.append(cur_sel)

        # Error lines
        for ln in self._error_lines:
            block = self.document().findBlockByNumber(ln - 1)
            if block.isValid():
                sel = QTextEdit.ExtraSelection()
                sel.format.setBackground(QColor("#3B151C"))
                sel.format.setProperty(QTextFormat.Property.FullWidthSelection, True)
                sel.cursor = QTextCursor(block)
                selections.append(sel)

        # Active simulation step line
        if self._active_line and self._active_line >= 1:
            block = self.document().findBlockByNumber(self._active_line - 1)
            if block.isValid():
                sel = QTextEdit.ExtraSelection()
                sel.format.setBackground(QColor("#173B56"))
                sel.format.setProperty(QTextFormat.Property.FullWidthSelection, True)
                sel.cursor = QTextCursor(block)
                selections.append(sel)

        self.setExtraSelections(selections)

    def keyPressEvent(self, event) -> None:  # type: ignore[override]
        # Auto-indent on Enter
        if event.key() in (Qt.Key.Key_Return, Qt.Key.Key_Enter):
            cur = self.textCursor()
            line_text = cur.block().text()
            indent = re.match(r"^\s*", line_text).group(0)
            super().keyPressEvent(event)
            self.insertPlainText(indent)
            return
        super().keyPressEvent(event)

    def toggle_comment_current_line(self) -> None:
        cur = self.textCursor()
        cur.movePosition(QTextCursor.MoveOperation.StartOfLine)
        cur.movePosition(QTextCursor.MoveOperation.EndOfLine, QTextCursor.MoveMode.KeepAnchor)
        txt = cur.selectedText().strip()
        if txt.startswith("(") and txt.endswith(")"):
            cur.insertText(txt[1:-1].strip())
        elif txt:
            cur.insertText(f"({txt})")
