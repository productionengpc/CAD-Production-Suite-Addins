# Changelog

All notable changes to the **CAD Production Suite Add-ins** (Autodesk Inventor 2025+, Autodesk Fusion & SOLIDWORKS 2020–2026) are documented in this file.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

---

## [Unreleased]

---

## [1.3.0] - 2026-12-24

### Added
- **SOLIDWORKS Design & Production Suite Add-in (`SolidWorks/SolidWorks Production Suite Addin/`, SOLIDWORKS 2020–2026 x64):**
  - Built a version-independent, zero-dependency 64-bit COM Add-In (`.NET Framework 4.8`, x64) implementing the official `ISwAddin` COM contract (`{DA306A0D-EAC5-4406-8610-B1DA805D9270}`) with late-bound COM automation (requires no version-locked `SolidWorks.Interop.*.dll`) and 64-bit `RegistryView.Registry64` registration into `HKLM\SOFTWARE\SolidWorks\AddIns`.
  - Adds a **Design & Production** CommandManager ribbon tab (Part, Assembly, Drawing) with generated 20/32/40/64/96 px Barlow BMP icon strips plus a **Barlow**-styled right-hand **Task Pane** quick-launch console.
  - Implements all **14 Design & Production / Sheet-Metal Manufacturing modules**: Sheet-Metal Flat-Pattern Batch DXF Exporter (`ExportToDWG2`) + Single-Stroke Laser Etch (`ETCH_MARK` + `$HANDSEED`), Press-Brake Bend Sequence & Setup Sheets (8×t V-die + air-bending tonnage), DFM & Design Checker, PEM Clinch & ISO Hole Validator, SOLIDWORKS `.SLDDRW` Drawing QC Auditor (with Barlow font check), Bulk Custom Properties & Routing Editor, ECO Revision Baseline / Diff & Delta DXF Exporter, Production BOM & Costing (`.xlsx`/`.csv`/`.html`), 2D Sheet Nesting (SVG + Excel), Weldment 1D 6000 mm Stock-Bar Saw Nesting & Hardware Pick-List, Press-Brake Capacity Planner, Code-128B SVG Barcode Shop Job Travelers, Packing/Crating & Lifting CG Calculator, and One-Click Revision-Stamped Release Packager.
  - Added 1-click Administrator installers (`Install_SolidWorks.bat` / `Uninstall_SolidWorks.bat`), 11 automated unit tests (`SolidWorksProductionSuite.Tests`), and a dedicated `solidworks-suite` GitHub Actions CI job.

### Changed
- **Workspace & Repository Folder Organization:** Grouped all CAD add-ins cleanly by platform under `Inventor/`, `Fusion/`, and `SolidWorks/` (`Inventor/Inventor Production Suite Addin`, `Inventor/Inventor DXF Export Addin`, `Inventor/Inventor Bend Sequence Addin`, `Fusion/Fusion Production Suite Addin`, `SolidWorks/SolidWorks Production Suite Addin`, alongside standalone `Manual G Code Suite/`) and updated CI workflow and documentation paths.

### Fixed
- **Mouse Gesture Command IDs (Both Inventor 2025 & Fusion):**
  - **Inventor (`InventorCommandCatalog.cs`, `ShortcutModels.cs`, `MouseKeyboardHookService.cs`):** Added bidirectional legacy-to-2025 command aliases and automatic `sw_shortcuts.json` self-healing migration for all 10 stale v1/v2 InternalNames (`SketchCircleCenterPointCmd` → `SketchCenterPointCircleCmd`, `SketchArcThreePointCmd` → `SketchThreePointArcCmd`, `SketchRectTwoPointCmd` → `SketchTwoPointRectangleCmd`, `SketchRectTwoPointCenterCmd` → `SketchTwoPointCenRectangleCmd`, `SketchFinishSketchCmd` → `Finish2dSketchCmd`, `PartSketch2dCmd` → `PartNewSketchCmd`, `AssemblyConstraintCmd` → `AssemblyInsertConstraintCmd`, `AssemblyJointCmd` → `AssemblyJointComponentCmd`, `DrawingHoleThreadNoteCmd` → `DrawingHoleThreadNotesCmd`, `DrawingBendNoteCmd` → `DrawingBendNotesCmd`), plus status-bar notices when a gesture command is disabled in the active document.
  - **Fusion (`sw_gestures_fusion.py`):** Updated all 38 `FUSION_CMD_ALIASES` entries with live-verified Fusion 2026 `CommandDefinition.id`s (`FusionSheetMetalFlangeCommand`, `FusionSheetMetalFlatPatternCmd`, `FusionSheetmetalUnfoldCommand`, `InterferenceCheckCommand`, `FusionHalfSectionViewCommand`, `FusionComputeAllCommand`, `JointAssembleCmdNew`, `FusionMoveComponentsCommand`, `FusionImportCommand`, `DrawSpline`, `DrawPolyline`, `ShapeRectangleTwoPoint`, `ShapeRectangleCenter`, `TrimSketchCmd`, `CircleCenterRadius`, `HomeCommand`, `ZoomFitCommandGroup`, `FusionDrawingCentermarkCommand`, `FusionDrawingViewProjectCommand`, `FusionDrawingViewBaseCommand`, `FusionDrawingViewSectionCommand`, `FusionDrawingCreatePartsListCommand`, `FusionDrawingMTextCommand`, `FusionHoleCommand`, `FusionShellBodyCommand`, `FusionPressPullCommand`, plus Sketch/Drawing fallbacks).

