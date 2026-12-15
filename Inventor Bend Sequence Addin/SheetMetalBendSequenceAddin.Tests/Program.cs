using System.Drawing;
using SheetMetalBendSequenceAddin;

int passed = 0;
int failed = 0;

void RunTest(string name, Action body)
{
    try
    {
        body();
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"  [PASS] {name}");
        Console.ResetColor();
        passed++;
    }
    catch (Exception ex)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"  [FAIL] {name}: {ex.Message}");
        Console.ResetColor();
        failed++;
    }
}

void Assert(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

Console.WriteLine("=== SheetMetalBendSequenceAddin Unit Tests ===");

// 1. V-Die, Material UTS & Tonnage Physics
RunTest("V-Die selection, UTS lookup, and air-bending tonnage calculation", () =>
{
    double utsMs = BendSequencePredictor.ResolveMaterialUtsMpa("Mild Steel");
    double utsSs = BendSequencePredictor.ResolveMaterialUtsMpa("Stainless Steel 304");
    double utsAl = BendSequencePredictor.ResolveMaterialUtsMpa("Aluminum 5052");
    Assert(Math.Abs(utsMs - 420.0) < 0.1, $"Expected Mild Steel 420 MPa, got {utsMs}");
    Assert(Math.Abs(utsSs - 600.0) < 0.1, $"Expected SS304 600 MPa, got {utsSs}");
    Assert(Math.Abs(utsAl - 215.0) < 0.1, $"Expected Al5052 215 MPa, got {utsAl}");

    // Shop has ONLY V12 and V20 dies by default:
    // 1.5mm -> V12; 2.0mm -> V20; 3.0mm -> V20!
    double vDie15mm = BendSequencePredictor.RecommendVDieMm(1.5, 1.5, 8.0);
    double vDie2mm = BendSequencePredictor.RecommendVDieMm(2.0, 2.0, 8.0);
    Assert(Math.Abs(vDie15mm - 12.0) < 0.1, $"Expected V12 for 1.5mm sheet (shop dies 12/20), got V{vDie15mm}");
    Assert(Math.Abs(vDie2mm - 20.0) < 0.1, $"Expected V20 for 2.0mm sheet (shop dies 12/20), got V{vDie2mm}");

    // 2mm Mild Steel, 1000mm length, V20 -> ~12.2 metric tons
    double tons = BendSequencePredictor.EstimateAirBendingTonnageMetricTons(420.0, 2.0, 1000.0, 20.0);
    Assert(tons > 11.0 && tons < 13.5, $"Expected ~12.2 tons/m for 2mm MS on V20, got {tons:0.##}");

    double minFlange = BendSequencePredictor.ComputeMinSafeFlangeMm(20.0, 90.0, 2.0);
    Assert(minFlange >= 13.5 && minFlange <= 16.5, $"Expected min flange ~15mm on V20, got {minFlange:0.##}");
});

// 2. Outside-In Return Flange Ordering (C-Channel with Return Lips)
RunTest("C-Channel with return lips bends outer return flanges BEFORE inner walls", () =>
{
    var part = new PartBendAnalysis
    {
        PartName = "CChannel_ReturnLips",
        MaterialName = "Mild Steel",
        ThicknessMm = 2.0,
        FlatMinXMm = 0, FlatMaxXMm = 220, FlatMinYMm = 0, FlatMaxYMm = 100,
        Plates = new List<PlateNode>
        {
            RectPlate(0, 0, 20, 0, 100),     // Left outer lip (depth 2)
            RectPlate(1, 20, 60, 0, 100),    // Left wall (depth 1)
            RectPlate(2, 60, 160, 0, 100, isBase: true), // Base web (depth 0, largest)
            RectPlate(3, 160, 200, 0, 100),  // Right wall (depth 1)
            RectPlate(4, 200, 220, 0, 100)   // Right outer lip (depth 2)
        },
        Bends = new List<BendFeatureData>
        {
            // Intentionally add inner bends first to verify predictor reorders outside-in
            MakeBend("InnerLeft", 60, 0, 60, 100, 90, 2.0, BendDirection.Up, 2, 1),
            MakeBend("InnerRight", 160, 0, 160, 100, 90, 2.0, BendDirection.Up, 2, 3),
            MakeBend("OuterLeft", 20, 0, 20, 100, 90, 2.0, BendDirection.Up, 1, 0),
            MakeBend("OuterRight", 200, 0, 200, 100, 90, 2.0, BendDirection.Up, 3, 4)
        }
    };

    BendSequencePlan plan = BendSequencePredictor.Predict(part, new BendSequenceSettings());
    Assert(plan.Steps.Count == 4, $"Expected 4 bends, got {plan.Steps.Count}");
    Assert(plan.BasePlateId == 2, $"Expected BasePlateId=2, got {plan.BasePlateId}");

    int outerMaxStep = plan.Steps.Where(s => s.Bend.InternalName.StartsWith("Outer")).Max(s => s.StepNumber);
    int innerMinStep = plan.Steps.Where(s => s.Bend.InternalName.StartsWith("Inner")).Min(s => s.StepNumber);
    Assert(outerMaxStep < innerMinStep, $"Outer return lips (max step {outerMaxStep}) must bend before inner walls (min step {innerMinStep})!");
    Assert(plan.EstimatedPartFlips == 0, $"All UP bends should require 0 flips, got {plan.EstimatedPartFlips}");
});

// 3. Collinear Split-Tab Grouping
RunTest("Collinear split tabs are grouped into the same press-brake operation step", () =>
{
    var part = new PartBendAnalysis
    {
        PartName = "SplitTabs",
        MaterialName = "Mild Steel",
        ThicknessMm = 1.5,
        FlatMinXMm = 0, FlatMaxXMm = 200, FlatMinYMm = 0, FlatMaxYMm = 120,
        Plates = new List<PlateNode>
        {
            RectPlate(0, 0, 200, 0, 90, isBase: true),
            RectPlate(1, 10, 60, 90, 120),
            RectPlate(2, 140, 190, 90, 120)
        },
        Bends = new List<BendFeatureData>
        {
            MakeBend("TabLeft", 10, 90, 60, 90, 90, 1.5, BendDirection.Up, 0, 1),
            MakeBend("TabRight", 140, 90, 190, 90, 90, 1.5, BendDirection.Up, 0, 2)
        }
    };

    BendSequencePlan plan = BendSequencePredictor.Predict(part, new BendSequenceSettings { GroupCollinearBends = true });
    Assert(plan.Steps.Count == 2, "Expected 2 bend entries");
    Assert(plan.TotalOperationSteps == 1, $"Collinear tabs should merge into 1 operation step, got {plan.TotalOperationSteps}");
    Assert(plan.Steps.All(s => s.IsCollinearGroup), "Both bends should be flagged IsCollinearGroup=true");
});

// 4. Flip Minimization on Mixed UP/DOWN Part
RunTest("Mixed UP/DOWN bends minimize operator part flips", () =>
{
    var part = new PartBendAnalysis
    {
        PartName = "MixedDirections",
        MaterialName = "Aluminum 5052",
        ThicknessMm = 2.0,
        FlatMinXMm = 0, FlatMaxXMm = 200, FlatMinYMm = 0, FlatMaxYMm = 200,
        Plates = new List<PlateNode>
        {
            RectPlate(0, 40, 160, 40, 160, isBase: true),
            RectPlate(1, 0, 40, 40, 160),
            RectPlate(2, 160, 200, 40, 160),
            RectPlate(3, 40, 160, 0, 40),
            RectPlate(4, 40, 160, 160, 200)
        },
        Bends = new List<BendFeatureData>
        {
            // Interleaved UP, DOWN, UP, DOWN
            MakeBend("LeftUp", 40, 40, 40, 160, 90, 2.0, BendDirection.Up, 0, 1),
            MakeBend("BottomDown", 40, 40, 160, 40, 90, 2.0, BendDirection.Down, 0, 3),
            MakeBend("RightUp", 160, 40, 160, 160, 90, 2.0, BendDirection.Up, 0, 2),
            MakeBend("TopDown", 40, 160, 160, 160, 90, 2.0, BendDirection.Down, 0, 4)
        }
    };

    BendSequencePlan plan = BendSequencePredictor.Predict(part, new BendSequenceSettings { MinimizePartFlips = true });
    Assert(plan.EstimatedPartFlips == 1, $"Grouping UP together and DOWN together should take exactly 1 flip, got {plan.EstimatedPartFlips}");
});

// 5. 4-Sided Tray / Box Closing Bend Detection & Segmented Punch Advisory
RunTest("4-sided tray detects closing bends and issues segmented/horn punch advisory", () =>
{
    var part = new PartBendAnalysis
    {
        PartName = "Tray4Sided",
        MaterialName = "Mild Steel",
        ThicknessMm = 1.5,
        FlatMinXMm = 0, FlatMaxXMm = 260, FlatMinYMm = 0, FlatMaxYMm = 180,
        Plates = new List<PlateNode>
        {
            RectPlate(0, 30, 230, 30, 150, isBase: true),
            RectPlate(1, 0, 30, 30, 150),
            RectPlate(2, 230, 260, 30, 150),
            RectPlate(3, 30, 230, 0, 30),
            RectPlate(4, 30, 230, 150, 180)
        },
        Bends = new List<BendFeatureData>
        {
            MakeBend("ShortLeft", 30, 30, 30, 150, 90, 1.5, BendDirection.Up, 0, 1),
            MakeBend("ShortRight", 230, 30, 230, 150, 90, 1.5, BendDirection.Up, 0, 2),
            MakeBend("LongBottom", 30, 30, 230, 30, 90, 1.5, BendDirection.Up, 0, 3),
            MakeBend("LongTop", 30, 150, 230, 150, 90, 1.5, BendDirection.Up, 0, 4)
        }
    };

    BendSequencePlan plan = BendSequencePredictor.Predict(part, new BendSequenceSettings());
    Assert(plan.Steps.Count == 4, "Expected 4 tray bends");
    Assert(plan.Warnings.Any(w => w.Code == "BOX_CLEARANCE"), "Expected BOX_CLEARANCE warning for 4-sided tray closing bends");
    Assert(plan.Steps.Last().OperatorNote.Contains("segmented", StringComparison.OrdinalIgnoreCase), "Closing bend should advise segmented/horn punch");
});

// 6. Short Flange & Manual Inside-Out Critical Warning
RunTest("Short flange warning and manual inside-out critical warning", () =>
{
    var part = new PartBendAnalysis
    {
        PartName = "ShortLip",
        MaterialName = "Mild Steel",
        ThicknessMm = 3.0, // V-die = 25mm -> min safe flange ~17.5mm
        FlatMinXMm = 0, FlatMaxXMm = 140, FlatMinYMm = 0, FlatMaxYMm = 80,
        Plates = new List<PlateNode>
        {
            RectPlate(0, 0, 100, 0, 80, isBase: true),
            RectPlate(1, 100, 132, 0, 80),
            RectPlate(2, 132, 140, 0, 80) // 8mm flange < 17.5mm!
        },
        Bends = new List<BendFeatureData>
        {
            MakeBend("Wall", 100, 0, 100, 80, 90, 3.0, BendDirection.Up, 0, 1),
            MakeBend("TinyLip", 132, 0, 132, 80, 90, 3.0, BendDirection.Up, 1, 2)
        }
    };

    BendSequencePlan plan = BendSequencePredictor.Predict(part, new BendSequenceSettings());
    Assert(plan.Warnings.Any(w => w.Code == "SHORT_FLANGE"), "Expected SHORT_FLANGE warning for 8mm lip on 3mm sheet");

    // Simulate user manually swapping steps inside-out
    (plan.Steps[0], plan.Steps[1]) = (plan.Steps[1], plan.Steps[0]);
    plan.Steps[0].StepNumber = 1;
    plan.Steps[1].StepNumber = 2;
    BendSequencePredictor.RefreshDerivedSequenceData(plan);
    Assert(plan.Warnings.Any(w => w.Code == "INSIDE_OUT_ORDER" && w.Severity == BendWarningSeverity.Critical),
        "Expected Critical INSIDE_OUT_ORDER warning when user puts inner bend before outer lip");
});

// 7. 3D Kinematic Fold Simulator Accuracy (90 deg UP L-Bracket)
RunTest("3D kinematic fold simulator rotates L-bracket flange exactly +90 deg into +Z", () =>
{
    var part = new PartBendAnalysis
    {
        PartName = "LBracket",
        MaterialName = "Mild Steel",
        ThicknessMm = 2.0,
        FlatMinXMm = 0, FlatMaxXMm = 150, FlatMinYMm = 0, FlatMaxYMm = 60,
        Plates = new List<PlateNode>
        {
            RectPlate(0, 0, 100, 0, 60, isBase: true),
            RectPlate(1, 100, 150, 0, 60)
        },
        Bends = new List<BendFeatureData>
        {
            MakeBend("Bend1", 100, 0, 100, 60, 90.0, 2.0, BendDirection.Up, 0, 1)
        }
    };

    BendSequencePlan plan = BendSequencePredictor.Predict(part, new BendSequenceSettings());
    Assert(plan.SimulationStages.Count == 2, "Expected Stage 0 (flat) + Stage 1 (bent)");

    List<Point3D> foldedFlange = plan.SimulationStages[1].PlatePolygons3D[1];
    double maxZ = foldedFlange.Max(p => p.Z);
    Assert(Math.Abs(maxZ - 50.0) < 0.2, $"Expected 50mm flange to stand at Z=+50.0mm after 90° UP bend, got Z={maxZ:0.##}");
});

// 8. Barlow Font XML Sanitizer & FormattedText Builder
RunTest("BarlowFontEnforcer strips Arial/Tahoma overrides and enforces Barlow", () =>
{
    string dirty = "<StyleOverride Font='Arial' FontSize='0.35'>PART NO:</StyleOverride> <StyleOverride Font=\"Tahoma\">12345</StyleOverride>";
    string clean = BarlowFontEnforcer.SanitizeFormattedTextToBarlow(dirty, "Barlow");
    Assert(!clean.Contains("Arial", StringComparison.OrdinalIgnoreCase), $"Arial leaked into: {clean}");
    Assert(!clean.Contains("Tahoma", StringComparison.OrdinalIgnoreCase), $"Tahoma leaked into: {clean}");
    Assert(clean.Contains("Font='Barlow'"), $"Expected Font='Barlow' in: {clean}");

    string plain = "BEND #1: UP 90° R2.0";
    string wrapped = BarlowFontEnforcer.SanitizeFormattedTextToBarlow(plain, "Barlow");
    Assert(wrapped == "<StyleOverride Font='Barlow'>BEND #1: UP 90° R2.0</StyleOverride>", $"Unexpected plain wrap: {wrapped}");

    string formatted = BarlowFontEnforcer.BuildBarlowFormattedText("LINE 1 & 2\nLINE 3", "Barlow", 0.25, bold: true);
    Assert(formatted.Contains("Font='Barlow'") && formatted.Contains("Bold='True'") && formatted.Contains("&amp;") && formatted.Contains("<Br/>"),
        $"Unexpected BuildBarlowFormattedText output: {formatted}");
});

// 9. Drawing Layout Calculator Non-Overlapping Zones & Standard Scales
RunTest("DrawingLayoutCalculator produces clean non-overlapping A3/A4/A2 zones and valid scales", () =>
{
    var part = new PartBendAnalysis
    {
        PartName = "Enclosure",
        FlatMinXMm = 0, FlatMaxXMm = 320, FlatMinYMm = 0, FlatMaxYMm = 210,
        FoldedLengthMm = 200, FoldedWidthMm = 140, FoldedHeightMm = 60
    };
    var settings = new BendSequenceSettings { SheetSize = PreferredSheetSize.Auto };

    DrawingLayoutPlan layout = DrawingLayoutCalculator.CalculateLayout(part, bendCount: 6, settings);
    Assert(layout.ResolvedSheetSize == PreferredSheetSize.A3, $"Expected A3 for 320x210mm part, got {layout.ResolvedSheetSize}");
    Assert(layout.OrthoScale > 0 && layout.FlatScale > 0 && layout.IsoScale > 0, "All scales must be positive");
    Assert(layout.OrthoZoneCm.Bottom >= layout.FlatZoneCm.Top, "Ortho zone must sit cleanly above Flat Pattern zone without overlap");
    Assert(layout.RightInfoZoneCm.Left >= layout.FlatZoneCm.Right, "Right info column (Bend Table & Notes) must sit cleanly to the right of Flat Pattern zone");
    Assert(layout.IsoZoneCm.Left >= layout.OrthoZoneCm.Right, "Isometric zone must sit cleanly to the right of Orthographic zone");
    Assert(DrawingLayoutCalculator.FormatScaleLabel(0.5) == "1:2", "0.5 should format as 1:2");
    Assert(DrawingLayoutCalculator.FormatScaleLabel(1.0) == "1:1", "1.0 should format as 1:1");

    // Verify all explicit sheet sizes (A4, A3, A2, A1) compute safely with compact Yatri Title Block & Datum-Only View!
    foreach (PreferredSheetSize sz in new[] { PreferredSheetSize.A4, PreferredSheetSize.A3, PreferredSheetSize.A2, PreferredSheetSize.A1 })
    {
        var s2 = new BendSequenceSettings { SheetSize = sz, IncludeDatumReferenceView = true, IncludeGdtAndDatums = true };
        DrawingLayoutPlan lp = DrawingLayoutCalculator.CalculateLayout(
            part, bendCount: 4, s2, titleBlockHeightCm: BarlowTitleBlockBuilder.HeightCm, titleBlockWidthCm: BarlowTitleBlockBuilder.WidthCm);
        Assert(lp.OrthoZoneCm.Width > 0 && lp.FlatZoneCm.Width > 0 && lp.RightInfoZoneCm.Width > 0 && lp.DatumZoneCm.Width > 0 && lp.DatumZoneCm.Height > 0,
            $"All layout zones (including DatumZoneCm) must be positive on sheet size {sz}");
        Assert(lp.IsoZoneCm.Bottom >= lp.DatumZoneCm.Top, $"Iso zone must sit cleanly above Datum-Only zone on {sz}");
        Assert(lp.DatumZoneCm.Left >= lp.OrthoZoneCm.Right, $"Datum-Only zone must sit cleanly right of Ortho zone on {sz}");
    }
});

// 10. Settings Sanitization & Icon Generation
RunTest("BendSequenceSettings sanitization and vector ribbon icon generation", () =>
{
    var s = new BendSequenceSettings { VDieMultiplier = 99, FontFamilyName = "", GeneralToleranceStandard = "", SurfaceFinish = "" };
    s.Sanitize();
    Assert(Math.Abs(s.VDieMultiplier - 8.0) < 0.01, "Invalid VDieMultiplier should reset to 8.0");
    Assert(s.FontFamilyName == "Barlow", "Empty font should default to Barlow");
    Assert(s.GeneralToleranceStandard == "+/-0.5mm, +/-0.5 degrees", "Empty tolerance should default to +/-0.5mm, +/-0.5 degrees");
    Assert(!string.IsNullOrWhiteSpace(s.SurfaceFinish), "Empty finish should restore default");

    using Bitmap icon16 = PictureDispConverter.CreateBendSequenceIcon(16);
    using Bitmap icon32 = PictureDispConverter.CreateBendSequenceIcon(32);
    using Bitmap batch32 = PictureDispConverter.CreateBatchDrawingIcon(32);
    Assert(icon16.Width == 16 && icon32.Width == 32 && batch32.Width == 32, "Icon dimensions mismatch");
});

// 11. Custom Stationary Base Plate Override
RunTest("Custom stationary base plate override recomputes bend tree from chosen plate", () =>
{
    var part = new PartBendAnalysis
    {
        PartName = "UChannel",
        MaterialName = "Mild Steel",
        ThicknessMm = 2.0,
        FlatMinXMm = 0, FlatMaxXMm = 200, FlatMinYMm = 0, FlatMaxYMm = 80,
        Plates = new List<PlateNode>
        {
            RectPlate(0, 0, 50, 0, 80),
            RectPlate(1, 50, 150, 0, 80, isBase: true),
            RectPlate(2, 150, 200, 0, 80)
        },
        Bends = new List<BendFeatureData>
        {
            MakeBend("Left", 50, 0, 50, 80, 90, 2.0, BendDirection.Up, 1, 0),
            MakeBend("Right", 150, 0, 150, 80, 90, 2.0, BendDirection.Up, 1, 2)
        }
    };

    BendSequencePlan planDefault = BendSequencePredictor.Predict(part, new BendSequenceSettings());
    Assert(planDefault.BasePlateId == 1, "Default base should be largest plate (1)");
    Assert(planDefault.Steps.All(s => s.TreeDepth == 1), "Both bends are depth 1 from center web");

    BendSequencePlan planOverride = BendSequencePredictor.Predict(part, new BendSequenceSettings(), basePlateOverrideId: 0);
    Assert(planOverride.BasePlateId == 0, "Overridden base should be plate 0");
    Assert(planOverride.Steps.Any(s => s.TreeDepth == 2), "Far flange should now be depth 2 from plate 0");
});

// 12. 3D Geometric Punch / Die Envelope Collision Detection
RunTest("3D kinematic simulator detects overhanging return-flange punch collision", () =>
{
    // Closed C-box: Base web is only 50mm wide, Right wall is 40mm tall, Right return lip is 60mm long!
    // When Right wall + Right return lip bend UP 90 deg each, the 60mm return lip reaches completely across
    // the 50mm base web directly over the Left bend line (x=0) at Z=40mm -> real punch collision!
    var part = new PartBendAnalysis
    {
        PartName = "OverhangingBox",
        MaterialName = "Mild Steel",
        ThicknessMm = 2.0,
        FlatMinXMm = -40, FlatMaxXMm = 150, FlatMinYMm = 0, FlatMaxYMm = 80,
        Plates = new List<PlateNode>
        {
            RectPlate(0, -40, 0, 0, 80),                // Left wall
            RectPlate(1, 0, 50, 0, 80, isBase: true),   // Narrow 50mm base web
            RectPlate(2, 50, 90, 0, 80),                // 40mm tall right wall
            RectPlate(3, 90, 150, 0, 80)                // 60mm long overhanging return top!
        },
        Bends = new List<BendFeatureData>
        {
            MakeBend("LeftWall", 0, 0, 0, 80, 90, 2.0, BendDirection.Up, 1, 0),
            MakeBend("RightWall", 50, 0, 50, 80, 90, 2.0, BendDirection.Up, 1, 2),
            MakeBend("LongReturnTop", 90, 0, 90, 80, 90, 2.0, BendDirection.Up, 2, 3)
        }
    };

    BendSequencePlan plan = BendSequencePredictor.Predict(part, new BendSequenceSettings());
    // Force sequence: LongReturnTop (1) -> RightWall (2) -> LeftWall (3) so the 60mm top overhangs x=0 before LeftWall bends!
    var bTop = plan.Steps.First(s => s.Bend.InternalName == "LongReturnTop");
    var bRight = plan.Steps.First(s => s.Bend.InternalName == "RightWall");
    var bLeft = plan.Steps.First(s => s.Bend.InternalName == "LeftWall");
    plan.Steps.Clear();
    bTop.StepNumber = 1;
    bRight.StepNumber = 2;
    bLeft.StepNumber = 3;
    plan.Steps.AddRange(new[] { bTop, bRight, bLeft });

    BendSequencePredictor.RefreshDerivedSequenceData(plan);
    Assert(bLeft.HasGeometricPunchCollision, "LeftWall should flag HasGeometricPunchCollision when 60mm top overhangs x=0 at Z=40mm!");
    Assert(plan.Warnings.Any(w => w.Code == "PUNCH_COLLISION" && w.Severity == BendWarningSeverity.Critical),
        "Expected Critical PUNCH_COLLISION warning!");
});

// 13. Barlow HTML Setup Sheet & CSV Export
RunTest("Barlow HTML Press-Brake Setup Sheet (with SVGs) and CSV export", () =>
{
    var part = new PartBendAnalysis
    {
        PartName = "Bracket_Test",
        PartNumber = "BRK-001",
        MaterialName = "Mild Steel",
        ThicknessMm = 2.0,
        FlatMinXMm = 0, FlatMaxXMm = 160, FlatMinYMm = 0, FlatMaxYMm = 80,
        FoldedLengthMm = 110, FoldedWidthMm = 80, FoldedHeightMm = 50,
        Plates = new List<PlateNode>
        {
            RectPlate(0, 0, 110, 0, 80, isBase: true),
            RectPlate(1, 110, 160, 0, 80)
        },
        Bends = new List<BendFeatureData>
        {
            MakeBend("B1", 110, 0, 110, 80, 90, 2.0, BendDirection.Up, 0, 1)
        }
    };
    var settings = new BendSequenceSettings { FontFamilyName = "Barlow", SurfaceFinish = "Powder Coat Black" };
    BendSequencePlan plan = BendSequencePredictor.Predict(part, settings);

    string html = BendSetupSheetExporter.BuildHtmlContent(plan, settings);
    Assert(html.Contains("font-family: 'Barlow'"), "HTML Setup Sheet must enforce Barlow font");
    Assert(html.Contains("<svg"), "HTML Setup Sheet must embed crisp SVG diagrams");
    Assert(html.Contains("Powder Coat Black"), "HTML Setup Sheet must include Surface Finish");
    Assert(plan.RecommendedPressBrakeCapacityTons >= 5.0, "Recommended press-brake tonnage should be >= 5t");

    string tempCsv = Path.Combine(Path.GetTempPath(), $"BendSeqTest_{Guid.NewGuid():N}.csv");
    try
    {
        BendSetupSheetExporter.ExportCsvBendTable(plan, tempCsv);
        string[] lines = File.ReadAllLines(tempCsv);
        Assert(lines.Length == 2 && lines[0].StartsWith("Step,BendID"), "CSV should contain header + 1 bend row");
    }
    finally
    {
        if (File.Exists(tempCsv)) File.Delete(tempCsv);
    }
});

// 14. Scale 1:1-First Policy
RunTest("Scale calculator tries 1:1 first and reduces cleanly without enlarging beyond 1:1", () =>
{
    double sSmall = DrawingLayoutCalculator.PickStandardScale(8.0, 5.0, 20.0, 12.0);
    Assert(Math.Abs(sSmall - 1.0) < 1e-6, $"Small part that fits should stay 1:1, got {sSmall}");
    Assert(DrawingLayoutCalculator.FormatScaleLabel(sSmall) == "1:1", "Expected '1:1'");

    double sMedium = DrawingLayoutCalculator.PickStandardScale(30.0, 10.0, 20.0, 12.0);
    Assert(Math.Abs(sMedium - (1.0 / 1.5)) < 1e-4, $"30cm part in 20cm zone should reduce to 1:1.5, got {sMedium}");

    double sLong = DrawingLayoutCalculator.PickStandardScale(58.1, 4.5, 22.0, 10.0);
    Assert(Math.Abs(sLong - (1.0 / 3.0)) < 1e-4, $"58.1cm part in 22cm zone should pick 1:3, got {sLong}");
    Assert(DrawingLayoutCalculator.FormatScaleLabel(sLong) == "1:3", $"Expected '1:3', got {DrawingLayoutCalculator.FormatScaleLabel(sLong)}");
});

// 15. Flat Pattern Bend ID-Only Mode & Custom Barlow Title Block Prompt Values
RunTest("Flat pattern uses Bend ID only with Bend Table, and Title Block includes Ajay Oli, Qty, Thickness, Scale", () =>
{
    var step = new PredictedBendStep
    {
        StepNumber = 1,
        BendId = "B1",
        Bend = MakeBend("B1", 0, 0, 0, 50, 90, 2.0, BendDirection.Up, 0, 1)
    };
    Assert(ManufacturingDrawingGenerator.BuildFlatPatternBendLabel(step, idOnlyMode: true) == "B1",
        "Flat pattern callout must show ONLY Bend ID when Bend Sequence Table is enabled");
    Assert(ManufacturingDrawingGenerator.BuildFlatPatternBendLabel(step, idOnlyMode: false).Contains("UP 90"),
        "Full callout mode should include direction and angle");

    var tb = new TitleBlockSheetValues
    {
        MadeBy = "Ajay Oli",
        PartName = "P1_CH_701_010^P1_CH_701_FrontFrame_LongName_Extra",
        Material = "Mild Steel",
        ThicknessText = "2 mm",
        QuantityText = BarlowTitleBlockBuilder.FormatQuantityN(4),
        ScaleText = "1:2",
        SheetText = "2 of 5",
        RevisionNumber = "0"
    };
    string[] prompts = BarlowTitleBlockBuilder.BuildPromptStrings(tb);
    Assert(prompts.Length == 9, "Expected 9 Yatri Title Block prompt entries");
    Assert(prompts[0].Length <= 36, "Long Part Name must truncate cleanly so it never overflows Title Block cell");
    Assert(prompts[1] == "Ajay Oli", "Prompt 1 must be Drawn By (Ajay Oli)");
    Assert(prompts[3] == "4N", "Prompt 3 must be Qty using N convention (4N)");
    Assert(prompts[4] == "2 mm", "Prompt 4 must be Thickness");
    Assert(prompts[6] == "1:2", "Prompt 6 must be Scale");
    Assert(prompts[7] == "2 of 5", "Prompt 7 must be Sheet (2 of 5)");
    Assert(prompts[8] == "0", "Prompt 8 must be Rev No");
});

// 16. GD&T Tolerances & Thickness-Grouped Multi-Sheet Batch Grouping
RunTest("GD&T sheet-metal tolerances and thickness-grouped multi-sheet batch grouping", () =>
{
    var (flat, perp, pos, prof) = ManufacturingDrawingGenerator.ComputeSheetMetalGdtTolerances(2.0, 580.0);
    Assert(flat > 0 && perp > 0 && pos > 0 && prof > 0, "GD&T tolerances must be positive");

    var mockParts = new[]
    {
        (Name: "PartA", Thick: 2.0),
        (Name: "PartB", Thick: 1.5),
        (Name: "PartC", Thick: 2.0),
        (Name: "PartD", Thick: 3.0),
        (Name: "PartE", Thick: 1.5)
    };
    var groups = AssemblyBendBatchProcessor.GroupItemsByThickness(mockParts, x => x.Thick);
    Assert(groups.Count == 3, $"Expected 3 thickness groups (1.5mm, 2mm, 3mm), got {groups.Count}");
    Assert(groups[0].ThicknessTag == "1.5mm" && groups[0].Items.Count == 2, "1.5mm group should hold 2 parts (2 sheets)");
    Assert(groups[1].ThicknessTag == "2mm" && groups[1].Items.Count == 2, "2mm group should hold 2 parts (2 sheets)");
    Assert(groups[2].ThicknessTag == "3mm" && groups[2].Items.Count == 1, "3mm group should hold 1 part (1 sheet)");
});

// 17. Shop V12/V20-Only Dies, Review-Before-Save Default & Prefix/Suffix Thickness Naming
RunTest("Shop V12/V20-only enforcement, thickness prefix/suffix naming, and review-before-save default", () =>
{
    var defaults = new BendSequenceSettings();
    Assert(defaults.SaveDrawingAutomatically == false, "Default must NOT auto-save drawings until user checks them!");
    Assert(defaults.KeepDrawingOpenInInventor == true, "Default must keep drawings open in Inventor for review!");

    double[] dies = defaults.GetAvailableVDiesMm();
    Assert(dies.Length == 2 && dies[0] == 12.0 && dies[1] == 20.0, "Default shop V-dies must be [12, 20] only");

    // 4mm plate clamps to V20 and emits VDIE_CAPACITY caution warning
    var thickPart = new PartBendAnalysis
    {
        PartName = "HeavyBracket",
        MaterialName = "Mild Steel",
        ThicknessMm = 4.0,
        FlatMinXMm = 0, FlatMaxXMm = 200, FlatMinYMm = 0, FlatMaxYMm = 100,
        Plates = new List<PlateNode> { RectPlate(0, 0, 120, 0, 100, isBase: true), RectPlate(1, 120, 200, 0, 100) },
        Bends = new List<BendFeatureData> { MakeBend("B1", 120, 0, 120, 100, 90, 4.0, BendDirection.Up, 0, 1) }
    };
    BendSequencePlan thickPlan = BendSequencePredictor.Predict(thickPart, defaults);
    Assert(Math.Abs(thickPlan.RecommendedPrimaryVDieMm - 20.0) < 0.1, "4mm sheet must clamp to max shop die V20");
    Assert(thickPlan.Warnings.Any(w => w.Code == "VDIE_CAPACITY"), "Expected VDIE_CAPACITY caution when thickness exceeds V20 ideal");

    string pre = ManufacturingDrawingGenerator.BuildDrawingFileName("FrontFrame", 2.0, true, ThicknessNamePosition.Prefix);
    string suf = ManufacturingDrawingGenerator.BuildDrawingFileName("FrontFrame", 2.0, true, ThicknessNamePosition.Suffix);
    string none = ManufacturingDrawingGenerator.BuildDrawingFileName("FrontFrame", 2.0, false, ThicknessNamePosition.Prefix);
    Assert(pre == "2mm_FrontFrame.idw", $"Expected '2mm_FrontFrame.idw', got '{pre}'");
    Assert(suf == "FrontFrame_2mm.idw", $"Expected 'FrontFrame_2mm.idw', got '{suf}'");
    Assert(none == "FrontFrame.idw", $"Expected 'FrontFrame.idw', got '{none}'");
});

// 18. Three Drawing Tolerance Modes (Normal Mfg / Tolerances Only / GD&T Datums + Tolerances)
RunTest("Three drawing modes toggle Datum-Only View and GD&T flags cleanly", () =>
{
    var samplePart = new PartBendAnalysis
    {
        PartName = "ModeTest",
        FlatMinXMm = 0, FlatMaxXMm = 260, FlatMinYMm = 0, FlatMaxYMm = 120,
        FoldedLengthMm = 200, FoldedWidthMm = 100, FoldedHeightMm = 50
    };

    var sNormal = new BendSequenceSettings { ToleranceMode = DrawingToleranceMode.NormalManufacturing };
    Assert(!sNormal.IncludeDatums && !sNormal.IncludeGeometricTolerances, "Normal mode must disable both datums and GD&T");
    DrawingLayoutPlan lpNormal = DrawingLayoutCalculator.CalculateLayout(samplePart, 2, sNormal);
    Assert(lpNormal.DatumZoneCm.Width == 0, "Normal mode must not allocate a Datum-Only view zone");

    var sTolOnly = new BendSequenceSettings { ToleranceMode = DrawingToleranceMode.ManufacturingWithTolerancesOnly };
    Assert(!sTolOnly.IncludeDatums && sTolOnly.IncludeGeometricTolerances, "Tolerances-Only mode must enable tolerances without datums");
    DrawingLayoutPlan lpTolOnly = DrawingLayoutCalculator.CalculateLayout(samplePart, 2, sTolOnly);
    Assert(lpTolOnly.DatumZoneCm.Width == 0, "Tolerances-Only mode must not allocate a Datum-Only view zone");

    var sFull = new BendSequenceSettings { ToleranceMode = DrawingToleranceMode.GdtDatumsAndTolerances, IncludeDatumReferenceView = true };
    Assert(sFull.IncludeDatums && sFull.IncludeGeometricTolerances, "Full GD&T mode must enable both datums and tolerances");
    DrawingLayoutPlan lpFull = DrawingLayoutCalculator.CalculateLayout(samplePart, 2, sFull);
    Assert(lpFull.DatumZoneCm.Width > 0 && lpFull.DatumZoneCm.Height > 0, "Full GD&T mode must allocate Datum-Only view zone");

    var sFlatIso = new BendSequenceSettings { ToleranceMode = DrawingToleranceMode.FlatPatternIsoAndBendTable };
    Assert(sFlatIso.IsFlatIsoBendTableOnlyMode && !sFlatIso.IncludeDatums && !sFlatIso.IncludeGeometricTolerances,
        "Flat+Iso+BendTable mode must disable datums/GD&T and activate dedicated flat-iso layout");
    foreach (PreferredSheetSize sz in new[] { PreferredSheetSize.A4, PreferredSheetSize.A3, PreferredSheetSize.A2, PreferredSheetSize.A1 })
    {
        sFlatIso.SheetSize = sz;
        DrawingLayoutPlan lpFI = DrawingLayoutCalculator.CalculateLayout(
            samplePart, 4, sFlatIso, titleBlockHeightCm: BarlowTitleBlockBuilder.HeightCm, titleBlockWidthCm: BarlowTitleBlockBuilder.WidthCm);
        Assert(lpFI.IsFlatIsoRightColumnLayout, $"Expected full-height Flat + right-column Iso layout on {sz}");
        Assert(lpFI.OrthoZoneCm.Width == 0 && lpFI.DatumZoneCm.Width == 0, $"Ortho & Datum zones must be disabled on {sz}");
        Assert(lpFI.FlatZoneCm.Width > 5 && lpFI.FlatZoneCm.Height > 12, $"Flat Pattern must get full sheet height on {sz}");
        Assert(lpFI.IsoZoneCm.Left >= lpFI.FlatZoneCm.Right && lpFI.IsoZoneCm.Width > 5, $"Iso view must sit cleanly in right column on {sz}");
    }
});

Console.WriteLine();
Console.WriteLine($"Results: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;

static PlateNode RectPlate(int id, double x0, double x1, double y0, double y1, bool isBase = false) => new()
{
    Id = id,
    AreaMm2 = (x1 - x0) * (y1 - y0),
    Centroid = new Point2D((x0 + x1) * 0.5, (y0 + y1) * 0.5),
    IsInventorBaseFace = isBase,
    MinX = x0, MaxX = x1, MinY = y0, MaxY = y1,
    OutlinePolygon = new List<Point2D>
    {
        new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)
    }
};

static BendFeatureData MakeBend(
    string name, double x1, double y1, double x2, double y2,
    double angleDeg, double radiusMm, BendDirection dir, int plateA, int plateB) => new()
{
    InternalName = name,
    AngleDeg = angleDeg,
    InnerRadiusMm = radiusMm,
    Direction = dir,
    StartMm = new Point2D(x1, y1),
    EndMm = new Point2D(x2, y2),
    PlateAId = plateA,
    PlateBId = plateB
};
