"""Dimensioned Drawing Challenges View with Blueprint Canvas & Geometry Grader (Section 7)."""

from __future__ import annotations

from typing import Callable

from PySide6.QtCore import QPointF, Qt
from PySide6.QtGui import QColor, QFont, QPainter, QPen
from PySide6.QtWidgets import (
    QHBoxLayout,
    QLabel,
    QListWidget,
    QPushButton,
    QSplitter,
    QTextBrowser,
    QVBoxLayout,
    QWidget,
)

from manual_gcode_studio.challenges.evaluator import DRAWING_CHALLENGES, DrawingChallenge, evaluate_drawing_challenge
from manual_gcode_studio.core.models import AppSettings, MachineType
from manual_gcode_studio.sim2d.backplot_widget import ToolpathBackplotWidget
from manual_gcode_studio.ui.widgets.gcode_editor import GCodeCodeEdit


class _BlueprintWidget(QWidget):
    """Renders a clean technical blueprint sketch of the challenge part & dimensions."""

    def __init__(self, parent: QWidget | None = None) -> None:
        super().__init__(parent)
        self.setMinimumHeight(180)
        self.challenge: DrawingChallenge | None = None

    def set_challenge(self, ch: DrawingChallenge) -> None:
        self.challenge = ch
        self.update()

    def paintEvent(self, _event) -> None:  # type: ignore[override]
        p = QPainter(self)
        p.setRenderHint(QPainter.RenderHint.Antialiasing)
        w, h = self.width(), self.height()
        p.fillRect(0, 0, w, h, QColor("#0B1626"))
        p.setPen(QPen(QColor("#1E3A5F"), 1))
        p.drawRect(4, 4, w - 8, h - 8)

        if not self.challenge:
            return

        if self.challenge.machine == MachineType.MILL_3AXIS:
            scale = min((w - 80) / 100.0, (h - 60) / 70.0)
            ox, oy = 40.0, h - 32.0
            for prim in self.challenge.drawing_primitives:
                kind = prim[0]
                if kind == "rect":
                    _, x, y, rw, rh = prim
                    p.setPen(QPen(QColor("#38BDF8"), 2))
                    p.drawRect(int(ox + x * scale), int(oy - (y + rh) * scale), int(rw * scale), int(rh * scale))
                elif kind == "circle":
                    _, cx, cy, dia = prim
                    r = (dia * 0.5) * scale
                    p.setPen(QPen(QColor("#E879F9"), 2))
                    p.drawEllipse(QPointF(ox + cx * scale, oy - cy * scale), r, r)
                elif kind == "dim":
                    _, txt, tx, ty = prim
                    p.setPen(QColor("#FCD34D"))
                    p.setFont(QFont("Barlow", 9, QFont.Weight.Bold))
                    p.drawText(int(ox + tx * scale) - 24, int(oy - ty * scale), txt)
        else:
            # Lathe cross-section blueprint
            ox, oy = w - 45.0, h * 0.5
            scale = min((w - 90) / 60.0, (h - 40) / 60.0)
            p.setPen(QPen(QColor("#64748B"), 1, Qt.PenStyle.DashLine))
            p.drawLine(15, int(oy), w - 15, int(oy))
            for prim in self.challenge.drawing_primitives:
                if prim[0] == "profile":
                    pts = prim[1]
                    p.setPen(QPen(QColor("#38BDF8"), 2))
                    for i in range(len(pts) - 1):
                        z0, d0 = pts[i]
                        z1, d1 = pts[i + 1]
                        p.drawLine(QPointF(ox + z0 * scale, oy - d0 * 0.5 * scale), QPointF(ox + z1 * scale, oy - d1 * 0.5 * scale))
                        p.drawLine(QPointF(ox + z0 * scale, oy + d0 * 0.5 * scale), QPointF(ox + z1 * scale, oy + d1 * 0.5 * scale))
                    p.setPen(QColor("#FCD34D"))
                    p.setFont(QFont("Barlow", 9, QFont.Weight.Bold))
                    p.drawText(20, 22, "Ø24×20mm  |  Ø38×40mm  |  Stock Ø50mm  (Z0 = Right Face)")


