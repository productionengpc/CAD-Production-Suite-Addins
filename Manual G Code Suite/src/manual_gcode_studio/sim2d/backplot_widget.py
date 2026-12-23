"""Live 2D/Isometric (Mill) and XZ Cross-Section (Lathe) Toolpath Backplot Widget (Phase 4)."""

from __future__ import annotations

import math
from typing import Callable, List, Optional, Tuple

from PySide6.QtCore import QPointF, Qt, QTimer
from PySide6.QtGui import QColor, QFont, QMouseEvent, QPainter, QPainterPath, QPen, QWheelEvent
from PySide6.QtWidgets import (
    QCheckBox,
    QHBoxLayout,
    QLabel,
    QPushButton,
    QSlider,
    QVBoxLayout,
    QWidget,
)

from manual_gcode_studio.core.models import MachineType
from manual_gcode_studio.core.tool_table import KeepOutZone
from manual_gcode_studio.execution.engine import ExecutionResult, MoveSegment, MoveType


class _BackplotCanvas(QWidget):
    """High-DPI QPainter canvas for 2D XY/XZ/Iso Mill and XZ Lathe toolpath rendering."""

    def __init__(self, parent: QWidget | None = None) -> None:
        super().__init__(parent)
        self.setMinimumHeight(260)
        self.setMouseTracking(True)
        self.result: Optional[ExecutionResult] = None
        self.keep_out_zones: List[KeepOutZone] = []
        self.view_mode: str = "XY"  # XY | XZ | ISO | LATHE_XZ
        self.current_step: int = 0
        self.show_rapids: bool = True
        self.scale: float = 3.0
        self.pan_x: float = 0.0
        self.pan_y: float = 0.0
        self._drag_pos: Optional[QPointF] = None
        self._press_pos: Optional[QPointF] = None
        self._hover_screen: Optional[QPointF] = None
        self._hover_seg_idx: Optional[int] = None
        self.on_segment_clicked: Optional[Callable[[int], None]] = None

    def set_result(self, result: ExecutionResult, reset_step: bool = True) -> None:
        self.result = result
        if result.machine == MachineType.LATHE_2AXIS:
            self.view_mode = "LATHE_XZ"
        elif self.view_mode == "LATHE_XZ":
            self.view_mode = "XY"
        if reset_step:
            self.current_step = len(result.segments)
        self.fit_view()

    def _project(self, x: float, y: float, z: float) -> Tuple[float, float]:
        if self.view_mode == "LATHE_XZ":
            return (z, x * 0.5)
        if self.view_mode == "XZ":
            return (x, z)
        if self.view_mode == "ISO":
            ang = math.radians(30.0)
            return ((x - y) * math.cos(ang), (x + y) * math.sin(ang) * 0.65 + z)
        return (x, y)

    def _to_screen(self, u: float, v: float) -> QPointF:
        w, h = max(1, self.width()), max(1, self.height())
        return QPointF(w * 0.5 + (u + self.pan_x) * self.scale, h * 0.5 - (v + self.pan_y) * self.scale)

    def _from_screen(self, sx: float, sy: float) -> Tuple[float, float]:
        w, h = max(1, self.width()), max(1, self.height())
        u = (sx - w * 0.5) / max(1e-6, self.scale) - self.pan_x
        v = -(sy - h * 0.5) / max(1e-6, self.scale) - self.pan_y
        return (u, v)

    def _find_nearest_segment(self, pos: QPointF, max_px: float = 12.0) -> Optional[int]:
        if not self.result or not self.result.segments:
            return None
        best_idx: Optional[int] = None
        best_d2 = max_px * max_px
        px, py = pos.x(), pos.y()
        for idx, seg in enumerate(self.result.segments[: self.current_step]):
            if seg.move_type == MoveType.RAPID and not self.show_rapids:
                continue
            pts = seg.points
            for i in range(len(pts) - 1):
                a = self._to_screen(*self._project(*pts[i]))
                b = self._to_screen(*self._project(*pts[i + 1]))
                ax, ay, bx, by = a.x(), a.y(), b.x(), b.y()
                dx, dy = bx - ax, by - ay
                l2 = dx * dx + dy * dy
                t = 0.0 if l2 < 1e-6 else max(0.0, min(1.0, ((px - ax) * dx + (py - ay) * dy) / l2))
                cx, cy = ax + t * dx, ay + t * dy
                d2 = (px - cx) ** 2 + (py - cy) ** 2
                if d2 < best_d2:
                    best_d2 = d2
                    best_idx = idx
        return best_idx

    def fit_view(self) -> None:
        # Draw Keep-Out Zones (Mill Clamps / Lathe Chuck Jaws)
        for z in self.keep_out_zones:
            if self.view_mode == "LATHE_XZ" and z.kind == "lathe_chuck":
                p1 = self._to_screen(z.z_max_chuck - 30.0, z.od_max_chuck * 0.5)
                p2 = self._to_screen(z.z_max_chuck, -z.od_max_chuck * 0.5)
                p.setPen(QPen(QColor("#EF4444"), 1.5, Qt.PenStyle.DashLine))
                p.setBrush(QColor(239, 68, 68, 35))
                p.drawRect(int(min(p1.x(), p2.x())), int(min(p1.y(), p2.y())), int(abs(p2.x() - p1.x())), int(abs(p2.y() - p1.y())))
                p.setPen(QColor("#FCA5A5"))
                p.drawText(int(min(p1.x(), p2.x())) + 4, int(min(p1.y(), p2.y())) + 14, z.name)
            elif self.view_mode == "XY" and z.kind == "mill_clamp":
                p1 = self._to_screen(z.x_min, z.y_max)
                p2 = self._to_screen(z.x_max, z.y_min)
                p.setPen(QPen(QColor("#EF4444"), 1.5, Qt.PenStyle.DashLine))
                p.setBrush(QColor(239, 68, 68, 40))
                p.drawRect(int(p1.x()), int(p1.y()), int(p2.x() - p1.x()), int(p2.y() - p1.y()))
                p.setPen(QColor("#FCA5A5"))
                p.drawText(int(p1.x()) + 4, int(p1.y()) + 14, z.name)

        if not self.result or not self.result.segments:
            self.scale, self.pan_x, self.pan_y = 3.0, 0.0, 0.0
            self.update()
            return
        us, vs = [0.0], [0.0]
        for seg in self.result.segments:
            for px, py, pz in seg.points:
                u, v = self._project(px, py, pz)
                us.append(u)
                vs.append(v)
                if self.view_mode == "LATHE_XZ":
                    vs.append(-v)
        span_u = max(10.0, max(us) - min(us))
        span_v = max(10.0, max(vs) - min(vs))
        w, h = max(200, self.width()), max(200, self.height())
        self.scale = min((w * 0.78) / span_u, (h * 0.78) / span_v)
        self.pan_x = -0.5 * (min(us) + max(us))
        self.pan_y = -0.5 * (min(vs) + max(vs))
        self.update()

    def wheelEvent(self, event: QWheelEvent) -> None:  # type: ignore[override]
        factor = 1.15 if event.angleDelta().y() > 0 else 1.0 / 1.15
        self.scale = max(0.05, min(250.0, self.scale * factor))
        self.update()

    def mousePressEvent(self, event: QMouseEvent) -> None:  # type: ignore[override]
        if event.button() == Qt.MouseButton.LeftButton:
            self._drag_pos = event.position()
            self._press_pos = event.position()

    def mouseMoveEvent(self, event: QMouseEvent) -> None:  # type: ignore[override]
        self._hover_screen = event.position()
        if self._drag_pos is not None:
            delta = event.position() - self._drag_pos
            self._drag_pos = event.position()
            self.pan_x += delta.x() / max(1e-6, self.scale)
            self.pan_y -= delta.y() / max(1e-6, self.scale)
        else:
            self._hover_seg_idx = self._find_nearest_segment(event.position())
        self.update()

    def mouseReleaseEvent(self, event: QMouseEvent) -> None:  # type: ignore[override]
        if self._press_pos is not None:
            moved = (event.position() - self._press_pos).manhattanLength()
            if moved < 5.0:
                hit = self._find_nearest_segment(event.position(), max_px=14.0)
                if hit is not None and self.on_segment_clicked:
                    self.on_segment_clicked(hit)
        self._drag_pos = None
        self._press_pos = None

    def leaveEvent(self, _event) -> None:  # type: ignore[override]
        self._hover_screen = None
        self._hover_seg_idx = None
        self.update()

    def paintEvent(self, _event) -> None:  # type: ignore[override]
        p = QPainter(self)
        p.setRenderHint(QPainter.RenderHint.Antialiasing)
        w, h = self.width(), self.height()
        p.fillRect(0, 0, w, h, QColor("#090D12"))

        # Adaptive grid
        raw_step = 55.0 / max(1e-6, self.scale)
        exp = 10.0 ** math.floor(math.log10(max(1e-4, raw_step)))
        step = exp * 10.0
        for mult in (1.0, 2.0, 5.0, 10.0):
            if exp * mult >= raw_step:
                step = exp * mult
                break

        u_l = -w * 0.5 / self.scale - self.pan_x
        u_r = w * 0.5 / self.scale - self.pan_x
        v_b = -h * 0.5 / self.scale - self.pan_y
        v_t = h * 0.5 / self.scale - self.pan_y

        p.setPen(QPen(QColor("#141C27"), 1))
        u = math.floor(u_l / step) * step
        while u <= u_r:
            sx = self._to_screen(u, 0).x()
            p.drawLine(QPointF(sx, 0), QPointF(sx, h))
            u += step
        v = math.floor(v_b / step) * step
        while v <= v_t:
            sy = self._to_screen(0, v).y()
            p.drawLine(QPointF(0, sy), QPointF(w, sy))
            v += step

        # Origin & axes
        orig = self._to_screen(0, 0)
        if self.view_mode == "LATHE_XZ":
            p.setPen(QPen(QColor("#475569"), 1, Qt.PenStyle.DashLine))
            p.drawLine(QPointF(0, orig.y()), QPointF(w, orig.y()))
            p.setPen(QPen(QColor("#334155"), 1))
            p.drawLine(QPointF(orig.x(), 0), QPointF(orig.x(), h))
            p.setPen(QColor("#F59E0B"))
            p.drawText(int(orig.x()) + 6, int(orig.y()) - 6, "Z0 / X0 (Centerline)")
        else:
            p.setPen(QPen(QColor("#EF4444"), 2))
            p.drawLine(orig, QPointF(orig.x() + 36, orig.y()))
            p.setPen(QPen(QColor("#10B981"), 2))
            p.drawLine(orig, QPointF(orig.x(), orig.y() - 36))
            p.setPen(QColor("#F59E0B"))
            p.drawText(int(orig.x()) + 6, int(orig.y()) + 14, "G54")

        # Draw Keep-Out Zones (Mill Clamps / Lathe Chuck Jaws)
        for z in self.keep_out_zones:
            if self.view_mode == "LATHE_XZ" and z.kind == "lathe_chuck":
                p1 = self._to_screen(z.z_max_chuck - 30.0, z.od_max_chuck * 0.5)
                p2 = self._to_screen(z.z_max_chuck, -z.od_max_chuck * 0.5)
                p.setPen(QPen(QColor("#EF4444"), 1.5, Qt.PenStyle.DashLine))
                p.setBrush(QColor(239, 68, 68, 35))
                p.drawRect(int(min(p1.x(), p2.x())), int(min(p1.y(), p2.y())), int(abs(p2.x() - p1.x())), int(abs(p2.y() - p1.y())))
                p.setPen(QColor("#FCA5A5"))
                p.drawText(int(min(p1.x(), p2.x())) + 4, int(min(p1.y(), p2.y())) + 14, z.name)
            elif self.view_mode == "XY" and z.kind == "mill_clamp":
                p1 = self._to_screen(z.x_min, z.y_max)
                p2 = self._to_screen(z.x_max, z.y_min)
                p.setPen(QPen(QColor("#EF4444"), 1.5, Qt.PenStyle.DashLine))
                p.setBrush(QColor(239, 68, 68, 40))
                p.drawRect(int(p1.x()), int(p1.y()), int(p2.x() - p1.x()), int(p2.y() - p1.y()))
                p.setPen(QColor("#FCA5A5"))
                p.drawText(int(p1.x()) + 4, int(p1.y()) + 14, z.name)

        if not self.result or not self.result.segments:
            p.setPen(QColor("#64748B"))
            p.setFont(QFont("Barlow", 11))
            p.drawText(self.rect(), Qt.AlignmentFlag.AlignCenter, "Write or load G-code to simulate toolpath")
            return

        segs = self.result.segments[: self.current_step]
        # Ghost remaining cutting segments
        for seg in self.result.segments[self.current_step :]:
            if seg.move_type != MoveType.RAPID:
                self._draw_seg(p, seg, QColor("#1E293B"), 1.0, False, False)

        for i, seg in enumerate(segs):
            if seg.move_type == MoveType.RAPID and not self.show_rapids:
                continue
            color, width, dashed = self._seg_style(seg, i == len(segs) - 1)
            self._draw_seg(p, seg, color, width, dashed, self.view_mode == "LATHE_XZ")

        # Tool marker
        if segs:
            last = segs[-1]
            tp = self._to_screen(*self._project(last.x1, last.y1, last.z1))
            p.setPen(QPen(QColor("#FFFFFF"), 2))
            p.setBrush(QColor("#FB923C"))
            p.drawEllipse(tp, 5.5, 5.5)

        # Interactive hover crosshair & live coordinate/move readout
        if self._hover_screen is not None:
            hx, hy = self._hover_screen.x(), self._hover_screen.y()
            p.setPen(QPen(QColor(56, 189, 248, 95), 1, Qt.PenStyle.DotLine))
            p.drawLine(QPointF(hx, 0), QPointF(hx, h))
            p.drawLine(QPointF(0, hy), QPointF(w, hy))

            wu, wv = self._from_screen(hx, hy)
            u_lbl = self.result.units.length_unit if self.result else "mm"
            if self.view_mode == "LATHE_XZ":
                coord_txt = f"Z: {wu:.2f} {u_lbl}  ØX: {abs(wv) * 2.0:.2f} {u_lbl}"
            elif self.view_mode == "XZ":
                coord_txt = f"X: {wu:.2f} {u_lbl}  Z: {wv:.2f} {u_lbl}"
            else:
                coord_txt = f"X: {wu:.2f} {u_lbl}  Y: {wv:.2f} {u_lbl}"

            if self._hover_seg_idx is not None and self.result and self._hover_seg_idx < len(self.result.segments):
                hseg = self.result.segments[self._hover_seg_idx]
                self._draw_seg(p, hseg, QColor("#FFFFFF"), 3.2, False, False)
                coord_txt += f"  |  Click → Line {hseg.line} ({hseg.move_type.value.upper()} F{hseg.feed:g})"

            p.setPen(QColor("#E6EDF3"))
            p.setBrush(QColor(13, 17, 23, 215))
            box_w = min(w - 20, max(180, len(coord_txt) * 7 + 16))
            p.drawRoundedRect(10, 10, box_w, 24, 4, 4)
            p.setFont(QFont("Consolas", 9))
            p.drawText(18, 26, coord_txt)

        # Grid footer
        u_lbl = self.result.units.length_unit
        p.setPen(QColor("#64748B"))
        p.setFont(QFont("Barlow", 9))
        p.drawText(10, h - 10, f"Grid: {step:g} {u_lbl}  |  View: {self.view_mode}  |  Click Move: Inspect Line  |  Scroll: Zoom  |  Drag: Pan")

    @staticmethod
    def _seg_style(seg: MoveSegment, is_last: bool) -> Tuple[QColor, float, bool]:
        if seg.move_type == MoveType.RAPID:
            return QColor("#F59E0B"), 1.3 if is_last else 1.0, True
        if seg.move_type in (MoveType.ARC_CW, MoveType.ARC_CCW):
            return QColor("#10B981"), 3.0 if is_last else 2.0, False
        if seg.move_type == MoveType.DRILL:
            return QColor("#E879F9"), 3.0 if is_last else 2.0, False
        if seg.move_type == MoveType.THREAD:
            return QColor("#FB923C"), 2.5, False
        return QColor("#22D3EE"), 3.0 if is_last else 2.0, False

    def _draw_seg(
        self, p: QPainter, seg: MoveSegment, color: QColor, width: float, dashed: bool, lathe_mirror: bool
    ) -> None:
        if len(seg.points) < 2:
            return
        pen = QPen(color, width, Qt.PenStyle.DashLine if dashed else Qt.PenStyle.SolidLine)
        p.setPen(pen)
        path = QPainterPath()
        mpath = QPainterPath()
        for idx, (px, py, pz) in enumerate(seg.points):
            u, v = self._project(px, py, pz)
            pt = self._to_screen(u, v)
            mpt = self._to_screen(u, -v)
            if idx == 0:
                path.moveTo(pt)
                mpath.moveTo(mpt)
            else:
                path.lineTo(pt)
                mpath.lineTo(mpt)
        p.drawPath(path)

        if lathe_mirror and seg.move_type != MoveType.RAPID:
            p.setPen(QPen(QColor("#1E3A5F"), 1.0, Qt.PenStyle.DotLine))
            p.drawPath(mpath)

        # Draw G41/G42 compensated tool-center path if active
        if seg.compensated_points and len(seg.compensated_points) >= 2:
            cpath = QPainterPath()
            for idx, (cx, cy, cz) in enumerate(seg.compensated_points):
                cpt = self._to_screen(*self._project(cx, cy, cz))
                if idx == 0:
                    cpath.moveTo(cpt)
                else:
                    cpath.lineTo(cpt)
            p.setPen(QPen(QColor("#A78BFA"), 1.6, Qt.PenStyle.DashLine))
            p.drawPath(cpath)

        if seg.move_type == MoveType.DRILL and self.view_mode == "XY":
            pt = self._to_screen(*self._project(seg.x1, seg.y1, seg.z1))
            p.setPen(QPen(QColor("#E879F9"), 1.5))
            p.setBrush(Qt.BrushStyle.NoBrush)
            p.drawEllipse(pt, 5.0, 5.0)


