"""Standalone headless helper process for Fusion SolidWorks 12-Direction Mouse Gestures.
Renders an ultra-crisp, anti-aliased, per-pixel alpha Win32 Layered Window via native gdiplus.dll
matching Inventor's GestureWheelOverlayForm.cs & GestureVectorIcons.cs pixel-for-pixel:
- Per-Monitor High-DPI aware (crisp native pixels + exact cursor centering)
- Soft multi-ring ambient drop shadow (zero chroma-key halo)
- Vertical LinearGradient frosted SolidWorks glass ring (#FCFDFE -> #ECF2F9)
- ForwardDiagonal LinearGradient active CAD Sky-Blue wedge (#0EA5E9 -> #026CB2) + crisp outer arc
- All 24 rounded-cap vector CAD icons (matching Inventor GestureVectorIcons.cs 1:1)
- Frosted vertical-gradient center hub + sky-blue/white-rimmed directional pointer dot
- Barlow typography (UnitPoint) with NoWrap micro-labels and wrapped full center-hub command
Runs in its own zero-GIL isolated process with automatic parent-PID watchdog and live UDP hot-reload.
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
WH_KEYBOARD_LL = 13
WH_MOUSE_LL = 14
WM_ACTIVATE = 0x0006
WM_KEYDOWN = 0x0100
WM_SYSKEYDOWN = 0x0104
WM_MOUSEMOVE = 0x0200
WM_LBUTTONDOWN = 0x0201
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

HWND_TOPMOST = ctypes.c_void_p(-1)
SWP_NOSIZE = 0x0001
SWP_NOACTIVATE = 0x0010
SWP_SHOWWINDOW = 0x0040

# GDI+ Enums (matching System.Drawing.Drawing2D / System.Drawing)
UNIT_PIXEL = 2
UNIT_POINT = 3
FONT_STYLE_BOLD = 1
LINE_CAP_ROUND = 2
LINE_JOIN_ROUND = 2
DASH_STYLE_DASH = 1
WRAP_MODE_TILE_FLIP_XY = 3
LINEAR_GRADIENT_VERTICAL = 1
LINEAR_GRADIENT_FORWARD_DIAGONAL = 2
STRING_FORMAT_FLAG_NO_WRAP = 0x00001000
STRING_TRIMMING_ELLIPSIS_CHARACTER = 3

LRESULT = ctypes.c_ssize_t
ULONG_PTR = ctypes.c_size_t
HHOOK = ctypes.c_void_p


class MSLLHOOKSTRUCT(ctypes.Structure):
    _fields_ = [("pt", wintypes.POINT), ("mouseData", wintypes.DWORD), ("flags", wintypes.DWORD), ("time", wintypes.DWORD), ("dwExtraInfo", ULONG_PTR)]


class KBDLLHOOKSTRUCT(ctypes.Structure):
    _fields_ = [("vkCode", wintypes.DWORD), ("scanCode", wintypes.DWORD), ("flags", wintypes.DWORD), ("time", wintypes.DWORD), ("dwExtraInfo", ULONG_PTR)]


class GUITHREADINFO(ctypes.Structure):
    _fields_ = [
        ("cbSize", wintypes.DWORD), ("flags", wintypes.DWORD),
        ("hwndActive", wintypes.HWND), ("hwndFocus", wintypes.HWND),
        ("hwndCapture", wintypes.HWND), ("hwndMenuOwner", wintypes.HWND),
        ("hwndMoveSize", wintypes.HWND), ("hwndCaret", wintypes.HWND),
        ("rcCaret", wintypes.RECT),
    ]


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


class PointF(ctypes.Structure):
    _fields_ = [("X", ctypes.c_float), ("Y", ctypes.c_float)]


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
_user32.SetWindowPos.argtypes = [wintypes.HWND, ctypes.c_void_p, ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_int, wintypes.UINT]
_user32.SetWindowPos.restype = wintypes.BOOL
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
_user32.IsIconic.argtypes = [wintypes.HWND]
_user32.IsIconic.restype = wintypes.BOOL
_user32.GetWindowTextW.argtypes = [wintypes.HWND, wintypes.LPWSTR, ctypes.c_int]
_user32.GetWindowTextW.restype = ctypes.c_int
_user32.GetWindowRect.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.RECT)]
_user32.GetWindowRect.restype = wintypes.BOOL
_user32.GetWindowThreadProcessId.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.DWORD)]
_user32.GetWindowThreadProcessId.restype = wintypes.DWORD
_user32.GetGUIThreadInfo.argtypes = [wintypes.DWORD, ctypes.POINTER(GUITHREADINFO)]
_user32.GetGUIThreadInfo.restype = wintypes.BOOL
_user32.GetClassNameW.argtypes = [wintypes.HWND, wintypes.LPWSTR, ctypes.c_int]
_user32.GetClassNameW.restype = ctypes.c_int
_user32.GetCursorPos.argtypes = [ctypes.POINTER(wintypes.POINT)]
_user32.GetCursorPos.restype = wintypes.BOOL
_user32.GetSystemMetrics.argtypes = [ctypes.c_int]
_user32.GetSystemMetrics.restype = ctypes.c_int
_user32.SetForegroundWindow.argtypes = [wintypes.HWND]
_user32.SetForegroundWindow.restype = wintypes.BOOL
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
_gdip.GdipSetInterpolationMode.argtypes = [ctypes.c_void_p, ctypes.c_int]
_gdip.GdipSetPixelOffsetMode.argtypes = [ctypes.c_void_p, ctypes.c_int]
_gdip.GdipSetTextRenderingHint.argtypes = [ctypes.c_void_p, ctypes.c_int]
_gdip.GdipGraphicsClear.argtypes = [ctypes.c_void_p, ctypes.c_uint32]
_gdip.GdipCreateSolidFill.argtypes = [ctypes.c_uint32, ctypes.POINTER(ctypes.c_void_p)]
_gdip.GdipCreateLineBrushFromRect.argtypes = [ctypes.POINTER(RectF), ctypes.c_uint32, ctypes.c_uint32, ctypes.c_int, ctypes.c_int, ctypes.POINTER(ctypes.c_void_p)]
_gdip.GdipDeleteBrush.argtypes = [ctypes.c_void_p]
_gdip.GdipCreatePen1.argtypes = [ctypes.c_uint32, ctypes.c_float, ctypes.c_int, ctypes.POINTER(ctypes.c_void_p)]
_gdip.GdipSetPenStartCap.argtypes = [ctypes.c_void_p, ctypes.c_int]
_gdip.GdipSetPenEndCap.argtypes = [ctypes.c_void_p, ctypes.c_int]
_gdip.GdipSetPenLineJoin.argtypes = [ctypes.c_void_p, ctypes.c_int]
_gdip.GdipSetPenDashStyle.argtypes = [ctypes.c_void_p, ctypes.c_int]
_gdip.GdipDeletePen.argtypes = [ctypes.c_void_p]
_gdip.GdipFillEllipse.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float]
_gdip.GdipDrawEllipse.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float]
_gdip.GdipFillPie.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float]
_gdip.GdipDrawArc.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float]
_gdip.GdipDrawLine.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float]
_gdip.GdipDrawLines.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.POINTER(PointF), ctypes.c_int]
_gdip.GdipDrawPolygon.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.POINTER(PointF), ctypes.c_int]
_gdip.GdipDrawBezier.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float]
_gdip.GdipDrawRectangle.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float]
_gdip.GdipFillRectangle.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_float]
_gdip.GdipCreateFontFamilyFromName.argtypes = [wintypes.LPCWSTR, ctypes.c_void_p, ctypes.POINTER(ctypes.c_void_p)]
_gdip.GdipDeleteFontFamily.argtypes = [ctypes.c_void_p]
_gdip.GdipCreateFont.argtypes = [ctypes.c_void_p, ctypes.c_float, ctypes.c_int, ctypes.c_int, ctypes.POINTER(ctypes.c_void_p)]
_gdip.GdipDeleteFont.argtypes = [ctypes.c_void_p]
_gdip.GdipCreateStringFormat.argtypes = [ctypes.c_int, wintypes.LANGID, ctypes.POINTER(ctypes.c_void_p)]
_gdip.GdipSetStringFormatAlign.argtypes = [ctypes.c_void_p, ctypes.c_int]
_gdip.GdipSetStringFormatLineAlign.argtypes = [ctypes.c_void_p, ctypes.c_int]
_gdip.GdipSetStringFormatTrimming.argtypes = [ctypes.c_void_p, ctypes.c_int]
_gdip.GdipDeleteStringFormat.argtypes = [ctypes.c_void_p]
_gdip.GdipDrawString.argtypes = [ctypes.c_void_p, wintypes.LPCWSTR, ctypes.c_int, ctypes.c_void_p, ctypes.POINTER(RectF), ctypes.c_void_p, ctypes.c_void_p]


def enable_high_dpi() -> None:
    """Matches Inventor's Per-Monitor High-DPI awareness so layered windows render at native 1:1 pixels."""
    if os.name != "nt":
        return
    try:
        _user32.SetProcessDpiAwarenessContext(ctypes.c_void_p(-4))
    except Exception:
        try:
            _user32.SetProcessDPIAware()
        except Exception:
            pass


