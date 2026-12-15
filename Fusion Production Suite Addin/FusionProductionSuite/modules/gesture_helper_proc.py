"""Standalone headless helper process for Fusion SolidWorks 12-Direction Mouse Gestures.
Renders an ultra-crisp, anti-aliased, per-pixel alpha Win32 Layered Window via native gdiplus.dll
(ZERO jagged Tkinter circles, ZERO magenta halo, frosted SolidWorks glass ring, mini vector CAD icons,
and Barlow typography) in its own zero-GIL isolated process with automatic parent-PID watchdog.
"""
from __future__ import annotations
import ctypes
from ctypes import wintypes
import json
import math
import os
import queue
import socket
import sys
import threading
import time

SYNTHETIC_TAG = 0x46505347
WH_MOUSE_LL = 14
WM_MOUSEMOVE = 0x0200
WM_RBUTTONDOWN = 0x0204
WM_RBUTTONUP = 0x0205
WM_MBUTTONDOWN = 0x0207
WM_MBUTTONUP = 0x0208
WM_XBUTTONDOWN = 0x020B
WM_XBUTTONUP = 0x020C
WM_APP_REDRAW = 0x8001

WS_POPUP = 0x80000000
WS_EX_LAYERED = 0x00080000
WS_EX_TRANSPARENT = 0x00000020
WS_EX_TOPMOST = 0x00000008
WS_EX_TOOLWINDOW = 0x00000080
WS_EX_NOACTIVATE = 0x08000000
SW_SHOWNOACTIVATE = 4
SW_HIDE = 0
ULW_ALPHA = 2
AC_SRC_OVER = 0
AC_SRC_ALPHA = 1

LRESULT = ctypes.c_ssize_t
ULONG_PTR = ctypes.c_size_t
HHOOK = ctypes.c_void_p


class MSLLHOOKSTRUCT(ctypes.Structure):
    _fields_ = [("pt", wintypes.POINT), ("mouseData", wintypes.DWORD), ("flags", wintypes.DWORD), ("time", wintypes.DWORD), ("dwExtraInfo", ULONG_PTR)]


class MOUSEINPUT(ctypes.Structure):
    _fields_ = [("dx", wintypes.LONG), ("dy", wintypes.LONG), ("mouseData", wintypes.DWORD), ("dwFlags", wintypes.DWORD), ("time", wintypes.DWORD), ("dwExtraInfo", ULONG_PTR)]


class _INPUT_UNION(ctypes.Union):
    _fields_ = [("mi", MOUSEINPUT)]


class INPUT(ctypes.Structure):
    _anonymous_ = ("u",)
    _fields_ = [("type", wintypes.DWORD), ("u", _INPUT_UNION)]


class BLENDFUNCTION(ctypes.Structure):
    _pack_ = 1
    _fields_ = [("BlendOp", ctypes.c_byte), ("BlendFlags", ctypes.c_byte), ("SourceConstantAlpha", ctypes.c_byte), ("AlphaFormat", ctypes.c_byte)]


class SIZE(ctypes.Structure):
    _fields_ = [("cx", wintypes.LONG), ("cy", wintypes.LONG)]


class RectF(ctypes.Structure):
    _fields_ = [("X", ctypes.c_float), ("Y", ctypes.c_float), ("Width", ctypes.c_float), ("Height", ctypes.c_float)]


class GdiplusStartupInput(ctypes.Structure):
    _fields_ = [("GdiplusVersion", wintypes.UINT), ("DebugEventCallback", ctypes.c_void_p), ("SuppressBackgroundThread", wintypes.BOOL), ("SuppressExternalCodecs", wintypes.BOOL)]


class BITMAPINFOHEADER(ctypes.Structure):
    _fields_ = [
        ("biSize", wintypes.DWORD), ("biWidth", wintypes.LONG), ("biHeight", wintypes.LONG),
        ("biPlanes", wintypes.WORD), ("biBitCount", wintypes.WORD), ("biCompression", wintypes.DWORD),
        ("biSizeImage", wintypes.DWORD), ("biXPelsPerMeter", wintypes.LONG), ("biYPelsPerMeter", wintypes.LONG),
        ("biClrUsed", wintypes.DWORD), ("biClrImportant", wintypes.DWORD),
    ]


WNDPROC = ctypes.WINFUNCTYPE(LRESULT, wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM)
HOOKPROC = ctypes.WINFUNCTYPE(LRESULT, ctypes.c_int, wintypes.WPARAM, wintypes.LPARAM)


class WNDCLASSEXW(ctypes.Structure):
    _fields_ = [
        ("cbSize", wintypes.UINT), ("style", wintypes.UINT), ("lpfnWndProc", WNDPROC),
        ("cbClsExtra", ctypes.c_int), ("cbWndExtra", ctypes.c_int), ("hInstance", wintypes.HINSTANCE),
        ("hIcon", wintypes.HANDLE), ("hCursor", wintypes.HANDLE), ("hbrBackground", wintypes.HANDLE),
        ("lpszMenuName", wintypes.LPCWSTR), ("lpszClassName", wintypes.LPCWSTR), ("hIconSm", wintypes.HANDLE),
    ]


_user32 = ctypes.WinDLL("user32", use_last_error=True)
_gdi32 = ctypes.WinDLL("gdi32", use_last_error=True)
_kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
_gdip = ctypes.WinDLL("gdiplus", use_last_error=True)

