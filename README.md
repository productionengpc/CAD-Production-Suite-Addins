# CAD Production Suite Add-ins

[![CAD Production Suite CI](https://github.com/productionengpc/CAD-Production-Suite-Addins/actions/workflows/ci.yml/badge.svg)](https://github.com/productionengpc/CAD-Production-Suite-Addins/actions/workflows/ci.yml)

Zero-dependency engineering and sheet-metal manufacturing automation suites for **Autodesk Inventor 2025+**, **Autodesk Fusion**, and **SOLIDWORKS 2020–2026**, bundled alongside **Manual G-Code Studio**, an offline Windows CNC training and macro simulation IDE.

Every UI dialog, radial HUD, Task Pane, HTML shop report, drawing template, and Excel (`.xlsx`) workbook across the suite uses consistent **Barlow** typography.

---

## Platform Overview

| Folder | Target Platform | Stack | Key Highlights |
|---|---|---|---|
| `Inventor/Inventor Production Suite Addin/` | **Autodesk Inventor 2025+** | C# / .NET 8 (x64) | Unified **Design & Production** ribbon tab, 15 manufacturing modules, 3D bend sequence & drawing generator, V-notch DXF processor, plus SolidWorks-style 4/8/12-direction Mouse Gestures, floating `S`-Key Quick Bar, and custom Keyboard Shortcuts. |
| `Fusion/Fusion Production Suite Addin/` | **Autodesk Fusion** | Pure Python 3 (zero external deps) | **DESIGN & PRODUCTION** ribbon tab mirroring the full production suite, plus zero-GIL native Win32/GDI+ frosted Mouse Gesture Wheel, floating `S`-Key Quick Bar, and unified Keyboard Shortcuts customizer. |
| `SolidWorks/SolidWorks Production Suite Addin/` | **SOLIDWORKS 2020–2026 (x64)** | C# / .NET Framework 4.8 (Late-bound COM) | Version-independent 64-bit COM Add-In (`ISwAddin` `InterfaceIsIUnknown`, IID `{DA306A0D-EAC5-4406-8610-B1DA805D9270}`) with zero SOLIDWORKS interop DLL dependencies, **Design & Production** CommandManager tab, and **Barlow** right-hand Task Pane. |
| `Manual G Code Suite/` | **Standalone Windows CNC IDE** | Python 3.13 + PySide6 + NumPy + Matplotlib | Local-first 14-module CNC learning, Fanuc ISO / Haas NGC / PathPilot macro IDE, live 2D backplot with `G41`/`G42` tool-center preview, 3D stock removal simulator, keep-out collision detection, and HTML setup sheets. |
| `Inventor/Inventor DXF Export Addin/` | Autodesk Inventor 2025+ *(Archived)* | C# / .NET 8 | Original standalone Sheet-Metal Flat-Pattern DXF & V-Notch add-in (merged into `Inventor Production Suite Addin`). |
| `Inventor/Inventor Bend Sequence Addin/` | Autodesk Inventor 2025+ *(Archived)* | C# / .NET 8 | Original standalone Bend Sequence & Manufacturing Drawing Generator (merged into `Inventor Production Suite Addin`). |

---

## Unified Manufacturing & Production Modules

All three CAD suites (`Inventor`, `Fusion`, and `SOLIDWORKS`) deliver a cohesive shop-floor workflow from 3D CAD directly to laser, press brake, saw, and shipping:

1. **Batch Flat-Pattern Laser DXF Export** — Groups sheet-metal flat patterns by material and thickness with clean naming (`PartNo_Thickness_QTY_Rev.dxf`), plus V-notch processing in Inventor and `ExportToDWG2` in SOLIDWORKS.
2. **Single-Stroke Laser Etch Marker (`ETCH_MARK`)** — Injects part numbers, revisions, and `UP` orientation arrows as single-stroke vector `LINE` entities on a dedicated `ETCH_MARK` DXF layer while safely updating `$HANDSEED`. Can also batch-stamp any existing DXF folder.
3. **Press-Brake Bend Sequence & Setup Sheets** — Predicts collision-aware bend order (short/inner flanges first), recommends 8×t standard V-dies, calculates air-bending tonnage by material tensile strength, and exports Barlow HTML + `.xlsx` setup sheets (plus full manufacturing drawings in Inventor).
4. **DFM & Design Checker** — Audits assemblies and sheet-metal parts for missing flat patterns, duplicate part numbers, oversized laser blanks, tight bend radii (`R < 0.8t`), short V-die flanges, laser hole-to-thickness ratios (`Ø < t`), and hole-to-bend distortion zones.
5. **PEM Clinch & ISO Metric Hole Validator** — Verifies sheet-metal holes against PEM `S/CLS` clinch nuts, rivet-nuts, and ISO metric clearance/tap drill standards, flagging exact matches and near-misses.
6. **Drawing QC Auditor** — Checks active engineering drawings (`.idw`/`.dwg` in Inventor, `.SLDDRW` in SOLIDWORKS) for blank title-block properties and Barlow font compliance.
7. **Bulk Custom Properties & Process Routing Editor** — Spreadsheet-style WinForms/UI editor for `PartNo`, `Description`, `Finish/RAL`, `Revision`, and `ProcessRoute`, with one-click fabricated-part auto-numbering and write-back to CAD files.
8. **ECO Revision Diff & Delta DXF Exporter** — Captures `.eco.json` revision baselines, compares revisions to classify `Added`, `Removed`, `GeometryModified`, and `QtyChanged` parts, and automatically exports delta laser DXFs only for affected sheet-metal parts.
9. **Production BOM & Costing** — Exports multi-sheet Barlow Excel (`.xlsx`), `.csv`, and `.html` cost sheets covering mass, paint surface area, laser cutting time, press-brake bending, material purchasing rollups, and batch multipliers.
10. **2D Stock-Sheet Nesting** — Shelf-packing 2D sheet nesting grouped by material and thickness with 90° rotation, sheet utilization metrics, oversized-part alerts, Excel summary, and scalable SVG layout visualizations.
11. **Weldment 1D Stock-Bar Saw Nesting & Hardware Pick-List** — Optimizes 6,000 mm stock bars with saw kerf and trim allowances alongside a consolidated fastener/purchased-part pick-list.
12. **Press-Brake Capacity & V-Die Planner** — Batches bent parts by V-die, estimates shop hours, assigns press-brake fleet machines by tonnage and bed length, and flags over-capacity parts.
13. **Code-128B Barcode Shop Job Travelers** — Generates printable A4 work-order routing cards with embedded SVG Code-128B barcodes and operator/QC sign-off tables.
14. **Packing, Crating & Lifting CG Calculator** — Computes outer crate dimensions, CBM shipping volume, net/tare/gross mass, and lifting advisories (manual, forklift, or overhead crane).
15. **One-Click Revision-Stamped Release Packager** — Runs the full pipeline into a timestamped, numbered release directory (`01_Laser_DXFs` through `05_Shop_Travelers_Packing`) with an executive `00_Release_Manifest.html` summary.

---

## SolidWorks-Style Mouse Gestures, `S`-Key Quick Bar & Keyboard Shortcuts

Available in both **Autodesk Inventor 2025+** and **Autodesk Fusion**, sharing an identical **3-Tab Barlow Shortcuts Manager** and per-pixel-alpha frosted GDI+ radial wheel HUD (24 vector CAD icons, High-DPI aware, strict foreground PID / caret / WPF text-input guards so shortcuts never hijack typing in Notepad or search boxes):

- **Where to open:**
  - **Inventor 2025+:** `Design & Production` ribbon tab → **Mouse Gestures & Shortcuts**
  - **Fusion:** `DESIGN & PRODUCTION` ribbon tab → **Gestures & Shortcuts**
- **Tab 1 — Mouse Gestures (4 / 8 / 12 Directions):** Hold **Right-Click + Drag** (or switch to `Alt+Right-Click`, `Side Button X1`, `Side Button X2`, or `Middle-Click`). Pick an environment (`Sketch`, `Part`/`Design`, `Assembly`, `Drawing`), click any wedge on the live wheel, double-click any command, and click **Save & Apply Live**.
- **Tab 2 — Floating `S`-Key Quick Bar:** Press `S` (customizable) in the viewport for an environment-aware quick-action toolbar right at your cursor.
- **Tab 3 — Unified Keyboard Shortcuts:** VS Code / SolidWorks-style searchable table — double-click a row (or press `Enter`), press any key or combo (`Q`, `F3`, `Alt+F`, `Ctrl+Shift+D`), resolve conflicts in one click, clear with `Delete`/`Backspace`, and export/import `.json` profiles across workstations.

> **Note:** CAD commands execute in the active workspace context (for example, Inventor's **Direct Edit** is only active inside a Part/Sheet-Metal document or when editing a part in-place inside an assembly).

---

## Manual G-Code Studio (`Manual G Code Suite/`)

A standalone local-first Windows CNC training & macro IDE supporting **Fanuc ISO**, **Haas NGC**, and **Tormach 1100MX (PathPilot)**:

- **14 Integrated Modules:** Dashboard, 6-Level Learning Center, 3-Axis Milling & 2-Axis Turning Workbenches, Syntax-Highlighted G-Code IDE, Live 2D QPainter Backplot + 3D NumPy/Matplotlib Stock Removal, Macro Programming Studio (Fanuc Macro B, Haas, PathPilot O-words, 14 parametric projects, step-through breakpoints & variable watch), Fusion-to-Manual 3-way comparator, Graded Drawing Challenges, EV Production Program Library, Cycle-Time Optimizer, Machining Calculators, Searchable Reference, and Controller Profiles.
- **Shop-Floor Verification:** Interactive Tool Table with live `G41`/`G42` compensated tool-center preview, Mill Clamp / Lathe Chuck Jaw keep-out collision detection, and printable Barlow HTML Setup Sheet export.

See [Manual G Code Suite/README.md](Manual%20G%20Code%20Suite/README.md) for full details and safety guidelines.

---

## Quick Install & Build From Source

### Autodesk Inventor 2025+ (x64)
- **1-Click Portable Installer:** Double-click `Inventor\Inventor Production Suite Addin\Portable_Installer\Install.bat` (deploys to `%APPDATA%\Autodesk\Inventor 2025\Addins\InventorProductionSuite`).
- **Build from source (.NET 8 SDK):**
  ```powershell
  dotnet build "Inventor\Inventor Production Suite Addin\InventorProductionSuite.sln" -c Release -p:Platform=x64
  ```

### Autodesk Fusion
- **1-Click Installer:** Double-click `Fusion\Fusion Production Suite Addin\Install_Fusion.bat` (deploys to `%APPDATA%\Autodesk\Autodesk Fusion 360\API\AddIns\FusionProductionSuite`).
- In Fusion, press `Shift+S` → **Add-Ins** → select `FusionProductionSuite` → **Run** (enable *Run on Startup*).
- **Run unit tests:**
  ```powershell
  python "Fusion\Fusion Production Suite Addin\tests\test_fusion_suite.py"
  ```

### SOLIDWORKS 2020–2026 (64-bit)
- **1-Click Portable Installer:** Close SOLIDWORKS, then right-click `SolidWorks\SolidWorks Production Suite Addin\Portable_Installer\Install_SolidWorks.bat` → **Run as administrator**.
  - Copies `SolidWorksProductionSuite.dll` to `%ProgramFiles%\SolidWorksProductionSuite`.
  - Registers the 64-bit COM Add-In via `RegAsm.exe /codebase` and writes both `HKLM\SOFTWARE\SolidWorks\AddIns` and `HKCU\SOFTWARE\SolidWorks\AddInsStartup`.
- Open SOLIDWORKS — the **Design & Production** CommandManager tab and right-hand **Design & Production Suite** Task Pane load automatically (also toggleable under **Tools → Add-Ins**).
- **Build & test from source (zero NuGet / SOLIDWORKS interop DLLs required):**
  ```powershell
  dotnet build "SolidWorks\SolidWorks Production Suite Addin\SolidWorksProductionSuite.sln" -c Release -p:Platform=x64
  & "SolidWorks\SolidWorks Production Suite Addin\SolidWorksProductionSuite.Tests\bin\x64\Release\net48\SolidWorksProductionSuite.Tests.exe"
  ```
- **Troubleshooting logs:** Runtime logs are written to `%APPDATA%\SolidWorksProductionSuite\solidworks_suite.log`.

### Manual G-Code Studio (Windows)
```powershell
cd "Manual G Code Suite"
python -m venv .venv
.\.venv\Scripts\pip install -r requirements.txt
.\.venv\Scripts\python.exe main.py   # or double-click Launch_Manual_GCode_Studio.bat
.\.venv\Scripts\pytest.exe -v        # run automated test suite
```

---

## CI, Branching & Release Workflow

- **`main`** — Stable releases (see [CHANGELOG.md](CHANGELOG.md) and GitHub Releases).
- **`develop`** — Active integration branch.
- **`feat/*`, `fix/*`, `docs/*`, `chore/*`** — Short-lived branches merged via Pull Request.
- **GitHub Actions CI (`.github/workflows/ci.yml`)** — Runs on `windows-latest` for every push and PR across three jobs:
  1. **Fusion Suite:** Python 3.13 `compileall`, unit tests, manifest & Barlow typography verification.
  2. **Inventor Suite:** XML `.addin` / `.csproj` validation, Barlow typography & portable staging checks.
  3. **SOLIDWORKS Suite:** `dotnet build (Release | x64)`, automated unit tests (including `ISwAddin` COM contract & `SwConst` verification), Barlow & staging checks.
