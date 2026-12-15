"""Standalone Visual Interactive Mouse Gesture Customizer for Autodesk Fusion.
Runs in an isolated Fusion Python subprocess (zero GIL impact on Fusion), uses Barlow typography
throughout, and renders the live clickable wheel with the exact same native GDI+ renderer used
by the on-screen HUD.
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
from typing import Any, Dict, List, Optional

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
    for k in ("enabled", "direction_count", "trigger", "drag_threshold_px", "wheel_radius_px"):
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
    return merged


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
    WHEEL_CANVAS_SIZE = 424
    WHEEL_PREVIEW_RADIUS = 152.0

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
        self._filtered_commands: List[Dict[str, str]] = []

        # Load profile
        raw_prof = {}
        try:
            if os.path.exists(profile_path):
                with open(profile_path, "r", encoding="utf-8") as f:
                    raw_prof = json.load(f)
        except Exception:
            pass
        self.profile = _ensure_profile_complete(raw_prof)

        # Load command catalog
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
        self._populate_command_list()
        self._refresh_wheel_and_slot_info()

    def _configure_window(self) -> None:
        self.root.title("SolidWorks-Style Mouse Gestures Customizer — Autodesk Fusion")
        self.root.geometry("1120x690")
        self.root.minsize(960, 610)
        self.root.configure(bg="#F8FAFC")

        # Center on screen
        self.root.update_idletasks()
        sw = self.root.winfo_screenwidth()
        sh = self.root.winfo_screenheight()
        x = max(20, (sw - 1120) // 2)
        y = max(20, (sh - 690) // 2)
        self.root.geometry(f"1120x690+{x}+{y}")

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

        self.root.protocol("WM_DELETE_WINDOW", self._on_close)

    def _build_ui(self, initial_ctx: str) -> None:
        # 1. Navy Header Banner (matches Inventor ShortcutsManagerDialog)
        header = tk.Frame(self.root, bg="#1B365D", height=62, padx=18, pady=8)
        header.pack(side=tk.TOP, fill=tk.X)
        header.pack_propagate(False)
        tk.Label(
            header,
            text="SolidWorks-Style Mouse Gestures Customizer (4 / 8 / 12 Directions)",
            bg="#1B365D",
            fg="#FFFFFF",
            font=("Barlow", 13, "bold"),
            anchor="w",
        ).pack(fill=tk.X)
        tk.Label(
            header,
            text="Click any sector on the radial wheel below, then search and double-click any Fusion or Design & Production Suite command to assign it.",
            bg="#1B365D",
            fg="#CBD5E1",
            font=("Barlow", 9),
            anchor="w",
        ).pack(fill=tk.X)

        # 2. Top Settings Toolbar
        top_bar = tk.Frame(self.root, bg="#F1F5F9", height=48, padx=14, pady=8, highlightbackground="#E2E8F0", highlightthickness=1)
        top_bar.pack(side=tk.TOP, fill=tk.X)

        self.var_enabled = tk.BooleanVar(value=bool(self.profile.get("enabled", True)))
        ttk.Checkbutton(top_bar, text="Enable Mouse Gestures", variable=self.var_enabled, style="Bar.TCheckbutton").pack(side=tk.LEFT, padx=(0, 14))

        ttk.Label(top_bar, text="Wheel:", style="Bar.TLabel").pack(side=tk.LEFT, padx=(0, 4))
        self.var_dirs = tk.StringVar()
        cur_dirs = int(self.profile.get("direction_count", 12))
        self.cmb_dirs = ttk.Combobox(top_bar, textvariable=self.var_dirs, state="readonly", width=16, values=[lbl for _, lbl in DIR_OPTIONS])
        self.cmb_dirs.current(0 if cur_dirs == 4 else (1 if cur_dirs == 8 else 2))
        self.cmb_dirs.pack(side=tk.LEFT, padx=(0, 12))
        self.cmb_dirs.bind("<<ComboboxSelected>>", self._on_direction_changed)

        ttk.Label(top_bar, text="Trigger:", style="Bar.TLabel").pack(side=tk.LEFT, padx=(0, 4))
        self.var_trigger = tk.StringVar()
        cur_trig = str(self.profile.get("trigger", "RightClickDrag"))
        trig_idx = next((i for i, (code, _) in enumerate(TRIGGER_OPTIONS) if code == cur_trig), 0)
        self.cmb_trigger = ttk.Combobox(top_bar, textvariable=self.var_trigger, state="readonly", width=21, values=[lbl for _, lbl in TRIGGER_OPTIONS])
        self.cmb_trigger.current(trig_idx)
        self.cmb_trigger.pack(side=tk.LEFT, padx=(0, 12))

        ttk.Label(top_bar, text="Deadzone:", style="Bar.TLabel").pack(side=tk.LEFT, padx=(0, 4))
        self.var_thresh = tk.IntVar(value=max(10, min(60, int(self.profile.get("drag_threshold_px", 18)))))
        ttk.Spinbox(top_bar, from_=10, to=60, increment=2, textvariable=self.var_thresh, width=4).pack(side=tk.LEFT, padx=(0, 12))

        ttk.Label(top_bar, text="Wheel Size:", style="Bar.TLabel").pack(side=tk.LEFT, padx=(0, 4))
        self.var_radius = tk.IntVar(value=max(80, min(160, int(self.profile.get("wheel_radius_px", 104)))))
        ttk.Spinbox(top_bar, from_=80, to=160, increment=4, textvariable=self.var_radius, width=4).pack(side=tk.LEFT, padx=(0, 12))

        ttk.Label(top_bar, text="Env:", style="Bar.TLabel").pack(side=tk.LEFT, padx=(0, 4))
        self.var_env = tk.StringVar(value=initial_ctx)
        self.cmb_env = ttk.Combobox(top_bar, textvariable=self.var_env, state="readonly", width=11, values=ENV_OPTIONS)
        self.cmb_env.set(initial_ctx)
        self.cmb_env.pack(side=tk.LEFT)
        self.cmb_env.bind("<<ComboboxSelected>>", lambda _e: self._refresh_wheel_and_slot_info())

        # 3. Bottom Action Footer (packed before main body so it always stays pinned)
        footer = tk.Frame(self.root, bg="#F1F5F9", height=54, padx=16, pady=9, highlightbackground="#CBD5E1", highlightthickness=1)
        footer.pack(side=tk.BOTTOM, fill=tk.X)
        footer.pack_propagate(False)

        tk.Button(
            footer, text="Reset SW Defaults", command=self._on_reset_defaults,
            bg="#FFFFFF", fg="#334155", activeforeground="#0F172A", relief="solid", bd=1,
            font=("Barlow", 9, "bold"), padx=12, pady=4, cursor="hand2"
        ).pack(side=tk.LEFT, padx=(0, 8))

        tk.Button(
            footer, text="Import JSON...", command=self._on_import_json,
            bg="#FFFFFF", fg="#334155", relief="solid", bd=1,
            font=("Barlow", 9), padx=10, pady=4, cursor="hand2"
        ).pack(side=tk.LEFT, padx=(0, 8))

        tk.Button(
            footer, text="Export JSON...", command=self._on_export_json,
            bg="#FFFFFF", fg="#334155", relief="solid", bd=1,
            font=("Barlow", 9), padx=10, pady=4, cursor="hand2"
        ).pack(side=tk.LEFT)

        tk.Button(
            footer, text="Save & Apply", command=self._on_save_and_apply,
            bg="#15803D", fg="#FFFFFF", activebackground="#166534", activeforeground="#FFFFFF",
            relief="flat", font=("Barlow", 10, "bold"), padx=18, pady=5, cursor="hand2"
        ).pack(side=tk.RIGHT, padx=(8, 0))

        tk.Button(
            footer, text="Cancel", command=self._on_close,
            bg="#FFFFFF", fg="#334155", relief="solid", bd=1,
            font=("Barlow", 10), padx=14, pady=5, cursor="hand2"
        ).pack(side=tk.RIGHT)

        # 4. Main Split Body
        body = tk.Frame(self.root, bg="#F8FAFC")
        body.pack(side=tk.TOP, fill=tk.BOTH, expand=True, padx=14, pady=12)

        # Left Panel: Interactive GDI+ Wheel
        left_frame = tk.Frame(body, bg="#F8FAFC", width=460)
        left_frame.pack(side=tk.LEFT, fill=tk.Y, padx=(0, 14))
        left_frame.pack_propagate(False)

        self.wheel_canvas = tk.Canvas(
            left_frame,
            width=self.WHEEL_CANVAS_SIZE,
            height=self.WHEEL_CANVAS_SIZE,
            bg="#F8FAFC",
            highlightthickness=0,
            cursor="hand2",
        )
        self.wheel_canvas.pack(anchor="center", pady=(14, 6))
        self.wheel_canvas.bind("<Button-1>", self._on_wheel_click)

        tk.Label(
            left_frame,
            text="Click any wedge on the wheel to select its slot",
            bg="#F8FAFC",
            fg="#475569",
            font=("Barlow", 9, "bold"),
        ).pack(pady=(2, 2))
        tk.Label(
            left_frame,
            text="Changes apply live to Fusion as soon as you click Save & Apply.",
            bg="#F8FAFC",
            fg="#64748B",
            font=("Barlow", 8),
        ).pack()

        # Vertical Divider
        tk.Frame(body, bg="#E2E8F0", width=1).pack(side=tk.LEFT, fill=tk.Y, padx=(0, 14))

        # Right Panel: Command Assignment
        right_frame = tk.Frame(body, bg="#F8FAFC")
        right_frame.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)

        self.lbl_slot_title = tk.Label(
            right_frame,
            text="Selected Sector: 12:00 (Top)",
            bg="#F8FAFC",
            fg="#1B365D",
            font=("Barlow", 12, "bold"),
            anchor="w",
        )
        self.lbl_slot_title.pack(fill=tk.X, pady=(0, 2))

        self.lbl_slot_cmd = tk.Label(
            right_frame,
            text="Assigned Command: —",
            bg="#F8FAFC",
            fg="#475569",
            font=("Barlow", 9),
            anchor="w",
        )
        self.lbl_slot_cmd.pack(fill=tk.X, pady=(0, 8))

        # Label edit row
        lbl_row = tk.Frame(right_frame, bg="#F8FAFC")
        lbl_row.pack(fill=tk.X, pady=(0, 10))
        tk.Label(lbl_row, text="Wheel Label:", bg="#F8FAFC", fg="#334155", font=("Barlow", 9, "bold")).pack(side=tk.LEFT, padx=(0, 6))
        self.var_slot_label = tk.StringVar()
        self.ent_slot_label = tk.Entry(lbl_row, textvariable=self.var_slot_label, font=("Barlow", 10), width=22, relief="solid", bd=1)
        self.ent_slot_label.pack(side=tk.LEFT, padx=(0, 8), ipady=3)
        self.ent_slot_label.bind("<Return>", lambda _e: self._on_update_label())

        tk.Button(
            lbl_row, text="Update Label", command=self._on_update_label,
            bg="#FFFFFF", fg="#0F172A", relief="solid", bd=1,
            font=("Barlow", 9), padx=10, pady=2, cursor="hand2"
        ).pack(side=tk.LEFT, padx=(0, 6))

        tk.Button(
            lbl_row, text="Clear Slot", command=self._on_clear_slot,
            bg="#FEF2F2", fg="#B91C1C", relief="solid", bd=1,
            font=("Barlow", 9), padx=10, pady=2, cursor="hand2"
        ).pack(side=tk.LEFT)

        # Category filter + Search row
        filter_row = tk.Frame(right_frame, bg="#F8FAFC")
        filter_row.pack(fill=tk.X, pady=(0, 6))
        tk.Label(filter_row, text="Filter:", bg="#F8FAFC", fg="#334155", font=("Barlow", 9, "bold")).pack(side=tk.LEFT, padx=(0, 6))

        cats = ["All Commands", "SW Gesture Defaults", "Production Suite", "Sketch", "Solid & Sheet Metal", "Assembly", "Drawing", "View & Inspect", "Other Fusion Commands"]
        self.var_category = tk.StringVar(value="All Commands")
        self.cmb_cat = ttk.Combobox(filter_row, textvariable=self.var_category, state="readonly", width=21, values=cats)
        self.cmb_cat.pack(side=tk.LEFT, padx=(0, 10))
        self.cmb_cat.bind("<<ComboboxSelected>>", lambda _e: self._populate_command_list())

        tk.Label(filter_row, text="Search:", bg="#F8FAFC", fg="#334155", font=("Barlow", 9, "bold")).pack(side=tk.LEFT, padx=(0, 6))
        self.var_search = tk.StringVar()
        self.ent_search = tk.Entry(filter_row, textvariable=self.var_search, font=("Barlow", 10), relief="solid", bd=1)
        self.ent_search.pack(side=tk.LEFT, fill=tk.X, expand=True, ipady=3)
        self.var_search.trace_add("write", lambda *_: self._populate_command_list())

        # Command Catalog Listbox
        list_wrap = tk.Frame(right_frame, bg="#FFFFFF", highlightbackground="#CBD5E1", highlightthickness=1)
        list_wrap.pack(fill=tk.BOTH, expand=True, pady=(0, 8))

        sb = ttk.Scrollbar(list_wrap, orient=tk.VERTICAL)
        self.lst_commands = tk.Listbox(
            list_wrap,
            yscrollcommand=sb.set,
            font=("Barlow", 10),
            bg="#FFFFFF",
            fg="#0F172A",
            selectbackground="#0284C7",
            selectforeground="#FFFFFF",
            activestyle="none",
            bd=0,
            highlightthickness=0,
        )
        sb.config(command=self.lst_commands.yview)
        sb.pack(side=tk.RIGHT, fill=tk.Y)
        self.lst_commands.pack(side=tk.LEFT, fill=tk.BOTH, expand=True, padx=4, pady=4)
        self.lst_commands.bind("<Double-Button-1>", lambda _e: self._on_assign_selected())

        # Assign button
        tk.Button(
            right_frame,
            text="Assign Highlighted Command to Selected Wheel Sector",
            command=self._on_assign_selected,
            bg="#0284C7",
            fg="#FFFFFF",
            activebackground="#0369A1",
            activeforeground="#FFFFFF",
            relief="flat",
            font=("Barlow", 10, "bold"),
            pady=7,
            cursor="hand2",
        ).pack(fill=tk.X)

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
        env = self._current_env()
        idx = self._selected_slot_index()
        return self.profile["gestures"][env][idx]

    def _on_direction_changed(self, _evt=None) -> None:
        self.profile["direction_count"] = self._current_direction_count()
        self._selected_sector = 0
        self._refresh_wheel_and_slot_info()

    def _on_wheel_click(self, event: tk.Event) -> None:
        cx = cy = self.WHEEL_CANVAS_SIZE / 2.0
        dx = event.x - cx
        dy = event.y - cy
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
            self.WHEEL_CANVAS_SIZE,
            self.WHEEL_PREVIEW_RADIUS,
            self.profile,
            env,
            self._selected_sector,
            bg_rgb=(248, 250, 252),
        )
        self._wheel_photo = tk.PhotoImage(data=ppm)
        self.wheel_canvas.delete("all")
        self.wheel_canvas.create_image(0, 0, anchor=tk.NW, image=self._wheel_photo)

    def _populate_command_list(self) -> None:
        cat = self.var_category.get()
        q = self.var_search.get().strip().lower()
        filtered: List[Dict[str, str]] = []
        for entry in self.all_commands:
            ecat = entry.get("category", "")
            if cat != "All Commands" and ecat != cat:
                continue
            if q:
                hay = f"{entry.get('name', '')} {entry.get('cmd', '')} {ecat} {entry.get('label', '')}".lower()
                if q not in hay:
                    continue
            filtered.append(entry)

        self._filtered_commands = filtered
        self.lst_commands.delete(0, tk.END)
        for entry in filtered:
            self.lst_commands.insert(tk.END, f"[{entry.get('category', 'Fusion')}]  {entry.get('name', '')}   —   {entry.get('cmd', '')}")

    def _on_assign_selected(self) -> None:
        sel = self.lst_commands.curselection()
        if not sel:
            return
        idx = sel[0]
        if idx < 0 or idx >= len(self._filtered_commands):
            return
        entry = self._filtered_commands[idx]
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

    def _on_reset_defaults(self) -> None:
        if not messagebox.askyesno(
            "Reset to SolidWorks Defaults",
            "Restore all 4 environments (Sketch, Design, Assembly, Drawing) to your default SolidWorks 12-direction layout?",
            parent=self.root,
        ):
            return
        self.profile = default_fusion_gesture_profile()
        self.var_enabled.set(bool(self.profile["enabled"]))
        self.cmb_dirs.current(2)
        self.cmb_trigger.current(0)
        self.var_thresh.set(int(self.profile["drag_threshold_px"]))
        self.var_radius.set(int(self.profile["wheel_radius_px"]))
        self._selected_sector = 0
        self._refresh_wheel_and_slot_info()

    def _on_import_json(self) -> None:
        path = filedialog.askopenfilename(
            parent=self.root,
            title="Import Fusion Mouse Gesture Profile (.json)",
            filetypes=[("JSON Profile", "*.json"), ("All Files", "*.*")],
        )
        if not path:
            return
        try:
            with open(path, "r", encoding="utf-8") as f:
                loaded = json.load(f)
            self.profile = _ensure_profile_complete(loaded)
            self.var_enabled.set(bool(self.profile["enabled"]))
            nd = int(self.profile["direction_count"])
            self.cmb_dirs.current(0 if nd == 4 else (1 if nd == 8 else 2))
            trig_idx = next((i for i, (c, _) in enumerate(TRIGGER_OPTIONS) if c == self.profile["trigger"]), 0)
            self.cmb_trigger.current(trig_idx)
            self.var_thresh.set(int(self.profile["drag_threshold_px"]))
            self.var_radius.set(int(self.profile["wheel_radius_px"]))
            self._selected_sector = 0
            self._refresh_wheel_and_slot_info()
        except Exception as exc:
            messagebox.showerror("Import Failed", f"Could not load profile JSON:\n\n{exc}", parent=self.root)

    def _on_export_json(self) -> None:
        path = filedialog.asksaveasfilename(
            parent=self.root,
            title="Export Fusion Mouse Gesture Profile (.json)",
            defaultextension=".json",
            initialfile="fusion_sw_gestures_backup.json",
            filetypes=[("JSON Profile", "*.json"), ("All Files", "*.*")],
        )
        if not path:
            return
        self._collect_top_bar_into_profile()
        try:
            with open(path, "w", encoding="utf-8") as f:
                json.dump(self.profile, f, indent=2)
            messagebox.showinfo("Exported", f"Saved gesture profile to:\n{path}", parent=self.root)
        except Exception as exc:
            messagebox.showerror("Export Failed", f"Could not save JSON:\n\n{exc}", parent=self.root)

    def _collect_top_bar_into_profile(self) -> None:
        self.profile["enabled"] = bool(self.var_enabled.get())
        self.profile["direction_count"] = self._current_direction_count()
        self.profile["trigger"] = self._current_trigger_code()
        try:
            self.profile["drag_threshold_px"] = max(10, min(60, int(self.var_thresh.get())))
        except Exception:
            self.profile["drag_threshold_px"] = 18
        try:
            self.profile["wheel_radius_px"] = max(80, min(160, int(self.var_radius.get())))
        except Exception:
            self.profile["wheel_radius_px"] = 104

    def _on_save_and_apply(self) -> None:
        self._collect_top_bar_into_profile()
        try:
            os.makedirs(os.path.dirname(os.path.abspath(self.profile_path)), exist_ok=True)
            with open(self.profile_path, "w", encoding="utf-8") as f:
                json.dump(self.profile, f, indent=2)
        except Exception as exc:
            messagebox.showerror("Save Failed", f"Could not write profile:\n\n{exc}", parent=self.root)
            return

        if self.notify_port > 0:
            try:
                sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
                sock.sendto(b'{"reload_profile":true}', ("127.0.0.1", self.notify_port))
                sock.close()
            except Exception:
                pass
        self._on_close()

    def _on_close(self) -> None:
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
        # Exercise selection, assignment, preview render, and clean teardown
        app._selected_sector = 3
        app._refresh_wheel_and_slot_info()
        assert app._wheel_photo is not None and app._wheel_photo.width() == app.WHEEL_CANVAS_SIZE
        app._on_close()
        return

    root.mainloop()


if __name__ == "__main__":
    main()
