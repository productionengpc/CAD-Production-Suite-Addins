"""Unit tests for FusionProductionSuite (executed directly with Autodesk Fusion's embedded Python)."""
from __future__ import annotations
import os
import sys
import tempfile
import unittest
import zipfile

SUITE_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "FusionProductionSuite"))
if SUITE_DIR not in sys.path:
    sys.path.insert(0, SUITE_DIR)

from core.fusion_scanner import BendInfo, HoleInfo, ScannedComponent, classify_component
from core.icon_generator import ensure_all_icons
from core.suite_core import SuiteSettings, build_thickness_folder_name, format_thickness_tag
from core.xlsx_writer import SimpleXlsxWorkbook
from modules.bend_setup_module import export_bend_setup_sheet_html
from modules.bom_cost_module import build_bom_report, export_bom_outputs
from modules.dfm_pem_module import export_dfm_reports, run_dfm_audit, run_pem_hole_audit
from modules.dxf_etch_module import apply_etch_to_dxf_content, build_dxf_filename, build_dxf_subfolder, format_etch_text
from modules.dxf_vnotch_module import process_dxf_content
from modules.eco_module import capture_snapshot, compare_snapshots
from modules.kitting_module import build_press_brake_plan, build_weldment_kitting
from modules.nesting_module import export_nesting_outputs, run_2d_nesting
from modules.packing_cg_module import compute_packing_cg, export_packing_cg_outputs
from modules.sw_gestures_fusion import compute_sector_index, default_fusion_gesture_profile
from modules.traveler_module import export_shop_travelers_html, render_code128_svg


