using System.Globalization;
using System.Text;
using SheetMetalDxfAddin;

namespace SheetMetalDxfAddin.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static int Main()
    {
        Console.WriteLine("=== SheetMetalDxfAddin Unit Tests ===");
        Console.WriteLine();

        Run("1. Triangle (V-Notch) on straight edges", TestTriangleNotch);
        Run("2. Circle (Semicircle) notch with +-1.0 bulge", TestCircleNotch);
        Run("3. U-Slot (Rounded) notch with straight sides + +-1.0 bulge", TestUSlotNotch);
        Run("4. Rectangle (Square) notch", TestRectangleNotch);
        Run("5. Curved arc bend-relief notch", TestCurvedArcBendReliefNotch);
        Run("6. 0.15 mm gap closing (bridges without jumping to adjacent loop)", TestGapClosing015mm);
        Run("7. 0.55 mm gap closing (progressive 1.00 mm tier)", TestGapClosing055mm);
        Run("8. Layer '0' outer profiles remapped to IV_OUTER_PROFILE", TestLayerZeroOuterProfile);
        Run("9. Heavy 2D POLYLINE/VERTEX/SEQEND with bulges -> LWPOLYLINE", TestHeavy2DPolylineConversion);
        Run("10. $HANDSEED validity & unique hex handles", TestHandseedValidity);
        Run("11. Flat bounding box calculation (arcs, circles, inch units)", TestBoundingBoxAndUnits);
        Run("12. IncludeBendLines option & SkippedEndpoints detection", TestKeepBendLinesAndSkippedEndpoints);
        Run("13. Filename thickness placement (Prefix vs Suffix + QTY)", TestFilenameThicknessPlacement);
        Run("14. Live DXF preview geometry parser (arcs, circles, ghost bends & focus points)", TestDxfPreviewGeometryParser);
        Run("15. Laser metrics (pierces, cut length) & small-hole/open-loop warnings", TestLaserMetricsAndWarnings);
        Run("16. Auto-orient longest side horizontal (90 deg CCW + rebase + preview alignment)", TestOrientLongestSideHorizontal);
        Run("17. Laser CAM ACI layer color codes (62: Outer=7, Interior=4, Bend=2/6)", TestLaserLayerAciColors);
        Run("18. Auto notch sizing by thickness tiers", TestAutoNotchSizingByThickness);
        Run("19. PictureDispConverter COM IPictureDisp creation (16x16 & 32x32)", TestPictureDispConverter);
        Run("20. Model Browser thickness Bracket folder naming & group icon", TestThicknessBracketFolderHelper);
        Run("21. Export folder naming ('<thickness> DXF FILES' + no double-nesting)", TestThicknessDxfFolderHelper);
        Run("22. Clean matching faces pass-through & OpenFolderAfterExport=false default", TestCleanFacesNoMismatchAndDefaults);
        Run("23. Concentric countersink cleanup (cut small hole, etch outer ring)", TestConcentricCountersinkCleanup);
        Run("24. Duplicate beveled edges & IV_FEATURE_PROFILES_DOWN -> IV_FEATURE_ETCH", TestDuplicateEdgesAndFeatureEtch);

        Console.WriteLine();
        Console.WriteLine($"Results: {_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.ForegroundColor = ConsoleColor.Green;
            Console.Write("[PASS] ");
            Console.ResetColor();
            Console.WriteLine(name);
        }
        catch (Exception ex)
        {
            _failed++;
            Console.ForegroundColor = ConsoleColor.Red;
            Console.Write("[FAIL] ");
            Console.ResetColor();
            Console.WriteLine($"{name}\n       {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void AssertNear(double actual, double expected, double tol, string label)
    {
        if (Math.Abs(actual - expected) > tol)
        {
            throw new Exception($"{label}: expected {expected:F4} +- {tol:F4}, got {actual:F4}");
        }
    }

    #region Test Cases

    private static void TestTriangleNotch()
    {
        string dxf = BuildPlateWithVerticalBend(width: 100, height: 60, bendX: 50);
        var opts = new DxfNotchOptions
        {
            EnableNotches = true,
            Shape = NotchShape.Triangle,
            NotchWidthMm = 4.0,
            NotchDepthMm = 2.5,
            IncludeBendLines = false
        };

        var (output, res) = DxfVNotchProcessor.ProcessContent(dxf, opts);

        Assert(res.BendLinesFound == 1, $"Expected 1 bend line, got {res.BendLinesFound}");
        Assert(res.NotchesCut == 2, $"Expected 2 notches cut, got {res.NotchesCut}");
        Assert(res.PolylinesEmitted == 1, $"Expected 1 closed polyline, got {res.PolylinesEmitted}");
        Assert(res.SkippedEndpoints == 0, $"Expected 0 skipped endpoints, got {res.SkippedEndpoints}");
        Assert(!ContainsLayerEntity(output, "IV_BEND"), "Bend line should be removed when IncludeBendLines=false");

        var polys = ParseLwPolylines(output);
        Assert(polys.Count == 1, $"Expected 1 LWPOLYLINE, got {polys.Count}");
        Assert(polys[0].Closed, "LWPOLYLINE must be closed (70=1)");
        Assert(polys[0].Layer == "IV_OUTER_PROFILE", $"Expected IV_OUTER_PROFILE, got {polys[0].Layer}");

        // Rectangle (4 corners) + 2 V-notches (each adds 3 vertices: E1, Tip, E2) = 10 vertices
        Assert(polys[0].Vertices.Count == 10, $"Expected 10 vertices for 2 V-notches, got {polys[0].Vertices.Count}");

        // Verify exact inward V-tips at (50, 2.5) and (50, 57.5)
        Assert(polys[0].Vertices.Any(v => Dist(v.X, v.Y, 50, 2.5) < 1e-4), "Missing bottom V-notch tip at (50, 2.5)");
        Assert(polys[0].Vertices.Any(v => Dist(v.X, v.Y, 50, 57.5) < 1e-4), "Missing top V-notch tip at (50, 57.5)");
        AssertHandseedValid(output);
    }

    private static void TestCircleNotch()
    {
        string dxf = BuildPlateWithVerticalBend(width: 100, height: 60, bendX: 50);
        var opts = new DxfNotchOptions
        {
            EnableNotches = true,
            Shape = NotchShape.Circle,
            NotchWidthMm = 4.0,
            NotchDepthMm = 2.0,
            IncludeBendLines = false
        };

        var (output, res) = DxfVNotchProcessor.ProcessContent(dxf, opts);
        Assert(res.NotchesCut == 2, $"Expected 2 semicircle notches, got {res.NotchesCut}");

        var polys = ParseLwPolylines(output);
        Assert(polys.Count == 1 && polys[0].Closed, "Expected 1 closed LWPOLYLINE");

        // 4 rectangle corners + 2 entry/exit pairs (2 verts each) = 8 vertices, with 2 semicircle +-1.0 bulges
        Assert(polys[0].Vertices.Count == 8, $"Expected 8 vertices, got {polys[0].Vertices.Count}");
        var semiBulges = polys[0].Vertices.Where(v => Math.Abs(Math.Abs(v.Bulge) - 1.0) < 1e-5).ToList();
        Assert(semiBulges.Count == 2, $"Expected 2 vertices with +-1.0 bulge, got {semiBulges.Count}");

        // Verify the semicircle arcs bulge INWARD (toward Y=30), never outward!
        foreach (var (segStart, segEnd, bulge) in GetLoopSegments(polys[0]))
        {
            if (Math.Abs(Math.Abs(bulge) - 1.0) < 1e-5)
            {
                (double mx, double my) = ArcMidpoint(segStart.X, segStart.Y, segEnd.X, segEnd.Y, bulge);
                Assert(my > 0.5 && my < 59.5, $"Semicircle arc bulged outward instead of inward! Midpoint=({mx:F2}, {my:F2})");
            }
        }
        AssertHandseedValid(output);
    }

    private static void TestUSlotNotch()
    {
        string dxf = BuildPlateWithVerticalBend(width: 100, height: 60, bendX: 50);
        var opts = new DxfNotchOptions
        {
            EnableNotches = true,
            Shape = NotchShape.USlot,
            NotchWidthMm = 3.0,
            NotchDepthMm = 4.0, // straight sides = 4.0 - 1.5 = 2.5 mm + semicircle radius 1.5 mm
            IncludeBendLines = false
        };

        var (output, res) = DxfVNotchProcessor.ProcessContent(dxf, opts);
        Assert(res.NotchesCut == 2, $"Expected 2 U-slot notches, got {res.NotchesCut}");

        var polys = ParseLwPolylines(output);
        Assert(polys.Count == 1 && polys[0].Closed, "Expected 1 closed LWPOLYLINE");

        // 4 corners + 2 U-slots (4 vertices each: E1, S1, S2, E2) = 12 vertices
        Assert(polys[0].Vertices.Count == 12, $"Expected 12 vertices, got {polys[0].Vertices.Count}");

        var semiBulges = polys[0].Vertices.Where(v => Math.Abs(Math.Abs(v.Bulge) - 1.0) < 1e-5).ToList();
        Assert(semiBulges.Count == 2, $"Expected 2 semicircle bottoms with +-1.0 bulge, got {semiBulges.Count}");

        // Check semicircle apexes reach exact depth 4.0 mm (Y=4.0 and Y=56.0)
        var apexYs = new List<double>();
        foreach (var (s, e, b) in GetLoopSegments(polys[0]))
        {
            if (Math.Abs(Math.Abs(b) - 1.0) < 1e-5)
            {
                (_, double my) = ArcMidpoint(s.X, s.Y, e.X, e.Y, b);
                apexYs.Add(my);
            }
        }
        Assert(apexYs.Any(y => Math.Abs(y - 4.0) < 1e-3), $"Bottom U-slot apex should reach Y=4.0, got [{string.Join(", ", apexYs)}]");
        Assert(apexYs.Any(y => Math.Abs(y - 56.0) < 1e-3), $"Top U-slot apex should reach Y=56.0, got [{string.Join(", ", apexYs)}]");
        AssertHandseedValid(output);
    }

    private static void TestRectangleNotch()
    {
        string dxf = BuildPlateWithVerticalBend(width: 100, height: 60, bendX: 50);
        var opts = new DxfNotchOptions
        {
            EnableNotches = true,
            Shape = NotchShape.Rectangle,
            NotchWidthMm = 4.0,
            NotchDepthMm = 3.0,
            IncludeBendLines = false
        };

        var (output, res) = DxfVNotchProcessor.ProcessContent(dxf, opts);
        Assert(res.NotchesCut == 2, $"Expected 2 rectangular notches, got {res.NotchesCut}");

        var polys = ParseLwPolylines(output);
        Assert(polys.Count == 1 && polys[0].Closed, "Expected 1 closed LWPOLYLINE");
        Assert(polys[0].Vertices.Count == 12, $"Expected 12 vertices, got {polys[0].Vertices.Count}");
        Assert(polys[0].Vertices.All(v => Math.Abs(v.Bulge) < 1e-6), "Rectangle notch must have zero bulges");

        // Verify bottom notch inner corners at (48, 3) and (52, 3)
        Assert(polys[0].Vertices.Any(v => Dist(v.X, v.Y, 48, 3) < 1e-4), "Missing bottom-left rect notch corner (48, 3)");
        Assert(polys[0].Vertices.Any(v => Dist(v.X, v.Y, 52, 3) < 1e-4), "Missing bottom-right rect notch corner (52, 3)");
        AssertHandseedValid(output);
    }

    private static void TestCurvedArcBendReliefNotch()
    {
        // Plate 100x60 with a curved semicircular bend relief ARC on the bottom edge centered at (50, 0), R=6 curving INWARD to (50, 6).
        // Bend line starts right on the curved relief arc at (50, 6) and goes up to the top edge (50, 60).
        var sb = new StringBuilder();
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 0, 44, 0, "101");
        // Semicircular relief arc from (44, 0) to (56, 0) curving into Y>0:
        // In DXF, ARC is CCW from startAngle to endAngle -> from 0° (56,0) to 180° (44,0) passes through 90° (50,6)!
        AppendArc(sb, "IV_OUTER_PROFILE", 50, 0, 6, 0, 180, "102");
        AppendLine(sb, "IV_OUTER_PROFILE", 56, 0, 100, 0, "103");
        AppendLine(sb, "IV_OUTER_PROFILE", 100, 0, 100, 60, "104");
        AppendLine(sb, "IV_OUTER_PROFILE", 100, 60, 0, 60, "105");
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 60, 0, 0, "106");

        // Bend line from the relief arc apex (50, 6) to top edge (50, 60)
        AppendLine(sb, "IV_BEND", 50, 6, 50, 60, "107");

        string dxf = WrapDxf(sb.ToString(), handseed: "200");
        var opts = new DxfNotchOptions
        {
            EnableNotches = true,
            Shape = NotchShape.Triangle,
            NotchWidthMm = 3.0,
            NotchDepthMm = 2.0,
            IncludeBendLines = false
        };

        var (output, res) = DxfVNotchProcessor.ProcessContent(dxf, opts);
        Assert(res.BendLinesFound == 1, $"Expected 1 bend line, got {res.BendLinesFound}");
        Assert(res.NotchesCut == 2, $"Expected 2 notches (curved relief + top edge), got {res.NotchesCut}");
        Assert(res.SkippedEndpoints == 0, $"Expected 0 skipped endpoints, got {res.SkippedEndpoints}");

        var polys = ParseLwPolylines(output);
        Assert(polys.Count == 1 && polys[0].Closed, "Expected 1 closed LWPOLYLINE");

        // Remaining curved relief arc halves on both sides of the notch should still have non-zero bulges!
        int arcSegCount = polys[0].Vertices.Count(v => Math.Abs(v.Bulge) > 1e-4);
        Assert(arcSegCount == 2, $"Expected 2 split sub-arc segments flanking the curved relief notch, got {arcSegCount}");

        // Tip of notch on curved relief at (50, 6) with depth 2.0 -> should penetrate to (50, 8.0)
        Assert(polys[0].Vertices.Any(v => Dist(v.X, v.Y, 50, 8.0) < 1e-3),
            "Curved arc bend-relief V-notch tip should reach (50, 8.0)");
        AssertHandseedValid(output);
    }

    private static void TestGapClosing015mm()
    {
        // Outer loop 100x60 has a 0.15 mm gap between bottom-left (0, 0.15) and (0, 0).
        // A second loop sits nearby at X = -0.25 (0.25 mm away) to verify the processor closes its own loop first!
        var sb = new StringBuilder();
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 0, 100, 0, "101");
        AppendLine(sb, "IV_OUTER_PROFILE", 100, 0, 100, 60, "102");
        AppendLine(sb, "IV_OUTER_PROFILE", 100, 60, 0, 60, "103");
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 60, 0, 0.15, "104"); // 0.15 mm gap to (0, 0)!

        // Nearby separate loop 0.25 mm away on same layer
        AppendLine(sb, "IV_OUTER_PROFILE", -20.25, 0, -0.25, 0, "105");
        AppendLine(sb, "IV_OUTER_PROFILE", -0.25, 0, -0.25, 20, "106");
        AppendLine(sb, "IV_OUTER_PROFILE", -0.25, 20, -20.25, 20, "107");
        AppendLine(sb, "IV_OUTER_PROFILE", -20.25, 20, -20.25, 0, "108");

        string dxf = WrapDxf(sb.ToString(), handseed: "200");
        var (output, res) = DxfVNotchProcessor.ProcessContent(dxf, new DxfNotchOptions { EnableNotches = false });

        Assert(res.GapsClosed == 1, $"Expected 1 gap closed (0.15 mm), got {res.GapsClosed}");
        Assert(res.PolylinesEmitted == 2, $"Expected 2 distinct closed polylines, got {res.PolylinesEmitted}");

        var polys = ParseLwPolylines(output);
        Assert(polys.Count == 2 && polys.All(p => p.Closed), "Both loops must be closed (70=1)");
        // Because 0.15 mm > 0.05 mm snap threshold, a bridge segment was inserted -> 5 vertices on the gapped rectangle!
        Assert(polys.Any(p => p.Vertices.Count == 5), "Expected 5 vertices (4 original + 1 bridge segment) on 0.15 mm gapped loop");
        AssertHandseedValid(output);
    }

    private static void TestGapClosing055mm()
    {
        // Outer loop 100x60 has a 0.55 mm gap (requires 1.00 mm progressive tier and inserts a bridge segment).
        var sb = new StringBuilder();
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 0, 100, 0, "101");
        AppendLine(sb, "IV_OUTER_PROFILE", 100, 0, 100, 60, "102");
        AppendLine(sb, "IV_OUTER_PROFILE", 100, 60, 0, 60, "103");
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 60, 0, 0.55, "104"); // 0.55 mm gap!

        string dxf = WrapDxf(sb.ToString(), handseed: "200");
        var (output, res) = DxfVNotchProcessor.ProcessContent(dxf, new DxfNotchOptions { EnableNotches = false });

        Assert(res.GapsClosed == 1, $"Expected 1 gap closed (0.55 mm), got {res.GapsClosed}");
        Assert(res.PolylinesEmitted == 1, $"Expected 1 closed polyline, got {res.PolylinesEmitted}");

        var polys = ParseLwPolylines(output);
        Assert(polys.Count == 1 && polys[0].Closed, "0.55 mm gapped loop must close cleanly");
        Assert(polys[0].Vertices.Count == 5, $"Expected 5 vertices (bridge segment inserted), got {polys[0].Vertices.Count}");
        AssertHandseedValid(output);
    }

    private static void TestLayerZeroOuterProfile()
    {
        // Outer contour dumped on layer "0" by Inventor -> must be re-emitted on IV_OUTER_PROFILE with notches cut!
        var sb = new StringBuilder();
        AppendLine(sb, "0", 0, 0, 80, 0, "101");
        AppendLine(sb, "0", 80, 0, 80, 40, "102");
        AppendLine(sb, "0", 80, 40, 0, 40, "103");
        AppendLine(sb, "0", 0, 40, 0, 0, "104");
        AppendLine(sb, "IV_BEND_DOWN", 40, 0, 40, 40, "105");

        string dxf = WrapDxf(sb.ToString(), handseed: "200");
        var (output, res) = DxfVNotchProcessor.ProcessContent(dxf, new DxfNotchOptions
        {
            EnableNotches = true,
            Shape = NotchShape.Triangle,
            NotchWidthMm = 3.0,
            NotchDepthMm = 2.0
        });

        Assert(res.PolylinesEmitted == 1, $"Expected 1 polyline, got {res.PolylinesEmitted}");
        Assert(res.NotchesCut == 2, $"Expected 2 notches on layer-0 remapped profile, got {res.NotchesCut}");

        var polys = ParseLwPolylines(output);
        Assert(polys.Count == 1, "Expected 1 LWPOLYLINE");
        Assert(polys[0].Layer == "IV_OUTER_PROFILE", $"Layer '0' outer profile must be emitted on IV_OUTER_PROFILE, got '{polys[0].Layer}'");
        Assert(!ContainsLayerEntity(output, "0"), "No raw layer '0' entities should remain");
        AssertHandseedValid(output);
    }

    private static void TestHeavy2DPolylineConversion()
    {
        // Legacy heavy 2D POLYLINE + VERTEX (with bulge!) + SEQEND on IV_OUTER_PROFILE and IV_BEND
        var sb = new StringBuilder();
        sb.Append(
            "  0\r\nPOLYLINE\r\n  5\r\n110\r\n330\r\n1F\r\n100\r\nAcDbEntity\r\n  8\r\nIV_OUTER_PROFILE\r\n100\r\nAcDb2dPolyline\r\n 66\r\n1\r\n 70\r\n1\r\n" +
            "  0\r\nVERTEX\r\n  5\r\n111\r\n100\r\nAcDbEntity\r\n  8\r\nIV_OUTER_PROFILE\r\n100\r\nAcDbVertex\r\n100\r\nAcDb2dVertex\r\n 10\r\n10\r\n 20\r\n0\r\n" +
            "  0\r\nVERTEX\r\n  5\r\n112\r\n100\r\nAcDbEntity\r\n  8\r\nIV_OUTER_PROFILE\r\n100\r\nAcDbVertex\r\n100\r\nAcDb2dVertex\r\n 10\r\n90\r\n 20\r\n0\r\n 42\r\n0.41421356\r\n" +
            "  0\r\nVERTEX\r\n  5\r\n113\r\n100\r\nAcDbEntity\r\n  8\r\nIV_OUTER_PROFILE\r\n100\r\nAcDbVertex\r\n100\r\nAcDb2dVertex\r\n 10\r\n100\r\n 20\r\n10\r\n" +
            "  0\r\nVERTEX\r\n  5\r\n114\r\n100\r\nAcDbEntity\r\n  8\r\nIV_OUTER_PROFILE\r\n100\r\nAcDbVertex\r\n100\r\nAcDb2dVertex\r\n 10\r\n100\r\n 20\r\n50\r\n" +
            "  0\r\nVERTEX\r\n  5\r\n115\r\n100\r\nAcDbEntity\r\n  8\r\nIV_OUTER_PROFILE\r\n100\r\nAcDbVertex\r\n100\r\nAcDb2dVertex\r\n 10\r\n0\r\n 20\r\n50\r\n" +
            "  0\r\nVERTEX\r\n  5\r\n116\r\n100\r\nAcDbEntity\r\n  8\r\nIV_OUTER_PROFILE\r\n100\r\nAcDbVertex\r\n100\r\nAcDb2dVertex\r\n 10\r\n0\r\n 20\r\n10\r\n 42\r\n0.41421356\r\n" +
            "  0\r\nSEQEND\r\n  5\r\n117\r\n100\r\nAcDbEntity\r\n  8\r\nIV_OUTER_PROFILE\r\n");

        // Also put a heavy 2D POLYLINE bend line on IV_BEND
        sb.Append(
            "  0\r\nPOLYLINE\r\n  5\r\n120\r\n330\r\n1F\r\n100\r\nAcDbEntity\r\n  8\r\nIV_BEND\r\n100\r\nAcDb2dPolyline\r\n 66\r\n1\r\n 70\r\n0\r\n" +
            "  0\r\nVERTEX\r\n  5\r\n121\r\n100\r\nAcDbEntity\r\n  8\r\nIV_BEND\r\n100\r\nAcDbVertex\r\n100\r\nAcDb2dVertex\r\n 10\r\n50\r\n 20\r\n0\r\n" +
            "  0\r\nVERTEX\r\n  5\r\n122\r\n100\r\nAcDbEntity\r\n  8\r\nIV_BEND\r\n100\r\nAcDbVertex\r\n100\r\nAcDb2dVertex\r\n 10\r\n50\r\n 20\r\n50\r\n" +
            "  0\r\nSEQEND\r\n  5\r\n123\r\n100\r\nAcDbEntity\r\n  8\r\nIV_BEND\r\n");

        string dxf = WrapDxf(sb.ToString(), handseed: "150");
        var (output, res) = DxfVNotchProcessor.ProcessContent(dxf, new DxfNotchOptions
        {
            EnableNotches = true,
            Shape = NotchShape.Triangle,
            NotchWidthMm = 3.0,
            NotchDepthMm = 2.0
        });

        Assert(!output.Contains("\nPOLYLINE\r", StringComparison.Ordinal) && !output.Contains("\nVERTEX\r", StringComparison.Ordinal) && !output.Contains("\nSEQEND\r", StringComparison.Ordinal),
            "Legacy POLYLINE/VERTEX/SEQEND entities must be completely converted and removed");
        Assert(res.BendLinesFound == 1, $"Expected 1 heavy-polyline bend line, got {res.BendLinesFound}");
        Assert(res.NotchesCut == 2, $"Expected 2 notches cut, got {res.NotchesCut}");

        var polys = ParseLwPolylines(output);
        Assert(polys.Count == 1 && polys[0].Closed, "Expected 1 closed LWPOLYLINE");
        int cornerBulges = polys[0].Vertices.Count(v => Math.Abs(Math.Abs(v.Bulge) - 0.41421356) < 1e-4);
        Assert(cornerBulges == 2, $"Expected 2 preserved 90-deg corner bulges (0.4142), got {cornerBulges}");
        AssertHandseedValid(output);
    }

    private static void TestHandseedValidity()
    {
        // High existing handle 0x2FA0 with stale lower $HANDSEED 0x100 -> must bump $HANDSEED strictly above all new handles!
        var sb = new StringBuilder();
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 0, 50, 0, "2FA0");
        AppendLine(sb, "IV_OUTER_PROFILE", 50, 0, 50, 30, "2FA1");
        AppendLine(sb, "IV_OUTER_PROFILE", 50, 30, 0, 30, "2FA2");
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 30, 0, 0, "2FA3");

        // Interior cutout loop
        AppendLine(sb, "IV_INTERIOR_PROFILES", 10, 10, 20, 10, "2FA4");
        AppendLine(sb, "IV_INTERIOR_PROFILES", 20, 10, 20, 20, "2FA5");
        AppendLine(sb, "IV_INTERIOR_PROFILES", 20, 20, 10, 20, "2FA6");
        AppendLine(sb, "IV_INTERIOR_PROFILES", 10, 20, 10, 10, "2FA7");

        string dxf = WrapDxf(sb.ToString(), handseed: "100");
        var (output, res) = DxfVNotchProcessor.ProcessContent(dxf, new DxfNotchOptions { EnableNotches = false });

        Assert(res.PolylinesEmitted == 2, $"Expected 2 polylines, got {res.PolylinesEmitted}");
        ulong handseed = AssertHandseedValid(output);
        Assert(handseed > 0x2FA7, $"$HANDSEED (0x{handseed:X}) must exceed max old handle 0x2FA7");
    }

    private static void TestBoundingBoxAndUnits()
    {
        // Rounded-end slot plate in INCHES:
        // Straight X from 1.0 to 5.0 (4 in), semicircular ends of radius 1.0 in at X=1 (leftmost=0.0) and X=5 (rightmost=6.0), Y from 0.0 to 2.0 in.
        // Plus a preserved CIRCLE hole inside at (3.0, 1.0) R=0.25 in.
        // Expected flat size: 6.0 in x 2.0 in = 152.4 mm x 50.8 mm!
        var sb = new StringBuilder();
        AppendLine(sb, "IV_OUTER_PROFILE", 1, 0, 5, 0, "101");
        AppendArc(sb, "IV_OUTER_PROFILE", 5, 1, 1, 270, 90, "102");
        AppendLine(sb, "IV_OUTER_PROFILE", 5, 2, 1, 2, "103");
        AppendArc(sb, "IV_OUTER_PROFILE", 1, 1, 1, 90, 270, "104");
        AppendCircle(sb, "IV_INTERIOR_PROFILES", 3, 1, 0.25, "105");

        string dxf = WrapDxf(sb.ToString(), handseed: "200");
        var opts = new DxfNotchOptions
        {
            EnableNotches = false,
            UnitsPerMm = 1.0 / 25.4 // inches
        };

        var (output, res) = DxfVNotchProcessor.ProcessContent(dxf, opts);
        AssertNear(res.PartWidthMm, 152.4, 0.05, "PartWidthMm (6 inches)");
        AssertNear(res.PartHeightMm, 50.8, 0.05, "PartHeightMm (2 inches)");
        Assert(output.Contains("\r\nCIRCLE\r\n", StringComparison.Ordinal), "CIRCLE hole must be preserved as-is");
        AssertHandseedValid(output);
    }

    private static void TestKeepBendLinesAndSkippedEndpoints()
    {
        // Plate 100x60 with one normal bend line + one floating bend line whose endpoints don't touch any edge
        var sb = new StringBuilder();
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 0, 100, 0, "101");
        AppendLine(sb, "IV_OUTER_PROFILE", 100, 0, 100, 60, "102");
        AppendLine(sb, "IV_OUTER_PROFILE", 100, 60, 0, 60, "103");
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 60, 0, 0, "104");
        AppendLine(sb, "IV_BEND", 50, 0, 50, 60, "105");
        AppendLine(sb, "IV_BEND_DOWN", 25, 15, 25, 45, "106"); // both endpoints 15mm away from edges -> 2 skipped!

        string dxf = WrapDxf(sb.ToString(), handseed: "200");
        var (output, res) = DxfVNotchProcessor.ProcessContent(dxf, new DxfNotchOptions
        {
            EnableNotches = true,
            Shape = NotchShape.Triangle,
            NotchWidthMm = 3.0,
            NotchDepthMm = 2.0,
            IncludeBendLines = true
        });

        Assert(res.BendLinesFound == 2, $"Expected 2 bend lines, got {res.BendLinesFound}");
        Assert(res.NotchesCut == 2, $"Expected 2 notches cut, got {res.NotchesCut}");
        Assert(res.SkippedEndpoints == 2, $"Expected 2 skipped endpoints, got {res.SkippedEndpoints}");
        Assert(ContainsLayerEntity(output, "IV_BEND"), "Bend lines must be preserved when IncludeBendLines=true");
        Assert(ContainsLayerEntity(output, "IV_BEND_DOWN"), "IV_BEND_DOWN must be preserved when IncludeBendLines=true");
        AssertHandseedValid(output);
    }

    private static void TestFilenameThicknessPlacement()
    {
        string suffixSingle = FlatPatternDxfExporter.BuildOutputFileName(
            "Bracket", 2.0, includeThickness: true, thicknessPosition: ThicknessNamePosition.Suffix);
        Assert(suffixSingle == "Bracket_2mm.dxf", $"Expected Bracket_2mm.dxf, got {suffixSingle}");

        string prefixSingle = FlatPatternDxfExporter.BuildOutputFileName(
            "Bracket", 2.0, includeThickness: true, thicknessPosition: ThicknessNamePosition.Prefix);
        Assert(prefixSingle == "2mm_Bracket.dxf", $"Expected 2mm_Bracket.dxf, got {prefixSingle}");

        string prefixBatch = FlatPatternDxfExporter.BuildOutputFileName(
            "Bracket", 1.5, includeThickness: true, quantity: 4, appendQuantity: true, thicknessPosition: ThicknessNamePosition.Prefix);
        Assert(prefixBatch == "1.5mm_Bracket_QTY4.dxf", $"Expected 1.5mm_Bracket_QTY4.dxf, got {prefixBatch}");

        string suffixBatch = FlatPatternDxfExporter.BuildOutputFileName(
            "Bracket", 1.5, includeThickness: true, quantity: 4, appendQuantity: true, thicknessPosition: ThicknessNamePosition.Suffix);
        Assert(suffixBatch == "Bracket_1.5mm_QTY4.dxf", $"Expected Bracket_1.5mm_QTY4.dxf, got {suffixBatch}");

        string noThickness = FlatPatternDxfExporter.BuildOutputFileName(
            "Bracket", 2.0, includeThickness: false, quantity: 3, appendQuantity: true, thicknessPosition: ThicknessNamePosition.Prefix);
        Assert(noThickness == "Bracket_QTY3.dxf", $"Expected Bracket_QTY3.dxf, got {noThickness}");
    }

    private static void TestDxfPreviewGeometryParser()
    {
        var sb = new StringBuilder();
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 0, 120, 0, "101");
        AppendLine(sb, "IV_OUTER_PROFILE", 120, 0, 120, 80, "102");
        AppendLine(sb, "IV_OUTER_PROFILE", 120, 80, 0, 80, "103");
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 80, 0, 0, "104");
        AppendCircle(sb, "IV_INTERIOR_PROFILES", 30, 40, 5, "105");
        AppendLine(sb, "IV_BEND", 60, 0, 60, 80, "106");
        string rawDxf = WrapDxf(sb.ToString(), handseed: "200");

        var (processedDxf, _) = DxfVNotchProcessor.ProcessContent(rawDxf, new DxfNotchOptions
        {
            EnableNotches = true,
            Shape = NotchShape.Circle,
            NotchWidthMm = 4.0,
            NotchDepthMm = 2.0,
            IncludeBendLines = false
        });

        DxfPreviewGeometry geom = DxfPreviewGeometry.Parse(processedDxf, rawDxf);
        Assert(geom.HasGeometry, "Preview geometry must be populated");
        Assert(geom.Circles.Count == 1, $"Expected 1 preview circle hole, got {geom.Circles.Count}");
        Assert(geom.NotchFocusPoints.Count == 2, $"Expected 2 notch focus points, got {geom.NotchFocusPoints.Count}");
        Assert(geom.Polylines.Any(p => p.IsGhostBend), "Expected ghost reference bend line when bends are hidden");
        Assert(geom.Polylines.Any(p => !p.IsGhostBend && p.Layer == "IV_OUTER_PROFILE" && p.Points.Count > 10),
            "Outer profile polyline should tessellate semicircle notch arcs into smooth points");
        AssertNear(geom.MaxX - geom.MinX, 120.0, 0.1, "Preview bounding width");
        AssertNear(geom.MaxY - geom.MinY, 80.0, 0.1, "Preview bounding height");
    }

    private static void TestLaserMetricsAndWarnings()
    {
        // 100x50 rectangle (perimeter = 300 mm) + 2 CIRCLE holes:
        // Hole 1: D=10 mm (R=5, circ=31.4159 mm) -> OK for 3mm plate
        // Hole 2: D=2 mm (R=1, circ=6.2832 mm) -> < 3mm thickness -> SmallHoleCount = 1!
        var sb = new StringBuilder();
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 0, 100, 0, "101");
        AppendLine(sb, "IV_OUTER_PROFILE", 100, 0, 100, 50, "102");
        AppendLine(sb, "IV_OUTER_PROFILE", 100, 50, 0, 50, "103");
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 50, 0, 0, "104");
        AppendCircle(sb, "IV_INTERIOR_PROFILES", 25, 25, 5.0, "105");
        AppendCircle(sb, "IV_INTERIOR_PROFILES", 75, 25, 1.0, "106");

        string dxf = WrapDxf(sb.ToString(), handseed: "200");
        var (_, res) = DxfVNotchProcessor.ProcessContent(dxf, new DxfNotchOptions
        {
            EnableNotches = false,
            PartThicknessMm = 3.0
        });

        Assert(res.PierceCount == 3, $"Expected 3 pierces (1 outer + 2 holes), got {res.PierceCount}");
        double expectedCut = 300.0 + 2.0 * Math.PI * 5.0 + 2.0 * Math.PI * 1.0;
        AssertNear(res.TotalCutLengthMm, expectedCut, 0.05, "TotalCutLengthMm");
        Assert(res.SmallHoleCount == 1, $"Expected 1 small hole (< 3mm thickness), got {res.SmallHoleCount}");
        Assert(res.OpenLoopsRemaining == 0, $"Expected 0 open loops, got {res.OpenLoopsRemaining}");
        Assert(res.BuildWarningsSummary().Contains("1 hole(s) < thickness", StringComparison.Ordinal),
            $"Expected small-hole warning text, got '{res.BuildWarningsSummary()}'");
    }

    private static void TestOrientLongestSideHorizontal()
    {
        // Tall vertical plate: 40 wide x 120 tall, shifted to X=[10..50], Y=[20..140], with horizontal bend at Y=80 and hole at (30, 50) R=4.
        var sb = new StringBuilder();
        AppendLine(sb, "IV_OUTER_PROFILE", 10, 20, 50, 20, "101");
        AppendLine(sb, "IV_OUTER_PROFILE", 50, 20, 50, 140, "102");
        AppendLine(sb, "IV_OUTER_PROFILE", 50, 140, 10, 140, "103");
        AppendLine(sb, "IV_OUTER_PROFILE", 10, 140, 10, 20, "104");
        AppendCircle(sb, "IV_INTERIOR_PROFILES", 30, 50, 4.0, "105");
        AppendLine(sb, "IV_BEND", 10, 80, 50, 80, "106");

        string rawDxf = WrapDxf(sb.ToString(), handseed: "200");
        var (output, res) = DxfVNotchProcessor.ProcessContent(rawDxf, new DxfNotchOptions
        {
            EnableNotches = true,
            Shape = NotchShape.Triangle,
            NotchWidthMm = 4.0,
            NotchDepthMm = 2.0,
            IncludeBendLines = false,
            OrientLongestSideHorizontal = true
        });

        Assert(res.WasRotatedHorizontal, "Tall 40x120 plate should be rotated horizontal");
        AssertNear(res.PartWidthMm, 120.0, 0.05, "Rotated width");
        AssertNear(res.PartHeightMm, 40.0, 0.05, "Rotated height");
        Assert(res.NotchesCut == 2, $"Expected 2 notches cut, got {res.NotchesCut}");

        // Verify preview geometry is rebased to (0,0) and ghost bend focus points align with rotated notch X=60!
        DxfPreviewGeometry geom = DxfPreviewGeometry.Parse(output, rawDxf, wasRotatedHorizontal: res.WasRotatedHorizontal);
        AssertNear(geom.MinX, 0.0, 0.05, "Rebased MinX");
        AssertNear(geom.MinY, 0.0, 0.05, "Rebased MinY");
        AssertNear(geom.MaxX, 120.0, 0.05, "Rebased MaxX");
        AssertNear(geom.MaxY, 40.0, 0.05, "Rebased MaxY");
        Assert(geom.NotchFocusPoints.Count == 2 && geom.NotchFocusPoints.All(p => Math.Abs(p.X - 60f) < 0.1f),
            "Rotated notch focus points should align at X=60 mm");
        AssertHandseedValid(output);
    }

    private static void TestLaserLayerAciColors()
    {
        var sb = new StringBuilder();
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 0, 100, 0, "101");
        AppendLine(sb, "IV_OUTER_PROFILE", 100, 0, 100, 60, "102");
        AppendLine(sb, "IV_OUTER_PROFILE", 100, 60, 0, 60, "103");
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 60, 0, 0, "104");
        AppendCircle(sb, "IV_INTERIOR_PROFILES", 25, 30, 5, "105");
        AppendLine(sb, "IV_BEND", 50, 0, 50, 60, "106");
        AppendLine(sb, "IV_BEND_DOWN", 75, 0, 75, 60, "107");

        string dxf = WrapDxf(sb.ToString(), handseed: "200");
        var (output, _) = DxfVNotchProcessor.ProcessContent(dxf, new DxfNotchOptions
        {
            EnableNotches = false,
            IncludeBendLines = true,
            ApplyLaserLayerColors = true
        });

        Assert(HasEntityLayerColor(output, "IV_OUTER_PROFILE", 7), "IV_OUTER_PROFILE should have ACI color 7");
        Assert(HasEntityLayerColor(output, "IV_INTERIOR_PROFILES", 4), "IV_INTERIOR_PROFILES should have ACI color 4 (Cyan)");
        Assert(HasEntityLayerColor(output, "IV_BEND", 2), "IV_BEND should have ACI color 2 (Yellow)");
        Assert(HasEntityLayerColor(output, "IV_BEND_DOWN", 6), "IV_BEND_DOWN should have ACI color 6 (Magenta)");
        AssertHandseedValid(output);
    }

    private static void TestAutoNotchSizingByThickness()
    {
        var defaults = new ExportSettings();
        Assert(defaults.AutoNotchSizeByThickness, "AutoNotchSizeByThickness should default to true");
        Assert(defaults.ThicknessPosition == ThicknessNamePosition.Prefix, "ThicknessPosition should default to Prefix");

        var settings = new ExportSettings
        {
            NotchWidthMm = 4.5,
            NotchDepthMm = 3.5,
            AutoNotchSizeByThickness = true
        };

        Assert(settings.GetEffectiveNotchDimensions(0.8) == (1.2, 1.0), "0.8 mm sheet should auto-size to 1.2x1.0 mm");
        Assert(settings.GetEffectiveNotchDimensions(1.0) == (1.2, 1.0), "1.0 mm sheet should auto-size to 1.2x1.0 mm");
        Assert(settings.GetEffectiveNotchDimensions(1.5) == (1.6, 1.2), "1.5 mm sheet should auto-size to 1.6x1.2 mm");
        Assert(settings.GetEffectiveNotchDimensions(2.0) == (2.0, 1.5), "2.0 mm sheet should auto-size to 2.0x1.5 mm");
        Assert(settings.GetEffectiveNotchDimensions(3.0) == (2.5, 1.8), "3.0 mm sheet should auto-size to 2.5x1.8 mm");
        Assert(settings.GetEffectiveNotchDimensions(4.0) == (3.0, 2.0), "4.0 mm sheet should auto-size to 3.0x2.0 mm");
        Assert(settings.GetEffectiveNotchDimensions(6.0) == (3.5, 2.5), "6.0 mm plate should auto-size to 3.5x2.5 mm");
        Assert(settings.GetEffectiveNotchDimensions(8.0) == (4.0, 3.0), "8.0 mm plate should auto-size to 4.0x3.0 mm");

        settings.AutoNotchSizeByThickness = false;
        Assert(settings.GetEffectiveNotchDimensions(6.0) == (4.5, 3.5), "Manual mode should preserve user W/D");
    }

    [System.Runtime.InteropServices.ComImport]
    [System.Runtime.InteropServices.Guid("7BF80981-BF32-101A-8BBB-00AA00300CAB")]
    [System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIDispatch)]
    private interface ITestPictureDisp
    {
        int Handle { [System.Runtime.InteropServices.DispId(0)] get; }
        int hPal { [System.Runtime.InteropServices.DispId(2)] get; }
        short Type { [System.Runtime.InteropServices.DispId(3)] get; }
        int Width { [System.Runtime.InteropServices.DispId(4)] get; }
        int Height { [System.Runtime.InteropServices.DispId(5)] get; }
    }

    private static void TestPictureDispConverter()
    {
        using var single16 = PictureDispConverter.CreateSingleExportIcon(16);
        using var single32 = PictureDispConverter.CreateSingleExportIcon(32);
        using var batch16 = PictureDispConverter.CreateBatchExportIcon(16);
        using var batch32 = PictureDispConverter.CreateBatchExportIcon(32);

        object d1 = PictureDispConverter.ToIPictureDisp(single16);
        object d2 = PictureDispConverter.ToIPictureDisp(single32);
        object d3 = PictureDispConverter.ToIPictureDisp(batch16);
        object d4 = PictureDispConverter.ToIPictureDisp(batch32);

        Assert(System.Runtime.InteropServices.Marshal.IsComObject(d1), "16x16 single icon must be a valid COM IPictureDisp");
        Assert(System.Runtime.InteropServices.Marshal.IsComObject(d2), "32x32 single icon must be a valid COM IPictureDisp");
        Assert(System.Runtime.InteropServices.Marshal.IsComObject(d3), "16x16 batch icon must be a valid COM IPictureDisp");
        Assert(System.Runtime.InteropServices.Marshal.IsComObject(d4), "32x32 batch icon must be a valid COM IPictureDisp");

        // Verify IPictureDisp IDispatch contract directly (Type == 3 ICON or 1 BITMAP, Width > 0, Height > 0)
        var pic = (ITestPictureDisp)d2;
        short picType = pic.Type;
        int width = pic.Width;
        int height = pic.Height;
        Assert(picType == 3 || picType == 1, $"Expected IPictureDisp Type 3 (Icon) or 1 (Bitmap), got {picType}");
        Assert(width > 0 && height > 0, $"Expected positive IPictureDisp dimensions, got {width}x{height}");

        System.Runtime.InteropServices.Marshal.ReleaseComObject(d1);
        System.Runtime.InteropServices.Marshal.ReleaseComObject(d2);
        System.Runtime.InteropServices.Marshal.ReleaseComObject(d3);
        System.Runtime.InteropServices.Marshal.ReleaseComObject(d4);
    }

    private static void TestThicknessBracketFolderHelper()
    {
        Assert(AssemblyBrowserOrganizer.BuildThicknessFolderName(1.5) == "1.5mm Bracket",
            $"Expected '1.5mm Bracket', got '{AssemblyBrowserOrganizer.BuildThicknessFolderName(1.5)}'");
        Assert(AssemblyBrowserOrganizer.BuildThicknessFolderName(2.0) == "2mm Bracket",
            $"Expected '2mm Bracket', got '{AssemblyBrowserOrganizer.BuildThicknessFolderName(2.0)}'");
        Assert(AssemblyBrowserOrganizer.BuildThicknessFolderName(3.0) == "3mm Bracket",
            $"Expected '3mm Bracket', got '{AssemblyBrowserOrganizer.BuildThicknessFolderName(3.0)}'");

        using var icon16 = PictureDispConverter.CreateGroupByThicknessIcon(16);
        using var icon32 = PictureDispConverter.CreateGroupByThicknessIcon(32);
        object d16 = PictureDispConverter.ToIPictureDisp(icon16);
        object d32 = PictureDispConverter.ToIPictureDisp(icon32);

        Assert(System.Runtime.InteropServices.Marshal.IsComObject(d16), "16x16 group folder icon must be a valid COM IPictureDisp");
        Assert(System.Runtime.InteropServices.Marshal.IsComObject(d32), "32x32 group folder icon must be a valid COM IPictureDisp");
        var pic = (ITestPictureDisp)d32;
        Assert(pic.Width > 0 && pic.Height > 0, "32x32 group folder icon must have positive dimensions");

        System.Runtime.InteropServices.Marshal.ReleaseComObject(d16);
        System.Runtime.InteropServices.Marshal.ReleaseComObject(d32);
    }

    private static void TestThicknessDxfFolderHelper()
    {
        Assert(FlatPatternDxfExporter.BuildThicknessDxfFolderName(1.5) == "1.5mm DXF FILES",
            $"Expected '1.5mm DXF FILES', got '{FlatPatternDxfExporter.BuildThicknessDxfFolderName(1.5)}'");
        Assert(FlatPatternDxfExporter.BuildThicknessDxfFolderName(2.0) == "2mm DXF FILES",
            $"Expected '2mm DXF FILES', got '{FlatPatternDxfExporter.BuildThicknessDxfFolderName(2.0)}'");

        string created = FlatPatternDxfExporter.EnsureThicknessDxfSubfolder(@"C:\Exports", 2.0);
        Assert(created == @"C:\Exports\2mm DXF FILES", $"Expected 'C:\\Exports\\2mm DXF FILES', got '{created}'");

        string reused = FlatPatternDxfExporter.EnsureThicknessDxfSubfolder(@"C:\Exports\2mm DXF FILES", 2.0);
        Assert(reused == @"C:\Exports\2mm DXF FILES", $"Should not double-nest existing folder, got '{reused}'");

        string reusedCase = FlatPatternDxfExporter.EnsureThicknessDxfSubfolder(@"C:\Exports\2MM dxf files\", 2.0);
        Assert(reusedCase == @"C:\Exports\2MM dxf files", $"Case-insensitive match should not double-nest, got '{reusedCase}'");
    }

    private static void TestCleanFacesNoMismatchAndDefaults()
    {
        var defaults = new ExportSettings();
        Assert(!defaults.OpenFolderAfterExport, "OpenFolderAfterExport should default to false");
        Assert(defaults.CleanConcentricCountersinks && defaults.RemoveDuplicateEdges && defaults.MarkMismatchedFeaturesAsEtch,
            "Face mismatch protections should default to true");

        // Clean matching plate + single normal hole -> NO mismatch triggered, NO etch entities emitted!
        var sb = new StringBuilder();
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 0, 100, 0, "101");
        AppendLine(sb, "IV_OUTER_PROFILE", 100, 0, 100, 60, "102");
        AppendLine(sb, "IV_OUTER_PROFILE", 100, 60, 0, 60, "103");
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 60, 0, 0, "104");
        AppendCircle(sb, "IV_INTERIOR_PROFILES", 50, 30, 5.0, "105");

        string dxf = WrapDxf(sb.ToString(), handseed: "200");
        var (output, res) = DxfVNotchProcessor.ProcessContent(dxf, new DxfNotchOptions { EnableNotches = false });

        Assert(!res.FaceMismatchDetected, "Clean matching faces must NOT trigger FaceMismatchDetected");
        Assert(res.CountersinksCleaned == 0, $"Expected 0 countersinks cleaned, got {res.CountersinksCleaned}");
        Assert(res.DuplicateEdgesRemoved == 0, $"Expected 0 duplicate edges removed, got {res.DuplicateEdgesRemoved}");
        Assert(res.FeatureEtchEntitiesEmitted == 0, $"Expected 0 etch entities, got {res.FeatureEtchEntitiesEmitted}");
        Assert(!ContainsLayerEntity(output, "IV_FEATURE_ETCH"), "Clean matching part must not contain IV_FEATURE_ETCH");
        Assert(string.IsNullOrEmpty(res.BuildWarningsSummary()), $"Clean part should have no warnings, got '{res.BuildWarningsSummary()}'");
    }

    private static void TestConcentricCountersinkCleanup()
    {
        // Plate with a countersunk hole at (50, 30): through-hole R=3.25 + countersink outer ring R=6.0
        var sb = new StringBuilder();
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 0, 100, 0, "101");
        AppendLine(sb, "IV_OUTER_PROFILE", 100, 0, 100, 60, "102");
        AppendLine(sb, "IV_OUTER_PROFILE", 100, 60, 0, 60, "103");
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 60, 0, 0, "104");
        AppendCircle(sb, "IV_INTERIOR_PROFILES", 50, 30, 3.25, "105");
        AppendCircle(sb, "IV_INTERIOR_PROFILES", 50, 30, 6.0, "106"); // Countersink ring!

        string dxf = WrapDxf(sb.ToString(), handseed: "200");
        var (output, res) = DxfVNotchProcessor.ProcessContent(dxf, new DxfNotchOptions
        {
            EnableNotches = false,
            CleanConcentricCountersinks = true,
            MarkMismatchedFeaturesAsEtch = true,
            ApplyLaserLayerColors = true
        });

        Assert(res.FaceMismatchDetected, "Concentric countersink must trigger FaceMismatchDetected");
        Assert(res.CountersinksCleaned == 1, $"Expected 1 countersink cleaned, got {res.CountersinksCleaned}");
        Assert(res.FeatureEtchEntitiesEmitted == 1, $"Expected 1 etch ring emitted, got {res.FeatureEtchEntitiesEmitted}");
        Assert(res.PierceCount == 2, $"Expected 2 laser pierces (1 outer + 1 small through-hole), got {res.PierceCount}");
        Assert(HasEntityLayerColor(output, "IV_FEATURE_ETCH", 5), "Countersink etch ring must be on IV_FEATURE_ETCH with ACI color 5 (Blue)");

        DxfPreviewGeometry geom = DxfPreviewGeometry.Parse(output);
        var cutCircles = geom.Circles.Where(c => c.Layer == "IV_INTERIOR_PROFILES").ToList();
        var etchCircles = geom.Circles.Where(c => c.Layer == "IV_FEATURE_ETCH").ToList();
        Assert(cutCircles.Count == 1 && Math.Abs(cutCircles[0].Radius - 3.25f) < 0.01f, "Only R=3.25 through-hole should remain on cut layer");
        Assert(etchCircles.Count == 1 && Math.Abs(etchCircles[0].Radius - 6.0f) < 0.01f, "R=6.0 countersink ring should be on IV_FEATURE_ETCH");
        AssertHandseedValid(output);
    }

    private static void TestDuplicateEdgesAndFeatureEtch()
    {
        // Plate with a duplicate overlapping outer edge + an opposite-side bevel line on IV_FEATURE_PROFILES_DOWN
        var sb = new StringBuilder();
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 0, 100, 0, "101");
        AppendLine(sb, "IV_OUTER_PROFILE", 100, 0, 0, 0, "102"); // Exact reversed duplicate edge!
        AppendLine(sb, "IV_OUTER_PROFILE", 100, 0, 100, 60, "103");
        AppendLine(sb, "IV_OUTER_PROFILE", 100, 60, 0, 60, "104");
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 60, 0, 0, "105");
        AppendLine(sb, "IV_FEATURE_PROFILES_DOWN", 2, 2, 98, 2, "106"); // Opposite-side bevel/chamfer edge

        string dxf = WrapDxf(sb.ToString(), handseed: "200");

        // Case A: MarkMismatchedFeaturesAsEtch = true
        var (outEtch, resEtch) = DxfVNotchProcessor.ProcessContent(dxf, new DxfNotchOptions
        {
            EnableNotches = false,
            RemoveDuplicateEdges = true,
            MarkMismatchedFeaturesAsEtch = true,
            ApplyLaserLayerColors = true
        });

        Assert(resEtch.FaceMismatchDetected, "Expected FaceMismatchDetected=true");
        Assert(resEtch.DuplicateEdgesRemoved == 1, $"Expected 1 duplicate edge removed, got {resEtch.DuplicateEdgesRemoved}");
        Assert(resEtch.FeatureEtchEntitiesEmitted == 1, $"Expected 1 feature etch entity, got {resEtch.FeatureEtchEntitiesEmitted}");
        Assert(resEtch.PolylinesEmitted == 1, $"Expected 1 clean closed outer polyline, got {resEtch.PolylinesEmitted}");
        Assert(HasEntityLayerColor(outEtch, "IV_FEATURE_ETCH", 5), "Bevel edge must be emitted on IV_FEATURE_ETCH (ACI 5)");
        Assert(!ContainsLayerEntity(outEtch, "IV_FEATURE_PROFILES_DOWN"), "Raw IV_FEATURE_PROFILES_DOWN should be remapped");
        AssertHandseedValid(outEtch);

        // Case B: MarkMismatchedFeaturesAsEtch = false -> cleanly strips opposite-side feature lines
        var (outClean, resClean) = DxfVNotchProcessor.ProcessContent(dxf, new DxfNotchOptions
        {
            EnableNotches = false,
            RemoveDuplicateEdges = true,
            MarkMismatchedFeaturesAsEtch = false
        });

        Assert(resClean.FaceMismatchDetected, "Mismatch should still be reported even when etch is disabled");
        Assert(resClean.FeatureEtchEntitiesEmitted == 0, "No etch entities should be emitted when MarkMismatchedFeaturesAsEtch=false");
        Assert(!ContainsLayerEntity(outClean, "IV_FEATURE_ETCH"), "No IV_FEATURE_ETCH should remain when disabled");
        Assert(!ContainsLayerEntity(outClean, "IV_FEATURE_PROFILES_DOWN"), "No IV_FEATURE_PROFILES_DOWN should remain when disabled");
    }

    private static bool HasEntityLayerColor(string dxf, string layer, int expectedAci)
    {
        string[] lines = dxf.Replace("\r\n", "\n").Split('\n');
        var pairs = new List<(int Code, string Val)>();
        for (int i = 0; i + 1 < lines.Length; i += 2)
        {
            if (int.TryParse(lines[i].Trim(), out int c)) pairs.Add((c, lines[i + 1].Trim()));
        }

        bool inEntities = false;
        string? curLayer = null;
        int? curColor = null;

        for (int i = 0; i < pairs.Count; i++)
        {
            var (c, v) = pairs[i];
            if (c == 2 && v == "ENTITIES") { inEntities = true; continue; }
            if (!inEntities) continue;
            if (c == 0)
            {
                if (curLayer is not null && curLayer.Equals(layer, StringComparison.OrdinalIgnoreCase) && curColor == expectedAci)
                    return true;
                if (v == "ENDSEC") break;
                curLayer = null;
                curColor = null;
            }
            else if (c == 8) curLayer = v;
            else if (c == 62 && int.TryParse(v, out int aci)) curColor = aci;
        }

        return curLayer is not null && curLayer.Equals(layer, StringComparison.OrdinalIgnoreCase) && curColor == expectedAci;
    }

    #endregion

    #region DXF Builders & Verification Helpers

    private static string BuildPlateWithVerticalBend(double width, double height, double bendX)
    {
        var sb = new StringBuilder();
        AppendLine(sb, "IV_OUTER_PROFILE", 0, 0, width, 0, "101");
        AppendLine(sb, "IV_OUTER_PROFILE", width, 0, width, height, "102");
        AppendLine(sb, "IV_OUTER_PROFILE", width, height, 0, height, "103");
        AppendLine(sb, "IV_OUTER_PROFILE", 0, height, 0, 0, "104");
        AppendLine(sb, "IV_BEND", bendX, 0, bendX, height, "105");
        return WrapDxf(sb.ToString(), handseed: "200");
    }

    private static string WrapDxf(string entitiesBody, string handseed)
    {
        return
            "  0\r\nSECTION\r\n  2\r\nHEADER\r\n" +
            "  9\r\n$ACADVER\r\n  1\r\nAC1032\r\n" +
            $"  9\r\n$HANDSEED\r\n  5\r\n{handseed}\r\n" +
            "  0\r\nENDSEC\r\n" +
            "  0\r\nSECTION\r\n  2\r\nENTITIES\r\n" +
            entitiesBody +
            "  0\r\nENDSEC\r\n" +
            "  0\r\nEOF\r\n";
    }

    private static void AppendLine(StringBuilder sb, string layer, double x1, double y1, double x2, double y2, string handle)
    {
        sb.AppendFormat(CultureInfo.InvariantCulture,
            "  0\r\nLINE\r\n  5\r\n{0}\r\n330\r\n1F\r\n100\r\nAcDbEntity\r\n  8\r\n{1}\r\n100\r\nAcDbLine\r\n" +
            " 10\r\n{2}\r\n 20\r\n{3}\r\n 11\r\n{4}\r\n 21\r\n{5}\r\n",
            handle, layer, x1, y1, x2, y2);
    }

    private static void AppendArc(StringBuilder sb, string layer, double cx, double cy, double r, double startDeg, double endDeg, string handle)
    {
        sb.AppendFormat(CultureInfo.InvariantCulture,
            "  0\r\nARC\r\n  5\r\n{0}\r\n330\r\n1F\r\n100\r\nAcDbEntity\r\n  8\r\n{1}\r\n100\r\nAcDbCircle\r\n" +
            " 10\r\n{2}\r\n 20\r\n{3}\r\n 40\r\n{4}\r\n100\r\nAcDbArc\r\n 50\r\n{5}\r\n 51\r\n{6}\r\n",
            handle, layer, cx, cy, r, startDeg, endDeg);
    }

    private static void AppendCircle(StringBuilder sb, string layer, double cx, double cy, double r, string handle)
    {
        sb.AppendFormat(CultureInfo.InvariantCulture,
            "  0\r\nCIRCLE\r\n  5\r\n{0}\r\n330\r\n1F\r\n100\r\nAcDbEntity\r\n  8\r\n{1}\r\n100\r\nAcDbCircle\r\n" +
            " 10\r\n{2}\r\n 20\r\n{3}\r\n 40\r\n{4}\r\n",
            handle, layer, cx, cy, r);
    }

    private sealed class ParsedPoly
    {
        public string Layer { get; set; } = "";
        public bool Closed { get; set; }
        public List<(double X, double Y, double Bulge)> Vertices { get; } = new();
    }

    private static List<ParsedPoly> ParseLwPolylines(string dxf)
    {
        string[] lines = dxf.Replace("\r\n", "\n").Split('\n');
        var pairs = new List<(int Code, string Val)>();
        for (int i = 0; i + 1 < lines.Length; i += 2)
        {
            if (int.TryParse(lines[i].Trim(), out int c))
            {
                pairs.Add((c, lines[i + 1].Trim()));
            }
        }

        var result = new List<ParsedPoly>();
        int idx = 0;
        while (idx < pairs.Count)
        {
            if (pairs[idx].Code == 0 && pairs[idx].Val == "LWPOLYLINE")
            {
                var poly = new ParsedPoly();
                idx++;
                bool hasV = false;
                double vx = 0, vy = 0, vb = 0;

                while (idx < pairs.Count && pairs[idx].Code != 0)
                {
                    var (c, v) = pairs[idx];
                    if (c == 8) poly.Layer = v;
                    else if (c == 70) poly.Closed = (int.Parse(v, CultureInfo.InvariantCulture) & 1) != 0;
                    else if (c == 10)
                    {
                        if (hasV) poly.Vertices.Add((vx, vy, vb));
                        vx = double.Parse(v, CultureInfo.InvariantCulture);
                        vy = 0;
                        vb = 0;
                        hasV = true;
                    }
                    else if (c == 20) vy = double.Parse(v, CultureInfo.InvariantCulture);
                    else if (c == 42) vb = double.Parse(v, CultureInfo.InvariantCulture);
                    idx++;
                }

                if (hasV) poly.Vertices.Add((vx, vy, vb));
                result.Add(poly);
            }
            else
            {
                idx++;
            }
        }

        return result;
    }

    private static IEnumerable<((double X, double Y) Start, (double X, double Y) End, double Bulge)> GetLoopSegments(ParsedPoly poly)
    {
        for (int i = 0; i < poly.Vertices.Count; i++)
        {
            var a = poly.Vertices[i];
            var b = poly.Vertices[(i + 1) % poly.Vertices.Count];
            yield return ((a.X, a.Y), (b.X, b.Y), a.Bulge);
        }
    }

    private static (double X, double Y) ArcMidpoint(double x1, double y1, double x2, double y2, double bulge)
    {
        double dx = x2 - x1, dy = y2 - y1;
        double chord = Math.Sqrt(dx * dx + dy * dy);
        double sweep = 4.0 * Math.Atan(bulge);
        double r = chord / (2.0 * Math.Sin(Math.Abs(sweep) * 0.5));
        double ux = dx / chord, uy = dy / chord;
        double lnx = -uy, lny = ux;
        double k = (1.0 - bulge * bulge) / (2.0 * bulge);
        double cx = (x1 + x2) * 0.5 + k * chord * 0.5 * lnx;
        double cy = (y1 + y2) * 0.5 + k * chord * 0.5 * lny;
        double a0 = Math.Atan2(y1 - cy, x1 - cx);
        double aMid = a0 + sweep * 0.5;
        return (cx + r * Math.Cos(aMid), cy + r * Math.Sin(aMid));
    }

    private static bool ContainsLayerEntity(string dxf, string layer)
    {
        string[] lines = dxf.Replace("\r\n", "\n").Split('\n');
        bool inEntities = false;
        for (int i = 0; i + 1 < lines.Length; i += 2)
        {
            int c = int.TryParse(lines[i].Trim(), out int code) ? code : -1;
            string v = lines[i + 1].Trim();
            if (c == 2 && v == "ENTITIES") inEntities = true;
            if (inEntities && c == 0 && v == "ENDSEC") break;
            if (inEntities && c == 8 && v.Equals(layer, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static ulong AssertHandseedValid(string dxf)
    {
        string[] lines = dxf.Replace("\r\n", "\n").Split('\n');
        var pairs = new List<(int Code, string Val)>();
        for (int i = 0; i + 1 < lines.Length; i += 2)
        {
            if (int.TryParse(lines[i].Trim(), out int c))
            {
                pairs.Add((c, lines[i + 1].Trim()));
            }
        }

        ulong? handseed = null;
        var seen = new HashSet<ulong>();

        for (int i = 0; i < pairs.Count; i++)
        {
            if (pairs[i].Code == 9 && pairs[i].Val == "$HANDSEED" && i + 1 < pairs.Count && pairs[i + 1].Code == 5)
            {
                Assert(ulong.TryParse(pairs[i + 1].Val, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong hs),
                    $"$HANDSEED '{pairs[i + 1].Val}' is not valid hex");
                handseed = hs;
                i++;
                continue;
            }

            if (pairs[i].Code is 5 or 105)
            {
                Assert(ulong.TryParse(pairs[i].Val, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong h),
                    $"Handle '{pairs[i].Val}' is not valid hex");
                Assert(seen.Add(h), $"Duplicate entity handle 0x{h:X}");
            }
        }

        Assert(handseed.HasValue, "$HANDSEED missing from HEADER section");
        foreach (ulong h in seen)
        {
            Assert(h < handseed!.Value, $"Entity handle 0x{h:X} is not strictly less than $HANDSEED 0x{handseed.Value:X}");
        }

        return handseed!.Value;
    }

    private static double Dist(double x1, double y1, double x2, double y2) =>
        Math.Sqrt((x1 - x2) * (x1 - x2) + (y1 - y2) * (y1 - y2));

    #endregion
}
