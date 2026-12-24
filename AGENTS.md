# Workspace Rules — CAD Production Suite Add-ins

- **GitHub Version Control & Branching Workflow (`https://github.com/productionengpc/CAD-Production-Suite-Addins`):**
  - **`main`**: Always stable, release-ready code. Every milestone release is tagged with Semantic Versioning (`vX.Y.Z`) and published as a GitHub Release with `CHANGELOG.md` notes.
  - **`develop`**: Active integration branch for ongoing work. Keep `develop` synced with `main` after releases.
  - **Feature / Fix Branches**: For any non-trivial feature or bug fix, create a short-lived branch (`feat/<topic>`, `fix/<topic>`, or `chore/<topic>`) off `develop` (or `main` for urgent hotfixes), push the branch, verify CI (`CAD Production Suite CI`) passes, merge cleanly via PR (`gh pr create` / `gh pr merge --delete-branch`) or clean merge into `develop` / `main`, and push updates to `origin`.
  - **Always Push Verified Changes:** After completing, building, and verifying any code changes in this workspace, always update `CHANGELOG.md`, commit with a clear conventional message (`feat:`, `fix:`, `chore:`, `docs:`), and push to GitHub.
- **Barlow Typography Everywhere:** All UI dialogs, radial overlays, Task Panes, drawings, HTML reports, and Excel (`.xlsx`) workbooks across **Autodesk Inventor 2025+**, **Autodesk Fusion**, and **SOLIDWORKS 2020–2026** add-ins must use the **Barlow** font.
- **Zero External Dependencies:** Keep all three suites self-contained (pure .NET 8 + Inventor COM interop for Inventor; pure standard-library Python + Win32/GDI+ for Fusion; pure .NET Framework 4.8 + late-bound 64-bit COM for SOLIDWORKS).
- **Keep Deployed Copies in Sync:** After building/testing changes, update the deployed add-in folders (`%APPDATA%\Autodesk\Inventor 2025\Addins\InventorProductionSuite` and `%APPDATA%\Autodesk\Autodesk Fusion 360\API\AddIns\FusionProductionSuite`), `Inventor\Inventor Production Suite Addin\Portable_Installer\AddinFiles`, and `SolidWorks\SolidWorks Production Suite Addin\Portable_Installer\AddinFiles`.
- **Preserve Original Standalone Add-ins:** Keep `Inventor\Inventor DXF Export Addin` and `Inventor\Inventor Bend Sequence Addin` untouched unless explicitly requested.
