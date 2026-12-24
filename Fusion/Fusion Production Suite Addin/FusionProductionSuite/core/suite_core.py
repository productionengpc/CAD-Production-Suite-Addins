"""Core settings, logging, and pure-Python helpers for Fusion Production Suite."""
from __future__ import annotations
import json
import os
import re
from dataclasses import dataclass, field, asdict
from datetime import datetime
from typing import List


def get_app_data_dir() -> str:
    base = os.environ.get("APPDATA") or os.path.expanduser("~")
    path = os.path.join(base, "FusionProductionSuite")
    os.makedirs(path, exist_ok=True)
    return path


def log_info(msg: str) -> None:
    _write_log("INFO", msg)


def log_warn(msg: str) -> None:
    _write_log("WARN", msg)


def log_error(msg: str) -> None:
    _write_log("ERROR", msg)


def _write_log(level: str, msg: str) -> None:
    try:
        log_path = os.path.join(get_app_data_dir(), "fusion_suite.log")
        with open(log_path, "a", encoding="utf-8") as f:
            f.write(f"[{datetime.now().strftime('%Y-%m-%d %H:%M:%S')}] [{level}] {msg}\n")
    except Exception:
        pass


def sanitize_filename(raw: str) -> str:
    if not raw or not raw.strip():
        return "Unnamed"
    cleaned = re.sub(r'[<>:"/\\|?*]', "_", raw.strip())
    return cleaned.strip(" .") or "Unnamed"


def format_thickness_tag(thickness_mm: float) -> str:
    if thickness_mm <= 0:
        return "0mm"
    val = f"{round(thickness_mm, 2):.2f}".rstrip("0").rstrip(".")
    return f"{val}mm"


def build_thickness_folder_name(thickness_mm: float) -> str:
    return f"{format_thickness_tag(thickness_mm)} Bracket"


@dataclass
class PressBrakeMachine:
    name: str = "Press Brake"
    max_tonnage_tons: float = 120.0
    max_bed_length_mm: float = 3000.0
    hourly_rate: float = 75.0
    setup_minutes: float = 15.0
    available_vdies_mm: str = "6,8,10,12,16,20,24,32,40,50"

    def parse_vdies(self) -> List[float]:
        out: List[float] = []
        for tok in re.split(r"[,;\s]+", self.available_vdies_mm or ""):
            try:
                v = float(tok)
                if v > 0:
                    out.append(v)
            except ValueError:
                pass
        return sorted(out)