_user32.DefWindowProcW.argtypes = [wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM]
_user32.DefWindowProcW.restype = LRESULT
_user32.RegisterClassExW.argtypes = [ctypes.POINTER(WNDCLASSEXW)]
_user32.RegisterClassExW.restype = wintypes.ATOM
_user32.CreateWindowExW.argtypes = [wintypes.DWORD, wintypes.LPCWSTR, wintypes.LPCWSTR, wintypes.DWORD, ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_int, wintypes.HWND, wintypes.HMENU, wintypes.HINSTANCE, ctypes.c_void_p]
_user32.CreateWindowExW.restype = wintypes.HWND
_user32.ShowWindow.argtypes = [wintypes.HWND, ctypes.c_int]
_user32.ShowWindow.restype = wintypes.BOOL
_user32.UpdateLayeredWindow.argtypes = [wintypes.HWND, wintypes.HDC, ctypes.POINTER(wintypes.POINT), ctypes.POINTER(SIZE), wintypes.HDC, ctypes.POINTER(wintypes.POINT), wintypes.COLORREF, ctypes.POINTER(BLENDFUNCTION), wintypes.DWORD]
_user32.UpdateLayeredWindow.restype = wintypes.BOOL
_user32.GetDC.argtypes = [wintypes.HWND]
_user32.GetDC.restype = wintypes.HDC
_user32.ReleaseDC.argtypes = [wintypes.HWND, wintypes.HDC]
_user32.ReleaseDC.restype = ctypes.c_int
_user32.PostMessageW.argtypes = [wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM]
_user32.PostMessageW.restype = wintypes.BOOL
_user32.SetWindowsHookExW.argtypes = [ctypes.c_int, HOOKPROC, wintypes.HINSTANCE, wintypes.DWORD]
_user32.SetWindowsHookExW.restype = HHOOK
_user32.CallNextHookEx.argtypes = [HHOOK, ctypes.c_int, wintypes.WPARAM, wintypes.LPARAM]
_user32.CallNextHookEx.restype = LRESULT
_user32.UnhookWindowsHookEx.argtypes = [HHOOK]
_user32.UnhookWindowsHookEx.restype = wintypes.BOOL
_user32.GetForegroundWindow.argtypes = []
_user32.GetForegroundWindow.restype = wintypes.HWND
_user32.GetWindowTextW.argtypes = [wintypes.HWND, wintypes.LPWSTR, ctypes.c_int]
_user32.GetWindowTextW.restype = ctypes.c_int
_user32.GetWindowRect.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.RECT)]
_user32.GetWindowRect.restype = wintypes.BOOL
_user32.GetAsyncKeyState.argtypes = [ctypes.c_int]
_user32.GetAsyncKeyState.restype = ctypes.c_short
_user32.SendInput.argtypes = [wintypes.UINT, ctypes.POINTER(INPUT), ctypes.c_int]
_user32.SendInput.restype = wintypes.UINT
_user32.GetMessageW.argtypes = [ctypes.POINTER(wintypes.MSG), wintypes.HWND, wintypes.UINT, wintypes.UINT]
_user32.GetMessageW.restype = wintypes.BOOL
_user32.PostThreadMessageW.argtypes = [wintypes.DWORD, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM]
_user32.PostThreadMessageW.restype = wintypes.BOOL
_user32.TranslateMessage.argtypes = [ctypes.POINTER(wintypes.MSG)]
_user32.DispatchMessageW.argtypes = [ctypes.POINTER(wintypes.MSG)]

_gdi32.CreateCompatibleDC.argtypes = [wintypes.HDC]
_gdi32.CreateCompatibleDC.restype = wintypes.HDC
_gdi32.DeleteDC.argtypes = [wintypes.HDC]
_gdi32.SelectObject.argtypes = [wintypes.HDC, wintypes.HGDIOBJ]
_gdi32.SelectObject.restype = wintypes.HGDIOBJ
_gdi32.DeleteObject.argtypes = [wintypes.HGDIOBJ]
_gdi32.GetDIBits.argtypes = [wintypes.HDC, wintypes.HBITMAP, wintypes.UINT, wintypes.UINT, ctypes.c_void_p, ctypes.c_void_p, wintypes.UINT]
_gdi32.GetDIBits.restype = ctypes.c_int

_kernel32.GetModuleHandleW.argtypes = [wintypes.LPCWSTR]
_kernel32.GetModuleHandleW.restype = wintypes.HMODULE
_kernel32.GetCurrentThreadId.argtypes = []
_kernel32.GetCurrentThreadId.restype = wintypes.DWORD
_kernel32.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
_kernel32.OpenProcess.restype = wintypes.HANDLE
_kernel32.WaitForSingleObject.argtypes = [wintypes.HANDLE, wintypes.DWORD]
_kernel32.WaitForSingleObject.restype = wintypes.DWORD
_kernel32.CloseHandle.argtypes = [wintypes.HANDLE]

# GDI+ prototypes
_gdip.GdiplusStartup.argtypes = [ctypes.POINTER(ULONG_PTR), ctypes.POINTER(GdiplusStartupInput), ctypes.c_void_p]
_gdip.GdiplusShutdown.argtypes = [ULONG_PTR]
_gdip.GdipCreateBitmapFromScan0.argtypes = [ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_void_p, ctypes.POINTER(ctypes.c_void_p)]
_gdip.GdipCreateHBITMAPFromBitmap.argtypes = [ctypes.c_void_p, ctypes.POINTER(wintypes.HBITMAP), ctypes.c_uint32]
_gdip.GdipDisposeImage.argtypes = [ctypes.c_void_p]
_gdip.GdipGetImageGraphicsContext.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_void_p)]
_gdip.GdipDeleteGraphics.argtypes = [ctypes.c_void_p]
_gdip.GdipSetSmoothingMode.argtypes = [ctypes.c_void_p, ctypes.c_int]
_gdip.GdipSetTextRenderingHint.argtypes = [ctypes.c_void_p, ctypes.c_int]
_gdip.GdipGraphicsClear.argtypes = [ctypes.c_void_p, ctypes.c_uint32]
_gdip.GdipCreateSolidFill.argtypes = [ctypes.c_uint32, ctypes.POINTER(ctypes.c_void_p)]
_gdip.GdipDeleteBrush.argtypes = [ctypes.c_void_p]
_gdip.GdipCreatePen1.argtypes = [ctypes.c_uint32, ctypes.c_float, ctypes.c_int, ctypes.POINTER(ctypes.c_void_p)]
_gdip.GdipDeletePen.argtypes = [ctypes.c_void_p]
_gdip.GdipFillEllipse.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float]
_gdip.GdipDrawEllipse.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float]
_gdip.GdipFillPie.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float]
_gdip.GdipDrawArc.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float]
_gdip.GdipDrawLine.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float]
_gdip.GdipDrawRectangle.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float]
_gdip.GdipFillRectangle.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float]
_gdip.GdipCreateFontFamilyFromName.argtypes = [wintypes.LPCWSTR, ctypes.c_void_p, ctypes.POINTER(ctypes.c_void_p)]
_gdip.GdipDeleteFontFamily.argtypes = [ctypes.c_void_p]
_gdip.GdipCreateFont.argtypes = [ctypes.c_void_p, ctypes.c_float, ctypes.c_int, ctypes.c_int, ctypes.POINTER(ctypes.c_void_p)]
_gdip.GdipDeleteFont.argtypes = [ctypes.c_void_p]
_gdip.GdipCreateStringFormat.argtypes = [ctypes.c_int, wintypes.LANGID, ctypes.POINTER(ctypes.c_void_p)]
_gdip.GdipSetStringFormatAlign.argtypes = [ctypes.c_void_p, ctypes.c_int]
_gdip.GdipSetStringFormatLineAlign.argtypes = [ctypes.c_void_p, ctypes.c_int]
_gdip.GdipDeleteStringFormat.argtypes = [ctypes.c_void_p]
_gdip.GdipDrawString.argtypes = [ctypes.c_void_p, wintypes.LPCWSTR, ctypes.c_int, ctypes.c_void_p, ctypes.POINTER(RectF), ctypes.c_void_p, ctypes.c_void_p]