def active_slot_indices(direction_count: int) -> list[int]:
    """Matches Inventor ShortcutModels.MapActiveSectorTo12Index exactly."""
    if direction_count == 4:
        return [0, 3, 6, 9]
    if direction_count == 8:
        return [0, 2, 3, 5, 6, 7, 9, 11]
    return list(range(12))


def argb(a: int, r: int, g: int, b: int) -> int:
    return ((a & 0xFF) << 24) | ((r & 0xFF) << 16) | ((g & 0xFF) << 8) | (b & 0xFF)


def vk_to_combo(vk: int, ctrl: bool, shift: bool, alt: bool) -> str:
    """Converts a Windows virtual-key code + modifiers into a canonical shortcut string (e.g. 'Ctrl+Shift+D', 'F3', 'S')."""
    if vk in (0x10, 0x11, 0x12, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C):
        return ""
    key_name = ""
    if 0x41 <= vk <= 0x5A:
        key_name = chr(vk)
    elif 0x30 <= vk <= 0x39:
        key_name = chr(vk)
    elif 0x70 <= vk <= 0x7B:
        key_name = f"F{vk - 0x6F}"
    else:
        special = {
            0x20: "Space", 0x09: "Tab", 0x1B: "Escape", 0x0D: "Enter", 0x08: "Backspace",
            0x2D: "Insert", 0x2E: "Delete", 0x24: "Home", 0x23: "End",
            0x21: "PageUp", 0x22: "PageDown", 0x25: "Left", 0x26: "Up", 0x27: "Right", 0x28: "Down",
            0xBD: "-", 0xBB: "=", 0xDB: "[", 0xDD: "]", 0xBA: ";", 0xDE: "'",
            0xBC: ",", 0xBE: ".", 0xBF: "/", 0xC0: "`", 0xDC: "\\",
        }
        key_name = special.get(vk, "")
    if not key_name:
        return ""
    parts: list[str] = []
    if ctrl:
        parts.append("Ctrl")
    if shift:
        parts.append("Shift")
    if alt:
        parts.append("Alt")
    parts.append(key_name)
    return "+".join(parts)


def compute_sector(dx: float, dy: float, n: int, cancel_r: float) -> int:
    if math.hypot(dx, dy) < cancel_r:
        return -1
    deg = math.degrees(math.atan2(dx, -dy))
    if deg < 0:
        deg += 360.0
    sl = 360.0 / n
    return max(0, min(n - 1, int(((deg + sl * 0.5) % 360.0) / sl)))


def _pts(coords: list[tuple[float, float]]):
    arr = (PointF * len(coords))()
    for idx, (x, y) in enumerate(coords):
        arr[idx] = PointF(ctypes.c_float(x), ctypes.c_float(y))
    return arr, len(coords)


