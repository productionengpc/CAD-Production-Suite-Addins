# Workspace Rules — CAD Production Suite Add-ins

- **Always Push to GitHub:** After completing, building, and verifying any code changes in this workspace, always stage, commit with a clear message, and push to `origin/main` (`https://github.com/productionengpc/CAD-Production-Suite-Addins`).
- **Barlow Typography Everywhere:** All UI dialogs, radial overlays, drawings, HTML reports, and Excel (`.xlsx`) workbooks across both **Autodesk Inventor 2025+** and **Autodesk Fusion** add-ins must use the **Barlow** font.
- **Zero External Dependencies:** Keep both suites self-contained (pure .NET 8 + Inventor COM interop for Inventor; pure standard-library Python + Win32/GDI+ for Fusion).
- **Keep Deployed Copies in Sync:** After building/testing changes, update the deployed add-in folders (`%APPDATA%\Autodesk\Inventor 2025\Addins\InventorProductionSuite` and `%APPDATA%\Autodesk\Autodesk Fusion 360\API\AddIns\FusionProductionSuite`) and `Inventor Production Suite Addin\Portable_Installer\AddinFiles`.
- **Preserve Original Standalone Add-ins:** Keep `Inventor DXF Export Addin` and `Inventor Bend Sequence Addin` untouched unless explicitly requested.
