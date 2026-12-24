"""Standalone 3-Tab Visual Customizer for Autodesk Fusion (matching Inventor ShortcutsManagerDialog.cs):
  Tab 1: Mouse Gestures (4 / 8 / 12 Dir) with live anti-aliased GDI+ clickable radial wheel
  Tab 2: SolidWorks 'S'-Key Quick Bar customizer
  Tab 3: Custom Keyboard Shortcuts (bind ANY key or key combo to ANY Fusion or Production Suite feature)
Runs in an isolated Fusion Python subprocess (zero GIL impact), styled in Barlow font throughout,
and pushes instant UDP hot-reload back to Fusion on Save & Apply Live.
"""
from __future__ import annotations
import copy
import ctypes
from ctypes import wintypes
import json
import math
import os
import socket
import sys
import threading
import tkinter as tk
from tkinter import filedialog, messagebox, ttk
from typing import Dict, List, Optional

THIS_DIR = os.path.dirname(os.path.abspath(__file__))
SUITE_ROOT = os.path.dirname(THIS_DIR)
if SUITE_ROOT not in sys.path:
    sys.path.insert(0, SUITE_ROOT)
if THIS_DIR not in sys.path:
    sys.path.insert(0, THIS_DIR)

from gesture_helper_proc import GdipWheelRenderer, active_slot_indices, compute_sector
from sw_gestures_fusion import default_fusion_gesture_profile

CLOCK_NAMES: Dict[int, str] = {
    0: "12:00 (Top)",
    1: "1:00 (Top-Right)",
    2: "2:00 (Upper-Right)",
    3: "3:00 (Right)",
    4: "4:00 (Lower-Right)",
    5: "5:00 (Bottom-Right)",
    6: "6:00 (Bottom)",
    7: "7:00 (Bottom-Left)",
    8: "8:00 (Lower-Left)",
    9: "9:00 (Left)",
    10: "10:00 (Upper-Left)",
    11: "11:00 (Top-Left)",
}

TRIGGER_OPTIONS = [
    ("RightClickDrag", "Right-Click + Drag (SW)"),
    ("AltRightClickDrag", "Alt + Right-Click Drag"),
    ("XButton1Drag", "Side Button X1 + Drag"),
    ("XButton2Drag", "Side Button X2 + Drag"),
    ("MiddleClickDrag", "Middle-Click + Drag"),
]

DIR_OPTIONS = [
    (4, "4 Directions"),
    (8, "8 Directions"),
    (12, "12 Directions (SW)"),
]

ENV_OPTIONS = ["Sketch", "Design", "Assembly", "Drawing"]
SCOPE_OPTIONS = ["All", "Sketch", "Design", "Assembly", "Drawing"]
CATEGORIES = [
    "All Commands",
    "SW Gesture Defaults",
    "Production Suite",
    "Sketch",
    "Solid & Sheet Metal",
    "Assembly",
    "Drawing",
    "View & Inspect",
    "Other Fusion Commands",
]


def _enable_high_dpi() -> None:
    if os.name != "nt":
        return
    try:
        ctypes.windll.user32.SetProcessDpiAwarenessContext(ctypes.c_void_p(-4))
    except Exception:
        try:
            ctypes.windll.user32.SetProcessDPIAware()
        except Exception:
            pass


def _ensure_profile_complete(prof: dict) -> dict:
    defaults = default_fusion_gesture_profile()
    merged = copy.deepcopy(defaults)
    for k in (
        "enabled", "direction_count", "trigger", "drag_threshold_px", "wheel_radius_px",
        "enable_s_key_bar", "s_bar_key", "enable_keyboard_shortcuts",
    ):
        if k in prof:
            merged[k] = prof[k]
    src_g = prof.get("gestures", {})
    for env in ENV_OPTIONS:
        if isinstance(src_g.get(env), list) and len(src_g[env]) > 0:
            slots = []
            for i in range(12):
                if i < len(src_g[env]) and isinstance(src_g[env][i], dict):
                    slots.append({
                        "slot": i,
                        "cmd": str(src_g[env][i].get("cmd", "")),
                        "label": str(src_g[env][i].get("label", "")),
                    })
                else:
                    slots.append({"slot": i, "cmd": "", "label": ""})
            merged["gestures"][env] = slots

    src_sb = prof.get("s_bar_items", {})
    if isinstance(src_sb, dict):
        for env in ENV_OPTIONS:
            if isinstance(src_sb.get(env), list):
                merged["s_bar_items"][env] = [
                    {"cmd": str(it.get("cmd", "")), "label": str(it.get("label", ""))}
                    for it in src_sb[env]
                    if isinstance(it, dict) and it.get("cmd")
                ]

    if isinstance(prof.get("keyboard_shortcuts"), list):
        merged["keyboard_shortcuts"] = [
            {
                "key": str(b.get("key", "")).strip(),
                "cmd": str(b.get("cmd", "")).strip(),
                "label": str(b.get("label", "")).strip(),
                "context": str(b.get("context", "All") or "All"),
            }
            for b in prof["keyboard_shortcuts"]
            if isinstance(b, dict) and b.get("key") and b.get("cmd")
        ]
    return merged


def _tk_event_to_combo(event: tk.Event) -> str:
    """Converts a Tkinter KeyPress event into canonical shortcut string (matching gesture_helper_proc.vk_to_combo).
    On Windows, reads real hardware Ctrl/Shift/Alt via GetAsyncKeyState because Tkinter's 0x0008 state bit is NumLock!
    """
    ks = str(getattr(event, "keysym", "") or "")
    if ks in (
        "Shift_L", "Shift_R", "Control_L", "Control_R", "Alt_L", "Alt_R",
        "Super_L", "Super_R", "Win_L", "Win_R", "Caps_Lock", "Num_Lock", "Scroll_Lock",
    ):
        return ""

    if os.name == "nt":
        u32 = ctypes.windll.user32
        ctrl = bool((u32.GetAsyncKeyState(0x11) | u32.GetAsyncKeyState(0xA2) | u32.GetAsyncKeyState(0xA3)) & 0x8000)
        shift = bool((u32.GetAsyncKeyState(0x10) | u32.GetAsyncKeyState(0xA0) | u32.GetAsyncKeyState(0xA1)) & 0x8000)
        alt = bool((u32.GetAsyncKeyState(0x12) | u32.GetAsyncKeyState(0xA4) | u32.GetAsyncKeyState(0xA5)) & 0x8000)
    else:
        state = int(getattr(event, "state", 0) or 0)
        ctrl = bool(state & 0x0004)
        shift = bool(state & 0x0001)
        alt = bool(state & 0x20000)

    special = {
        "space": "Space", "Tab": "Tab", "Escape": "Escape", "Return": "Enter", "BackSpace": "Backspace",
        "Insert": "Insert", "Delete": "Delete", "Home": "Home", "End": "End",
        "Prior": "PageUp", "Next": "PageDown", "Left": "Left", "Up": "Up", "Right": "Right", "Down": "Down",
        "minus": "-", "equal": "=", "bracketleft": "[", "bracketright": "]",
        "semicolon": ";", "apostrophe": "'", "comma": ",", "period": ".",
        "slash": "/", "grave": "`", "backslash": "\\",
    }
    key_name = ""
    if len(ks) == 1 and ks.isalpha():
        key_name = ks.upper()
    elif len(ks) == 1 and ks.isdigit():
        key_name = ks
    elif ks.startswith("F") and ks[1:].isdigit() and 1 <= int(ks[1:]) <= 12:
        key_name = ks.upper()
    elif ks in special:
        key_name = special[ks]
    else:
        kc = int(getattr(event, "keycode", 0) or 0)
        if 0x41 <= kc <= 0x5A:
            key_name = chr(kc)
        elif 0x30 <= kc <= 0x39:
            key_name = chr(kc)

    if not key_name:
        return ""

    parts: List[str] = []
    if ctrl:
        parts.append("Ctrl")
    if shift:
        parts.append("Shift")
    if alt:
        parts.append("Alt")
    parts.append(key_name)
    return "+".join(parts)


