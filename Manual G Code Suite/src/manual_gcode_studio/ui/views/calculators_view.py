"""Shop-Floor CNC Machining Calculators View (Section 12)."""

from __future__ import annotations

import math
from typing import Callable

from PySide6.QtWidgets import (
    QDoubleSpinBox,
    QFormLayout,
    QFrame,
    QGridLayout,
    QLabel,
    QPushButton,
    QVBoxLayout,
    QWidget,
)

from manual_gcode_studio.core.models import AppSettings, UnitSystem


class CalculatorsView(QWidget):
    def __init__(self, get_settings: Callable[[], AppSettings], parent: QWidget | None = None) -> None:
        super().__init__(parent)
        self._get_settings = get_settings
        self._build_ui()
        self.recalculate_all()

    def _build_ui(self) -> None:
        outer = QVBoxLayout(self)
        outer.setContentsMargins(16, 14, 16, 14)

        title = QLabel("Shop-Floor CNC Machining Calculators")
        title.setObjectName("PageTitle")
        outer.addWidget(title)

        grid = QGridLayout()
        grid.setSpacing(12)

        # 1. Milling Speeds & Feeds
        c1, f1 = self._card("1. Milling Speeds, Feeds & MRR")
        self.m_vc = self._spin(180.0, 1.0, 3000.0)
        self.m_d = self._spin(10.0, 0.5, 250.0)
        self.m_z = self._spin(3.0, 1.0, 20.0, dec=0)
        self.m_fz = self._spin(0.06, 0.001, 2.0, dec=3)
        self.m_ap = self._spin(4.0, 0.1, 100.0)
        self.m_ae = self._spin(3.0, 0.1, 200.0)
        f1.addRow("Cutting Speed Vc (m/min or SFM):", self.m_vc)
        f1.addRow("Tool Diameter D:", self.m_d)
        f1.addRow("Flutes (Z):", self.m_z)
        f1.addRow("Chip Load fz:", self.m_fz)
        f1.addRow("Depth of Cut (ap):", self.m_ap)
        f1.addRow("Width of Cut (ae):", self.m_ae)
        self.m_out = QLabel("")
        self.m_out.setStyleSheet("color:#22D3EE; font-family:Consolas; font-weight:700;")
        f1.addRow(self.m_out)
        grid.addWidget(c1, 0, 0)

        # 2. Lathe CSS & Feed/Rev
        c2, f2 = self._card("2. Lathe CSS (G96/G50) & Feed/Rev")
        self.l_vc = self._spin(180.0, 1.0, 2000.0)
        self.l_od = self._spin(40.0, 1.0, 500.0)
        self.l_clamp = self._spin(2500.0, 100.0, 12000.0, dec=0)
        self.l_fn = self._spin(0.20, 0.01, 2.0, dec=3)
        f2.addRow("Surface Speed Vc:", self.l_vc)
        f2.addRow("Cut Diameter X:", self.l_od)
        f2.addRow("G50 Max RPM Clamp:", self.l_clamp)
        f2.addRow("Feed/Rev fn (G99):", self.l_fn)
        self.l_out = QLabel("")
        self.l_out.setStyleSheet("color:#10B981; font-family:Consolas; font-weight:700;")
        f2.addRow(self.l_out)
        grid.addWidget(c2, 0, 1)

        # 3. Rigid Tapping & Thread Pitch
        c3, f3 = self._card("3. Rigid Tapping (G84) & Threading")
        self.t_rpm = self._spin(800.0, 50.0, 6000.0, dec=0)
        self.t_pitch = self._spin(1.25, 0.1, 10.0, dec=3)
        self.t_major = self._spin(8.0, 1.0, 100.0)
        f3.addRow("Tapping RPM:", self.t_rpm)
        f3.addRow("Thread Pitch (mm or 1/TPI in):", self.t_pitch)
        f3.addRow("Nominal Major Ø:", self.t_major)
        self.t_out = QLabel("")
        self.t_out.setStyleSheet("color:#F59E0B; font-family:Consolas; font-weight:700;")
        f3.addRow(self.t_out)
        grid.addWidget(c3, 1, 0)

        # 4. Manual Cycle Time Calculator
        c4, f4 = self._card("4. Manual Cycle-Time Estimator")
        self.ct_dist = self._spin(450.0, 0.0, 50000.0)
        self.ct_feed = self._spin(600.0, 1.0, 20000.0)
        self.ct_tc = self._spin(2.0, 0.0, 50.0, dec=0)
        self.ct_tc_sec = self._spin(6.0, 1.0, 60.0)
        f4.addRow("Total Cut Length:", self.ct_dist)
        f4.addRow("Avg Cutting Feedrate:", self.ct_feed)
        f4.addRow("Tool Changes:", self.ct_tc)
        f4.addRow("Sec per Tool Change:", self.ct_tc_sec)
        self.ct_out = QLabel("")
        self.ct_out.setStyleSheet("color:#38BDF8; font-family:Consolas; font-weight:700;")
        f4.addRow(self.ct_out)
        grid.addWidget(c4, 1, 1)

        outer.addLayout(grid, 1)

        btn_calc = QPushButton("Recalculate All")
        btn_calc.setObjectName("PrimaryButton")
        btn_calc.clicked.connect(self.recalculate_all)
        outer.addWidget(btn_calc)

    def _card(self, title: str) -> tuple[QFrame, QFormLayout]:
        card = QFrame()
        card.setObjectName("Card")
        v = QVBoxLayout(card)
        v.setContentsMargins(14, 12, 14, 12)
        h = QLabel(title)
        h.setObjectName("SectionHeading")
        v.addWidget(h)
        form = QFormLayout()
        v.addLayout(form)
        return card, form

    def _spin(self, val: float, lo: float, hi: float, dec: int = 2) -> QDoubleSpinBox:
        s = QDoubleSpinBox()
        s.setRange(lo, hi)
        s.setDecimals(dec)
        s.setValue(val)
        s.valueChanged.connect(self.recalculate_all)
        return s

    def recalculate_all(self) -> None:
        u = UnitSystem(self._get_settings().unit_system)
        # Mill
        vc, d, z, fz = self.m_vc.value(), self.m_d.value(), self.m_z.value(), self.m_fz.value()
        rpm = ((1000.0 * vc) / (math.pi * d)) if u == UnitSystem.METRIC else ((3.8197 * vc) / d)
        feed = rpm * z * fz
        mrr = (self.m_ap.value() * self.m_ae.value() * feed) / (1000.0 if u == UnitSystem.METRIC else 1.0)
        mrr_u = "cm³/min" if u == UnitSystem.METRIC else "in³/min"
        self.m_out.setText(f"S{int(round(rpm))} M03  |  F{feed:.1f} {u.feed_per_min_unit}  |  MRR: {mrr:.2f} {mrr_u}")

        # Lathe
        l_vc, od, clamp, fn = self.l_vc.value(), self.l_od.value(), self.l_clamp.value(), self.l_fn.value()
        raw_rpm = ((1000.0 * l_vc) / (math.pi * od)) if u == UnitSystem.METRIC else ((3.8197 * l_vc) / od)
        eff_rpm = min(raw_rpm, clamp)
        clamped = " (G50 CLAMPED)" if raw_rpm > clamp else ""
        self.l_out.setText(f"RPM @ Ø{od:g}: {int(round(eff_rpm))}{clamped}\nG50 S{int(clamp)} / G96 S{int(l_vc)} M03 / G99 F{fn:.3f}")

        # Tapping
        tap_f = self.t_rpm.value() * self.t_pitch.value()
        tap_drill = self.t_major.value() - self.t_pitch.value()
        self.t_out.setText(f"G84 Feed: F{tap_f:.1f} {u.feed_per_min_unit}  |  Approx Tap Drill: Ø{tap_drill:.2f} {u.length_unit}")

        # Cycle time
        cut_sec = (self.ct_dist.value() / max(1e-6, self.ct_feed.value())) * 60.0
        tc_sec = self.ct_tc.value() * self.ct_tc_sec.value()
        tot = cut_sec + tc_sec
        self.ct_out.setText(f"Est. Cut: {cut_sec:.1f} s  +  Tool Change: {tc_sec:.1f} s  =  {tot:.1f} s ({tot/60.0:.2f} min)")