---

## [1.2.0] - 2026-12-24

### Fixed
- **Strict Foreground PID, Caret & WPF Search/Text-Input Guards (Both Inventor & Fusion):** Hardened `MouseKeyboardHookService.cs` (Inventor) and `gesture_helper_proc.py` (Fusion) so the `S`-Key Quick Bar and custom keyboard shortcuts NEVER hijack typing in external apps (e.g., Notepad, Sticky Notes, browsers) or inside CAD search bars / WPF property panels / dimension inputs — now verifies foreground window PID, non-minimized state (`!IsIconic`), global foreground thread `GetGUIThreadInfo(0)` active/focus PID, active blinking caret (`hwndCaret`), and WPF/WebView (`HwndWrapper`/`Chrome`/`DirectUI`) text focus, plus adds Inventor status-bar feedback when a shortcut command is disabled in the active environment.
- **Fusion Keyboard Shortcuts & S-Key Capture (`gesture_editor_proc.py`, `gesture_helper_proc.py`, `sw_gestures_fusion.py`):**
  - Fixed Windows Tkinter NumLock bug where `event.state & 0x0008` (NumLock) was misinterpreted as `Alt`, causing single-key bindings (like `S` or `V`) to be saved as `Alt+S` / `Alt+V` and never match in Fusion; key capture now reads real hardware Ctrl/Shift/Alt via Win32 `GetAsyncKeyState`.
  - Fixed foreground detection in `gesture_helper_proc.py` to match Fusion's actual `parent_pid` (`Fusion360.exe`) instead of window title substring, preventing stuck pause states and ensuring shortcuts work regardless of document window title while ignoring Save/Open dialogs and the customizer window.
  - Added `LLKHF_ALTDOWN` (`info.flags & 0x20`) and left/right modifier detection in `WH_KEYBOARD_LL` so `Alt+` shortcuts also trigger reliably.
  - Added curated Design-workspace `ShowHide` (`VisibilityToggleCmd`), `PressPull`, `Hole`, `Shell`, and `DirectEdit` aliases and demoted non-Design (`Publisher`/`Sim`/`CAM`/`Electron`) commands so Design commands appear first in search.

### Added
- **Manual G-Code Studio (`Manual G Code Suite`, v1.2.0):** Built a standalone, local-first Python + PySide6 Windows desktop CNC training, macro IDE, and simulation suite styled with **Barlow** typography for transitioning from Autodesk Fusion CAM to hand-written Fanuc ISO, Haas NGC, and Tormach 1100MX (PathPilot) G-code:
  - **14 Integrated Modules:** Dashboard, 6-Level Learning Center with quizzes, 3-Axis Milling & 2-Axis Turning Workbenches, Industrial G-Code Editor IDE, Live 2D QPainter Backplot + Interpreted 3D NumPy/Matplotlib Stock Removal, Macro Programming Studio (Fanuc Custom Macro B, Haas, PathPilot O-words, 14 parametric projects, variable watch, execution trace, step-through breakpoints), Fusion-to-Manual 3-way comparator & `.NC` decoder, Blueprint Drawing Challenges with geometry grading, EV Production Program Library, Program A vs B Cycle-Time Optimizer, Machining Calculators (`G21`/`G20`), Searchable G/M/Macro Reference, and Controller Settings.
  - **Interactive & Safety Upgrades:** Hover crosshair + live coordinate/segment readout on 2D backplot, click-move-to-line editor sync, double-click diagnostics jump, live plain-English current-line explainer, quick-insert G-code snippet bar, interactive Tool Table with true `G41`/`G42` compensated tool-center path preview, Mill Clamp & Lathe Chuck Jaw keep-out collision detection, Barlow-styled HTML Setup Sheet exporter, `build_exe.bat` PyInstaller script, and 25 automated `pytest` tests.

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
