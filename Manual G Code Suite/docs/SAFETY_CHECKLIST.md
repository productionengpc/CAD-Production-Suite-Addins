# Pre-Machine CNC Safety Verification Checklist

**Manual G-Code Studio is an educational, training, and offline verification tool. Simulation NEVER guarantees safety on a real CNC machine.**

Before running any manually written, macro-generated, or CAM-exported program on a real machine, verify:

1. **Machine Manual & Controller Configuration**: Confirm all G-codes, M-codes, canned cycles, dwell units (`G04 P` milliseconds on Fanuc vs seconds on PathPilot), and macro options are enabled on the exact machine.
2. **Approved Postprocessor & Dialect**: Never run a Fanuc program unchanged on Haas or Tormach PathPilot (or vice versa).
3. **Work Offsets (WCS)**: Verify `G54`–`G59` / `G154` / `G59.x` datum locations directly on the part/fixture.
4. **Tool Offsets**: Confirm every tool number (`T`), length offset (`H`), and diameter/wear offset (`D`) matches the physical tool table.
5. **Workholding & Clearance**: Verify clamps, vise jaws, chuck jaws, tailstock, and fixture bolts against retract planes (`G98`/`G99`, `G28`/`G30`/`G53`).
6. **Tool Specs & Cutting Parameters**: Confirm RPM, surface speed (`G96` with `G50` clamp on lathe), feedrate, and coolant against tooling manufacturer data and machine limits.
7. **Machine Travel Limits**: Verify program X/Y/Z extents stay inside soft/hard machine limits.
8. **Dry-Run & Setup Procedure**: Run graphics check on the controller, air-cut above the part (or Z-shift), use Single Block + reduced Rapid Override (5–25%), and keep a hand on Feed Hold / E-Stop on first article.
