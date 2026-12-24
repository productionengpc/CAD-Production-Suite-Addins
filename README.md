# CAD Design & Production Suite Add-ins (Autodesk Inventor 2025+, Autodesk Fusion & SOLIDWORKS 2020–2026)

Zero-dependency engineering and manufacturing automation suites for **Autodesk Inventor 2025+ (.NET 8 / C#)**, **Autodesk Fusion (Pure Python 3.14)**, and **SOLIDWORKS 2020–2026 (.NET Framework 4.8 / x64 late-bound COM)**, built for Design & Production / Sheet-Metal Fabrication Engineers. All UI dialogs, HUDs, Task Panes, HTML shop reports, drawings, and Excel (`.xlsx`) outputs use **Barlow** typography.

---

## Repository Structure

| Folder | Target CAD | Description |
|---|---|---|
| `Inventor/Inventor Production Suite Addin/` | **Autodesk Inventor 2025+** | Unified **Design & Production** ribbon suite combining Sheet-Metal Laser DXF + Etch Mark, Bend Sequence & Drawings, DFM & PEM Hole Auditors, Drawing QC Auditor, Bulk iProperties & Routing, ECO Revision Diff, Production BOM & Costing, 2D Sheet Nesting, Weldment & Hardware Kitting, Press-Brake Capacity Planner, Code-128 Barcode Shop Travelers, Packing & Lifting CG, One-Click Release Packager, and SolidWorks-style 4/8/12-Direction Mouse Gestures + `S`-Key Quick Bar + Custom Keyboard Shortcuts. |
| `Fusion/Fusion Production Suite Addin/` | **Autodesk Fusion** | Pure-Python **DESIGN & PRODUCTION** tab add-in mirroring the full production workflow (Batch DXF + Laser Etch, Bend Setup Sheets, DFM & PEM Audit, Bulk Properties, ECO Diff, Production BOM & Costing, 2D Nesting, Weldment/Hardware Kitting, Press-Brake Planner, Barcode Travelers, Packing/CG, One-Click Release Pack) plus zero-GIL native GDI+ SolidWorks 4/8/12-Direction Mouse Gestures, Floating `S`-Key Quick Bar, and Custom Keyboard Shortcuts. |
| `SolidWorks/SolidWorks Production Suite Addin/` | **SOLIDWORKS 2020–2026 (x64)** | Version-independent late-bound 64-bit COM Add-In (`ISwAddin` IID `{DA306A0D-EAC5-4406-8610-B1DA805D9270}`) with a **Design & Production** CommandManager tab + **Barlow** Task Pane delivering all 14 fabrication modules: Sheet-Metal Batch Flat-Pattern DXF (`ExportToDWG2`), Single-Stroke Laser Etch (`ETCH_MARK`), Press-Brake Bend Sequence & Setup Sheets, DFM Checker, PEM/ISO Hole Validator, Drawing QC Auditor (`.SLDDRW`), Bulk Custom Properties Editor, ECO Revision Diff & Delta DXFs, Production BOM & Costing, 2D Sheet Nesting (SVG + Excel), Weldment 1D 6000 mm Stock-Bar Saw Nesting & Hardware Pick-List, Press-Brake Capacity Planner, Code-128B Barcode Shop Job Travelers, Packing/Crating & Lifting CG Calculator, and One-Click Release Packager. |
| `Manual G Code Suite/` | **Standalone Windows CNC IDE** | Local-first Python + PySide6 CNC training, Fanuc/Haas/PathPilot macro IDE, live 2D/3D backplot & stock removal simulator styled with **Barlow** typography. |
| `Inventor/Inventor DXF Export Addin/` | **Autodesk Inventor 2025+** | Original standalone Sheet-Metal Flat Pattern DXF Export & V-Notch add-in (archived reference; merged into `Inventor/Inventor Production Suite Addin`). |
| `Inventor/Inventor Bend Sequence Addin/` | **Autodesk Inventor 2025+** | Original standalone Sheet-Metal Bend Sequence & Drawing Generator add-in (archived reference; merged into `Inventor/Inventor Production Suite Addin`). |

---

## SolidWorks-Style Mouse Gestures, `S`-Key Quick Bar & Keyboard Shortcuts

Both **Inventor 2025+** and **Autodesk Fusion** share the same **3-Tab Barlow Shortcuts Manager** and identical frosted per-pixel-alpha GDI+ radial wheel HUD (24 vector CAD icons, High-DPI aware, zero lag).

### Where to Open It
- **Autodesk Inventor 2025+:** **Design & Production** ribbon tab → **Mouse Gestures & Shortcuts**
- **Autodesk Fusion:** **DESIGN & PRODUCTION** ribbon tab → **Gestures & Shortcuts**

### Tab 1 — Mouse Gestures (4 / 8 / 12 Directions)
1. Hold **Right-Click + Drag** in the viewport (or switch trigger to `Alt + Right-Click`, `Side Button X1`, `Side Button X2`, or `Middle-Click`).
2. To customize any direction: choose **Env** (`Sketch`, `Part`/`Design`, `Assembly`, `Drawing`), **click any wedge on the live wheel**, search and double-click any CAD or Production Suite command, and click **Save & Apply Live**.

### Tab 2 — SolidWorks `S`-Key Quick Bar
- Press **`S`** (or customize the activation hotkey) in the viewport to open a floating **Barlow** quick-action toolbar right at your cursor for the active environment.
- Add, remove, or reorder buttons per environment (`Sketch`, `Part`/`Design`, `Assembly`, `Drawing`).

### Tab 3 — Custom Keyboard Shortcuts (Any Key → Any Feature)
Uses a fast **VS Code / SolidWorks unified searchable table** in both Inventor and Fusion:
1. Ensure **Enable Keyboard Shortcuts** is checked.
2. Type the feature name in **Search** (e.g., `Direct Edit`, `Fillet`, `Flange`, `Extrude`, `Measure`, `Batch DXF`).
3. **Double-click the row** *(or press `Enter`)* → a centered **Press Key** popup appears → press **any single key or combo** (`Q`, `F3`, `Alt+F`, `Ctrl+Shift+D`, etc.).
   - **Conflict check:** Automatically warns if that key is already assigned to another feature and offers one-click reassignment.
   - **Clear a shortcut:** Press `Delete` or `Backspace` on any selected row (or inside the key prompt).
   - **Assigned Only (N):** Toggle to view only your active shortcuts at a glance.
   - **Backup / Share:** Use **Export Profile (.json)** / **Import Profile (.json)** to copy your shortcuts across workstations.
4. Click **Save & Apply Live** — activates immediately with no restart required.

> **Tip — Environment-Specific CAD Commands:** Shortcuts execute the underlying CAD command in the active workspace. Some CAD features are only enabled by Inventor/Fusion in their matching environment — for example, **Direct Edit (`PartDirectCmd`)** in Inventor is only active inside a **Part / Sheet Metal (`.ipt`)** document or when **in-place editing a part** inside an assembly (it is disabled at the top-level `.iam` Assembly level).

---

## Quick Install

### Autodesk Inventor 2025+
- **Ready-to-run portable installer:** Double-click `Inventor\Inventor Production Suite Addin\Portable_Installer\Install.bat` (deploys to `%APPDATA%\Autodesk\Inventor 2025\Addins\InventorProductionSuite`).
- **Build from source:** Requires .NET 8 SDK (`dotnet build "Inventor\Inventor Production Suite Addin\InventorProductionSuite.sln" -c Release -p:Platform=x64`).

### Autodesk Fusion
- Double-click `Fusion\Fusion Production Suite Addin\Install_Fusion.bat` (deploys to `%APPDATA%\Autodesk\Autodesk Fusion 360\API\AddIns\FusionProductionSuite`), then open Fusion (`Shift+S` → **Add-Ins** → `FusionProductionSuite` → **Run**).

### SOLIDWORKS 2020–2026 (64-bit)
- **Ready-to-run 1-click portable installer:** Right-click `SolidWorks\SolidWorks Production Suite Addin\Portable_Installer\Install_SolidWorks.bat` → **Run as administrator** (copies `SolidWorksProductionSuite.dll` to `%ProgramFiles%\SolidWorksProductionSuite` and registers 64-bit COM + `HKLM\SOFTWARE\SolidWorks\AddIns` via `RegAsm.exe /codebase`).
- Open SOLIDWORKS → **Tools → Add-Ins** → enable **Design & Production Suite** (adds both the **Design & Production** CommandManager tab and the right-hand **Barlow Task Pane**).
- **Build from source:** `dotnet build "SolidWorks\SolidWorks Production Suite Addin\SolidWorksProductionSuite.sln" -c Release -p:Platform=x64` (zero NuGet / SOLIDWORKS interop DLLs required).

---

## Branching & Version Control
- **`main`**: Stable, tagged releases (see [CHANGELOG.md](CHANGELOG.md) and GitHub Releases).
- **`develop`**: Active integration branch verified by **GitHub Actions CI** (`.github/workflows/ci.yml`).
- **`feat/*`, `fix/*`, `docs/*`, `chore/*`**: Short-lived branches merged via Pull Request after CI passes.
