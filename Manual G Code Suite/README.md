# Manual G-Code Studio (v1.1.0 — Complete 13-Phase Suite)

A local-first Windows desktop application (**Python 3.13 + PySide6 + NumPy + Matplotlib**, dark industrial **Barlow** theme) built for production engineers transitioning from **Autodesk Fusion CAM** to hand-written **Fanuc ISO**, **Haas NGC**, and **Tormach 1100MX (PathPilot)** G-code and parametric macro programming.

## What's New in v1.1.0
- **Interactive Tool Table & True `G41`/`G42` Offset Preview**: Live dashed violet compensated tool-center path rendered directly on the 2D Backplot (Mill cutter radius + wear & Lathe nose radius).
- **Fixture Clamp & Chuck Jaw Keep-Out Collision Detection**: Configurable keep-out zones drawn as hazard boxes on the 2D backplot with automatic `FIXTURE_COLLISION` / `CHUCK_COLLISION` error diagnostics.
- **Step-Through Macro Breakpoints**: Set a breakpoint line in the Macro IDE, step line-by-line, or continue to breakpoint with live variable watch snapshots.
- **Operator-Ready Setup Sheet Exporter**: 1-click Barlow-styled printable HTML setup sheet with tool list, extents, estimated cycle time, diagnostics, and mandatory safety sign-off checklist.
- **Standalone Windows `.exe` Builder**: Run `build_exe.bat` to package a distributable Windows executable via PyInstaller.

## All 14 Integrated Modules
1. **Dashboard** — Active controller/machine/units summary, mandatory pre-machine safety banner, 13-phase status tracker, and controller compatibility warnings.
2. **Learning Center** — 6-level structured curriculum (Fundamentals → Basic/Intermediate/Advanced Milling → Turning → Production) with annotated G-code, knowledge checks, and 1-click simulator loading.
3. **Milling** — 3-axis milling templates (Facing, G41 Contour, Helical Bore, G83 Peck Drill + G84 Rigid Tap).
4. **Turning** — 2-axis lathe templates (Facing & Taper, G71/G70 Rough+Finish, G74 Peck Drill + G76 Threading).
5. **G-code Editor** — Industrial IDE with Fanuc/Haas/PathPilot + Macro syntax highlighting, line numbers, error & active-line highlights, auto-indent, toggle comment, Find & Replace, `.NC`/`.TAP`/`.TXT` load/save, and unified-diff Program Comparison.
6. **CNC Simulator** — Live **2D Backplot** (XY / XZ / 3D Iso Mill & XZ Lathe with Play/Pause/Stop/Reset/Step/Speed) + **3D Stock Removal** (interpreted numpy heightfield mill stock & revolved lathe stock).
7. **Macro Programming** — Fanuc Custom Macro B, Haas, and PathPilot O-word interpreter & debugger with Variable Watch, Execution Trace, Expanded G-Code output, and **14 Parametric Macro Projects** with live input controls.
8. **Fusion to Manual** — 3-way Fusion CAM vs Manual vs Macro comparison + `.NC` file importer with line-by-line postprocessor decoder.
9. **Drawing Challenges** — Dimensioned blueprint drawings graded directly on interpreted toolpath geometry, datums, and safety.
10. **Program Library** — EV motorcycle production templates (6061-T6, 7075-T6, 4140 steel — milling & turning) with estimated simulated cycle times.
11. **Production Optimization** — Program A vs B cycle-time, rapid-ratio, high-retract, and tool-change analyzer with concrete suggestions.
12. **Calculators** — Milling Speeds/Feeds/MRR, Lathe CSS (`G50`/`G96`), Rigid Tapping (`G84`), and Manual Cycle-Time Estimator (`G21`/`G20` aware).
13. **G-code Reference** — Searchable controller-aware G-code, M-code, and Macro reference.
14. **Controller Settings** — Separate, extensible profiles for **Fanuc ISO**, **Haas NGC**, and **Tormach 1100MX (PathPilot)** with explicit supported/unsupported commands, syntax differences, and system variable maps.

## Run & Test Instructions (Windows)
```powershell
# Launch the desktop application
.\.venv\Scripts\python.exe main.py
# Or double-click:
Launch_Manual_GCode_Studio.bat

# Run the full automated test suite
.\.venv\Scripts\pytest.exe -v
```

## Safety Notice
See [docs/SAFETY_CHECKLIST.md](docs/SAFETY_CHECKLIST.md). Simulation and educational profiles **never** guarantee real-machine safety. Always verify against the machine manual, controller parameters, offsets, workholding, travel limits, and single-block dry-run procedures before cutting metal.
