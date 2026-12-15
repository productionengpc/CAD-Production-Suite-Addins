# CAD Design & Production Suite Add-ins (Autodesk Inventor 2025+ & Autodesk Fusion)

Zero-dependency engineering and manufacturing automation suites for **Autodesk Inventor 2025+ (.NET 8 / C#)** and **Autodesk Fusion (Pure Python 3.14)**, built for Design & Production / Sheet-Metal Fabrication Engineers. All UI dialogs, HUDs, HTML shop reports, drawings, and Excel (`.xlsx`) outputs use **Barlow** typography.

---

## Repository Structure

| Folder | Target CAD | Description |
|---|---|---|
| `Inventor Production Suite Addin/` | **Autodesk Inventor 2025+** | Unified **Design & Production** ribbon suite combining Sheet-Metal Laser DXF + Etch Mark, Bend Sequence & Drawings, DFM & PEM Hole Auditors, Drawing QC Auditor, Bulk iProperties & Routing, ECO Revision Diff, Production BOM & Costing, 2D Sheet Nesting, Weldment & Hardware Kitting, Press-Brake Capacity Planner, Code-128 Barcode Shop Travelers, Packing & Lifting CG, One-Click Release Packager, and SolidWorks-style 4/8/12-Direction Mouse Gestures + `S`-Key Quick Bar + Keyboard Shortcuts. |
| `Fusion Production Suite Addin/` | **Autodesk Fusion** | Pure-Python **DESIGN & PRODUCTION** tab add-in mirroring the full production workflow (Batch DXF + Laser Etch, Bend Setup Sheets, DFM & PEM Audit, Bulk Properties, ECO Diff, Production BOM & Costing, 2D Nesting, Weldment/Hardware Kitting, Press-Brake Planner, Barcode Travelers, Packing/CG, One-Click Release Pack) plus zero-GIL GDI+ SolidWorks 4/8/12-Direction Mouse Gestures and a visual click-the-wheel customizer. |
| `Inventor DXF Export Addin/` | **Autodesk Inventor 2025+** | Original standalone Sheet-Metal Flat Pattern DXF Export & V-Notch add-in (archived reference; merged into `Inventor Production Suite Addin`). |
| `Inventor Bend Sequence Addin/` | **Autodesk Inventor 2025+** | Original standalone Sheet-Metal Bend Sequence & Drawing Generator add-in (archived reference; merged into `Inventor Production Suite Addin`). |

---

## Quick Install

### Autodesk Inventor 2025+
- **Ready-to-run portable installer:** Double-click `Inventor Production Suite Addin\Portable_Installer\Install.bat` (deploys to `%APPDATA%\Autodesk\Inventor 2025\Addins\InventorProductionSuite`).
- **Build from source:** Requires .NET 8 SDK (`dotnet build "Inventor Production Suite Addin\InventorProductionSuite.sln" -c Release -p:Platform=x64`).

### Autodesk Fusion
- Double-click `Fusion Production Suite Addin\Install_Fusion.bat` (deploys to `%APPDATA%\Autodesk\Autodesk Fusion 360\API\AddIns\FusionProductionSuite`), then open Fusion (`Shift+S` → **Add-Ins** → `FusionProductionSuite` → **Run**).