def _start_parent_watchdog(parent_pid: int, root: tk.Tk) -> None:
    if parent_pid <= 0 or os.name != "nt":
        return
    k32 = ctypes.WinDLL("kernel32", use_last_error=True)
    k32.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
    k32.OpenProcess.restype = wintypes.HANDLE
    k32.WaitForSingleObject.argtypes = [wintypes.HANDLE, wintypes.DWORD]
    k32.WaitForSingleObject.restype = wintypes.DWORD
    k32.CloseHandle.argtypes = [wintypes.HANDLE]

    def _watch() -> None:
        h = k32.OpenProcess(0x00100000, False, parent_pid)
        if not h:
            return
        try:
            if k32.WaitForSingleObject(h, 0xFFFFFFFF) == 0:
                try:
                    root.after(0, root.destroy)
                except Exception:
                    pass
        finally:
            k32.CloseHandle(h)

    threading.Thread(target=_watch, daemon=True).start()


class FusionGestureEditorApp:
    WHEEL_CANVAS_SIZE = 416
    WHEEL_PREVIEW_RADIUS = 148.0

    def __init__(
        self,
        root: tk.Tk,
        profile_path: str,
        catalog_path: str,
        notify_port: int,
        initial_ctx: str = "Design",
    ) -> None:
        self.root = root
        self.profile_path = profile_path
        self.catalog_path = catalog_path
        self.notify_port = notify_port

        self.renderer = GdipWheelRenderer()
        self._wheel_photo: Optional[tk.PhotoImage] = None
        self._selected_sector: int = 0
        self._filtered_gesture_cmds: List[Dict[str, str]] = []
        self._filtered_sbar_cmds: List[Dict[str, str]] = []
        self._filtered_kbd_cmds: List[Dict[str, str]] = []

        # No need to pause Fusion hooks: helper checks fg_pid == Fusion360 parent_pid,
        # so typing inside this customizer subprocess never fires Fusion shortcuts.
        self._send_notify({"editor_paused": False})

        raw_prof = {}
        try:
            if os.path.exists(profile_path):
                with open(profile_path, "r", encoding="utf-8") as f:
                    raw_prof = json.load(f)
        except Exception:
            pass
        self.profile = _ensure_profile_complete(raw_prof)

        self.all_commands: List[Dict[str, str]] = []
        try:
            if catalog_path and os.path.exists(catalog_path):
                with open(catalog_path, "r", encoding="utf-8") as f:
                    data = json.load(f)
                if isinstance(data, list):
                    self.all_commands = data
        except Exception:
            pass
        if not self.all_commands:
            from sw_gestures_fusion import build_fusion_command_catalog
            self.all_commands = build_fusion_command_catalog(None)

        self._configure_window()
        self._build_ui(initial_ctx if initial_ctx in ENV_OPTIONS else "Design")
        self._populate_gesture_cmds()
        self._populate_sbar_catalog()
        self._refresh_wheel_and_slot_info()
        self._refresh_sbar_list()
        self._refresh_kbd_tree()

    def _send_notify(self, payload: dict) -> None:
        if self.notify_port <= 0:
            return
        try:
            sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
            sock.sendto(json.dumps(payload).encode("utf-8"), ("127.0.0.1", self.notify_port))
            sock.close()
        except Exception:
            pass

    def _configure_window(self) -> None:
        self.root.title("SolidWorks-Style Mouse Gestures, S-Key Bar & Keyboard Shortcuts — Autodesk Fusion")
        self.root.geometry("1160x730")
        self.root.minsize(980, 630)
        self.root.configure(bg="#F8FAFC")

        self.root.update_idletasks()
        sw = self.root.winfo_screenwidth()
        sh = self.root.winfo_screenheight()
        x = max(20, (sw - 1160) // 2)
        y = max(20, (sh - 730) // 2)
        self.root.geometry(f"1160x730+{x}+{y}")

        style = ttk.Style(self.root)
        try:
            style.theme_use("vista")
        except Exception:
            try:
                style.theme_use("clam")
            except Exception:
                pass

        style.configure(".", font=("Barlow", 10))
        style.configure("TLabel", font=("Barlow", 10), background="#F8FAFC", foreground="#1E293B")
        style.configure("Bar.TLabel", font=("Barlow", 9), background="#F1F5F9", foreground="#334155")
        style.configure("Bar.TCheckbutton", font=("Barlow", 10, "bold"), background="#F1F5F9", foreground="#0F172A")
        style.configure("TButton", font=("Barlow", 9), padding=(10, 5))
        style.configure("TCombobox", font=("Barlow", 9))
        style.configure("TSpinbox", font=("Barlow", 9))
        style.configure("TNotebook", background="#F8FAFC")
        style.configure("TNotebook.Tab", font=("Barlow", 10, "bold"), padding=(14, 6))
        style.configure("Treeview", font=("Barlow", 10), rowheight=26)
        style.configure("Treeview.Heading", font=("Barlow", 9, "bold"))

        self.root.protocol("WM_DELETE_WINDOW", self._on_close)

    def _build_ui(self, initial_ctx: str) -> None:
        # 1. Navy Header Banner
        header = tk.Frame(self.root, bg="#1B365D", height=60, padx=18, pady=8)
        header.pack(side=tk.TOP, fill=tk.X)
        header.pack_propagate(False)
        tk.Label(
            header,
            text="SolidWorks-Style Mouse Gestures (4 / 8 / 12 Dir), S-Key Quick Bar & Custom Keyboard Shortcuts",
            bg="#1B365D",
            fg="#FFFFFF",
            font=("Barlow", 12, "bold"),
            anchor="w",
        ).pack(fill=tk.X)
        tk.Label(
            header,
            text="Right-Click + Drag for radial commands, press 'S' for the floating cursor Quick Bar, or bind ANY keyboard key to ANY Fusion or Suite feature.",
            bg="#1B365D",
            fg="#CBD5E1",
            font=("Barlow", 9),
            anchor="w",
        ).pack(fill=tk.X)

        # 2. Pinned Bottom Footer
        footer = tk.Frame(self.root, bg="#F1F5F9", height=54, padx=16, pady=9, highlightbackground="#CBD5E1", highlightthickness=1)
        footer.pack(side=tk.BOTTOM, fill=tk.X)
        footer.pack_propagate(False)

        tk.Button(
            footer, text="Reset SW Defaults", command=self._on_reset_defaults,
            bg="#FFFFFF", fg="#334155", relief="solid", bd=1,
            font=("Barlow", 9, "bold"), padx=12, pady=4, cursor="hand2"
        ).pack(side=tk.LEFT, padx=(0, 8))

        tk.Button(
            footer, text="Import Profile (.json)", command=self._on_import_json,
            bg="#FFFFFF", fg="#334155", relief="solid", bd=1,
            font=("Barlow", 9), padx=10, pady=4, cursor="hand2"
        ).pack(side=tk.LEFT, padx=(0, 8))

        tk.Button(
            footer, text="Export Profile (.json)", command=self._on_export_json,
            bg="#FFFFFF", fg="#334155", relief="solid", bd=1,
            font=("Barlow", 9), padx=10, pady=4, cursor="hand2"
        ).pack(side=tk.LEFT)

        tk.Button(
            footer, text="Save & Apply Live", command=self._on_save_and_apply,
            bg="#15803D", fg="#FFFFFF", activebackground="#166534", activeforeground="#FFFFFF",
            relief="flat", font=("Barlow", 10, "bold"), padx=18, pady=5, cursor="hand2"
        ).pack(side=tk.RIGHT, padx=(8, 0))

        tk.Button(
            footer, text="Cancel", command=self._on_close,
            bg="#FFFFFF", fg="#334155", relief="solid", bd=1,
            font=("Barlow", 10), padx=14, pady=5, cursor="hand2"
        ).pack(side=tk.RIGHT)

        # 3. 3-Tab Notebook (matching Inventor ShortcutsManagerDialog.cs)
        self.notebook = ttk.Notebook(self.root)
        self.notebook.pack(side=tk.TOP, fill=tk.BOTH, expand=True, padx=10, pady=(8, 6))

        self._build_tab_gestures(initial_ctx)
        self._build_tab_sbar(initial_ctx)
        self._build_tab_keyboard()

    # =====================================================================
    #  TAB 1: MOUSE GESTURES (4 / 8 / 12 DIR)
    # =====================================================================
    def _build_tab_gestures(self, initial_ctx: str) -> None:
        tab = tk.Frame(self.notebook, bg="#F8FAFC")
        self.notebook.add(tab, text="1. Mouse Gestures (4 / 8 / 12 Dir)")

        top_bar = tk.Frame(tab, bg="#F1F5F9", height=46, padx=12, pady=7, highlightbackground="#E2E8F0", highlightthickness=1)
        top_bar.pack(side=tk.TOP, fill=tk.X)

        self.var_enabled = tk.BooleanVar(value=bool(self.profile.get("enabled", True)))
        ttk.Checkbutton(top_bar, text="Enable Mouse Gestures", variable=self.var_enabled, style="Bar.TCheckbutton").pack(side=tk.LEFT, padx=(0, 12))

        ttk.Label(top_bar, text="Wheel:", style="Bar.TLabel").pack(side=tk.LEFT, padx=(0, 4))
        self.var_dirs = tk.StringVar()
        cur_dirs = int(self.profile.get("direction_count", 12))
        self.cmb_dirs = ttk.Combobox(top_bar, textvariable=self.var_dirs, state="readonly", width=16, values=[lbl for _, lbl in DIR_OPTIONS])
        self.cmb_dirs.current(0 if cur_dirs == 4 else (1 if cur_dirs == 8 else 2))
        self.cmb_dirs.pack(side=tk.LEFT, padx=(0, 10))
        self.cmb_dirs.bind("<<ComboboxSelected>>", self._on_direction_changed)

        ttk.Label(top_bar, text="Trigger:", style="Bar.TLabel").pack(side=tk.LEFT, padx=(0, 4))
        self.var_trigger = tk.StringVar()
        cur_trig = str(self.profile.get("trigger", "RightClickDrag"))
        trig_idx = next((i for i, (code, _) in enumerate(TRIGGER_OPTIONS) if code == cur_trig), 0)
        self.cmb_trigger = ttk.Combobox(top_bar, textvariable=self.var_trigger, state="readonly", width=21, values=[lbl for _, lbl in TRIGGER_OPTIONS])
        self.cmb_trigger.current(trig_idx)
        self.cmb_trigger.pack(side=tk.LEFT, padx=(0, 10))

        ttk.Label(top_bar, text="Deadzone:", style="Bar.TLabel").pack(side=tk.LEFT, padx=(0, 4))
        self.var_thresh = tk.IntVar(value=max(10, min(60, int(self.profile.get("drag_threshold_px", 18)))))
        ttk.Spinbox(top_bar, from_=10, to=60, increment=2, textvariable=self.var_thresh, width=4).pack(side=tk.LEFT, padx=(0, 10))

        ttk.Label(top_bar, text="Wheel Size:", style="Bar.TLabel").pack(side=tk.LEFT, padx=(0, 4))
        self.var_radius = tk.IntVar(value=max(82, min(165, int(self.profile.get("wheel_radius_px", 104)))))
        ttk.Spinbox(top_bar, from_=82, to=165, increment=4, textvariable=self.var_radius, width=4).pack(side=tk.LEFT, padx=(0, 10))

        ttk.Label(top_bar, text="Env:", style="Bar.TLabel").pack(side=tk.LEFT, padx=(0, 4))
        self.var_env = tk.StringVar(value=initial_ctx)
        self.cmb_env = ttk.Combobox(top_bar, textvariable=self.var_env, state="readonly", width=11, values=ENV_OPTIONS)
        self.cmb_env.set(initial_ctx)
        self.cmb_env.pack(side=tk.LEFT)
        self.cmb_env.bind("<<ComboboxSelected>>", lambda _e: self._refresh_wheel_and_slot_info())

        body = tk.Frame(tab, bg="#F8FAFC")
        body.pack(side=tk.TOP, fill=tk.BOTH, expand=True, padx=12, pady=10)

        left_frame = tk.Frame(body, bg="#F8FAFC", width=448)
        left_frame.pack(side=tk.LEFT, fill=tk.Y, padx=(0, 12))
        left_frame.pack_propagate(False)

        self.wheel_canvas = tk.Canvas(
            left_frame,
            width=self.WHEEL_CANVAS_SIZE,
            height=self.WHEEL_CANVAS_SIZE,
            bg="#F8FAFC",
            highlightthickness=0,
            cursor="hand2",
        )
        self.wheel_canvas.pack(anchor="center", pady=(8, 4))
        self.wheel_canvas.bind("<Button-1>", self._on_wheel_click)

        tk.Label(left_frame, text="Click any wedge on the wheel to select its slot", bg="#F8FAFC", fg="#475569", font=("Barlow", 9, "bold")).pack(pady=(2, 1))
        tk.Label(left_frame, text="Matches Inventor's frosted GDI+ wheel pixel-for-pixel.", bg="#F8FAFC", fg="#64748B", font=("Barlow", 8)).pack()

        tk.Frame(body, bg="#E2E8F0", width=1).pack(side=tk.LEFT, fill=tk.Y, padx=(0, 12))

        right_frame = tk.Frame(body, bg="#F8FAFC")
        right_frame.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)

        self.lbl_slot_title = tk.Label(right_frame, text="", bg="#F8FAFC", fg="#1B365D", font=("Barlow", 11, "bold"), anchor="w")
        self.lbl_slot_title.pack(fill=tk.X, pady=(0, 2))
        self.lbl_slot_cmd = tk.Label(right_frame, text="", bg="#F8FAFC", fg="#475569", font=("Barlow", 9), anchor="w")
        self.lbl_slot_cmd.pack(fill=tk.X, pady=(0, 8))

        lbl_row = tk.Frame(right_frame, bg="#F8FAFC")
        lbl_row.pack(fill=tk.X, pady=(0, 8))
        tk.Label(lbl_row, text="Wheel Label:", bg="#F8FAFC", fg="#334155", font=("Barlow", 9, "bold")).pack(side=tk.LEFT, padx=(0, 6))
        self.var_slot_label = tk.StringVar()
        ent_lbl = tk.Entry(lbl_row, textvariable=self.var_slot_label, font=("Barlow", 10), width=22, relief="solid", bd=1)
        ent_lbl.pack(side=tk.LEFT, padx=(0, 8), ipady=3)
        ent_lbl.bind("<Return>", lambda _e: self._on_update_label())

        tk.Button(lbl_row, text="Update Label", command=self._on_update_label, bg="#FFFFFF", fg="#0F172A", relief="solid", bd=1, font=("Barlow", 9), padx=10, pady=2, cursor="hand2").pack(side=tk.LEFT, padx=(0, 6))
        tk.Button(lbl_row, text="Clear Slot", command=self._on_clear_slot, bg="#FEF2F2", fg="#B91C1C", relief="solid", bd=1, font=("Barlow", 9), padx=10, pady=2, cursor="hand2").pack(side=tk.LEFT)

        filter_row = tk.Frame(right_frame, bg="#F8FAFC")
        filter_row.pack(fill=tk.X, pady=(0, 6))
        tk.Label(filter_row, text="Filter:", bg="#F8FAFC", fg="#334155", font=("Barlow", 9, "bold")).pack(side=tk.LEFT, padx=(0, 6))
        self.var_g_cat = tk.StringVar(value="All Commands")
        cmb_cat = ttk.Combobox(filter_row, textvariable=self.var_g_cat, state="readonly", width=20, values=CATEGORIES)
        cmb_cat.pack(side=tk.LEFT, padx=(0, 10))
        cmb_cat.bind("<<ComboboxSelected>>", lambda _e: self._populate_gesture_cmds())

        tk.Label(filter_row, text="Search:", bg="#F8FAFC", fg="#334155", font=("Barlow", 9, "bold")).pack(side=tk.LEFT, padx=(0, 6))
        self.var_g_search = tk.StringVar()
        tk.Entry(filter_row, textvariable=self.var_g_search, font=("Barlow", 10), relief="solid", bd=1).pack(side=tk.LEFT, fill=tk.X, expand=True, ipady=3)
        self.var_g_search.trace_add("write", lambda *_: self._populate_gesture_cmds())

        list_wrap = tk.Frame(right_frame, bg="#FFFFFF", highlightbackground="#CBD5E1", highlightthickness=1)
        list_wrap.pack(fill=tk.BOTH, expand=True, pady=(0, 8))
        sb = ttk.Scrollbar(list_wrap, orient=tk.VERTICAL)
        self.lst_g_cmds = tk.Listbox(list_wrap, yscrollcommand=sb.set, font=("Barlow", 10), bg="#FFFFFF", fg="#0F172A", selectbackground="#0284C7", selectforeground="#FFFFFF", activestyle="none", bd=0, highlightthickness=0)
        sb.config(command=self.lst_g_cmds.yview)
        sb.pack(side=tk.RIGHT, fill=tk.Y)
        self.lst_g_cmds.pack(side=tk.LEFT, fill=tk.BOTH, expand=True, padx=4, pady=4)
        self.lst_g_cmds.bind("<Double-Button-1>", lambda _e: self._on_assign_gesture_cmd())

        tk.Button(
            right_frame, text="Assign Highlighted Command to Selected Wheel Sector",
            command=self._on_assign_gesture_cmd, bg="#0284C7", fg="#FFFFFF",
            activebackground="#0369A1", activeforeground="#FFFFFF", relief="flat",
            font=("Barlow", 10, "bold"), pady=7, cursor="hand2"
        ).pack(fill=tk.X)

    # =====================================================================
    #  TAB 2: SOLIDWORKS 'S'-KEY QUICK BAR
    # =====================================================================
    def _build_tab_sbar(self, initial_ctx: str) -> None:
        tab = tk.Frame(self.notebook, bg="#F8FAFC")
        self.notebook.add(tab, text="2. SolidWorks 'S'-Key Quick Bar")

        top_bar = tk.Frame(tab, bg="#F1F5F9", height=46, padx=12, pady=7, highlightbackground="#E2E8F0", highlightthickness=1)
        top_bar.pack(side=tk.TOP, fill=tk.X)

        self.var_sbar_enabled = tk.BooleanVar(value=bool(self.profile.get("enable_s_key_bar", True)))
        ttk.Checkbutton(top_bar, text="Enable Floating S-Key Quick Bar", variable=self.var_sbar_enabled, style="Bar.TCheckbutton").pack(side=tk.LEFT, padx=(0, 14))

        ttk.Label(top_bar, text="Activation Hotkey (click & press key):", style="Bar.TLabel").pack(side=tk.LEFT, padx=(0, 6))
        self.var_sbar_key = tk.StringVar(value=str(self.profile.get("s_bar_key", "S")))
        self.ent_sbar_key = tk.Entry(top_bar, textvariable=self.var_sbar_key, font=("Barlow", 10, "bold"), width=14, relief="solid", bd=1, justify="center", bg="#FFFFFF", fg="#0369A1")
        self.ent_sbar_key.pack(side=tk.LEFT, padx=(0, 16), ipady=2)
        self.ent_sbar_key.bind("<KeyPress>", self._on_capture_sbar_key)

        ttk.Label(top_bar, text="Environment:", style="Bar.TLabel").pack(side=tk.LEFT, padx=(0, 6))
        self.var_sbar_env = tk.StringVar(value=initial_ctx)
        cmb_sb_env = ttk.Combobox(top_bar, textvariable=self.var_sbar_env, state="readonly", width=13, values=ENV_OPTIONS)
        cmb_sb_env.set(initial_ctx)
        cmb_sb_env.pack(side=tk.LEFT)
        cmb_sb_env.bind("<<ComboboxSelected>>", lambda _e: self._refresh_sbar_list())

        body = tk.Frame(tab, bg="#F8FAFC")
        body.pack(side=tk.TOP, fill=tk.BOTH, expand=True, padx=12, pady=10)

        left = tk.Frame(body, bg="#F8FAFC", width=440)
        left.pack(side=tk.LEFT, fill=tk.BOTH, expand=False, padx=(0, 12))
        left.pack_propagate(False)

        tk.Label(left, text="Buttons Shown on Floating S-Key Quick Bar:", bg="#F8FAFC", fg="#1B365D", font=("Barlow", 10, "bold"), anchor="w").pack(fill=tk.X, pady=(0, 6))
        lwrap = tk.Frame(left, bg="#FFFFFF", highlightbackground="#CBD5E1", highlightthickness=1)
        lwrap.pack(fill=tk.BOTH, expand=True, pady=(0, 8))
        sb_l = ttk.Scrollbar(lwrap, orient=tk.VERTICAL)
        self.lst_sbar_items = tk.Listbox(lwrap, yscrollcommand=sb_l.set, font=("Barlow", 10), bg="#FFFFFF", fg="#0F172A", selectbackground="#0284C7", selectforeground="#FFFFFF", activestyle="none", bd=0, highlightthickness=0)
        sb_l.config(command=self.lst_sbar_items.yview)
        sb_l.pack(side=tk.RIGHT, fill=tk.Y)
        self.lst_sbar_items.pack(side=tk.LEFT, fill=tk.BOTH, expand=True, padx=4, pady=4)

        lbtns = tk.Frame(left, bg="#F8FAFC")
        lbtns.pack(fill=tk.X)
        tk.Button(lbtns, text="Move Up", command=lambda: self._move_sbar_item(-1), bg="#FFFFFF", fg="#0F172A", relief="solid", bd=1, font=("Barlow", 9), padx=10, pady=4, cursor="hand2").pack(side=tk.LEFT, padx=(0, 6))
        tk.Button(lbtns, text="Move Down", command=lambda: self._move_sbar_item(+1), bg="#FFFFFF", fg="#0F172A", relief="solid", bd=1, font=("Barlow", 9), padx=10, pady=4, cursor="hand2").pack(side=tk.LEFT, padx=(0, 6))
        tk.Button(lbtns, text="Remove Selected", command=self._remove_sbar_item, bg="#FEF2F2", fg="#B91C1C", relief="solid", bd=1, font=("Barlow", 9), padx=10, pady=4, cursor="hand2").pack(side=tk.RIGHT)

        tk.Frame(body, bg="#E2E8F0", width=1).pack(side=tk.LEFT, fill=tk.Y, padx=(0, 12))

        right = tk.Frame(body, bg="#F8FAFC")
        right.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)

        frow = tk.Frame(right, bg="#F8FAFC")
        frow.pack(fill=tk.X, pady=(0, 6))
        tk.Label(frow, text="Filter:", bg="#F8FAFC", fg="#334155", font=("Barlow", 9, "bold")).pack(side=tk.LEFT, padx=(0, 6))
        self.var_sb_cat = tk.StringVar(value="All Commands")
        cmb_sbc = ttk.Combobox(frow, textvariable=self.var_sb_cat, state="readonly", width=20, values=CATEGORIES)
        cmb_sbc.pack(side=tk.LEFT, padx=(0, 10))
        cmb_sbc.bind("<<ComboboxSelected>>", lambda _e: self._populate_sbar_catalog())

        tk.Label(frow, text="Search:", bg="#F8FAFC", fg="#334155", font=("Barlow", 9, "bold")).pack(side=tk.LEFT, padx=(0, 6))
        self.var_sb_search = tk.StringVar()
        tk.Entry(frow, textvariable=self.var_sb_search, font=("Barlow", 10), relief="solid", bd=1).pack(side=tk.LEFT, fill=tk.X, expand=True, ipady=3)
        self.var_sb_search.trace_add("write", lambda *_: self._populate_sbar_catalog())

        rwrap = tk.Frame(right, bg="#FFFFFF", highlightbackground="#CBD5E1", highlightthickness=1)
        rwrap.pack(fill=tk.BOTH, expand=True, pady=(0, 8))
        sb_r = ttk.Scrollbar(rwrap, orient=tk.VERTICAL)
        self.lst_sb_catalog = tk.Listbox(rwrap, yscrollcommand=sb_r.set, font=("Barlow", 10), bg="#FFFFFF", fg="#0F172A", selectbackground="#0284C7", selectforeground="#FFFFFF", activestyle="none", bd=0, highlightthickness=0)
        sb_r.config(command=self.lst_sb_catalog.yview)
        sb_r.pack(side=tk.RIGHT, fill=tk.Y)
        self.lst_sb_catalog.pack(side=tk.LEFT, fill=tk.BOTH, expand=True, padx=4, pady=4)
        self.lst_sb_catalog.bind("<Double-Button-1>", lambda _e: self._add_sbar_item())

        tk.Button(
            right, text="Add Selected Command to Floating S-Key Bar",
            command=self._add_sbar_item, bg="#0284C7", fg="#FFFFFF",
            activebackground="#0369A1", activeforeground="#FFFFFF", relief="flat",
            font=("Barlow", 10, "bold"), pady=7, cursor="hand2"
        ).pack(fill=tk.X)

    # =====================================================================
    #  TAB 3: CUSTOM KEYBOARD SHORTCUTS (VS CODE / SW UNIFIED TABLE)
    # =====================================================================
    def _build_tab_keyboard(self) -> None:
        tab = tk.Frame(self.notebook, bg="#F8FAFC")
        self.notebook.add(tab, text="3. Custom Keyboard Shortcuts")

        top_bar = tk.Frame(tab, bg="#F1F5F9", height=48, padx=12, pady=8, highlightbackground="#E2E8F0", highlightthickness=1)
        top_bar.pack(side=tk.TOP, fill=tk.X)

        self.var_kbd_enabled = tk.BooleanVar(value=bool(self.profile.get("enable_keyboard_shortcuts", True)))
        ttk.Checkbutton(top_bar, text="Enable Keyboard Shortcuts", variable=self.var_kbd_enabled, style="Bar.TCheckbutton").pack(side=tk.LEFT, padx=(0, 14))

        ttk.Label(top_bar, text="Search:", style="Bar.TLabel").pack(side=tk.LEFT, padx=(0, 5))
        self.var_k_search = tk.StringVar()
        tk.Entry(top_bar, textvariable=self.var_k_search, font=("Barlow", 10), width=30, relief="solid", bd=1).pack(side=tk.LEFT, padx=(0, 12), ipady=2)
        self.var_k_search.trace_add("write", lambda *_: self._refresh_kbd_tree())

        ttk.Label(top_bar, text="Category:", style="Bar.TLabel").pack(side=tk.LEFT, padx=(0, 5))
        self.var_k_cat = tk.StringVar(value="All Commands")
        cmb_kc = ttk.Combobox(top_bar, textvariable=self.var_k_cat, state="readonly", width=20, values=CATEGORIES)
        cmb_kc.pack(side=tk.LEFT, padx=(0, 12))
        cmb_kc.bind("<<ComboboxSelected>>", lambda _e: self._refresh_kbd_tree())

        self.var_k_assigned_only = tk.BooleanVar(value=False)
        self.chk_k_assigned = ttk.Checkbutton(
            top_bar,
            text="Assigned Only (0)",
            variable=self.var_k_assigned_only,
            style="Bar.TCheckbutton",
            command=self._refresh_kbd_tree,
        )
        self.chk_k_assigned.pack(side=tk.LEFT, padx=(4, 0))

        body = tk.Frame(tab, bg="#F8FAFC")
        body.pack(side=tk.TOP, fill=tk.BOTH, expand=True, padx=12, pady=(8, 8))

        tk.Label(
            body,
            text="Tip: Search any feature -> Double-click its row (or press Enter) -> Press your desired key/combo -> Done! Press Delete/Backspace to clear.",
            bg="#F8FAFC",
            fg="#475569",
            font=("Barlow", 9, "italic"),
            anchor="w",
        ).pack(fill=tk.X, pady=(0, 6))

        twrap = tk.Frame(body, bg="#FFFFFF", highlightbackground="#CBD5E1", highlightthickness=1)
        twrap.pack(fill=tk.BOTH, expand=True, pady=(0, 8))
        sb_t = ttk.Scrollbar(twrap, orient=tk.VERTICAL)
        self.tree_kbd = ttk.Treeview(
            twrap,
            columns=("name", "cat", "key", "scope", "cmd"),
            show="headings",
            selectmode="browse",
            yscrollcommand=sb_t.set,
        )
        self.tree_kbd.heading("name", text="Command / Feature")
        self.tree_kbd.heading("cat", text="Category")
        self.tree_kbd.heading("key", text="Assigned Shortcut Key")
        self.tree_kbd.heading("scope", text="Scope")
        self.tree_kbd.heading("cmd", text="Fusion Command ID")
        self.tree_kbd.column("name", width=310, anchor="w")
        self.tree_kbd.column("cat", width=165, anchor="w")
        self.tree_kbd.column("key", width=155, anchor="center")
        self.tree_kbd.column("scope", width=95, anchor="center")
        self.tree_kbd.column("cmd", width=210, anchor="w")
        self.tree_kbd.tag_configure("assigned", background="#EFF6FF", foreground="#0369A1", font=("Barlow", 10, "bold"))
        self.tree_kbd.tag_configure("unassigned", background="#FFFFFF", foreground="#1E293B", font=("Barlow", 10))
        sb_t.config(command=self.tree_kbd.yview)
        sb_t.pack(side=tk.RIGHT, fill=tk.Y)
        self.tree_kbd.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)

        self.tree_kbd.bind("<Double-Button-1>", lambda _e: self._prompt_bind_selected_kbd_row())
        self.tree_kbd.bind("<Return>", lambda _e: self._prompt_bind_selected_kbd_row())
        self.tree_kbd.bind("<Delete>", lambda _e: self._clear_selected_kbd_row())
        self.tree_kbd.bind("<BackSpace>", lambda _e: self._clear_selected_kbd_row())

        bottom_row = tk.Frame(body, bg="#F8FAFC")
        bottom_row.pack(fill=tk.X)

        tk.Button(
            bottom_row, text="Set / Change Key... (Double-Click Row)",
            command=self._prompt_bind_selected_kbd_row, bg="#0284C7", fg="#FFFFFF",
            activebackground="#0369A1", activeforeground="#FFFFFF", relief="flat",
            font=("Barlow", 10, "bold"), padx=16, pady=6, cursor="hand2"
        ).pack(side=tk.LEFT, padx=(0, 8))

        tk.Button(
            bottom_row, text="Clear Key",
            command=self._clear_selected_kbd_row, bg="#FEF2F2", fg="#B91C1C",
            relief="solid", bd=1, font=("Barlow", 9, "bold"), padx=14, pady=5, cursor="hand2"
        ).pack(side=tk.LEFT)

        self.lbl_kbd_status = tk.Label(bottom_row, text="", bg="#F8FAFC", fg="#475569", font=("Barlow", 9), anchor="e")
        self.lbl_kbd_status.pack(side=tk.RIGHT)

    # =====================================================================
    #  TAB 1 LOGIC (MOUSE GESTURES)
    # =====================================================================
    def _filter_catalog(self, cat: str, query: str) -> List[Dict[str, str]]:
        q = query.strip().lower()
        out: List[Dict[str, str]] = []
        for entry in self.all_commands:
            ecat = entry.get("category", "")
            if cat != "All Commands" and ecat != cat:
                continue
            if q:
                hay = f"{entry.get('name', '')} {entry.get('cmd', '')} {ecat} {entry.get('label', '')}".lower()
                if q not in hay:
                    continue
            out.append(entry)
        return out

    def _populate_gesture_cmds(self) -> None:
        self._filtered_gesture_cmds = self._filter_catalog(self.var_g_cat.get(), self.var_g_search.get())
        self.lst_g_cmds.delete(0, tk.END)
        for e in self._filtered_gesture_cmds:
            self.lst_g_cmds.insert(tk.END, f"[{e.get('category', 'Fusion')}]  {e.get('name', '')}   —   {e.get('cmd', '')}")

    def _current_direction_count(self) -> int:
        idx = self.cmb_dirs.current()
        return DIR_OPTIONS[idx][0] if 0 <= idx < len(DIR_OPTIONS) else 12

    def _current_trigger_code(self) -> str:
        idx = self.cmb_trigger.current()
        return TRIGGER_OPTIONS[idx][0] if 0 <= idx < len(TRIGGER_OPTIONS) else "RightClickDrag"

    def _current_env(self) -> str:
        env = self.var_env.get()
        return env if env in ENV_OPTIONS else "Design"

    def _selected_slot_index(self) -> int:
        slots = active_slot_indices(self._current_direction_count())
        sec = max(0, min(len(slots) - 1, self._selected_sector))
        return slots[sec]

    def _get_selected_slot_dict(self) -> dict:
        return self.profile["gestures"][self._current_env()][self._selected_slot_index()]

    def _on_direction_changed(self, _evt=None) -> None:
        self.profile["direction_count"] = self._current_direction_count()
        self._selected_sector = 0
        self._refresh_wheel_and_slot_info()

    def _on_wheel_click(self, event: tk.Event) -> None:
        cx = cy = self.WHEEL_CANVAS_SIZE / 2.0
        dx, dy = event.x - cx, event.y - cy
        dist = math.hypot(dx, dy)
        inner_r = max(38.0, min(68.0, self.WHEEL_PREVIEW_RADIUS * 0.43))
        if dist < inner_r or dist > self.WHEEL_PREVIEW_RADIUS + 28.0:
            return
        sec = compute_sector(dx, dy, self._current_direction_count(), cancel_r=inner_r)
        if sec >= 0:
            self._selected_sector = sec
            self._refresh_wheel_and_slot_info()

    def _refresh_wheel_and_slot_info(self) -> None:
        self.profile["direction_count"] = self._current_direction_count()
        env = self._current_env()
        slot_idx = self._selected_slot_index()
        slot = self._get_selected_slot_dict()

        clock_lbl = CLOCK_NAMES.get(slot_idx, f"Slot {slot_idx}")
        cmd_lbl = slot.get("label", "").strip() or "(Empty)"
        cmd_id = slot.get("cmd", "").strip() or "None"
        self.lbl_slot_title.config(text=f"Selected Sector: {clock_lbl}  —  {cmd_lbl}")
        self.lbl_slot_cmd.config(text=f"Environment: {env}   |   Command ID / Alias: {cmd_id}")
        self.var_slot_label.set(slot.get("label", ""))

        ppm = self.renderer.render_to_ppm_bytes(
            self.WHEEL_CANVAS_SIZE, self.WHEEL_PREVIEW_RADIUS, self.profile, env, self._selected_sector, bg_rgb=(248, 250, 252)
        )
        self._wheel_photo = tk.PhotoImage(data=ppm)
        self.wheel_canvas.delete("all")
        self.wheel_canvas.create_image(0, 0, anchor=tk.NW, image=self._wheel_photo)

    def _on_assign_gesture_cmd(self) -> None:
        sel = self.lst_g_cmds.curselection()
        if not sel:
            return
        entry = self._filtered_gesture_cmds[sel[0]]
        slot = self._get_selected_slot_dict()
        slot["cmd"] = entry.get("cmd", "")
        slot["label"] = entry.get("label") or entry.get("name", "")[:14]
        self._refresh_wheel_and_slot_info()

    def _on_update_label(self) -> None:
        slot = self._get_selected_slot_dict()
        slot["label"] = self.var_slot_label.get().strip()[:18]
        self._refresh_wheel_and_slot_info()

    def _on_clear_slot(self) -> None:
        slot = self._get_selected_slot_dict()
        slot["cmd"] = ""
        slot["label"] = ""
        self._refresh_wheel_and_slot_info()

    # =====================================================================
    #  TAB 2 LOGIC (S-KEY QUICK BAR)
    # =====================================================================
    def _on_capture_sbar_key(self, event: tk.Event) -> str:
        combo = _tk_event_to_combo(event)
        if combo and combo != "Escape":
            self.var_sbar_key.set(combo)
        return "break"

    def _populate_sbar_catalog(self) -> None:
        self._filtered_sbar_cmds = self._filter_catalog(self.var_sb_cat.get(), self.var_sb_search.get())
        self.lst_sb_catalog.delete(0, tk.END)
        for e in self._filtered_sbar_cmds:
            self.lst_sb_catalog.insert(tk.END, f"[{e.get('category', 'Fusion')}]  {e.get('name', '')}   —   {e.get('cmd', '')}")

    def _refresh_sbar_list(self) -> None:
        env = self.var_sbar_env.get() if self.var_sbar_env.get() in ENV_OPTIONS else "Design"
        items = self.profile["s_bar_items"].setdefault(env, [])
        self.lst_sbar_items.delete(0, tk.END)
        for idx, it in enumerate(items, start=1):
            self.lst_sbar_items.insert(tk.END, f"{idx:02d}.  {it.get('label', '')}   [{it.get('cmd', '')}]")

    def _add_sbar_item(self) -> None:
        sel = self.lst_sb_catalog.curselection()
        if not sel:
            return
        entry = self._filtered_sbar_cmds[sel[0]]
        env = self.var_sbar_env.get()
        items = self.profile["s_bar_items"].setdefault(env, [])
        items.append({"cmd": entry.get("cmd", ""), "label": entry.get("label") or entry.get("name", "")[:14]})
        self._refresh_sbar_list()

    def _remove_sbar_item(self) -> None:
        sel = self.lst_sbar_items.curselection()
        if not sel:
            return
        env = self.var_sbar_env.get()
        items = self.profile["s_bar_items"].get(env, [])
        if 0 <= sel[0] < len(items):
            items.pop(sel[0])
            self._refresh_sbar_list()

    def _move_sbar_item(self, delta: int) -> None:
        sel = self.lst_sbar_items.curselection()
        if not sel:
            return
        i = sel[0]
        env = self.var_sbar_env.get()
        items = self.profile["s_bar_items"].get(env, [])
        j = i + delta
        if 0 <= i < len(items) and 0 <= j < len(items):
            items[i], items[j] = items[j], items[i]
            self._refresh_sbar_list()
            self.lst_sbar_items.selection_set(j)

    # =====================================================================
    #  TAB 3 LOGIC (UNIFIED VS CODE / SOLIDWORKS SHORTCUT TABLE)
    # =====================================================================
    def _refresh_kbd_tree(self) -> None:
        cat = self.var_k_cat.get()
        q = self.var_k_search.get().strip().lower()
        assigned_only = bool(self.var_k_assigned_only.get())

        bindings = self.profile.get("keyboard_shortcuts", [])
        by_cmd: Dict[str, dict] = {}
        for b in bindings:
            c = str(b.get("cmd", "")).strip()
            if c and c.lower() not in by_cmd:
                by_cmd[c.lower()] = b

        # Deduplicate catalog by command ID (skip SW Gesture Defaults duplicate wrapper unless filtered)
        merged: List[Dict[str, str]] = []
        seen_cmds: set[str] = set()
        for entry in self.all_commands:
            cid = str(entry.get("cmd", "")).strip()
            ecat = str(entry.get("category", ""))
            if not cid:
                continue
            if cat == "All Commands" and ecat == "SW Gesture Defaults":
                continue
            if cat != "All Commands" and ecat != cat:
                continue
            key_l = cid.lower()
            if key_l in seen_cmds:
                continue
            seen_cmds.add(key_l)
            merged.append(entry)

        # Ensure any custom binding not in catalog still appears
        for b in bindings:
            cid = str(b.get("cmd", "")).strip()
            if cid and cid.lower() not in seen_cmds and cat == "All Commands":
                seen_cmds.add(cid.lower())
                merged.append({"cmd": cid, "name": str(b.get("label", cid)), "label": str(b.get("label", cid)), "category": "Custom"})

        filtered: List[Dict[str, str]] = []
        for entry in merged:
            cid_l = entry["cmd"].lower()
            b = by_cmd.get(cid_l)
            if assigned_only and b is None:
                continue
            if q:
                hay = f"{entry.get('name', '')} {entry.get('cmd', '')} {entry.get('category', '')} {b.get('key', '') if b else ''}".lower()
                if q not in hay:
                    continue
            filtered.append(entry)

        # Float assigned shortcuts to top so active keys are immediately visible
        filtered.sort(key=lambda e: (0 if e["cmd"].lower() in by_cmd else 1, e.get("name", "").lower()))
        self._filtered_kbd_cmds = filtered[:350]

        for row_id in self.tree_kbd.get_children():
            self.tree_kbd.delete(row_id)

        for idx, entry in enumerate(self._filtered_kbd_cmds):
            b = by_cmd.get(entry["cmd"].lower())
            key_str = b.get("key", "") if b else "—"
            scope_str = b.get("context", "All") if b else ""
            tag = "assigned" if b else "unassigned"
            self.tree_kbd.insert(
                "", tk.END, iid=str(idx),
                values=(entry.get("name", ""), entry.get("category", ""), key_str, scope_str, entry.get("cmd", "")),
                tags=(tag,),
            )

        self.chk_k_assigned.config(text=f"Assigned Only ({len(bindings)})")
        self.lbl_kbd_status.config(text=f"Showing {len(self._filtered_kbd_cmds)} of {len(merged)} features  •  {len(bindings)} shortcut(s) assigned")

    def _assign_kbd_binding(self, entry: Dict[str, str], key_combo: str, scope: str = "All", confirm_conflict: bool = True) -> bool:
        bindings = self.profile.setdefault("keyboard_shortcuts", [])
        cid = entry.get("cmd", "").strip()
        cname = entry.get("name") or entry.get("label", cid)

        conflict = next(
            (b for b in bindings
             if b.get("key", "").lower() == key_combo.lower()
             and b.get("context", "All") == scope
             and b.get("cmd", "").lower() != cid.lower()),
            None,
        )
        if conflict is not None:
            if confirm_conflict:
                ok = messagebox.askyesno(
                    "Shortcut Conflict",
                    f"'{key_combo}' (Scope: {scope}) is currently assigned to '{conflict.get('label', conflict.get('cmd', ''))}'.\n\nReassign '{key_combo}' to '{cname}'?",
                    parent=self.root,
                )
                if not ok:
                    return False
            bindings.remove(conflict)

        bindings[:] = [b for b in bindings if b.get("cmd", "").lower() != cid.lower()]
        bindings.append({"key": key_combo, "cmd": cid, "label": cname, "context": scope})
        self._refresh_kbd_tree()
        return True

    def _clear_selected_kbd_row(self) -> None:
        sel = self.tree_kbd.selection()
        if not sel:
            return
        idx = int(sel[0])
        if idx < 0 or idx >= len(self._filtered_kbd_cmds):
            return
        cid = self._filtered_kbd_cmds[idx].get("cmd", "").lower()
        bindings = self.profile.get("keyboard_shortcuts", [])
        before = len(bindings)
        bindings[:] = [b for b in bindings if b.get("cmd", "").lower() != cid]
        if len(bindings) != before:
            self._refresh_kbd_tree()

    def _prompt_bind_selected_kbd_row(self) -> None:
        sel = self.tree_kbd.selection()
        if not sel:
            return
        idx = int(sel[0])
        if idx < 0 or idx >= len(self._filtered_kbd_cmds):
            return
        entry = self._filtered_kbd_cmds[idx]
        cid = entry.get("cmd", "")
        cname = entry.get("name") or entry.get("label", cid)
        existing = next((b for b in self.profile.get("keyboard_shortcuts", []) if b.get("cmd", "").lower() == cid.lower()), None)
        cur_key = existing.get("key", "") if existing else ""
        cur_scope = existing.get("context", "All") if existing else "All"

        dlg = tk.Toplevel(self.root)
        dlg.title("Assign Keyboard Shortcut")
        dlg.geometry("460x250")
        dlg.resizable(False, False)
        dlg.configure(bg="#F8FAFC")
        dlg.transient(self.root)
        dlg.grab_set()

        # Center over parent window
        self.root.update_idletasks()
        px = self.root.winfo_rootx() + (self.root.winfo_width() - 460) // 2
        py = self.root.winfo_rooty() + (self.root.winfo_height() - 250) // 2
        dlg.geometry(f"460x250+{max(20, px)}+{max(20, py)}")

        hdr = tk.Frame(dlg, bg="#1B365D", height=54, padx=14, pady=7)
        hdr.pack(side=tk.TOP, fill=tk.X)
        hdr.pack_propagate(False)
        tk.Label(hdr, text=cname, bg="#1B365D", fg="#FFFFFF", font=("Barlow", 12, "bold"), anchor="w").pack(fill=tk.X)
        tk.Label(hdr, text=cid, bg="#1B365D", fg="#CBD5E1", font=("Barlow", 8), anchor="w").pack(fill=tk.X)

        body = tk.Frame(dlg, bg="#F8FAFC", padx=18, pady=12)
        body.pack(fill=tk.BOTH, expand=True)

        prompt_txt = f"Current: {cur_key}  —  press new key now..." if cur_key else "Press desired key or combo now..."
        box = tk.Label(
            body, text=prompt_txt, bg="#FFFFFF", fg="#0284C7",
            font=("Barlow", 12, "bold"), height=2, relief="solid", bd=1
        )
        box.pack(fill=tk.X, pady=(0, 10))

        srow = tk.Frame(body, bg="#F8FAFC")
        srow.pack(fill=tk.X, pady=(0, 6))
        tk.Label(srow, text="Active Scope:", bg="#F8FAFC", fg="#334155", font=("Barlow", 9, "bold")).pack(side=tk.LEFT, padx=(0, 8))
        var_scope = tk.StringVar(value=cur_scope if cur_scope in SCOPE_OPTIONS else "All")
        ttk.Combobox(srow, textvariable=var_scope, state="readonly", width=14, values=SCOPE_OPTIONS).pack(side=tk.LEFT)

        tk.Label(body, text="Examples: Q, F3, Alt+F, Ctrl+Shift+D  •  Backspace/Delete = Clear  •  Esc = Cancel", bg="#F8FAFC", fg="#64748B", font=("Barlow", 8)).pack(anchor="w", pady=(0, 8))

        result = {"action": "cancel", "key": ""}

        def _on_clear() -> None:
            result["action"] = "clear"
            dlg.destroy()

        def _on_key(ev: tk.Event) -> str:
            combo = _tk_event_to_combo(ev)
            if not combo:
                return "break"
            if combo == "Escape":
                result["action"] = "cancel"
                dlg.destroy()
                return "break"
            if combo in ("Backspace", "Delete"):
                result["action"] = "clear"
                dlg.destroy()
                return "break"
            result["action"] = "set"
            result["key"] = combo
            dlg.destroy()
            return "break"

        brow = tk.Frame(body, bg="#F8FAFC")
        brow.pack(fill=tk.X, side=tk.BOTTOM)
        tk.Button(brow, text="Cancel (Esc)", command=dlg.destroy, bg="#FFFFFF", fg="#334155", relief="solid", bd=1, font=("Barlow", 9), padx=10, pady=3, cursor="hand2").pack(side=tk.RIGHT)
        tk.Button(brow, text="Clear Key", command=_on_clear, bg="#FEF2F2", fg="#B91C1C", relief="solid", bd=1, font=("Barlow", 9, "bold"), padx=10, pady=3, cursor="hand2").pack(side=tk.RIGHT, padx=(0, 8))

        dlg.bind("<KeyPress>", _on_key)
        dlg.focus_force()
        self.root.wait_window(dlg)

        if result["action"] == "clear":
            self._clear_selected_kbd_row()
        elif result["action"] == "set" and result["key"]:
            self._assign_kbd_binding(entry, result["key"], scope=var_scope.get(), confirm_conflict=True)

    # =====================================================================
    #  FOOTER ACTIONS (RESET / IMPORT / EXPORT / SAVE & APPLY)
    # =====================================================================
    def _sync_ui_to_profile(self) -> None:
        self.profile["enabled"] = bool(self.var_enabled.get())
        self.profile["direction_count"] = self._current_direction_count()
        self.profile["trigger"] = self._current_trigger_code()
        try:
            self.profile["drag_threshold_px"] = max(10, min(60, int(self.var_thresh.get())))
        except Exception:
            self.profile["drag_threshold_px"] = 18
        try:
            self.profile["wheel_radius_px"] = max(82, min(165, int(self.var_radius.get())))
        except Exception:
            self.profile["wheel_radius_px"] = 104
        self.profile["enable_s_key_bar"] = bool(self.var_sbar_enabled.get())
        self.profile["s_bar_key"] = self.var_sbar_key.get().strip() or "S"
        self.profile["enable_keyboard_shortcuts"] = bool(self.var_kbd_enabled.get())

    def _sync_profile_to_ui(self) -> None:
        self.var_enabled.set(bool(self.profile["enabled"]))
        nd = int(self.profile["direction_count"])
        self.cmb_dirs.current(0 if nd == 4 else (1 if nd == 8 else 2))
        trig_idx = next((i for i, (c, _) in enumerate(TRIGGER_OPTIONS) if c == self.profile["trigger"]), 0)
        self.cmb_trigger.current(trig_idx)
        self.var_thresh.set(int(self.profile["drag_threshold_px"]))
        self.var_radius.set(int(self.profile["wheel_radius_px"]))
        self.var_sbar_enabled.set(bool(self.profile["enable_s_key_bar"]))
        self.var_sbar_key.set(str(self.profile["s_bar_key"]))
        self.var_kbd_enabled.set(bool(self.profile["enable_keyboard_shortcuts"]))
        self._selected_sector = 0
        self._refresh_wheel_and_slot_info()
        self._refresh_sbar_list()
        self._refresh_kbd_tree()

    def _on_reset_defaults(self) -> None:
        if not messagebox.askyesno(
            "Reset to SolidWorks Defaults",
            "Restore Mouse Gestures, S-Key Quick Bar, and Keyboard Shortcuts to defaults?",
            parent=self.root,
        ):
            return
        self.profile = default_fusion_gesture_profile()
        self._sync_profile_to_ui()

    def _on_import_json(self) -> None:
        path = filedialog.askopenfilename(
            parent=self.root,
            title="Import Fusion Shortcuts & Gestures Profile (.json)",
            filetypes=[("JSON Profile", "*.json"), ("All Files", "*.*")],
        )
        if not path:
            return
        try:
            with open(path, "r", encoding="utf-8") as f:
                loaded = json.load(f)
            self.profile = _ensure_profile_complete(loaded)
            self._sync_profile_to_ui()
        except Exception as exc:
            messagebox.showerror("Import Failed", f"Could not load profile JSON:\n\n{exc}", parent=self.root)

    def _on_export_json(self) -> None:
        path = filedialog.asksaveasfilename(
            parent=self.root,
            title="Export Fusion Shortcuts & Gestures Profile (.json)",
            defaultextension=".json",
            initialfile="fusion_shortcuts_profile.json",
            filetypes=[("JSON Profile", "*.json"), ("All Files", "*.*")],
        )
        if not path:
            return
        self._sync_ui_to_profile()
        try:
            with open(path, "w", encoding="utf-8") as f:
                json.dump(self.profile, f, indent=2)
            messagebox.showinfo("Exported", f"Saved profile to:\n{path}", parent=self.root)
        except Exception as exc:
            messagebox.showerror("Export Failed", f"Could not save JSON:\n\n{exc}", parent=self.root)

    def _on_save_and_apply(self) -> None:
        self._sync_ui_to_profile()
        try:
            os.makedirs(os.path.dirname(os.path.abspath(self.profile_path)), exist_ok=True)
            with open(self.profile_path, "w", encoding="utf-8") as f:
                json.dump(self.profile, f, indent=2)
        except Exception as exc:
            messagebox.showerror("Save Failed", f"Could not write profile:\n\n{exc}", parent=self.root)
            return

        self._send_notify({"reload_profile": True})
        self._cleanup_and_destroy()

    def _on_close(self) -> None:
        self._send_notify({"editor_paused": False})
        self._cleanup_and_destroy()

    def _cleanup_and_destroy(self) -> None:
        try:
            self.renderer.shutdown()
        except Exception:
            pass
        try:
            self.root.destroy()
        except Exception:
            pass


