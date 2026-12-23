"""6-Level Learning Center View with Assessments & 1-Click Simulator Load (Section 2)."""

from __future__ import annotations

from typing import Callable

from PySide6.QtCore import Qt
from PySide6.QtWidgets import (
    QButtonGroup,
    QFrame,
    QHBoxLayout,
    QLabel,
    QListWidget,
    QPushButton,
    QRadioButton,
    QSplitter,
    QTextBrowser,
    QVBoxLayout,
    QWidget,
)

from manual_gcode_studio.core.models import MachineType
from manual_gcode_studio.curriculum.lessons import CURRICULUM_LESSONS, LessonModule


class LearningCenterView(QWidget):
    def __init__(
        self,
        on_load_in_simulator: Callable[[str, MachineType], None],
        parent: QWidget | None = None,
    ) -> None:
        super().__init__(parent)
        self._on_load = on_load_in_simulator
        self._active: LessonModule = CURRICULUM_LESSONS[0]
        self._build_ui()
        self._select_lesson(0)

    def _build_ui(self) -> None:
        outer = QVBoxLayout(self)
        outer.setContentsMargins(12, 10, 12, 10)

        split = QSplitter(Qt.Orientation.Horizontal)

        left = QWidget()
        ll = QVBoxLayout(left)
        ll.setContentsMargins(0, 0, 0, 0)
        hdr = QLabel("6-LEVEL CNC CURRICULUM")
        hdr.setObjectName("SectionHeading")
        ll.addWidget(hdr)
        self.lesson_list = QListWidget()
        for ls in CURRICULUM_LESSONS:
            self.lesson_list.addItem(f"[{ls.level_name}] {ls.title}")
        self.lesson_list.currentRowChanged.connect(self._select_lesson)
        ll.addWidget(self.lesson_list)
        split.addWidget(left)

        right = QWidget()
        rl = QVBoxLayout(right)
        rl.setContentsMargins(8, 0, 0, 0)
        rl.setSpacing(8)

        top = QHBoxLayout()
        self.title_lbl = QLabel("")
        self.title_lbl.setObjectName("PageTitle")
        top.addWidget(self.title_lbl)
        top.addStretch()
        btn_load = QPushButton("Load Example in Simulator →")
        btn_load.setObjectName("PrimaryButton")
        btn_load.clicked.connect(lambda: self._on_load(self._active.sample_gcode, self._active.machine))
        top.addWidget(btn_load)
        rl.addLayout(top)

        self.browser = QTextBrowser()
        rl.addWidget(self.browser, 3)

        # Assessment card
        quiz_card = QFrame()
        quiz_card.setObjectName("Card")
        ql = QVBoxLayout(quiz_card)
        ql.setContentsMargins(12, 10, 12, 10)
        qhdr = QLabel("LESSON KNOWLEDGE CHECK")
        qhdr.setObjectName("SectionHeading")
        ql.addWidget(qhdr)
        self.quiz_q_lbl = QLabel("")
        self.quiz_q_lbl.setWordWrap(True)
        ql.addWidget(self.quiz_q_lbl)

        self.radio_group = QButtonGroup(self)
        self.radios = []
        for i in range(4):
            rb = QRadioButton("")
            self.radio_group.addButton(rb, i)
            ql.addWidget(rb)
            self.radios.append(rb)

        qrow = QHBoxLayout()
        btn_check = QPushButton("Check Answer")
        btn_check.setObjectName("PrimaryButton")
        btn_check.clicked.connect(self._check_quiz)
        self.quiz_feedback = QLabel("")
        qrow.addWidget(btn_check)
        qrow.addWidget(self.quiz_feedback)
        qrow.addStretch()
        ql.addLayout(qrow)

        rl.addWidget(quiz_card, 1)
        split.addWidget(right)
        split.setSizes([310, 860])
        outer.addWidget(split)

    def _select_lesson(self, row: int) -> None:
        if row < 0 or row >= len(CURRICULUM_LESSONS):
            return
        ls = CURRICULUM_LESSONS[row]
        self._active = ls
        self.title_lbl.setText(f"{ls.level_name}: {ls.title}")
        self.browser.setHtml(
            f"<h4 style='color:#22D3EE;'>Concept</h4><p>{ls.concept}</p>"
            f"<h4 style='color:#38BDF8;'>Command Syntax</h4><pre style='color:#34D399;'>{ls.syntax}</pre>"
            f"<h4 style='color:#22D3EE;'>EV / Production Manufacturing Use</h4><p>{ls.manufacturing_use}</p>"
            f"<h4 style='color:#F59E0B;'>Common Shop-Floor Mistakes</h4><p>{ls.common_mistakes}</p>"
            f"<h4 style='color:#10B981;'>Hands-On Exercise</h4><p>{ls.exercise}</p>"
            f"<h4 style='color:#22D3EE;'>Annotated G-Code Example</h4><pre style='color:#E6EDF3;'>{ls.sample_gcode}</pre>"
        )
        self.quiz_q_lbl.setText(ls.quiz_question)
        self.radio_group.setExclusive(False)
        for i, rb in enumerate(self.radios):
            rb.setChecked(False)
            rb.setText(ls.quiz_options[i])
        self.radio_group.setExclusive(True)
        self.quiz_feedback.setText("")

    def _check_quiz(self) -> None:
        picked = self.radio_group.checkedId()
        if picked < 0:
            self.quiz_feedback.setText("Select an option first.")
            return
        if picked == self._active.quiz_answer_index:
            self.quiz_feedback.setStyleSheet("color: #10B981; font-weight: 700;")
            self.quiz_feedback.setText("✔ Correct!")
        else:
            self.quiz_feedback.setStyleSheet("color: #EF4444; font-weight: 700;")
            self.quiz_feedback.setText("✖ Not quite — review the concept and try again.")