@dataclass
class SuiteSettings:
    # DFM thresholds
    min_hole_to_thickness_ratio: float = 1.0
    min_hole_to_bend_mult: float = 2.5
    min_flange_to_thickness_ratio: float = 4.0
    v_die_multiplier: float = 8.0

    # Costing
    currency: str = "$"
    steel_price_per_kg: float = 1.85
    stainless_price_per_kg: float = 4.80
    aluminum_price_per_kg: float = 5.20
    galvanized_price_per_kg: float = 2.10
    laser_rate_per_m: float = 0.65
    laser_pierce_cost: float = 0.08
    bend_cost_per_bend: float = 0.45
    powder_coat_per_sqm: float = 14.00
    scrap_overhead_pct: float = 18.0

    # 2D Sheet Nesting
    sheet_width_mm: float = 2500.0
    sheet_height_mm: float = 1250.0
    sheet_margin_mm: float = 15.0
    part_kerf_mm: float = 8.0
    allow_90_rotation: bool = True
    batch_multiplier: int = 1

    # 1D Tube / Bar Nesting
    bar_length_mm: float = 6000.0
    saw_kerf_mm: float = 3.0
    bar_end_trim_mm: float = 20.0

    # Laser DXF Etch & Bend-Line V-Notch (parity with Inventor & SOLIDWORKS)
    enable_auto_dxf_etch: bool = True
    etch_layer_name: str = "ETCH_MARK"
    etch_aci_color: int = 3
    etch_text_height_mm: float = 8.0
    etch_template: str = "{PartNumber} {Rev}"
    etch_include_up_arrow: bool = True
    enable_notches: bool = True
    notch_shape: str = "Triangle"  # Triangle, Circle, U-Slot, Rectangle
    notch_width_mm: float = 2.0
    notch_depth_mm: float = 1.5
    auto_notch_size_by_thickness: bool = True
    include_bend_lines: bool = False
    orient_longest_side_horizontal: bool = False
    remove_duplicate_edges: bool = True
    sort_into_thickness_subfolders: bool = True
    sort_into_material_subfolders: bool = False
    thickness_as_prefix: bool = True
    append_quantity_to_filename: bool = True

    def get_effective_notch_dimensions(self, thickness_mm: float) -> tuple[float, float]:
        if not self.auto_notch_size_by_thickness or thickness_mm <= 0:
            return (max(0.4, float(self.notch_width_mm)), max(0.4, float(self.notch_depth_mm)))
        if thickness_mm <= 1.0:
            return (1.2, 1.0)
        if thickness_mm <= 1.5:
            return (1.6, 1.2)
        if thickness_mm <= 2.0:
            return (2.0, 1.5)
        if thickness_mm <= 3.0:
            return (2.5, 1.8)
        if thickness_mm <= 4.0:
            return (3.0, 2.0)
        if thickness_mm <= 6.0:
            return (3.5, 2.5)
        return (4.0, 3.0)

    # Packing & CG
    crate_side_clr_mm: float = 60.0
    crate_top_clr_mm: float = 80.0
    pallet_base_height_mm: float = 145.0
    crate_tare_pct: float = 12.0
    min_crate_tare_kg: float = 28.0
    max_cg_offset_pct: float = 15.0

    # Metadata
    default_revision: str = "REV A"
    default_finish: str = "Powder Coat RAL 7035"
    press_brakes: List[dict] = field(default_factory=lambda: [
        asdict(PressBrakeMachine("Press Brake #1 (Small)", 50, 1500, 55, 12, "6,8,10,12,16,20")),
        asdict(PressBrakeMachine("Press Brake #2 (Main)", 135, 3100, 75, 15, "8,10,12,16,20,24,32,40,50")),
        asdict(PressBrakeMachine("Press Brake #3 (Heavy)", 250, 4100, 95, 20, "16,20,24,32,40,50,63,80")),
    ])

    @staticmethod
    def settings_path() -> str:
        return os.path.join(get_app_data_dir(), "suite_settings.json")

    @classmethod
    def load(cls) -> "SuiteSettings":
        path = cls.settings_path()
        try:
            if os.path.exists(path):
                with open(path, "r", encoding="utf-8") as f:
                    data = json.load(f)
                valid = {k: v for k, v in data.items() if k in cls.__dataclass_fields__}
                return cls(**valid)
        except Exception as ex:
            log_warn(f"Failed loading settings, using defaults: {ex}")
        return cls()

    def save(self) -> None:
        try:
            with open(self.settings_path(), "w", encoding="utf-8") as f:
                json.dump(asdict(self), f, indent=2)
        except Exception as ex:
            log_warn(f"Failed saving settings: {ex}")

    def get_material_price_per_kg(self, material: str) -> float:
        m = (material or "").lower()
        if any(k in m for k in ("stainless", "304", "316", "inox")):
            return self.stainless_price_per_kg
        if any(k in m for k in ("alum", "5052", "6061")):
            return self.aluminum_price_per_kg
        if any(k in m for k in ("galv", "zinc", "gi ")):
            return self.galvanized_price_per_kg
        return self.steel_price_per_kg

    def get_press_brakes(self) -> List[PressBrakeMachine]:
        out: List[PressBrakeMachine] = []
        for d in self.press_brakes:
            if isinstance(d, PressBrakeMachine):
                out.append(d)
            elif isinstance(d, dict):
                out.append(PressBrakeMachine(**{k: v for k, v in d.items() if k in PressBrakeMachine.__dataclass_fields__}))
        return out or [PressBrakeMachine()]