def main() -> None:
    _enable_high_dpi()
    args = sys.argv[1:]
    smoke = "--smoke-test" in args
    pos = [a for a in args if not a.startswith("--")]

    profile_path = pos[0] if len(pos) > 0 else os.path.join(os.environ.get("APPDATA", "."), "FusionProductionSuite", "fusion_sw_gestures.json")
    catalog_path = pos[1] if len(pos) > 1 and pos[1].upper() != "NONE" else ""
    try:
        notify_port = int(pos[2]) if len(pos) > 2 else 0
    except ValueError:
        notify_port = 0
    try:
        parent_pid = int(pos[3]) if len(pos) > 3 else 0
    except ValueError:
        parent_pid = 0
    initial_ctx = pos[4] if len(pos) > 4 else "Design"

    root = tk.Tk()
    if smoke:
        root.withdraw()
    app = FusionGestureEditorApp(root, profile_path, catalog_path, notify_port, initial_ctx=initial_ctx)
    _start_parent_watchdog(parent_pid, root)

    if smoke:
        # Exercise all 3 tabs: wheel render, S-Key bar, and unified VS Code-style shortcut binding
        app._selected_sector = 3
        app._refresh_wheel_and_slot_info()
        assert app._wheel_photo is not None and app._wheel_photo.width() == app.WHEEL_CANVAS_SIZE
        assert len(app._filtered_kbd_cmds) > 20
        ok = app._assign_kbd_binding(app._filtered_kbd_cmds[0], "F4", scope="All", confirm_conflict=False)
        assert ok and any(b["key"] == "F4" for b in app.profile["keyboard_shortcuts"])
        app._on_close()
        return

    root.mainloop()


if __name__ == "__main__":
    main()