def active_slot_indices(direction_count: int) -> list[int]:
    if direction_count == 4:
        return [0, 3, 6, 9]
    if direction_count == 8:
        return [0, 2, 3, 5, 6, 8, 9, 11]
    return list(range(12))


def argb(a: int, r: int, g: int, b: int) -> int:
    return ((a & 0xFF) << 24) | ((r & 0xFF) << 16) | ((g & 0xFF) << 8) | (b & 0xFF)


def compute_sector(dx: float, dy: float, n: int, cancel_r: float) -> int:
    if math.hypot(dx, dy) < cancel_r:
        return -1
    deg = math.degrees(math.atan2(dx, -dy))
    if deg < 0:
        deg += 360.0
    sl = 360.0 / n
    return max(0, min(n - 1, int(((deg + sl * 0.5) % 360.0) / sl)))


class GdipWheelRenderer:
    """Anti-aliased per-pixel-alpha frosted SolidWorks glass wheel using native GDI+ + Barlow."""

    def __init__(self) -> None:
        self._token = ULONG_PTR(0)
        si = GdiplusStartupInput(1, None, False, False)
        _gdip.GdiplusStartup(ctypes.byref(self._token), ctypes.byref(si), None)

        self._family = ctypes.c_void_p()
        if _gdip.GdipCreateFontFamilyFromName("Barlow", None, ctypes.byref(self._family)) != 0:
            _gdip.GdipCreateFontFamilyFromName("Arial", None, ctypes.byref(self._family))

        self._font_micro = ctypes.c_void_p()
        self._font_ctx = ctypes.c_void_p()
        self._font_cmd = ctypes.c_void_p()
        _gdip.GdipCreateFont(self._family, ctypes.c_float(8.5), 1, 2, ctypes.byref(self._font_micro))
        _gdip.GdipCreateFont(self._family, ctypes.c_float(9.0), 1, 2, ctypes.byref(self._font_ctx))
        _gdip.GdipCreateFont(self._family, ctypes.c_float(11.5), 1, 2, ctypes.byref(self._font_cmd))

        self._sf = ctypes.c_void_p()
        _gdip.GdipCreateStringFormat(0, 0, ctypes.byref(self._sf))
        _gdip.GdipSetStringFormatAlign(self._sf, 1)      # Center
        _gdip.GdipSetStringFormatLineAlign(self._sf, 1)  # Middle

    def shutdown(self) -> None:
        for obj, fn in (
            (self._sf, _gdip.GdipDeleteStringFormat),
            (self._font_micro, _gdip.GdipDeleteFont),
            (self._font_ctx, _gdip.GdipDeleteFont),
            (self._font_cmd, _gdip.GdipDeleteFont),
            (self._family, _gdip.GdipDeleteFontFamily),
        ):
            if obj:
                fn(obj)
        if self._token.value:
            _gdip.GdiplusShutdown(self._token)

    def _brush(self, col: int) -> ctypes.c_void_p:
        b = ctypes.c_void_p()
        _gdip.GdipCreateSolidFill(col, ctypes.byref(b))
        return b

    def _pen(self, col: int, width: float = 1.5) -> ctypes.c_void_p:
        p = ctypes.c_void_p()
        _gdip.GdipCreatePen1(col, ctypes.c_float(width), 2, ctypes.byref(p))
        return p

    def _draw_mini_icon(self, g: ctypes.c_void_p, label: str, cx: float, cy: float, r: float, active: bool) -> None:
        key = (label or "").lower()
        p_pri = self._pen(argb(255, 255, 255, 255) if active else argb(255, 27, 54, 93), 1.5)
        p_acc = self._pen(argb(255, 254, 240, 138) if active else argb(255, 2, 132, 199), 1.6)
        p_warm = self._pen(argb(255, 254, 215, 170) if active else argb(255, 234, 88, 12), 1.6)
        b_warm = self._brush(argb(255, 254, 215, 170) if active else argb(255, 234, 88, 12))
        b_acc = self._brush(argb(255, 254, 240, 138) if active else argb(255, 2, 132, 199))
        try:
            if "circle" in key:
                _gdip.GdipDrawEllipse(g, p_acc, cx - r * 0.7, cy - r * 0.7, r * 1.4, r * 1.4)
                _gdip.GdipFillEllipse(g, b_warm, cx - 1.5, cy - 1.5, 3.0, 3.0)
            elif "line" in key and "linear" not in key:
                _gdip.GdipDrawLine(g, p_acc, cx - r * 0.7, cy + r * 0.6, cx + r * 0.7, cy - r * 0.6)
                _gdip.GdipFillRectangle(g, b_warm, cx - r * 0.7 - 1.5, cy + r * 0.6 - 1.5, 3.0, 3.0)
                _gdip.GdipFillRectangle(g, b_warm, cx + r * 0.7 - 1.5, cy - r * 0.6 - 1.5, 3.0, 3.0)
            elif "dim" in key:
                _gdip.GdipDrawLine(g, p_pri, cx - r * 0.7, cy - r * 0.4, cx - r * 0.7, cy + r * 0.5)
                _gdip.GdipDrawLine(g, p_pri, cx + r * 0.7, cy - r * 0.4, cx + r * 0.7, cy + r * 0.5)
                _gdip.GdipDrawLine(g, p_acc, cx - r * 0.65, cy + r * 0.05, cx + r * 0.65, cy + r * 0.05)
            elif "rect" in key:
                _gdip.GdipDrawRectangle(g, p_acc, cx - r * 0.7, cy - r * 0.5, r * 1.4, r * 1.0)
                _gdip.GdipFillEllipse(g, b_warm, cx - 1.5, cy - 1.5, 3.0, 3.0)
            elif "trim" in key:
                _gdip.GdipDrawLine(g, p_acc, cx - r * 0.65, cy - r * 0.55, cx + r * 0.65, cy + r * 0.55)
                _gdip.GdipDrawLine(g, p_warm, cx - r * 0.65, cy + r * 0.55, cx + r * 0.65, cy - r * 0.55)
            elif "measure" in key:
                _gdip.GdipDrawRectangle(g, p_warm, cx - r * 0.7, cy - r * 0.35, r * 1.4, r * 0.7)
                _gdip.GdipDrawLine(g, p_pri, cx, cy - r * 0.35, cx, cy + r * 0.1)
            elif "flange" in key or "flatten" in key:
                _gdip.GdipDrawLine(g, p_warm, cx - r * 0.6, cy - r * 0.6, cx - r * 0.6, cy + r * 0.55)
                _gdip.GdipDrawLine(g, p_warm, cx - r * 0.6, cy + r * 0.55, cx + r * 0.65, cy + r * 0.55)
                _gdip.GdipDrawLine(g, p_acc, cx - r * 0.15, cy - r * 0.2, cx + r * 0.5, cy - r * 0.2)
            elif "extrude" in key:
                _gdip.GdipDrawRectangle(g, p_pri, cx - r * 0.6, cy - r * 0.05, r * 1.2, r * 0.65)
                _gdip.GdipDrawLine(g, p_warm, cx, cy + r * 0.1, cx, cy - r * 0.72)
            elif "fillet" in key:
                _gdip.GdipDrawArc(g, p_acc, cx - r * 0.65, cy - r * 0.65, r * 1.3, r * 1.3, 180.0, 90.0)
            elif "chamfer" in key:
                _gdip.GdipDrawLine(g, p_warm, cx - r * 0.65, cy - r * 0.1, cx - r * 0.1, cy - r * 0.65)
                _gdip.GdipDrawLine(g, p_pri, cx - r * 0.65, cy + r * 0.6, cx - r * 0.65, cy - r * 0.1)
                _gdip.GdipDrawLine(g, p_pri, cx - r * 0.1, cy - r * 0.65, cx + r * 0.65, cy - r * 0.65)
            elif "zoom" in key or "inspect" in key:
                _gdip.GdipDrawEllipse(g, p_acc, cx - r * 0.6, cy - r * 0.6, r * 0.95, r * 0.95)
                _gdip.GdipDrawLine(g, p_pri, cx + r * 0.2, cy + r * 0.2, cx + r * 0.65, cy + r * 0.65)
            elif "pat" in key:
                d = r * 0.42
                _gdip.GdipFillRectangle(g, b_acc, cx - d * 1.35, cy - d * 1.35, d, d)
                _gdip.GdipFillRectangle(g, b_acc, cx + d * 0.35, cy - d * 1.35, d, d)
                _gdip.GdipFillRectangle(g, b_acc, cx - d * 1.35, cy + d * 0.35, d, d)
                _gdip.GdipFillRectangle(g, b_warm, cx + d * 0.35, cy + d * 0.35, d, d)
            elif "mirror" in key:
                _gdip.GdipDrawLine(g, p_pri, cx, cy - r * 0.7, cx, cy + r * 0.7)
                _gdip.GdipDrawRectangle(g, p_acc, cx - r * 0.7, cy - r * 0.35, r * 0.45, r * 0.7)
                _gdip.GdipDrawRectangle(g, p_warm, cx + r * 0.25, cy - r * 0.35, r * 0.45, r * 0.7)
            elif "mate" in key or "joint" in key:
                _gdip.GdipDrawArc(g, p_acc, cx - r * 0.6, cy - r * 0.35, r * 0.7, r * 0.7, 90.0, 180.0)
                _gdip.GdipDrawArc(g, p_warm, cx - r * 0.1, cy - r * 0.35, r * 0.7, r * 0.7, 270.0, 180.0)
            else:
                _gdip.GdipDrawRectangle(g, p_pri, cx - r * 0.55, cy - r * 0.5, r * 1.1, r * 1.0)
                _gdip.GdipFillEllipse(g, b_acc, cx - 2.0, cy - 2.0, 4.0, 4.0)
        finally:
            for p in (p_pri, p_acc, p_warm):
                _gdip.GdipDeletePen(p)
            for b in (b_warm, b_acc):
                _gdip.GdipDeleteBrush(b)

    def _draw_wheel_to_graphics(
        self, g: ctypes.c_void_p, sz: int, outer_r: float, profile: dict, ctx: str, active_sec: int, show_clock_ticks: bool = False
    ) -> None:
        inner_r = max(38.0, min(68.0, outer_r * 0.43))
        n = int(profile.get("direction_count", 12))
        if n not in (4, 8, 12):
            n = 12
        cx = cy = sz / 2.0
        slice_deg = 360.0 / n
        all_slots = profile.get("gestures", {}).get(ctx, [])
        slot_indices = active_slot_indices(n)
        slots = [all_slots[idx] if idx < len(all_slots) else {"slot": idx, "cmd": "", "label": ""} for idx in slot_indices]

        # 1. Soft multi-ring drop shadow
        b_sh = self._brush(argb(14, 15, 23, 42))
        for s in range(6, 0, -1):
            sr = outer_r + s * 1.8
            _gdip.GdipFillEllipse(g, b_sh, cx - sr, cy - sr + 2.0, sr * 2, sr * 2)
        _gdip.GdipDeleteBrush(b_sh)

        # 2. Frosted SolidWorks light-glass ring
        b_ring = self._brush(argb(242, 246, 250, 254))
        _gdip.GdipFillEllipse(g, b_ring, cx - outer_r, cy - outer_r, outer_r * 2, outer_r * 2)
        _gdip.GdipDeleteBrush(b_ring)

        # 3. Hovered/selected wedge + subtle radial spokes
        b_hot = self._brush(argb(245, 2, 132, 199))
        p_arc = self._pen(argb(255, 3, 105, 161), 2.4)
        p_div = self._pen(argb(95, 148, 163, 184), 0.9)
        for i in range(n):
            start_deg = -90.0 + i * slice_deg - slice_deg * 0.5
            if i == active_sec:
                _gdip.GdipFillPie(g, b_hot, cx - outer_r + 1.0, cy - outer_r + 1.0, (outer_r - 1.0) * 2, (outer_r - 1.0) * 2, start_deg, slice_deg)
                _gdip.GdipDrawArc(g, p_arc, cx - outer_r + 1.0, cy - outer_r + 1.0, (outer_r - 1.0) * 2, (outer_r - 1.0) * 2, start_deg, slice_deg)
            rad = math.radians(start_deg)
            _gdip.GdipDrawLine(g, p_div, cx + inner_r * math.cos(rad), cy + inner_r * math.sin(rad), cx + (outer_r - 1.0) * math.cos(rad), cy + (outer_r - 1.0) * math.sin(rad))
        _gdip.GdipDeleteBrush(b_hot)
        _gdip.GdipDeletePen(p_arc)
        _gdip.GdipDeletePen(p_div)

        # Outer crisp rim
        p_rim = self._pen(argb(220, 148, 163, 184), 1.4)
        _gdip.GdipDrawEllipse(g, p_rim, cx - outer_r, cy - outer_r, outer_r * 2, outer_r * 2)
        _gdip.GdipDeletePen(p_rim)

        # Optional clock labels around outer perimeter (for interactive editor)
        if show_clock_ticks:
            clock_map = {0: "12:00", 1: "1:00", 2: "2:00", 3: "3:00", 4: "4:00", 5: "5:00", 6: "6:00", 7: "7:00", 8: "8:00", 9: "9:00", 10: "10:00", 11: "11:00"}
            b_tick = self._brush(argb(215, 71, 85, 105))
            b_tick_hot = self._brush(argb(255, 2, 132, 199))
            tick_r = outer_r + 19.0
            for i in range(n):
                mid = math.radians(-90.0 + i * slice_deg)
                tx, ty = cx + tick_r * math.cos(mid), cy + tick_r * math.sin(mid)
                t_lbl = clock_map.get(slot_indices[i], str(slot_indices[i]))
                rf_t = RectF(tx - 22.0, ty - 7.5, 44.0, 15.0)
                _gdip.GdipDrawString(g, t_lbl, -1, self._font_ctx, ctypes.byref(rf_t), self._sf, b_tick_hot if i == active_sec else b_tick)
            _gdip.GdipDeleteBrush(b_tick)
            _gdip.GdipDeleteBrush(b_tick_hot)

        # 4. Mini vector icons + compact Barlow labels inside wedges
        mid_r = (inner_r + outer_r) * 0.5
        icon_r = (9.0 if show_clock_ticks else 7.5) if n == 12 else (11.0 if show_clock_ticks else 9.5)
        b_txt_dark = self._brush(argb(235, 30, 41, 59))
        b_txt_white = self._brush(argb(255, 255, 255, 255))
        b_empty = self._brush(argb(145, 148, 163, 184))
        for i in range(n):
            mid = math.radians(-90.0 + i * slice_deg)
            sx, sy = cx + mid_r * math.cos(mid), cy + mid_r * math.sin(mid)
            lbl = str(slots[i].get("label", "")).strip()
            hot = i == active_sec
            if lbl:
                self._draw_mini_icon(g, lbl, sx, sy - 4.5, icon_r, hot)
                short_lbl = lbl[:9] if show_clock_ticks else lbl[:8]
                rf = RectF(sx - 28.0, sy + icon_r * 0.55, 56.0, 14.0)
                _gdip.GdipDrawString(g, short_lbl, -1, self._font_micro, ctypes.byref(rf), self._sf, b_txt_white if hot else b_txt_dark)
            else:
                rf = RectF(sx - 22.0, sy - 7.0, 44.0, 14.0)
                _gdip.GdipDrawString(g, "(Empty)", -1, self._font_micro, ctypes.byref(rf), self._sf, b_txt_white if hot else b_empty)
        _gdip.GdipDeleteBrush(b_txt_dark)
        _gdip.GdipDeleteBrush(b_txt_white)
        _gdip.GdipDeleteBrush(b_empty)

        # 5. Center Hub showing FULL active command in crisp Barlow
        b_hub = self._brush(argb(248, 255, 255, 255))
        p_hub = self._pen(argb(255, 2, 132, 199) if active_sec >= 0 else argb(220, 148, 163, 184), 2.2 if active_sec >= 0 else 1.4)
        _gdip.GdipFillEllipse(g, b_hub, cx - inner_r, cy - inner_r, inner_r * 2, inner_r * 2)
        _gdip.GdipDrawEllipse(g, p_hub, cx - inner_r, cy - inner_r, inner_r * 2, inner_r * 2)
        _gdip.GdipDeleteBrush(b_hub)
        _gdip.GdipDeletePen(p_hub)

        if active_sec >= 0:
            mid = math.radians(-90.0 + active_sec * slice_deg)
            dx_pt, dy_pt = cx + (inner_r - 1.0) * math.cos(mid), cy + (inner_r - 1.0) * math.sin(mid)
            b_dot = self._brush(argb(255, 2, 132, 199))
            _gdip.GdipFillEllipse(g, b_dot, dx_pt - 4.0, dy_pt - 4.0, 8.0, 8.0)
            _gdip.GdipDeleteBrush(b_dot)

        b_ctx = self._brush(argb(190, 100, 116, 139))
        b_cmd = self._brush(argb(255, 15, 23, 42))
        if 0 <= active_sec < len(slots):
            r_ctx = RectF(cx - inner_r + 6, cy - inner_r + 12, (inner_r - 6) * 2, 15)
            r_cmd = RectF(cx - inner_r + 5, cy - 10, (inner_r - 5) * 2, 34)
            _gdip.GdipDrawString(g, ctx.upper(), -1, self._font_ctx, ctypes.byref(r_ctx), self._sf, b_ctx)
            active_lbl = str(slots[active_sec].get("label", "")).strip() or "(Empty)"
            _gdip.GdipDrawString(g, active_lbl, -1, self._font_cmd, ctypes.byref(r_cmd), self._sf, b_cmd)
        else:
            r_t = RectF(cx - inner_r + 4, cy - 14, (inner_r - 4) * 2, 18)
            r_s = RectF(cx - inner_r + 4, cy + 5, (inner_r - 4) * 2, 14)
            _gdip.GdipDrawString(g, ctx.upper(), -1, self._font_cmd, ctypes.byref(r_t), self._sf, b_cmd)
            _gdip.GdipDrawString(g, "Cancel", -1, self._font_ctx, ctypes.byref(r_s), self._sf, b_ctx)
        _gdip.GdipDeleteBrush(b_ctx)
        _gdip.GdipDeleteBrush(b_cmd)

    def render_to_layered_window(self, hwnd: int, center_x: int, center_y: int, profile: dict, ctx: str, active_sec: int) -> None:
        outer_r = float(max(80, min(165, int(profile.get("wheel_radius_px", 112)))))
        sz = int((outer_r + 24) * 2)

        bmp = ctypes.c_void_p()
        _gdip.GdipCreateBitmapFromScan0(sz, sz, 0, 0xE200B, None, ctypes.byref(bmp))
        g = ctypes.c_void_p()
        _gdip.GdipGetImageGraphicsContext(bmp, ctypes.byref(g))
        _gdip.GdipSetSmoothingMode(g, 4)        # AntiAlias
        _gdip.GdipSetTextRenderingHint(g, 4)    # AntiAliasGridFit
        _gdip.GdipGraphicsClear(g, 0)

        self._draw_wheel_to_graphics(g, sz, outer_r, profile, ctx, active_sec, show_clock_ticks=False)

        hbitmap = wintypes.HBITMAP()
        _gdip.GdipCreateHBITMAPFromBitmap(bmp, ctypes.byref(hbitmap), 0)
        screen_dc = _user32.GetDC(None)
        mem_dc = _gdi32.CreateCompatibleDC(screen_dc)
        old_obj = _gdi32.SelectObject(mem_dc, hbitmap)
        try:
            dst_pt = wintypes.POINT(int(center_x - sz // 2), int(center_y - sz // 2))
            win_sz = SIZE(sz, sz)
            src_pt = wintypes.POINT(0, 0)
            blend = BLENDFUNCTION(AC_SRC_OVER, 0, 255, AC_SRC_ALPHA)
            _user32.UpdateLayeredWindow(hwnd, screen_dc, ctypes.byref(dst_pt), ctypes.byref(win_sz), mem_dc, ctypes.byref(src_pt), 0, ctypes.byref(blend), ULW_ALPHA)
        finally:
            _gdi32.SelectObject(mem_dc, old_obj)
            _gdi32.DeleteObject(hbitmap)
            _gdi32.DeleteDC(mem_dc)
            _user32.ReleaseDC(None, screen_dc)
            _gdip.GdipDeleteGraphics(g)
            _gdip.GdipDisposeImage(bmp)

    def render_to_ppm_bytes(
        self, sz: int, outer_r: float, profile: dict, ctx: str, active_sec: int, bg_rgb: tuple[int, int, int] = (248, 250, 252)
    ) -> bytes:
        sz = (int(sz) + 3) & ~3  # multiple of 4 so 24-bit DIB rows have zero padding
        bmp = ctypes.c_void_p()
        _gdip.GdipCreateBitmapFromScan0(sz, sz, 0, 0x26200A, None, ctypes.byref(bmp))  # 32bppARGB
        g = ctypes.c_void_p()
        _gdip.GdipGetImageGraphicsContext(bmp, ctypes.byref(g))
        _gdip.GdipSetSmoothingMode(g, 4)
        _gdip.GdipSetTextRenderingHint(g, 4)
        _gdip.GdipGraphicsClear(g, argb(255, bg_rgb[0], bg_rgb[1], bg_rgb[2]))

        self._draw_wheel_to_graphics(g, sz, float(outer_r), profile, ctx, active_sec, show_clock_ticks=True)

        hbitmap = wintypes.HBITMAP()
        _gdip.GdipCreateHBITMAPFromBitmap(bmp, ctypes.byref(hbitmap), argb(255, bg_rgb[0], bg_rgb[1], bg_rgb[2]))
        screen_dc = _user32.GetDC(None)
        buf = (ctypes.c_ubyte * (sz * sz * 3))()
        bmi = BITMAPINFOHEADER()
        bmi.biSize = ctypes.sizeof(BITMAPINFOHEADER)
        bmi.biWidth = sz
        bmi.biHeight = -sz  # top-down
        bmi.biPlanes = 1
        bmi.biBitCount = 24
        bmi.biCompression = 0  # BI_RGB
        try:
            _gdi32.GetDIBits(screen_dc, hbitmap, 0, sz, buf, ctypes.byref(bmi), 0)
        finally:
            _gdi32.DeleteObject(hbitmap)
            _user32.ReleaseDC(None, screen_dc)
            _gdip.GdipDeleteGraphics(g)
            _gdip.GdipDisposeImage(bmp)

        raw = bytearray(buf)
        rgb = bytearray(len(raw))
        rgb[0::3] = raw[2::3]
        rgb[1::3] = raw[1::3]
        rgb[2::3] = raw[0::3]
        return f"P6\n{sz} {sz}\n255\n".encode("ascii") + bytes(rgb)


def main() -> None:
    if len(sys.argv) < 4:
        return
    udp_port = int(sys.argv[1])
    parent_pid = int(sys.argv[2])
    profile_path = sys.argv[3]

    with open(profile_path, "r", encoding="utf-8") as f:
        profile = json.load(f)

    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    ui_queue: "queue.Queue[tuple]" = queue.Queue()
    stop_evt = threading.Event()
    ctx_holder = {"ctx": "Design", "hook_tid": 0, "hwnd": 0}

    def send_udp(payload: dict) -> None:
        try:
            sock.sendto(json.dumps(payload).encode("utf-8"), ("127.0.0.1", udp_port))
        except Exception:
            pass

    def post_ui(evt: tuple) -> None:
        ui_queue.put(evt)
        if ctx_holder["hwnd"]:
            _user32.PostMessageW(ctx_holder["hwnd"], WM_APP_REDRAW, 0, 0)

    def replay_rmb_async() -> None:
        def _do():
            try:
                arr = (INPUT * 2)(
                    INPUT(type=0, mi=MOUSEINPUT(0, 0, 0, 0x0008, 0, SYNTHETIC_TAG)),
                    INPUT(type=0, mi=MOUSEINPUT(0, 0, 0, 0x0010, 0, SYNTHETIC_TAG)),
                )
                _user32.SendInput(2, arr, ctypes.sizeof(INPUT))
            except Exception:
                pass
        threading.Thread(target=_do, daemon=True).start()

    ctrl_sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    ctrl_sock.bind(("127.0.0.1", 0))
    ctrl_port = ctrl_sock.getsockname()[1]
    ctrl_sock.settimeout(0.5)
    send_udp({"hello_ctrl_port": ctrl_port})

    def shutdown_all() -> None:
        stop_evt.set()
        post_ui(("quit",))
        if ctx_holder["hook_tid"]:
            _user32.PostThreadMessageW(ctx_holder["hook_tid"], 0x0012, 0, 0)

    def ctrl_loop() -> None:
        while not stop_evt.is_set():
            try:
                data, _ = ctrl_sock.recvfrom(4096)
                msg = json.loads(data.decode("utf-8"))
                if "ctx" in msg:
                    ctx_holder["ctx"] = msg["ctx"]
                if msg.get("reload"):
                    try:
                        with open(profile_path, "r", encoding="utf-8") as pf:
                            new_prof = json.load(pf)
                        profile.clear()
                        profile.update(new_prof)
                    except Exception:
                        pass
                if msg.get("quit"):
                    shutdown_all()
                    break
            except socket.timeout:
                continue
            except Exception:
                continue

    def watchdog_loop() -> None:
        h = _kernel32.OpenProcess(0x00100000, False, parent_pid)
        if not h:
            return
        try:
            while not stop_evt.is_set():
                if _kernel32.WaitForSingleObject(h, 500) == 0:
                    shutdown_all()
                    break
        finally:
            _kernel32.CloseHandle(h)

    def hook_loop() -> None:
        ctx_holder["hook_tid"] = int(_kernel32.GetCurrentThreadId())
        state = {"tracking": False, "active": False, "sx": 0, "sy": 0, "sector": -1, "down_ts": 0.0}
        hook_ref = [None]

        def is_fusion_viewport(pt: wintypes.POINT) -> bool:
            hwnd = _user32.GetForegroundWindow()
            if not hwnd:
                return False
            buf = ctypes.create_unicode_buffer(256)
            _user32.GetWindowTextW(hwnd, buf, 256)
            if "Fusion" not in buf.value:
                return False
            rect = wintypes.RECT()
            if _user32.GetWindowRect(hwnd, ctypes.byref(rect)):
                if pt.y < rect.top + 145 or pt.y > rect.bottom - 60 or pt.x < rect.left + 250:
                    return False
            return True

        def mouse_proc(nCode: int, wParam: int, lParam: int) -> int:
            try:
                if nCode >= 0:
                    if not state["tracking"] and wParam == WM_MOUSEMOVE:
                        return _user32.CallNextHookEx(hook_ref[0], nCode, wParam, lParam)
                    info = ctypes.cast(lParam, ctypes.POINTER(MSLLHOOKSTRUCT)).contents
                    if info.dwExtraInfo == SYNTHETIC_TAG:
                        return _user32.CallNextHookEx(hook_ref[0], nCode, wParam, lParam)

                    trig = profile.get("trigger", "RightClickDrag")
                    alt_d = bool(_user32.GetAsyncKeyState(0x12) & 0x8000)
                    ctrl_d = bool(_user32.GetAsyncKeyState(0x11) & 0x8000)
                    shift_d = bool(_user32.GetAsyncKeyState(0x10) & 0x8000)
                    is_down = (
                        (trig == "RightClickDrag" and wParam == WM_RBUTTONDOWN and not alt_d and not ctrl_d and not shift_d)
                        or (trig == "AltRightClickDrag" and wParam == WM_RBUTTONDOWN and alt_d)
                        or (trig == "XButton1Drag" and wParam == WM_XBUTTONDOWN and ((info.mouseData >> 16) == 1))
                        or (trig == "XButton2Drag" and wParam == WM_XBUTTONDOWN and ((info.mouseData >> 16) == 2))
                        or (trig == "MiddleClickDrag" and wParam == WM_MBUTTONDOWN and not alt_d and not ctrl_d and not shift_d)
                    )
                    is_up = (
                        (trig in ("RightClickDrag", "AltRightClickDrag") and wParam == WM_RBUTTONUP)
                        or (trig == "XButton1Drag" and wParam == WM_XBUTTONUP and ((info.mouseData >> 16) == 1))
                        or (trig == "XButton2Drag" and wParam == WM_XBUTTONUP and ((info.mouseData >> 16) == 2))
                        or (trig == "MiddleClickDrag" and wParam == WM_MBUTTONUP)
                    )

                    if not state["tracking"]:
                        if is_down and is_fusion_viewport(info.pt):
                            state.update({"tracking": True, "active": False, "sx": info.pt.x, "sy": info.pt.y, "sector": -1, "down_ts": time.monotonic()})
                            send_udp({"sync_ctx": True})
                            return 1
                    else:
                        if wParam == WM_MOUSEMOVE:
                            if (time.monotonic() - state["down_ts"]) > 10.0:
                                state["tracking"] = False
                                if state["active"]:
                                    state["active"] = False
                                    post_ui(("hide",))
                                return _user32.CallNextHookEx(hook_ref[0], nCode, wParam, lParam)
                            dx, dy = info.pt.x - state["sx"], info.pt.y - state["sy"]
                            thresh = profile.get("drag_threshold_px", 18)
                            ndir = profile.get("direction_count", 12)
                            if not state["active"] and math.hypot(dx, dy) >= thresh:
                                state["active"] = True
                                state["sector"] = compute_sector(dx, dy, ndir, thresh)
                                post_ui(("show", state["sx"], state["sy"], ctx_holder["ctx"], state["sector"]))
                            elif state["active"]:
                                sec = compute_sector(dx, dy, ndir, thresh)
                                if sec != state["sector"]:
                                    state["sector"] = sec
                                    post_ui(("update", sec))
                        elif is_up:
                            was_act, final_sec = state["active"], state["sector"]
                            state["tracking"] = False
                            state["active"] = False
                            if was_act:
                                post_ui(("hide",))
                                if final_sec >= 0:
                                    send_udp({"sector": final_sec})
                            elif trig in ("RightClickDrag", "AltRightClickDrag"):
                                replay_rmb_async()
                            return 1
            except Exception:
                pass
            return _user32.CallNextHookEx(hook_ref[0], nCode, wParam, lParam)

        cb = HOOKPROC(mouse_proc)
        hook_ref[0] = _user32.SetWindowsHookExW(WH_MOUSE_LL, cb, None, 0)
        if not hook_ref[0]:
            return
        msg = wintypes.MSG()
        try:
            while not stop_evt.is_set():
                if _user32.GetMessageW(ctypes.byref(msg), None, 0, 0) <= 0:
                    break
        finally:
            if hook_ref[0]:
                _user32.UnhookWindowsHookEx(hook_ref[0])

    # Create native Win32 Layered Window on Main Thread
    renderer = GdipWheelRenderer()
    cur = {"sx": 0, "sy": 0, "ctx": "Design", "sec": -1, "visible": False}

    def wnd_proc(hwnd: int, msg: int, wparam: int, lparam: int) -> int:
        if msg == WM_APP_REDRAW:
            while not ui_queue.empty():
                evt = ui_queue.get_nowait()
                kind = evt[0]
                if kind == "quit":
                    _user32.ShowWindow(hwnd, SW_HIDE)
                    _user32.PostThreadMessageW(_kernel32.GetCurrentThreadId(), 0x0012, 0, 0)
                    return 0
                elif kind == "show":
                    _, sx, sy, ctx, sec = evt
                    cur.update({"sx": sx, "sy": sy, "ctx": ctx, "sec": sec, "visible": True})
                    renderer.render_to_layered_window(hwnd, sx, sy, profile, ctx, sec)
                    _user32.ShowWindow(hwnd, SW_SHOWNOACTIVATE)
                elif kind == "update":
                    _, sec = evt
                    cur["sec"] = sec
                    if cur["visible"]:
                        renderer.render_to_layered_window(hwnd, cur["sx"], cur["sy"], profile, cur["ctx"], sec)
                elif kind == "hide":
                    cur["visible"] = False
                    _user32.ShowWindow(hwnd, SW_HIDE)
            return 0
        return _user32.DefWindowProcW(hwnd, msg, wparam, lparam)

    hinst = _kernel32.GetModuleHandleW(None)
    cls_name = f"FPS_GdipWheel_{os.getpid()}"
    wp = WNDPROC(wnd_proc)
    wc = WNDCLASSEXW()
    wc.cbSize = ctypes.sizeof(WNDCLASSEXW)
    wc.lpfnWndProc = wp
    wc.hInstance = hinst
    wc.lpszClassName = cls_name
    _user32.RegisterClassExW(ctypes.byref(wc))

    ex_style = WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
    hwnd = _user32.CreateWindowExW(ex_style, cls_name, "", WS_POPUP, 0, 0, 280, 280, None, None, hinst, None)
    ctx_holder["hwnd"] = int(hwnd)

    threading.Thread(target=ctrl_loop, daemon=True).start()
    threading.Thread(target=watchdog_loop, daemon=True).start()
    threading.Thread(target=hook_loop, daemon=True).start()

    msg = wintypes.MSG()
    try:
        while not stop_evt.is_set():
            if _user32.GetMessageW(ctypes.byref(msg), None, 0, 0) <= 0:
                break
            _user32.TranslateMessage(ctypes.byref(msg))
            _user32.DispatchMessageW(ctypes.byref(msg))
    finally:
        stop_evt.set()
        if ctx_holder["hook_tid"]:
            _user32.PostThreadMessageW(ctx_holder["hook_tid"], 0x0012, 0, 0)
        renderer.shutdown()


if __name__ == "__main__":
    main()