class FusionProductionSuiteTests(unittest.TestCase):
    def test_xlsx_writer_valid_zip(self):
        with tempfile.TemporaryDirectory() as d:
            p = os.path.join(d, "test.xlsx")
            wb = SimpleXlsxWorkbook()
            s = wb.add_sheet("BOM")
            s.set_headers("Item", "Qty", "Cost")
            s.add_row("Bracket", 4, 12.5)
            s.add_total_row("TOTAL", 4, 12.5)
            wb.save(p)
            self.assertTrue(os.path.exists(p))
            with zipfile.ZipFile(p) as zf:
                names = set(zf.namelist())
                self.assertIn("[Content_Types].xml", names)
                self.assertIn("xl/workbook.xml", names)
                self.assertIn("xl/worksheets/sheet1.xml", names)

    def test_icon_generator(self):
        with tempfile.TemporaryDirectory() as d:
            ensure_all_icons(d)
            self.assertTrue(os.path.exists(os.path.join(d, "release", "32x32.png")))
            self.assertTrue(os.path.exists(os.path.join(d, "gestures", "16x16.png")))
            self.assertTrue(os.path.exists(os.path.join(d, "group_thk", "32x32.png")))
            self.assertTrue(os.path.exists(os.path.join(d, "step", "32x32.png")))
            self.assertTrue(os.path.exists(os.path.join(d, "settings", "32x32.png")))

    def test_classifier(self):
        self.assertEqual(classify_component(True, "Bracket"), "SheetMetal")
        self.assertEqual(classify_component(False, "RHS 50x50 Frame"), "TubeOrFrame")
        self.assertEqual(classify_component(False, "ISO 4762 M6 Bolt"), "HardwareFastener")
        self.assertEqual(classify_component(False, "SpindleBlock"), "MachinedOrSolid")

    def test_dxf_etch_marker(self):
        dxf = "\r\n".join([
            "0","SECTION","2","HEADER","9","$HANDSEED","5","100","0","ENDSEC",
            "0","SECTION","2","ENTITIES",
            "0","LINE","5","50","8","0","10","0","20","0","11","200","21","100",
            "0","ENDSEC","0","EOF",
        ])
        lbl = format_etch_text("{PartNumber} {Rev}", "P-101", "Cover", "REV A", 2.0, 2)
        self.assertEqual(lbl, "P-101 REV A")
        updated, ok, count = apply_etch_to_dxf_content(dxf, lbl)
        self.assertTrue(ok)
        self.assertGreater(count, 20)
        self.assertIn("ETCH_MARK", updated)

    def test_dfm_and_pem_and_bend_setup(self):
        settings = SuiteSettings()
        comps = [
            ScannedComponent("1", "BadPanel", "DUP-1", category="SheetMetal", material="Mild Steel",
                             thickness_mm=3.0, blank_length_mm=2600, blank_width_mm=200, has_flat_pattern=True,
                             holes=[HoleInfo(2.0), HoleInfo(8.75), HoleInfo(8.20)],
                             bends=[BendInfo(1, 200, 90, 3.0, "UP", 6.0)], bend_count=1),
            ScannedComponent("2", "Other", "DUP-1", category="MachinedOrSolid", material="Generic"),
        ]
        rep = run_dfm_audit("Asm", comps, settings)
        rules = {i.rule for i in rep.issues}
        self.assertTrue({"ENG-01", "ENG-02", "SM-02", "SM-04", "SM-06"}.issubset(rules))
        with tempfile.TemporaryDirectory() as d:
            export_dfm_reports(rep, os.path.join(d, "dfm.xlsx"), os.path.join(d, "dfm.html"))
            total_h, flagged = run_pem_hole_audit("Asm", comps, os.path.join(d, "pem.xlsx"), os.path.join(d, "pem.html"))
            self.assertEqual(total_h, 3)
            self.assertGreaterEqual(flagged, 1)
            n_sm = export_bend_setup_sheet_html("Asm", comps, settings, os.path.join(d, "bend.html"))
            self.assertEqual(n_sm, 1)

    def test_bom_nesting_kitting_brake_travelers_packing_eco(self):
        settings = SuiteSettings()
        comps = [
            ScannedComponent("1", "Side", "P-01", category="SheetMetal", material="Mild Steel", quantity=4,
                             mass_kg=4.0, surface_area_sqm=0.8, thickness_mm=2.0, blank_length_mm=900, blank_width_mm=450,
                             cut_perimeter_mm=2800, pierce_count=4, bend_count=2, has_flat_pattern=True,
                             finish="Powder Coat", bends=[BendInfo(1, 450, 90, 2.0), BendInfo(2, 450, 90, 2.0)]),
            ScannedComponent("2", "Post", "T-01", category="TubeOrFrame", material="Mild Steel", quantity=4,
                             mass_kg=8.0, frame_profile="RHS 50x50x3", frame_cut_length_mm=2100),
            ScannedComponent("3", "M6_Bolt", "HW-01", category="HardwareFastener", quantity=12, mass_kg=0.01),
        ]
        with tempfile.TemporaryDirectory() as d:
            bom = build_bom_report("Frame", comps, settings, batch=2)
            self.assertGreater(bom.grand_total_cost, 0)
            export_bom_outputs(bom, os.path.join(d, "b.xlsx"), os.path.join(d, "b.csv"), os.path.join(d, "b.html"))

            nest = run_2d_nesting("Frame", comps, settings, batch=2)
            self.assertEqual(nest.total_parts, 8)
            self.assertGreaterEqual(nest.total_sheets, 2)
            export_nesting_outputs(nest, os.path.join(d, "n.xlsx"), os.path.join(d, "n.html"))

            bars, hw = build_weldment_kitting("Frame", comps, settings, 1, os.path.join(d, "k.xlsx"), os.path.join(d, "k.html"))
            self.assertEqual(bars, 2)  # 4 * 2100mm -> 2 bars of 6000mm
            self.assertEqual(hw, 12)

            parts, hrs, over = build_press_brake_plan("Frame", comps, settings, 2, os.path.join(d, "pb.xlsx"), os.path.join(d, "pb.html"))
            self.assertEqual(parts, 1)
            self.assertGreater(hrs, 0)
            self.assertEqual(over, 0)

            svg = render_code128_svg("WO-100-P01")
            self.assertIn("<svg", svg)
            cnt = export_shop_travelers_html("Frame", comps, os.path.join(d, "t.html"), wo_number="WO-100")
            self.assertEqual(cnt, 2)

            pack = compute_packing_cg("Frame", 1000, 600, 1800, 250, 220, 10, -50, settings)
            self.assertTrue(pack.unbalanced)
            export_packing_cg_outputs(pack, os.path.join(d, "p.xlsx"), os.path.join(d, "p.html"))

            s1 = capture_snapshot("Frame", "REV A", comps)
            comps[0].blank_length_mm = 950
            s2 = capture_snapshot("Frame", "REV B", comps)
            diff = compare_snapshots(s1, s2)
            self.assertTrue(any(r["status"] == "GeometryModified" for r in diff))

    def test_sw_12dir_gestures_math(self):
        self.assertEqual(compute_sector_index(4, -4, 12, 18), -1)
        self.assertEqual(compute_sector_index(0, -80, 12, 18), 0)   # 12:00
        self.assertEqual(compute_sector_index(80, 0, 12, 18), 3)    # 3:00
        self.assertEqual(compute_sector_index(0, 80, 12, 18), 6)    # 6:00
        self.assertEqual(compute_sector_index(-80, 0, 12, 18), 9)   # 9:00
        prof = default_fusion_gesture_profile()
        self.assertEqual(len(prof["gestures"]["Sketch"]), 12)
        self.assertEqual(prof["gestures"]["Sketch"][0]["label"], "Circle")
        self.assertEqual(prof["gestures"]["Design"][0]["label"], "Flange")
        self.assertEqual(prof["gestures"]["Assembly"][3]["label"], "Mate/Joint")

    def test_vnotch_and_thickness_grouping_parity(self):
        self.assertEqual(format_thickness_tag(2.0), "2mm")
        self.assertEqual(format_thickness_tag(1.5), "1.5mm")
        self.assertEqual(build_thickness_folder_name(2.0), "2mm Bracket")

        dxf = "\r\n".join([
            "0","SECTION","2","HEADER","9","$HANDSEED","5","600","0","ENDSEC",
            "0","SECTION","2","ENTITIES",
            "0","LINE","5","501","8","0","10","0","20","0","30","0","11","100","21","0","31","0",
            "0","LINE","5","502","8","0","10","100","20","0","30","0","11","100","21","240","31","0",
            "0","LINE","5","503","8","0","10","100","20","240","30","0","11","0","21","240","31","0",
            "0","LINE","5","504","8","0","10","0","20","240","30","0","11","0","21","0","31","0",
            "0","LINE","5","505","8","0","10","0","20","0","30","0","11","100","21","0","31","0",
            "0","LINE","5","506","8","BEND_LINES","62","3","10","0","20","120","30","0","11","100","21","120","31","0",
            "0","ENDSEC","0","EOF",
        ])

        for shape in ("Triangle", "Circle", "U-Slot", "Rectangle"):
            st = SuiteSettings(
                enable_notches=True,
                notch_shape=shape,
                auto_notch_size_by_thickness=True,
                include_bend_lines=False,
                orient_longest_side_horizontal=True,
                remove_duplicate_edges=True,
            )
            out_dxf, stats = process_dxf_content(dxf, 2.0, st)
            self.assertEqual(stats["notches_inserted"], 2, f"Expected 2 notches for {shape}")
            self.assertEqual(stats["duplicates_removed"], 1)
            self.assertTrue(stats["rotated_horizontal"])
            self.assertNotIn("BEND_LINES", out_dxf)

        sc = ScannedComponent("1", "BracketA", "P-1", category="SheetMetal", material="Mild Steel", thickness_mm=2.0, quantity=4)
        st2 = SuiteSettings(thickness_as_prefix=True, append_quantity_to_filename=True, sort_into_thickness_subfolders=True, sort_into_material_subfolders=False)
        self.assertEqual(build_dxf_filename(sc, st2, "REV A", 4), "2mm_BracketA_Qty4_REV A.dxf")
        self.assertEqual(build_dxf_subfolder(sc, st2), "2mm")


if __name__ == "__main__":
    unittest.main(verbosity=2)
