# Manual G-Code Studio — Architecture (13-Phase Modular Design)

## Design Principles
- **Local-first & Offline**: PySide6 desktop app with local JSON settings (`~/.manual_gcode_studio/settings.json`).
- **Strict Separation of Concerns**: UI views never embed parsing, simulation, or controller dialect rules.
- **Extensible Controller Profiles**: Adding a new CNC controller (e.g., Siemens Sinumerik, Mazak, Okuma) requires only registering a new `ControllerProfile` instance in `ControllerRegistry` — zero rewrites.
- **Accuracy & Safety First**: Simulation and educational profiles never claim to guarantee real-machine safety.

## Package Layout (`src/manual_gcode_studio/`)
| Package | Target Phase | Responsibility |
|---|---|---|
| `core/` | Phase 1 | Domain models (`MachineType`, `UnitSystem`, `AppSettings`), atomic JSON `SettingsManager`, Metric/Imperial conversion helpers |
| `controllers/` | Phase 1 (expanded in 11 & 13) | Separate `ControllerProfile` definitions for **Fanuc ISO**, **Haas NGC**, and **Tormach 1100MX (PathPilot)** + `ControllerRegistry` |
| `ui/` | Phase 1 (expanded each phase) | Dark industrial QSS theme (`Barlow` font), `MainWindow` shell, Dashboard, Controller Settings inspector, and upcoming module views |
| `parser/` | Phase 3 | Controller-aware G-code tokenizer, parser, and syntax validator |
| `execution/` | Phase 3 | Modal machine state machine, coordinate tracking, and safety/collision diagnostics |
| `toolpath/` & `sim2d/` | Phase 4 | Interpreted motion segment generator and live 2D toolpath backplot with step playback |
| `curriculum/` | Phase 5 & 8 | 6-level curriculum, Fusion-to-Manual module, G/M reference, and EV-manufacturing Program Library |
| `challenges/` | Phase 7 | Dimensioned drawing challenges graded on simulated geometry and datums |
| `macros/` | Phase 9 | Fanuc Custom Macro B, Haas, and PathPilot O-word interpreter, debugger, watch window, and 14 parametric projects |
| `optimization/` | Phase 10 | Cycle-time analysis, Program A vs B comparison, and machining calculators |
| `sim3d/` | Phase 12 | Interpreted 3D milling and turning stock-removal engine |
