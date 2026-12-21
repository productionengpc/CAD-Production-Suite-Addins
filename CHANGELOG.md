# Changelog

All notable changes to the **CAD Production Suite Add-ins** (Autodesk Inventor 2025+ & Autodesk Fusion) are documented in this file.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

---

## [Unreleased]

---

## [1.1.0] - 2026-12-16

### Added
- **Fusion Custom Keyboard Shortcuts & Floating S-Key Quick Bar (`gesture_editor_proc.py`, `gesture_helper_proc.py`, `sw_gestures_fusion.py`, `FusionProductionSuite.py`):** Upgraded Fusion's customizer to the full 3-tab Barlow manager matching Inventor (`1. Mouse Gestures`, `2. SolidWorks 'S'-Key Quick Bar`, `3. Custom Keyboard Shortcuts`), allowing users to bind any keyboard key or key combo to any Fusion or Production Suite feature with optional environment scoping, native GDI+ floating S-Key Quick Bar, zero-GIL `WH_KEYBOARD_LL` hook, and instant UDP hot-reload.
- **Documentation (`README.md`):** Added complete Mouse Gestures, `S`-Key Quick Bar, and unified Keyboard Shortcuts usage guide (including environment-specific command guidance for Part vs. Assembly tools like `Direct Edit`).
- **GitHub Engineering Setup:** `develop` integration branch, `.gitattributes`, `CHANGELOG.md`, GitHub Actions CI workflow (`.github/workflows/ci.yml`), PR/Issue templates, `CODEOWNERS`, and repository labels.

### Changed
- **Unified VS Code / SolidWorks Keyboard Shortcuts UI (Both Inventor & Fusion):** Replaced the multi-panel Tab 3 layout in `ShortcutsManagerDialog.cs` (Inventor) and `gesture_editor_proc.py` (Fusion) with a single searchable feature table, `Assigned Only (N)` toggle, and a centered Barlow **Press Key** popup — search any feature, double-click its row, press any key or combo, and you're done (with automatic conflict detection and one-key `Backspace`/`Delete` clearing).
- **Fusion Mouse Gesture Wheel (`gesture_helper_proc.py`, `sw_gestures_fusion.py`):** Matched Autodesk Inventor's reference `GestureWheelOverlayForm` & `GestureVectorIcons` pixel-for-pixel — added Per-Monitor High-DPI awareness, frosted vertical/diagonal GDI+ `LinearGradientBrush` fills, all 24 rounded-cap vector CAD icons, exact Barlow point sizing (`6.6pt`/`7.6pt`/`7.0pt`/`8.8pt`) with `NoWrap` + ellipsis micro-labels, white-rimmed directional pointer dot, `HWND_TOPMOST` z-order enforcement, live context-sync redraw on workspace switch, and 8-direction slot alignment.

---

## [1.0.0] - 2026-12-15

### Added
- **Autodesk Inventor 2025+ Unified Suite (`Inventor Production Suite Addin`):**
  - Combined standalone Sheet Metal DXF Export & Bend Sequence add-ins into one unified **Design & Production** ribbon tab.
  - Added 13 engineering & manufacturing modules: DFM & Design Checker, PEM & ISO Hole Validator, Drawing QC Auditor, Bulk iProperties & Routing Editor, ECO Revision Diff & Delta DXF Exporter, Production BOM & Costing (`.xlsx`/`.csv`/`.html`), 2D Sheet Nesting, Weldment 1D Bar Nesting & Hardware Pick-List, Press-Brake Capacity Planner, Code-128 Barcode Shop Job Travelers, Packing/Crating & Lifting CG Sheet, Laser Etch DXF Marker, and One-Click Production Release Packager.
  - Added SolidWorks-style 4/8/12-direction Mouse Gestures, floating `S`-Key Quick Bar, and custom Keyboard Shortcuts with 58 live-verified Inventor 2025 command definitions.
  - Upgraded the radial Mouse Gesture Wheel to a per-pixel alpha Win32 Layered Window with frosted glass ring, mini vector CAD icons, and interactive click-to-assign customizer.
  - Enforced **Barlow** typography across all WinForms dialogs, radial HUDs, HTML reports, drawings, and Excel `.xlsx` outputs.
- **Autodesk Fusion Unified Suite (`Fusion Production Suite Addin`):**
  - Pure-Python zero-dependency **DESIGN & PRODUCTION** ribbon tab mirroring all sheet-metal, laser DXF/etch, DFM/PEM, bend setup, bulk properties, ECO diff, BOM/costing, 2D nesting, weldment/hardware kitting, press-brake planning, barcode travelers, packing/CG, and one-click release packager workflows.
  - Isolated zero-GIL native `gdiplus.dll` per-pixel alpha SolidWorks-style 4/8/12-direction Mouse Gesture Wheel (`< 12 ms` start / `< 1 ms` stop) with parent-PID watchdog and 5 trigger modes.
  - Standalone visual click-the-wheel **Mouse Gestures Customizer** with live Fusion `CommandDefinitions` search, Production Suite command mapping, JSON import/export, and instant UDP hot-reload.
  - Enforced **Barlow** typography across the GDI+ wheel, visual customizer, HTML reports, and Excel `.xlsx` exports.