class ToolpathBackplotWidget(QWidget):
    """Complete 2D Toolpath Simulator with view switchers, playback controls, and live HUD."""

    def __init__(
        self,
        on_line_focus: Optional[Callable[[Optional[int]], None]] = None,
        parent: QWidget | None = None,
    ) -> None:
        super().__init__(parent)
        self._on_line_focus = on_line_focus
        self._result: Optional[ExecutionResult] = None
        self._timer = QTimer(self)
        self._timer.timeout.connect(self._tick)
        self._build_ui()

    def _build_ui(self) -> None:
        layout = QVBoxLayout(self)
        layout.setContentsMargins(0, 0, 0, 0)
        layout.setSpacing(6)

        # Top view bar
        vbar = QHBoxLayout()
        hdr = QLabel("2D TOOLPATH BACKPLOT")
        hdr.setObjectName("SectionHeading")
        vbar.addWidget(hdr)
        vbar.addStretch()

        self.chk_rapids = QCheckBox("Show Rapids")
        self.chk_rapids.setChecked(True)
        self.chk_rapids.toggled.connect(self._toggle_rapids)
        vbar.addWidget(self.chk_rapids)

        self.btn_xy = QPushButton("Top XY")
        self.btn_xz = QPushButton("Front XZ")
        self.btn_iso = QPushButton("3D Iso")
        self.btn_fit = QPushButton("Fit")
        self.btn_xy.clicked.connect(lambda: self._set_view("XY"))
        self.btn_xz.clicked.connect(lambda: self._set_view("XZ"))
        self.btn_iso.clicked.connect(lambda: self._set_view("ISO"))
        self.btn_fit.clicked.connect(lambda: self.canvas.fit_view())
        for b in (self.btn_xy, self.btn_xz, self.btn_iso, self.btn_fit):
            vbar.addWidget(b)
        layout.addLayout(vbar)

        self.canvas = _BackplotCanvas(self)
        self.canvas.on_segment_clicked = self._on_segment_clicked
        layout.addWidget(self.canvas, 1)

        # Playback controls
        cbar = QHBoxLayout()
        btn_reset = QPushButton("⏮ Reset")
        btn_back = QPushButton("◀ Step")
        self.btn_play = QPushButton("▶ Play")
        self.btn_play.setObjectName("PrimaryButton")
        btn_stop = QPushButton("■ Stop")
        btn_fwd = QPushButton("Step ▶")
        btn_all = QPushButton("All ⏭")

        btn_reset.clicked.connect(self.reset_playback)
        btn_back.clicked.connect(self.step_back)
        self.btn_play.clicked.connect(self.toggle_play)
        btn_stop.clicked.connect(self.stop_playback)
        btn_fwd.clicked.connect(self.step_forward)
        btn_all.clicked.connect(self.show_all)

        for b in (btn_reset, btn_back, self.btn_play, btn_stop, btn_fwd, btn_all):
            cbar.addWidget(b)

        cbar.addWidget(QLabel("Speed:"))
        self.speed_slider = QSlider(Qt.Orientation.Horizontal)
        self.speed_slider.setRange(20, 400)
        self.speed_slider.setValue(120)
        self.speed_slider.setFixedWidth(90)
        cbar.addWidget(self.speed_slider)

        self.step_lbl = QLabel("Move 0 / 0")
        self.step_lbl.setStyleSheet("font-family: Consolas; font-weight: 700;")
        cbar.addWidget(self.step_lbl)
        layout.addLayout(cbar)

        # Live modal & coordinate HUD
        self.hud_lbl = QLabel("Ready.")
        self.hud_lbl.setStyleSheet(
            "background-color: #0D1117; border: 1px solid #283546; border-radius: 4px; "
            "padding: 6px 10px; font-family: Consolas; font-size: 9pt;"
        )
        layout.addWidget(self.hud_lbl)

    def set_execution_result(self, result: ExecutionResult) -> None:
        self.stop_playback()
        self._result = result
        is_mill = result.machine == MachineType.MILL_3AXIS
        self.btn_xy.setVisible(is_mill)
        self.btn_xz.setVisible(is_mill)
        self.btn_iso.setVisible(is_mill)
        self.canvas.set_result(result, reset_step=True)
        self._update_hud()

    def _toggle_rapids(self, checked: bool) -> None:
        self.canvas.show_rapids = checked
        self.canvas.update()

    def _on_segment_clicked(self, seg_idx: int) -> None:
        self.stop_playback()
        if self._result and 0 <= seg_idx < len(self._result.segments):
            self.canvas.current_step = seg_idx + 1
            self.canvas.update()
            self._update_hud()

    def _set_view(self, mode: str) -> None:
        self.canvas.view_mode = mode
        self.canvas.fit_view()

    def reset_playback(self) -> None:
        self.stop_playback()
        self.canvas.current_step = 0
        self.canvas.update()
        self._update_hud()

    def show_all(self) -> None:
        self.stop_playback()
        if self._result:
            self.canvas.current_step = len(self._result.segments)
            self.canvas.update()
            self._update_hud()

    def step_forward(self) -> None:
        self.stop_playback()
        if self._result and self.canvas.current_step < len(self._result.segments):
            self.canvas.current_step += 1
            self.canvas.update()
            self._update_hud()

    def step_back(self) -> None:
        self.stop_playback()
        if self.canvas.current_step > 0:
            self.canvas.current_step -= 1
            self.canvas.update()
            self._update_hud()

    def toggle_play(self) -> None:
        if self._timer.isActive():
            self.stop_playback()
            return
        if not self._result or not self._result.segments:
            return
        if self.canvas.current_step >= len(self._result.segments):
            self.canvas.current_step = 0
        self.btn_play.setText("⏸ Pause")
        self._timer.start(max(20, 420 - self.speed_slider.value()))

    def stop_playback(self) -> None:
        self._timer.stop()
        self.btn_play.setText("▶ Play")

    def _tick(self) -> None:
        if not self._result or self.canvas.current_step >= len(self._result.segments):
            self.stop_playback()
            return
        self.canvas.current_step += 1
        self.canvas.update()
        self._update_hud()
        self._timer.setInterval(max(20, 420 - self.speed_slider.value()))

    def _update_hud(self) -> None:
        if not self._result:
            return
        total = len(self._result.segments)
        cur = self.canvas.current_step
        self.step_lbl.setText(f"Move {cur} / {total}")
        u = self._result.units.length_unit

        if 0 < cur <= total:
            seg = self._result.segments[cur - 1]
            st = self._result.line_states.get(seg.line, self._result.final_state)
            line_tag = f"Line {seg.line}"
            x, y, z = seg.x1, seg.y1, seg.z1
            if self._on_line_focus:
                self._on_line_focus(seg.line)
        else:
            st = self._result.final_state
            line_tag = "Idle"
            x, y, z = st.x, st.y, st.z
            if self._on_line_focus:
                self._on_line_focus(None)

        if self._result.machine == MachineType.LATHE_2AXIS:
            pos = f"X(Ø): {x:7.3f} {u}  Z: {z:7.3f} {u}"
            mod = f"{st.motion} {st.spindle_mode} {st.feed_mode} T{st.tool:04d} S{st.spindle_speed:g} F{st.feed_rate:g}"
        else:
            pos = f"X: {x:7.3f}  Y: {y:7.3f}  Z: {z:7.3f} {u}"
            mod = f"{st.motion} {st.distance} {st.wcs} {st.cutter_comp} {st.canned_cycle} T{st.tool:02d} H{st.h_offset:02d} S{st.spindle_speed:g} F{st.feed_rate:g}"

        self.hud_lbl.setText(
            f"[{line_tag}]  {pos}  |  {mod}\n"
            f"Cut: {self._result.cut_distance:.1f} {u}  |  Rapid: {self._result.rapid_distance:.1f} {u}  |  "
            f"Est. Cycle (Not Measured): {self._result.est_total_time_sec:.1f} s"
        )
