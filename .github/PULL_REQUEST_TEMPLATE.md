## Summary
<!-- Briefly describe what this PR adds, fixes, or improves -->

## Target Suite(s)
- [ ] Autodesk Inventor 2025+ (`Inventor Production Suite Addin`)
- [ ] Autodesk Fusion (`Fusion Production Suite Addin`)
- [ ] Repository / Tooling / Docs

## Verification Checklist
- [ ] **Barlow Typography:** All new/modified UI dialogs, HUDs, HTML reports, drawings, and `.xlsx` outputs use **Barlow**.
- [ ] **Zero External Dependencies:** No NuGet or pip third-party dependencies added.
- [ ] **Inventor Build & Tests** *(if Inventor touched)*: `Release | x64` built with 0 warnings/errors, `InventorProductionSuite.Tests` passed, and `Portable_Installer/AddinFiles` + `%APPDATA%` updated.
- [ ] **Fusion Tests** *(if Fusion touched)*: `compileall` & `tests/test_fusion_suite.py` passed, and `%APPDATA%` AddIns folder updated.
- [ ] **Changelog:** Updated `CHANGELOG.md` under `[Unreleased]`.