class GdipWheelRenderer:
    """Anti-aliased per-pixel-alpha frosted SolidWorks glass wheel matching Inventor pixel-for-pixel."""

    def __init__(self) -> None:
        self._token = ULONG_PTR(0)
        si = GdiplusStartupInput(1, None, False, False)
        _gdip.GdiplusStartup(ctypes.byref(self._token), ctypes.byref(si), None)

        self._family = ctypes.c_void_p()
        if _gdip.GdipCreateFontFamilyFromName("Barlow", None, ctypes.byref(self._family)) != 0:
            _gdip.GdipCreateFontFamilyFromName("Arial", None, ctypes.byref(self._family))

        # Exact Inventor GestureWheelOverlayForm.cs point sizes (UnitPoint = 3, Bold = 1)
        self._font_micro_12 = ctypes.c_void_p()
        self._font_micro_8 = ctypes.c_void_p()
        self._font_ctx = ctypes.c_void_p()
        self._font_cmd = ctypes.c_void_p()
        _gdip.GdipCreateFont(self._family, ctypes.c_float(6.6), FONT_STYLE_BOLD, UNIT_POINT, ctypes.byref(self._font_micro_12))
        _gdip.GdipCreateFont(self._family, ctypes.c_float(7.6), FONT_STYLE_BOLD, UNIT_POINT, ctypes.byref(self._font_micro_8))
        _gdip.GdipCreateFont(self._family, ctypes.c_float(7.0), FONT_STYLE_BOLD, UNIT_POINT, ctypes.byref(self._font_ctx))
        _gdip.GdipCreateFont(self._family, ctypes.c_float(8.8), FONT_STYLE_BOLD, UNIT_POINT, ctypes.byref(self._font_cmd))

        # NoWrap + EllipsisCharacter (for sector micro-labels and context tags)
        self._sf_nowrap = ctypes.c_void_p()
        _gdip.GdipCreateStringFormat(STRING_FORMAT_FLAG_NO_WRAP, 0, ctypes.byref(self._sf_nowrap))
        _gdip.GdipSetStringFormatAlign(self._sf_nowrap, 1)
        _gdip.GdipSetStringFormatLineAlign(self._sf_nowrap, 1)
        _gdip.GdipSetStringFormatTrimming(self._sf_nowrap, STRING_TRIMMING_ELLIPSIS_CHARACTER)

        # Wrapping allowed + EllipsisCharacter (for full center-hub command name)
        self._sf_wrap = ctypes.c_void_p()
        _gdip.GdipCreateStringFormat(0, 0, ctypes.byref(self._sf_wrap))
        _gdip.GdipSetStringFormatAlign(self._sf_wrap, 1)
        _gdip.GdipSetStringFormatLineAlign(self._sf_wrap, 1)
        _gdip.GdipSetStringFormatTrimming(self._sf_wrap, STRING_TRIMMING_ELLIPSIS_CHARACTER)

    def shutdown(self) -> None:
        for obj, fn in (
            (self._sf_nowrap, _gdip.GdipDeleteStringFormat),
            (self._sf_wrap, _gdip.GdipDeleteStringFormat),
            (self._font_micro_12, _gdip.GdipDeleteFont),
            (self._font_micro_8, _gdip.GdipDeleteFont),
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

    def _grad_brush(self, x: float, y: float, w: float, h: float, col1: int, col2: int, mode: int) -> ctypes.c_void_p:
        b = ctypes.c_void_p()
        rf = RectF(ctypes.c_float(x), ctypes.c_float(y), ctypes.c_float(w), ctypes.c_float(h))
        _gdip.GdipCreateLineBrushFromRect(ctypes.byref(rf), col1, col2, mode, WRAP_MODE_TILE_FLIP_XY, ctypes.byref(b))
        return b

    def _pen(self, col: int, width: float = 1.5, rounded: bool = False, dashed: bool = False) -> ctypes.c_void_p:
        p = ctypes.c_void_p()
        _gdip.GdipCreatePen1(col, ctypes.c_float(width), UNIT_PIXEL, ctypes.byref(p))
        if rounded:
            _gdip.GdipSetPenStartCap(p, LINE_CAP_ROUND)
            _gdip.GdipSetPenEndCap(p, LINE_CAP_ROUND)
            _gdip.GdipSetPenLineJoin(p, LINE_JOIN_ROUND)
        if dashed:
            _gdip.GdipSetPenDashStyle(p, DASH_STYLE_DASH)
        return p

    def _draw_mini_icon(self, g: ctypes.c_void_p, label_or_cmd: str, cx: float, cy: float, r: float, active: bool) -> None:
        """Exact 1:1 port of Inventor GestureVectorIcons.DrawIcon (all 24 CAD vector icons)."""
        key = (label_or_cmd or "").lower()
        c_pri = argb(255, 255, 255, 255) if active else argb(255, 27, 54, 93)
        c_acc = argb(255, 254, 240, 138) if active else argb(255, 2, 132, 199)
        c_warm = argb(255, 254, 215, 170) if active else argb(255, 234, 88, 12)

        p_pri = self._pen(c_pri, 1.55, rounded=True)
        p_acc = self._pen(c_acc, 1.6, rounded=True)
        p_warm = self._pen(c_warm, 1.6, rounded=True)
        b_acc = self._brush(c_acc)
        b_warm = self._brush(c_warm)
        try:
            if "circle" in key:
                _gdip.GdipDrawEllipse(g, p_acc, cx - r * 0.72, cy - r * 0.72, r * 1.44, r * 1.44)
                _gdip.GdipFillEllipse(g, b_warm, cx - 1.6, cy - 1.6, 3.2, 3.2)
            elif "line" in key and "linear" not in key:
                _gdip.GdipDrawLine(g, p_acc, cx - r * 0.7, cy + r * 0.65, cx + r * 0.7, cy - r * 0.65)
                _gdip.GdipFillRectangle(g, b_warm, cx - r * 0.7 - 1.5, cy + r * 0.65 - 1.5, 3.0, 3.0)
                _gdip.GdipFillRectangle(g, b_warm, cx + r * 0.7 - 1.5, cy - r * 0.65 - 1.5, 3.0, 3.0)
            elif "dim" in key or "model item" in key:
                _gdip.GdipDrawLine(g, p_pri, cx - r * 0.75, cy - r * 0.4, cx - r * 0.75, cy + r * 0.55)
                _gdip.GdipDrawLine(g, p_pri, cx + r * 0.75, cy - r * 0.4, cx + r * 0.75, cy + r * 0.55)
                _gdip.GdipDrawLine(g, p_acc, cx - r * 0.68, cy + r * 0.1, cx + r * 0.68, cy + r * 0.1)
                _gdip.GdipDrawLine(g, p_acc, cx - r * 0.68, cy + r * 0.1, cx - r * 0.35, cy - r * 0.18)
                _gdip.GdipDrawLine(g, p_acc, cx + r * 0.68, cy + r * 0.1, cx + r * 0.35, cy - r * 0.18)
            elif "center rect" in key or "centerrect" in key:
                _gdip.GdipDrawRectangle(g, p_acc, cx - r * 0.72, cy - r * 0.52, r * 1.44, r * 1.04)
                _gdip.GdipFillEllipse(g, b_warm, cx - 1.8, cy - 1.8, 3.6, 3.6)
            elif "rect" in key:
                _gdip.GdipDrawRectangle(g, p_acc, cx - r * 0.72, cy - r * 0.52, r * 1.44, r * 1.04)
                _gdip.GdipFillRectangle(g, b_warm, cx - r * 0.72 - 1.5, cy + r * 0.52 - 1.5, 3.0, 3.0)
                _gdip.GdipFillRectangle(g, b_warm, cx + r * 0.72 - 1.5, cy - r * 0.52 - 1.5, 3.0, 3.0)
            elif "trim" in key:
                _gdip.GdipDrawLine(g, p_acc, cx - r * 0.7, cy - r * 0.6, cx + r * 0.7, cy + r * 0.6)
                _gdip.GdipDrawLine(g, p_warm, cx - r * 0.7, cy + r * 0.6, cx + r * 0.7, cy - r * 0.6)
            elif "offset" in key:
                a1, n1 = _pts([(cx - r * 0.7, cy - r * 0.6), (cx - r * 0.7, cy + r * 0.6), (cx + r * 0.7, cy + r * 0.6)])
                a2, n2 = _pts([(cx - r * 0.22, cy - r * 0.6), (cx - r * 0.22, cy + r * 0.15), (cx + r * 0.7, cy + r * 0.15)])
                _gdip.GdipDrawLines(g, p_pri, a1, n1)
                _gdip.GdipDrawLines(g, p_acc, a2, n2)
            elif "spline" in key:
                _gdip.GdipDrawBezier(
                    g, p_acc,
                    cx - r * 0.75, cy + r * 0.55,
                    cx - r * 0.2, cy - r * 1.1,
                    cx + r * 0.2, cy + r * 1.1,
                    cx + r * 0.75, cy - r * 0.55,
                )
            elif "measure" in key:
                _gdip.GdipDrawRectangle(g, p_warm, cx - r * 0.7, cy - r * 0.35, r * 1.4, r * 0.75)
                _gdip.GdipDrawLine(g, p_pri, cx - r * 0.35, cy - r * 0.35, cx - r * 0.35, cy + r * 0.05)
                _gdip.GdipDrawLine(g, p_pri, cx, cy - r * 0.35, cx, cy + r * 0.15)
                _gdip.GdipDrawLine(g, p_pri, cx + r * 0.35, cy - r * 0.35, cx + r * 0.35, cy + r * 0.05)
            elif "normal" in key or "look" in key:
                _gdip.GdipDrawRectangle(g, p_acc, cx - r * 0.52, cy - r * 0.65, r * 1.04, r * 1.3)
                p_dash = self._pen(c_warm, 1.3, dashed=True)
                try:
                    _gdip.GdipDrawLine(g, p_dash, cx, cy - r * 0.8, cx, cy + r * 0.8)
                finally:
                    _gdip.GdipDeletePen(p_dash)
            elif "iso" in key or "home" in key:
                hx, hn = _pts([
                    (cx, cy - r * 0.75), (cx + r * 0.68, cy - r * 0.36),
                    (cx + r * 0.68, cy + r * 0.38), (cx, cy + r * 0.76),
                    (cx - r * 0.68, cy + r * 0.38), (cx - r * 0.68, cy - r * 0.36),
                ])
                _gdip.GdipDrawPolygon(g, p_pri, hx, hn)
                _gdip.GdipDrawLine(g, p_acc, cx, cy, cx, cy + r * 0.75)
                _gdip.GdipDrawLine(g, p_acc, cx, cy, cx + r * 0.68, cy - r * 0.36)
                _gdip.GdipDrawLine(g, p_acc, cx, cy, cx - r * 0.68, cy - r * 0.36)
            elif "flange" in key or "flatten" in key:
                fl, fn = _pts([(cx - r * 0.65, cy - r * 0.65), (cx - r * 0.65, cy + r * 0.55), (cx + r * 0.7, cy + r * 0.55)])
                _gdip.GdipDrawLines(g, p_warm, fl, fn)
                _gdip.GdipDrawLine(g, p_acc, cx - r * 0.2, cy - r * 0.25, cx + r * 0.55, cy - r * 0.25)
            elif "extrude" in key:
                _gdip.GdipDrawRectangle(g, p_pri, cx - r * 0.62, cy - r * 0.1, r * 1.24, r * 0.72)
                _gdip.GdipDrawLine(g, p_warm, cx, cy + r * 0.1, cx, cy - r * 0.75)
                _gdip.GdipDrawLine(g, p_warm, cx - r * 0.32, cy - r * 0.42, cx, cy - r * 0.75)
                _gdip.GdipDrawLine(g, p_warm, cx + r * 0.32, cy - r * 0.42, cx, cy - r * 0.75)
            elif "fillet" in key:
                _gdip.GdipDrawLine(g, p_pri, cx - r * 0.7, cy + r * 0.65, cx - r * 0.7, cy - r * 0.1)
                _gdip.GdipDrawLine(g, p_pri, cx + r * 0.1, cy - r * 0.7, cx + r * 0.7, cy - r * 0.7)
                _gdip.GdipDrawArc(g, p_acc, cx - r * 0.7, cy - r * 0.7, r * 1.4, r * 1.4, 180.0, 90.0)
            elif "chamfer" in key:
                ch, cn = _pts([
                    (cx - r * 0.7, cy + r * 0.65),
                    (cx - r * 0.7, cy - r * 0.15),
                    (cx - r * 0.15, cy - r * 0.7),
                    (cx + r * 0.7, cy - r * 0.7),
                ])
                _gdip.GdipDrawLines(g, p_pri, ch, cn)
                _gdip.GdipDrawLine(g, p_warm, cx - r * 0.7, cy - r * 0.15, cx - r * 0.15, cy - r * 0.7)
            elif "zoom" in key or "fit" in key or "inspect" in key:
                _gdip.GdipDrawEllipse(g, p_acc, cx - r * 0.65, cy - r * 0.65, r * 1.0, r * 1.0)
                _gdip.GdipDrawLine(g, p_pri, cx + r * 0.22, cy + r * 0.22, cx + r * 0.72, cy + r * 0.72)
            elif "linear" in key or "circular" in key or "pat" in key:
                d = r * 0.42
                _gdip.GdipFillRectangle(g, b_acc, cx - d * 1.4, cy - d * 1.4, d, d)
                _gdip.GdipFillRectangle(g, b_acc, cx + d * 0.4, cy - d * 1.4, d, d)
                _gdip.GdipFillRectangle(g, b_acc, cx - d * 1.4, cy + d * 0.4, d, d)
                _gdip.GdipFillRectangle(g, b_warm, cx + d * 0.4, cy + d * 0.4, d, d)
            elif "mirror" in key:
                p_dash = self._pen(c_pri, 1.2, dashed=True)
                try:
                    _gdip.GdipDrawLine(g, p_dash, cx, cy - r * 0.75, cx, cy + r * 0.75)
                finally:
                    _gdip.GdipDeletePen(p_dash)
                t1, n1 = _pts([(cx - r * 0.2, cy - r * 0.5), (cx - r * 0.75, cy), (cx - r * 0.2, cy + r * 0.5)])
                t2, n2 = _pts([(cx + r * 0.2, cy - r * 0.5), (cx + r * 0.75, cy), (cx + r * 0.2, cy + r * 0.5)])
                _gdip.GdipDrawPolygon(g, p_acc, t1, n1)
                _gdip.GdipDrawPolygon(g, p_warm, t2, n2)
            elif "mate" in key or "constr" in key or "joint" in key:
                _gdip.GdipDrawArc(g, p_acc, cx - r * 0.6, cy - r * 0.4, r * 0.75, r * 0.8, 90.0, 180.0)
                _gdip.GdipDrawArc(g, p_warm, cx - r * 0.15, cy - r * 0.4, r * 0.75, r * 0.8, 270.0, 180.0)
                _gdip.GdipDrawLine(g, p_pri, cx - r * 0.2, cy, cx + r * 0.2, cy)
            elif "centermark" in key:
                _gdip.GdipDrawEllipse(g, p_acc, cx - r * 0.45, cy - r * 0.45, r * 0.9, r * 0.9)
                _gdip.GdipDrawLine(g, p_pri, cx - r * 0.75, cy, cx + r * 0.75, cy)
                _gdip.GdipDrawLine(g, p_pri, cx, cy - r * 0.75, cx, cy + r * 0.75)
            elif "section" in key:
                _gdip.GdipDrawLine(g, p_pri, cx, cy - r * 0.72, cx, cy + r * 0.72)
                _gdip.GdipDrawLine(g, p_warm, cx, cy - r * 0.55, cx + r * 0.55, cy - r * 0.55)
                _gdip.GdipDrawLine(g, p_warm, cx, cy + r * 0.55, cx + r * 0.55, cy + r * 0.55)
            elif "finish" in key or "sketch" in key:
                ck, cn = _pts([(cx - r * 0.65, cy + r * 0.05), (cx - r * 0.15, cy + r * 0.55), (cx + r * 0.68, cy - r * 0.52)])
                _gdip.GdipDrawLines(g, p_acc, ck, cn)
            elif "rebuild" in key:
                _gdip.GdipDrawArc(g, p_acc, cx - r * 0.62, cy - r * 0.62, r * 1.24, r * 1.24, 30.0, 300.0)
                _gdip.GdipFillEllipse(g, b_warm, cx + r * 0.32, cy - r * 0.45, 3.6, 3.6)
            elif "rotate" in key:
                _gdip.GdipDrawArc(g, p_acc, cx - r * 0.62, cy - r * 0.62, r * 1.24, r * 1.24, 45.0, 270.0)
            elif "note" in key:
                f_note = ctypes.c_void_p()
                b_pri = self._brush(c_pri)
                _gdip.GdipCreateFont(self._family, ctypes.c_float(max(7.5, r * 1.15)), FONT_STYLE_BOLD, UNIT_POINT, ctypes.byref(f_note))
                try:
                    rf = RectF(cx - r, cy - r, r * 2.0, r * 2.0)
                    _gdip.GdipDrawString(g, "A", -1, f_note, ctypes.byref(rf), self._sf_nowrap, b_pri)
                finally:
                    _gdip.GdipDeleteFont(f_note)
                    _gdip.GdipDeleteBrush(b_pri)
            elif "bom" in key or "list" in key:
                _gdip.GdipDrawRectangle(g, p_pri, cx - r * 0.65, cy - r * 0.55, r * 1.3, r * 1.1)
                _gdip.GdipDrawLine(g, p_acc, cx - r * 0.65, cy - r * 0.15, cx + r * 0.65, cy - r * 0.15)
                _gdip.GdipDrawLine(g, p_pri, cx - r * 0.15, cy - r * 0.55, cx - r * 0.15, cy + r * 0.55)
            else:
                _gdip.GdipDrawRectangle(g, p_pri, cx - r * 0.58, cy - r * 0.52, r * 1.16, r * 1.04)
                _gdip.GdipFillEllipse(g, b_acc, cx - 2.2, cy - 2.2, 4.4, 4.4)
        finally:
            for p in (p_pri, p_acc, p_warm):
                _gdip.GdipDeletePen(p)
            for b in (b_acc, b_warm):
                _gdip.GdipDeleteBrush(b)

    def _draw_wheel_to_graphics(
        self, g: ctypes.c_void_p, sz: int, outer_r: float, profile: dict, ctx: str, active_sec: int, show_clock_ticks: bool = False
    ) -> None:
        inner_r = max(38.0, min(68.0 if show_clock_ticks else 58.0, outer_r * 0.43))
        n = int(profile.get("direction_count", 12))
        if n not in (4, 8, 12):
            n = 12
        cx = cy = sz / 2.0
        slice_deg = 360.0 / n
        all_slots = profile.get("gestures", {}).get(ctx, [])
        slot_indices = active_slot_indices(n)
        slots = [all_slots[idx] if idx < len(all_slots) else {"slot": idx, "cmd": "", "label": ""} for idx in slot_indices]

        # 1. Soft multi-ring ambient drop shadow (exact Inventor GestureWheelOverlayForm.cs)
        b_sh = self._brush(argb(14, 15, 23, 42))
        for s in range(6, 0, -1):
            sr = outer_r + s * 1.8
            _gdip.GdipFillEllipse(g, b_sh, cx - sr, cy - sr + 2.0, sr * 2.0, sr * 2.0)
        _gdip.GdipDeleteBrush(b_sh)

        # 2. Sleek SolidWorks-style frosted-light CAD ring body (vertical gradient)
        b_ring = self._grad_brush(
            cx - outer_r, cy - outer_r, outer_r * 2.0, outer_r * 2.0,
            argb(242, 252, 253, 255), argb(242, 236, 242, 249),
            LINEAR_GRADIENT_VERTICAL,
        )
        _gdip.GdipFillEllipse(g, b_ring, cx - outer_r, cy - outer_r, outer_r * 2.0, outer_r * 2.0)
        _gdip.GdipDeleteBrush(b_ring)

        # 3. Active hovered wedge (Sky Blue diagonal gradient + outer arc) + subtle spoke dividers
        b_hot = self._grad_brush(
            cx - outer_r, cy - outer_r, outer_r * 2.0, outer_r * 2.0,
            argb(245, 14, 165, 233), argb(245, 2, 108, 178),
            LINEAR_GRADIENT_FORWARD_DIAGONAL,
        )
        p_arc = self._pen(argb(255, 3, 105, 161), 2.5)
        p_div = self._pen(argb(95, 148, 163, 184), 0.9)
        for i in range(n):
            start_deg = -90.0 + i * slice_deg - slice_deg * 0.5
            if i == active_sec:
                _gdip.GdipFillPie(g, b_hot, cx - outer_r + 1.0, cy - outer_r + 1.0, (outer_r - 1.0) * 2.0, (outer_r - 1.0) * 2.0, start_deg, slice_deg)
                _gdip.GdipDrawArc(g, p_arc, cx - outer_r + 1.0, cy - outer_r + 1.0, (outer_r - 1.0) * 2.0, (outer_r - 1.0) * 2.0, start_deg, slice_deg)
            rad = math.radians(start_deg)
            _gdip.GdipDrawLine(g, p_div, cx + inner_r * math.cos(rad), cy + inner_r * math.sin(rad), cx + (outer_r - 1.0) * math.cos(rad), cy + (outer_r - 1.0) * math.sin(rad))
        _gdip.GdipDeleteBrush(b_hot)
        _gdip.GdipDeletePen(p_arc)
        _gdip.GdipDeletePen(p_div)

        # Crisp thin outer rim
        p_rim = self._pen(argb(220, 148, 163, 184), 1.4)
        _gdip.GdipDrawEllipse(g, p_rim, cx - outer_r, cy - outer_r, outer_r * 2.0, outer_r * 2.0)
        _gdip.GdipDeletePen(p_rim)

        # Optional clock labels around outer perimeter (for interactive editor preview)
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
                _gdip.GdipDrawString(g, t_lbl, -1, self._font_ctx, ctypes.byref(rf_t), self._sf_nowrap, b_tick_hot if i == active_sec else b_tick)
            _gdip.GdipDeleteBrush(b_tick)
            _gdip.GdipDeleteBrush(b_tick_hot)

        # 4. Crisp Mini Vector CAD Icon + Tiny Barlow micro-label inside each sector (exact Inventor layout)
        mid_r = (inner_r + outer_r) * 0.5
        icon_r = max(6.5, min(9.5, (outer_r - inner_r) * 0.24)) if n == 12 else 10.0
        micro_font = self._font_micro_12 if n == 12 else self._font_micro_8
        b_txt_dark = self._brush(argb(235, 30, 41, 59))
        b_txt_white = self._brush(argb(255, 255, 255, 255))
        b_empty = self._brush(argb(145, 148, 163, 184))
        for i in range(n):
            mid = math.radians(-90.0 + i * slice_deg)
            sx, sy = cx + mid_r * math.cos(mid), cy + mid_r * math.sin(mid)
            lbl = str(slots[i].get("label", "")).strip()
            cmd = str(slots[i].get("cmd", "")).strip()
            hot = i == active_sec
            if lbl or cmd:
                self._draw_mini_icon(g, f"{lbl} {cmd}", sx, sy - 4.5, icon_r, hot)
                if lbl:
                    short_lbl = lbl[:8]
                    rf = RectF(sx - 23.0, sy + icon_r * 0.55, 46.0, 12.0)
                    _gdip.GdipDrawString(g, short_lbl, -1, micro_font, ctypes.byref(rf), self._sf_nowrap, b_txt_white if hot else b_txt_dark)
            else:
                rf = RectF(sx - 23.0, sy - 6.0, 46.0, 12.0)
                _gdip.GdipDrawString(g, "(Empty)", -1, micro_font, ctypes.byref(rf), self._sf_nowrap, b_txt_white if hot else b_empty)
        _gdip.GdipDeleteBrush(b_txt_dark)
        _gdip.GdipDeleteBrush(b_txt_white)
        _gdip.GdipDeleteBrush(b_empty)

        # 5. Sleek Center Hub (vertical frosted gradient + active sky-blue rim + pointer dot with white border)
        b_hub = self._grad_brush(
            cx - inner_r, cy - inner_r, inner_r * 2.0, inner_r * 2.0,
            argb(248, 255, 255, 255), argb(248, 241, 245, 249),
            LINEAR_GRADIENT_VERTICAL,
        )
        p_hub = self._pen(argb(255, 2, 132, 199) if active_sec >= 0 else argb(220, 148, 163, 184), 2.2 if active_sec >= 0 else 1.4)
        _gdip.GdipFillEllipse(g, b_hub, cx - inner_r, cy - inner_r, inner_r * 2.0, inner_r * 2.0)
        _gdip.GdipDrawEllipse(g, p_hub, cx - inner_r, cy - inner_r, inner_r * 2.0, inner_r * 2.0)
        _gdip.GdipDeleteBrush(b_hub)
        _gdip.GdipDeletePen(p_hub)

        if active_sec >= 0:
            mid = math.radians(-90.0 + active_sec * slice_deg)
            dx_pt, dy_pt = cx + (inner_r - 1.0) * math.cos(mid), cy + (inner_r - 1.0) * math.sin(mid)
            b_dot = self._brush(argb(255, 2, 132, 199))
            p_dot = self._pen(argb(255, 255, 255, 255), 1.0)
            _gdip.GdipFillEllipse(g, b_dot, dx_pt - 4.0, dy_pt - 4.0, 8.0, 8.0)
            _gdip.GdipDrawEllipse(g, p_dot, dx_pt - 4.0, dy_pt - 4.0, 8.0, 8.0)
            _gdip.GdipDeleteBrush(b_dot)
            _gdip.GdipDeletePen(p_dot)

        ctx_tag = ctx.upper()
        active_lbl = str(slots[active_sec].get("label", "")).strip() if 0 <= active_sec < len(slots) else ""
        if 0 <= active_sec < len(slots) and active_lbl:
            b_ctx = self._brush(argb(190, 100, 116, 139))
            b_cmd = self._brush(argb(255, 15, 23, 42))
            r_ctx = RectF(cx - inner_r + 6.0, cy - inner_r + 10.0, (inner_r - 6.0) * 2.0, 14.0)
            r_cmd = RectF(cx - inner_r + 5.0, cy - 10.0, (inner_r - 5.0) * 2.0, 32.0)
            _gdip.GdipDrawString(g, ctx_tag, -1, self._font_ctx, ctypes.byref(r_ctx), self._sf_nowrap, b_ctx)
            _gdip.GdipDrawString(g, active_lbl, -1, self._font_cmd, ctypes.byref(r_cmd), self._sf_wrap, b_cmd)
            _gdip.GdipDeleteBrush(b_ctx)
            _gdip.GdipDeleteBrush(b_cmd)
        else:
            b_title = self._brush(argb(255, 27, 54, 93))
            b_sub = self._brush(argb(180, 100, 116, 139))
            r_t = RectF(cx - inner_r + 4.0, cy - 14.0, (inner_r - 4.0) * 2.0, 18.0)
            r_s = RectF(cx - inner_r + 4.0, cy + 4.0, (inner_r - 4.0) * 2.0, 14.0)
            _gdip.GdipDrawString(g, ctx_tag, -1, self._font_cmd, ctypes.byref(r_t), self._sf_nowrap, b_title)
            _gdip.GdipDrawString(g, "Cancel" if active_sec < 0 else "(Empty)", -1, self._font_ctx, ctypes.byref(r_s), self._sf_nowrap, b_sub)
            _gdip.GdipDeleteBrush(b_title)
            _gdip.GdipDeleteBrush(b_sub)

    def render_to_layered_window(self, hwnd: int, center_x: int, center_y: int, profile: dict, ctx: str, active_sec: int) -> None:
        outer_r = float(max(82, min(165, int(profile.get("wheel_radius_px", 104)))))
        sz = int((outer_r + 24) * 2)

        bmp = ctypes.c_void_p()
        _gdip.GdipCreateBitmapFromScan0(sz, sz, 0, 0xE200B, None, ctypes.byref(bmp))  # 32bppPARGB
        g = ctypes.c_void_p()
        _gdip.GdipGetImageGraphicsContext(bmp, ctypes.byref(g))
        _gdip.GdipSetSmoothingMode(g, 4)        # HighQuality / AntiAlias
        _gdip.GdipSetInterpolationMode(g, 7)    # HighQualityBicubic
        _gdip.GdipSetPixelOffsetMode(g, 4)      # HighQuality
        _gdip.GdipSetTextRenderingHint(g, 4)    # AntiAliasGridFit
        _gdip.GdipGraphicsClear(g, 0)

        self._draw_wheel_to_graphics(g, sz, outer_r, profile, ctx, active_sec, show_clock_ticks=False)

        hbitmap = wintypes.HBITMAP()
        _gdip.GdipCreateHBITMAPFromBitmap(bmp, ctypes.byref(hbitmap), 0)
        screen_dc = _user32.GetDC(None)
        mem_dc = _gdi32.CreateCompatibleDC(screen_dc)
        old_obj = _gdi32.SelectObject(mem_dc, hbitmap)
        try:
            left = int(center_x - sz // 2)
            top = int(center_y - sz // 2)
            dst_pt = wintypes.POINT(left, top)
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
        _gdip.GdipSetInterpolationMode(g, 7)
        _gdip.GdipSetPixelOffsetMode(g, 4)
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

    def calc_sbar_layout(self, items: list[dict]) -> tuple[int, int, int, int, int, int, int]:
        cols = 4
        rows = max(1, (len(items) + cols - 1) // cols)
        pad = 10
        header_h = 28
        tile_w = 82
        tile_h = 56
        gap = 6
        w = pad * 2 + cols * tile_w + (cols - 1) * gap
        h = header_h + pad * 2 + rows * tile_h + (rows - 1) * gap
        return w, h, cols, pad, header_h, tile_w, tile_h

    def render_sbar_to_layered_window(
        self, hwnd: int, x: int, y: int, ctx: str, sbar_key: str, items: list[dict], hover_idx: int
    ) -> tuple[int, int, int, int]:
        w, h, cols, pad, header_h, tile_w, tile_h = self.calc_sbar_layout(items)
        gap = 6
        scr_w = max(800, int(_user32.GetSystemMetrics(0)))
        scr_h = max(600, int(_user32.GetSystemMetrics(1)))
        left = max(10, min(scr_w - w - 10, int(x - w // 2)))
        top = max(10, min(scr_h - h - 10, int(y - 24)))

        bmp = ctypes.c_void_p()
        _gdip.GdipCreateBitmapFromScan0(w, h, 0, 0xE200B, None, ctypes.byref(bmp))
        g = ctypes.c_void_p()
        _gdip.GdipGetImageGraphicsContext(bmp, ctypes.byref(g))
        _gdip.GdipSetSmoothingMode(g, 4)
        _gdip.GdipSetPixelOffsetMode(g, 4)
        _gdip.GdipSetTextRenderingHint(g, 4)
        _gdip.GdipGraphicsClear(g, 0)

        # Card body + crisp border
        b_bg = self._brush(argb(246, 248, 250, 252))
        b_hdr = self._brush(argb(255, 27, 54, 93))
        p_bdr = self._pen(argb(240, 148, 163, 184), 1.4)
        _gdip.GdipFillRectangle(g, b_bg, 1.0, 1.0, float(w - 2), float(h - 2))
        _gdip.GdipFillRectangle(g, b_hdr, 1.0, 1.0, float(w - 2), float(header_h))
        _gdip.GdipDrawRectangle(g, p_bdr, 1.0, 1.0, float(w - 2), float(h - 2))

        b_white = self._brush(argb(255, 255, 255, 255))
        rf_hdr = RectF(8.0, 2.0, float(w - 16), float(header_h - 4))
        _gdip.GdipDrawString(g, f"{ctx.upper()} — QUICK BAR ({sbar_key})", -1, self._font_ctx, ctypes.byref(rf_hdr), self._sf_nowrap, b_white)

        # Tiles
        b_tile = self._brush(argb(255, 255, 255, 255))
        b_hot = self._brush(argb(255, 2, 132, 199))
        p_tile = self._pen(argb(210, 203, 213, 225), 1.0)
        p_hot = self._pen(argb(255, 3, 105, 161), 1.4)
        b_dark = self._brush(argb(245, 15, 23, 42))

        for idx, item in enumerate(items):
            r = idx // cols
            c = idx % cols
            tx = float(pad + c * (tile_w + gap))
            ty = float(header_h + pad + r * (tile_h + gap))
            hot = idx == hover_idx
            _gdip.GdipFillRectangle(g, b_hot if hot else b_tile, tx, ty, float(tile_w), float(tile_h))
            _gdip.GdipDrawRectangle(g, p_hot if hot else p_tile, tx, ty, float(tile_w), float(tile_h))
            lbl = str(item.get("label", "")).strip()
            cmd = str(item.get("cmd", "")).strip()
            self._draw_mini_icon(g, f"{lbl} {cmd}", tx + tile_w * 0.5, ty + 19.0, 9.0, hot)
            rf = RectF(tx + 3.0, ty + 34.0, float(tile_w - 6), 18.0)
            _gdip.GdipDrawString(g, lbl[:12], -1, self._font_micro_8, ctypes.byref(rf), self._sf_nowrap, b_white if hot else b_dark)

        for b in (b_bg, b_hdr, b_white, b_tile, b_hot, b_dark):
            _gdip.GdipDeleteBrush(b)
        for p in (p_bdr, p_tile, p_hot):
            _gdip.GdipDeletePen(p)

        hbitmap = wintypes.HBITMAP()
        _gdip.GdipCreateHBITMAPFromBitmap(bmp, ctypes.byref(hbitmap), 0)
        screen_dc = _user32.GetDC(None)
        mem_dc = _gdi32.CreateCompatibleDC(screen_dc)
        old_obj = _gdi32.SelectObject(mem_dc, hbitmap)
        try:
            dst_pt = wintypes.POINT(left, top)
            win_sz = SIZE(w, h)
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
        return left, top, w, h


def main() -> None:
    enable_high_dpi()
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
    ctx_holder = {"ctx": "Design", "hook_tid": 0, "hwnd": 0, "sbar_hwnd": 0, "paused": False}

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
                    new_ctx = str(msg["ctx"])
                    if new_ctx != ctx_holder["ctx"]:
                        ctx_holder["ctx"] = new_ctx
                        post_ui(("ctx", new_ctx))
                if "paused" in msg:
                    ctx_holder["paused"] = bool(msg["paused"])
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
        hook_ref = [None, None]

        def is_fusion_foreground() -> int:
            hwnd = _user32.GetForegroundWindow()
            if not hwnd or _user32.IsIconic(hwnd):
                return 0
            # Primary check: foreground window belongs to the actual Fusion360.exe parent process
            # (never matches Notepad, browsers, or our own python.exe customizer!)
            if parent_pid > 0:
                fg_pid = wintypes.DWORD(0)
                _user32.GetWindowThreadProcessId(hwnd, ctypes.byref(fg_pid))
                if int(fg_pid.value) != int(parent_pid):
                    return 0
                # Skip standard Win32 Save/Open modal dialogs (#32770)
                cbuf = ctypes.create_unicode_buffer(64)
                _user32.GetClassNameW(hwnd, cbuf, 64)
                if cbuf.value == "#32770":
                    return 0
                return int(hwnd)
            buf = ctypes.create_unicode_buffer(256)
            _user32.GetWindowTextW(hwnd, buf, 256)
            if "Fusion" not in buf.value:
                return 0
            return int(hwnd)

        def is_text_input_focused(fg_hwnd: int) -> bool:
            try:
                gti = GUITHREADINFO()
                gti.cbSize = ctypes.sizeof(GUITHREADINFO)
                if not _user32.GetGUIThreadInfo(0, ctypes.byref(gti)):
                    return True
                if parent_pid > 0 and gti.hwndActive:
                    apid = wintypes.DWORD(0)
                    _user32.GetWindowThreadProcessId(gti.hwndActive, ctypes.byref(apid))
                    if int(apid.value) != int(parent_pid):
                        return True
                # Any active blinking caret means the user is typing in a text/search box
                if gti.hwndCaret:
                    return True
                if gti.hwndFocus:
                    if parent_pid > 0:
                        fpid = wintypes.DWORD(0)
                        _user32.GetWindowThreadProcessId(gti.hwndFocus, ctypes.byref(fpid))
                        if int(fpid.value) != int(parent_pid):
                            return True
                    cbuf = ctypes.create_unicode_buffer(128)
                    _user32.GetClassNameW(gti.hwndFocus, cbuf, 128)
                    cname = cbuf.value.lower()
                    if any(t in cname for t in ("edit", "combobox", "textbox", "scintilla", "richedit", "chrome")):
                        return True
            except Exception:
                return True
            return False

        def is_fusion_viewport(pt: wintypes.POINT) -> bool:
            hwnd = is_fusion_foreground()
            if not hwnd:
                return False
            rect = wintypes.RECT()
            if _user32.GetWindowRect(hwnd, ctypes.byref(rect)):
                if pt.y < rect.top + 145 or pt.y > rect.bottom - 60 or pt.x < rect.left + 250:
                    return False
            return True

        def mouse_proc(nCode: int, wParam: int, lParam: int) -> int:
            try:
                if nCode >= 0:
                    if not state["tracking"] and (wParam == WM_MOUSEMOVE or ctx_holder["paused"] or not profile.get("enabled", True)):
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

        def kbd_proc(nCode: int, wParam: int, lParam: int) -> int:
            try:
                if nCode >= 0 and not ctx_holder["paused"] and wParam in (WM_KEYDOWN, WM_SYSKEYDOWN):
                    en_sbar = bool(profile.get("enable_s_key_bar", True))
                    en_kbd = bool(profile.get("enable_keyboard_shortcuts", True))
                    if en_sbar or en_kbd:
                        info = ctypes.cast(lParam, ctypes.POINTER(KBDLLHOOKSTRUCT)).contents
                        if info.dwExtraInfo != SYNTHETIC_TAG:
                            fg = is_fusion_foreground()
                            if fg and not is_text_input_focused(fg):
                                ctrl_d = bool((_user32.GetAsyncKeyState(0x11) | _user32.GetAsyncKeyState(0xA2) | _user32.GetAsyncKeyState(0xA3)) & 0x8000)
                                shift_d = bool((_user32.GetAsyncKeyState(0x10) | _user32.GetAsyncKeyState(0xA0) | _user32.GetAsyncKeyState(0xA1)) & 0x8000)
                                alt_d = bool(info.flags & 0x20) or bool((_user32.GetAsyncKeyState(0x12) | _user32.GetAsyncKeyState(0xA4) | _user32.GetAsyncKeyState(0xA5)) & 0x8000)
                                combo = vk_to_combo(int(info.vkCode), ctrl_d, shift_d, alt_d)
                                if combo:
                                    sbar_key = str(profile.get("s_bar_key", "S")).strip()
                                    if en_sbar and sbar_key and combo.lower() == sbar_key.lower():
                                        pt = wintypes.POINT()
                                        _user32.GetCursorPos(ctypes.byref(pt))
                                        send_udp({"sync_ctx": True})
                                        post_ui(("sbar_toggle", int(pt.x), int(pt.y)))
                                        return 1
                                    if en_kbd:
                                        for b in profile.get("keyboard_shortcuts", []):
                                            bkey = str(b.get("key", "")).strip()
                                            bcmd = str(b.get("cmd", "")).strip()
                                            if bkey and bcmd and combo.lower() == bkey.lower():
                                                send_udp({"cmd": bcmd, "req_ctx": str(b.get("context", "All"))})
                                                return 1
            except Exception:
                pass
            return _user32.CallNextHookEx(hook_ref[1], nCode, wParam, lParam)

        cb_mouse = HOOKPROC(mouse_proc)
        cb_kbd = HOOKPROC(kbd_proc)
        hook_ref[0] = _user32.SetWindowsHookExW(WH_MOUSE_LL, cb_mouse, None, 0)
        hook_ref[1] = _user32.SetWindowsHookExW(WH_KEYBOARD_LL, cb_kbd, None, 0)
        if not hook_ref[0] and not hook_ref[1]:
            return
        msg = wintypes.MSG()
        try:
            while not stop_evt.is_set():
                if _user32.GetMessageW(ctypes.byref(msg), None, 0, 0) <= 0:
                    break
        finally:
            if hook_ref[0]:
                _user32.UnhookWindowsHookEx(hook_ref[0])
            if hook_ref[1]:
                _user32.UnhookWindowsHookEx(hook_ref[1])

    # Create native Win32 Layered Windows (Wheel + Floating Barlow S-Key Quick Bar) on Main Thread
    renderer = GdipWheelRenderer()
    cur = {"sx": 0, "sy": 0, "ctx": "Design", "sec": -1, "visible": False}
    sbar_state = {"visible": False, "x": 0, "y": 0, "hover": -1, "items": [], "ctx": "Design"}

    def sbar_hit_test(lx: int, ly: int) -> int:
        items = sbar_state["items"]
        if not items:
            return -1
        _, _, cols, pad, header_h, tile_w, tile_h = renderer.calc_sbar_layout(items)
        gap = 6
        for idx in range(len(items)):
            r = idx // cols
            c = idx % cols
            tx = pad + c * (tile_w + gap)
            ty = header_h + pad + r * (tile_h + gap)
            if tx <= lx <= tx + tile_w and ty <= ly <= ty + tile_h:
                return idx
        return -1

    def render_sbar_now() -> None:
        shwnd = ctx_holder["sbar_hwnd"]
        if not shwnd:
            return
        items = sbar_state["items"]
        if not items:
            return
        left, top, w, h = renderer.render_sbar_to_layered_window(
            shwnd, sbar_state["x"], sbar_state["y"], sbar_state["ctx"], str(profile.get("s_bar_key", "S")), items, sbar_state["hover"]
        )
        _user32.SetWindowPos(shwnd, HWND_TOPMOST, left, top, w, h, SWP_SHOWWINDOW)

    def hide_sbar() -> None:
        sbar_state["visible"] = False
        sbar_state["hover"] = -1
        if ctx_holder["sbar_hwnd"]:
            _user32.ShowWindow(ctx_holder["sbar_hwnd"], SW_HIDE)

    def sbar_wnd_proc(shwnd: int, msg: int, wparam: int, lparam: int) -> int:
        if msg == WM_MOUSEMOVE:
            lx = ctypes.c_short(lparam & 0xFFFF).value
            ly = ctypes.c_short((lparam >> 16) & 0xFFFF).value
            h_idx = sbar_hit_test(lx, ly)
            if h_idx != sbar_state["hover"]:
                sbar_state["hover"] = h_idx
                if sbar_state["visible"]:
                    render_sbar_now()
            return 0
        if msg == WM_LBUTTONDOWN:
            lx = ctypes.c_short(lparam & 0xFFFF).value
            ly = ctypes.c_short((lparam >> 16) & 0xFFFF).value
            idx = sbar_hit_test(lx, ly)
            items = sbar_state["items"]
            hide_sbar()
            if 0 <= idx < len(items):
                cmd = str(items[idx].get("cmd", "")).strip()
                if cmd:
                    send_udp({"cmd": cmd, "req_ctx": "All"})
            return 0
        if msg == WM_RBUTTONDOWN or (msg == WM_KEYDOWN and wparam == 0x1B):
            hide_sbar()
            return 0
        if msg == WM_ACTIVATE and (wparam & 0xFFFF) == 0:
            hide_sbar()
            return 0
        return _user32.DefWindowProcW(shwnd, msg, wparam, lparam)

    def wnd_proc(hwnd: int, msg: int, wparam: int, lparam: int) -> int:
        if msg == WM_APP_REDRAW:
            while not ui_queue.empty():
                evt = ui_queue.get_nowait()
                kind = evt[0]
                if kind == "quit":
                    _user32.ShowWindow(hwnd, SW_HIDE)
                    hide_sbar()
                    _user32.PostThreadMessageW(_kernel32.GetCurrentThreadId(), 0x0012, 0, 0)
                    return 0
                elif kind == "show":
                    _, sx, sy, ctx, sec = evt
                    hide_sbar()
                    cur.update({"sx": sx, "sy": sy, "ctx": ctx, "sec": sec, "visible": True})
                    renderer.render_to_layered_window(hwnd, sx, sy, profile, ctx, sec)
                    outer_r = float(max(82, min(165, int(profile.get("wheel_radius_px", 104)))))
                    sz = int((outer_r + 24) * 2)
                    _user32.ShowWindow(hwnd, SW_SHOWNOACTIVATE)
                    _user32.SetWindowPos(hwnd, HWND_TOPMOST, int(sx - sz // 2), int(sy - sz // 2), 0, 0, SWP_NOACTIVATE | SWP_NOSIZE | SWP_SHOWWINDOW)
                elif kind == "update":
                    _, sec = evt
                    cur["sec"] = sec
                    if cur["visible"]:
                        renderer.render_to_layered_window(hwnd, cur["sx"], cur["sy"], profile, cur["ctx"], sec)
                elif kind == "ctx":
                    _, new_ctx = evt
                    cur["ctx"] = new_ctx
                    if cur["visible"]:
                        renderer.render_to_layered_window(hwnd, cur["sx"], cur["sy"], profile, cur["ctx"], cur["sec"])
                    if sbar_state["visible"]:
                        sbar_state["ctx"] = new_ctx
                        sbar_state["items"] = list(profile.get("s_bar_items", {}).get(new_ctx, []))
                        render_sbar_now()
                elif kind == "sbar_toggle":
                    _, cx_s, cy_s = evt
                    if sbar_state["visible"]:
                        hide_sbar()
                    else:
                        ctx_now = ctx_holder["ctx"]
                        items = list(profile.get("s_bar_items", {}).get(ctx_now, []))
                        if items:
                            sbar_state.update({"visible": True, "x": cx_s, "y": cy_s, "hover": -1, "items": items, "ctx": ctx_now})
                            render_sbar_now()
                            _user32.ShowWindow(ctx_holder["sbar_hwnd"], 5)  # SW_SHOW
                            _user32.SetForegroundWindow(ctx_holder["sbar_hwnd"])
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

    sbar_cls_name = f"FPS_GdipSBar_{os.getpid()}"
    swp = WNDPROC(sbar_wnd_proc)
    swc = WNDCLASSEXW()
    swc.cbSize = ctypes.sizeof(WNDCLASSEXW)
    swc.lpfnWndProc = swp
    swc.hInstance = hinst
    swc.lpszClassName = sbar_cls_name
    _user32.RegisterClassExW(ctypes.byref(swc))

    ex_style = WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
    hwnd = _user32.CreateWindowExW(ex_style, cls_name, "", WS_POPUP, 0, 0, 280, 280, None, None, hinst, None)
    ctx_holder["hwnd"] = int(hwnd)

    sbar_ex_style = WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW
    shwnd = _user32.CreateWindowExW(sbar_ex_style, sbar_cls_name, "", WS_POPUP, 0, 0, 360, 220, None, None, hinst, None)
    ctx_holder["sbar_hwnd"] = int(shwnd)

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