class DrawingChallengesView(QWidget):
    def __init__(
        self,
        get_settings: Callable[[], AppSettings],
        parent: QWidget | None = None,
    ) -> None:
        super().__init__(parent)
        self._get_settings = get_settings
        self._active: DrawingChallenge = DRAWING_CHALLENGES[0]
        self._build_ui()
        self._select(0)

    def _build_ui(self) -> None:
        outer = QVBoxLayout(self)
        outer.setContentsMargins(10, 8, 10, 8)

        split = QSplitter(Qt.Orientation.Horizontal)

        left = QWidget()
        ll = QVBoxLayout(left)
        ll.setContentsMargins(0, 0, 0, 0)
        hdr = QLabel("DRAWING CHALLENGES")
        hdr.setObjectName("SectionHeading")
        ll.addWidget(hdr)

        self.ch_list = QListWidget()
        for ch in DRAWING_CHALLENGES:
            self.ch_list.addItem(f"[{ch.difficulty}] {ch.title}")
        self.ch_list.currentRowChanged.connect(self._select)
        ll.addWidget(self.ch_list, 1)

        self.blueprint = _BlueprintWidget()
        ll.addWidget(self.blueprint, 1)

        self.spec_lbl = QLabel("")
        self.spec_lbl.setWordWrap(True)
        self.spec_lbl.setObjectName("MutedLabel")
        ll.addWidget(self.spec_lbl)
        split.addWidget(left)

        right = QWidget()
        rl = QVBoxLayout(right)
        rl.setContentsMargins(6, 0, 0, 0)

        bar = QHBoxLayout()
        self.title_lbl = QLabel("")
        self.title_lbl.setObjectName("PageTitle")
        bar.addWidget(self.title_lbl)
        bar.addStretch()

        btn_hint = QPushButton("Show Hint")
        btn_reset = QPushButton("Reset Starter")
        btn_grade = QPushButton("✔ Evaluate Geometry & Safety")
        btn_grade.setObjectName("PrimaryButton")
        btn_hint.clicked.connect(self._show_hint)
        btn_reset.clicked.connect(lambda: self.editor.setPlainText(self._active.starter_code))
        btn_grade.clicked.connect(self.grade_submission)
        for b in (btn_hint, btn_reset, btn_grade):
            bar.addWidget(b)
        rl.addLayout(bar)

        work_split = QSplitter(Qt.Orientation.Horizontal)
        self.editor = GCodeCodeEdit(font_size=10)
        work_split.addWidget(self.editor)

        eval_col = QSplitter(Qt.Orientation.Vertical)
        self.backplot = ToolpathBackplotWidget()
        self.report_view = QTextBrowser()
        eval_col.addWidget(self.backplot)
        eval_col.addWidget(self.report_view)
        eval_col.setSizes([320, 220])
        work_split.addWidget(eval_col)
        work_split.setSizes([420, 480])

        rl.addWidget(work_split, 1)
        split.addWidget(right)
        split.setSizes([310, 900])
        outer.addWidget(split)

    def _select(self, row: int) -> None:
        if row < 0 or row >= len(DRAWING_CHALLENGES):
            return
        ch = DRAWING_CHALLENGES[row]
        self._active = ch
        self.title_lbl.setText(ch.title)
        self.blueprint.set_challenge(ch)
        self.spec_lbl.setText(
            f"Material: {ch.material}\nStock: {ch.stock_spec}\nDatum: {ch.datum}\n"
            f"Tools: {ch.tools}\n\nGoal:\n{ch.requirements}"
        )
        self.editor.setPlainText(ch.starter_code)
        self.report_view.setHtml("<p style='color:#94A3B8;'>Write your program and click <b>Evaluate Geometry & Safety</b>.</p>")

    def _show_hint(self) -> None:
        self.report_view.setHtml(f"<h4 style='color:#F59E0B;'>Engineering Hint</h4><p>{self._active.hint}</p>")

    def grade_submission(self) -> None:
        s = self._get_settings()
        ev = evaluate_drawing_challenge(self._active, self.editor.toPlainText(), controller_id=s.controller_id)
        if ev.execution:
            self.backplot.set_execution_result(ev.execution)
        color = "#10B981" if ev.passed else "#EF4444"
        status = f"PASSED ({ev.score}%)" if ev.passed else f"NEEDS REVISION ({ev.score}%)"
        rows_html = "".join(
            f"<li style='color:{'#10B981' if c.passed else '#EF4444'};'>"
            f"{'✔' if c.passed else '✖'} {c.criterion}{f' ({c.detail})' if c.detail else ''}</li>"
            for c in ev.checks
        )
        self.report_view.setHtml(f"<h3 style='color:{color};'>{status}</h3><ul>{rows_html}</ul>")
