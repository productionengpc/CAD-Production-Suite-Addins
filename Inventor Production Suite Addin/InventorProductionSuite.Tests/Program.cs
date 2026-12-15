using System.IO.Compression;
using InventorProductionSuite.Core;
using InventorProductionSuite.Modules.DfmChecker;
using InventorProductionSuite.Modules.DrawingAuditor;
using InventorProductionSuite.Modules.DxfEtchMarker;
using InventorProductionSuite.Modules.EcoComparator;
using InventorProductionSuite.Modules.PackingCg;
using InventorProductionSuite.Modules.PemHoleValidator;
using InventorProductionSuite.Modules.PressBrakePlanner;
using InventorProductionSuite.Modules.ProductionBom;
using InventorProductionSuite.Modules.PropertiesManager;
using InventorProductionSuite.Modules.SheetNesting;
using InventorProductionSuite.Modules.ShopTraveler;
using InventorProductionSuite.Modules.SwShortcuts;
using InventorProductionSuite.Modules.WeldmentKitting;
using SheetMetalBendSequenceAddin;

namespace InventorProductionSuite.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static int Main()
    {
        Console.WriteLine("=== InventorProductionSuite Unit Tests ===");

        Run("SimpleXlsxWriter creates valid multi-sheet OpenXML .xlsx", TestXlsxWriter);
        Run("InventorHelper classifies SheetMetal, Tube, CNC, Hardware, Purchased", TestComponentClassifier);
        Run("DFM Analyzer flags tiny holes, hole-to-bend, short flange, tight radius, oversized blank, duplicate P/N", TestDfmAnalyzer);
        Run("PropertiesManager auto-numbers fabricated parts and detects duplicate P/N", TestPropertiesManager);
        Run("ProductionBomCalculator computes accurate mass, paint area, costs, rollup & exports", TestProductionBom);
        Run("SheetNestingEngine packs 2D blanks without overlap, respects margins/rotation, flags oversized", TestSheetNesting);
        Run("WeldmentKittingEngine optimizes 1D stock bars with kerf & trim and rolls up hardware kit", TestWeldmentKitting);
        Run("Integrated BendSequencePredictor still predicts valid bend sequences", TestIntegratedBendPredictor);
        Run("DxfPartEtchMarker injects single-stroke ETCH_MARK lines and updates $HANDSEED", TestDxfEtchMarker);
        Run("EcoComparatorEngine detects Added, Removed, GeometryModified, QtyChanged & persists JSON", TestEcoComparator);
        Run("Code128SvgGenerator & ShopTravelerGenerator output valid scannable SVG travelers", TestShopTraveler);
        Run("PressBrakePlannerEngine assigns right press brakes, groups V-dies & flags over-capacity", TestPressBrakePlanner);
        Run("PemHoleValidatorEngine matches PEM M6, catches near-miss diameters & tight bend anvil clearance", TestPemHoleValidator);
        Run("PackingCgEngine computes crate size, CBM, pallet fit & flags unbalanced lifting CG", TestPackingCg);
        Run("DrawingAuditorEngine exports styled Excel & HTML drawing QC reports", TestDrawingAuditExports);
        Run("SwShortcuts 12/8/4-direction clock math, cancel deadzone, key combos & JSON profile roundtrip", TestSwShortcuts);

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
            Console.WriteLine($"  [PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"  [FAIL] {name}\n         {ex.Message}");
        }
    }

    private static void Assert(bool cond, string message)
    {
        if (!cond) throw new InvalidOperationException(message);
    }

    private static void TestXlsxWriter()
    {
        Assert(SimpleXlsxWorkbook.GetColLetter(0) == "A", "Col 0 should be A");
        Assert(SimpleXlsxWorkbook.GetColLetter(25) == "Z", "Col 25 should be Z");
        Assert(SimpleXlsxWorkbook.GetColLetter(26) == "AA", "Col 26 should be AA");

        string tmp = Path.Combine(Path.GetTempPath(), $"ips_test_{Guid.NewGuid():N}.xlsx");
        try
        {
            var wb = new SimpleXlsxWorkbook();
            var s1 = wb.AddSheet("BOM Summary");
            s1.SetHeaders("Item", "Qty", "Cost");
            s1.AddRow("Bracket", 4, 12.55);
            s1.AddTotalRow("TOTAL", 4, 12.55);

            var s2 = wb.AddSheet("Alerts: /Test*Name?");
            s2.SetHeaders("Status", "Note");
            s2.AddStyledRow(XlsxRowKind.Error, "ERROR", "Check <hole> & bend");
            wb.Save(tmp);

            Assert(File.Exists(tmp), "XLSX file not created.");
            using ZipArchive zip = ZipFile.OpenRead(tmp);
            Assert(zip.GetEntry("[Content_Types].xml") is not null, "Missing [Content_Types].xml");
            Assert(zip.GetEntry("xl/workbook.xml") is not null, "Missing xl/workbook.xml");
            Assert(zip.GetEntry("xl/styles.xml") is not null, "Missing xl/styles.xml");
            Assert(zip.GetEntry("xl/worksheets/sheet1.xml") is not null, "Missing sheet1.xml");
            Assert(zip.GetEntry("xl/worksheets/sheet2.xml") is not null, "Missing sheet2.xml");
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    private static void TestComponentClassifier()
    {
        Assert(InventorHelper.ClassifyPart(true, false, false, "", "Bracket", "", "", "") == ComponentCategory.SheetMetal, "Expected SheetMetal");
        Assert(InventorHelper.ClassifyPart(false, false, true, "", "Frame01", "RHS 50x50x3", "", "") == ComponentCategory.TubeOrFrame, "Expected TubeOrFrame");
        Assert(InventorHelper.ClassifyPart(false, false, false, "", "ISO 4762 M6x20 SHCS", "Socket Head Cap Screw", "", "") == ComponentCategory.HardwareFastener, "Expected HardwareFastener");
        Assert(InventorHelper.ClassifyPart(false, true, false, @"C:\Content Center\Motor.ipt", "StepperMotor", "NEMA23", "", "") == ComponentCategory.PurchasedComponent, "Expected PurchasedComponent");
        Assert(InventorHelper.ClassifyPart(false, false, false, "", "SpindleBlock", "Machined Aluminum Block", "", "") == ComponentCategory.MachinedOrSolid, "Expected MachinedOrSolid");
    }

    private static void TestDfmAnalyzer()
    {
        var settings = new SuiteSettings
        {
            MinHoleToThicknessRatio = 1.0,
            MinHoleToBendDistanceMultiplier = 2.5,
            DefaultVDieMultiplier = 8.0,
            MinFlangeToThicknessRatio = 4.0,
            MinBendRadiusToThicknessRatio = 0.5,
            SheetWidthMm = 2500,
            SheetHeightMm = 1250,
            SheetEdgeMarginMm = 15
        };

        var analysis = new PartBendAnalysis
        {
            PartName = "BadBracket",
            ThicknessMm = 3.0,
            FlatMinXMm = 0,
            FlatMaxXMm = 2600, // Oversized > 2470 usable
            FlatMinYMm = 0,
            FlatMaxYMm = 200
        };
        // Base plate (0..2594) + short flange plate (2594..2600 -> 6mm flange < V-die min)
        analysis.Plates.Add(new PlateNode { Id = 0, AreaMm2 = 2594 * 200, MinX = 0, MaxX = 2594, MinY = 0, MaxY = 200, Centroid = new Point2D(1297, 100), IsInventorBaseFace = true });
        analysis.Plates.Add(new PlateNode { Id = 1, AreaMm2 = 6 * 200, MinX = 2594, MaxX = 2600, MinY = 0, MaxY = 200, Centroid = new Point2D(2597, 100) });

        // Tiny hole Ø2.0mm in 3mm sheet (< 0.75*t -> SM-02 Error) AND close to bend line (SM-03)
        analysis.FlatHoles.Add(new Circle2D(new Point2D(2591.0, 50.0), 1.0));
        // Bend at X=2594 with tight radius 0.5mm (< 1.5mm -> SM-05 Error) and short 6mm flange (SM-04)
        analysis.Bends.Add(new BendFeatureData
        {
            Index = 0,
            StartMm = new Point2D(2594, 0),
            EndMm = new Point2D(2594, 200),
            AngleDeg = 90,
            InnerRadiusMm = 0.5,
            PlateAId = 0,
            PlateBId = 1
        });

        var report = new DfmReport { DocumentName = "TestAsm" };
        DfmAnalyzer.EvaluateSheetMetalGeometry(analysis, "PN-100", "", settings, report);

        var comps = new List<ScannedComponent>
        {
            new() { PartName = "A", PartNumber = "DUP-1" },
            new() { PartName = "B", PartNumber = "DUP-1" }
        };
        DfmAnalyzer.CheckDuplicatePartNumbers(comps, report);

        var codes = report.Issues.Select(i => i.RuleCode).ToHashSet();
        Assert(codes.Contains("SM-02"), "Expected SM-02 (tiny hole)");
        Assert(codes.Contains("SM-03"), "Expected SM-03 (hole near bend)");
        Assert(codes.Contains("SM-04"), "Expected SM-04 (short flange)");
        Assert(codes.Contains("SM-05"), "Expected SM-05 (tight bend radius)");
        Assert(codes.Contains("SM-06"), "Expected SM-06 (oversized blank)");
        Assert(codes.Contains("ENG-01"), "Expected ENG-01 (duplicate P/N)");
        Assert(!report.IsReleaseReady, "Report with errors should not be release ready");

        string tmpXlsx = Path.Combine(Path.GetTempPath(), $"dfm_{Guid.NewGuid():N}.xlsx");
        string tmpHtml = Path.Combine(Path.GetTempPath(), $"dfm_{Guid.NewGuid():N}.html");
        try
        {
            DfmAnalyzer.ExportToExcel(report, tmpXlsx);
            DfmAnalyzer.ExportToHtml(report, tmpHtml);
            Assert(File.Exists(tmpXlsx) && new FileInfo(tmpXlsx).Length > 500, "DFM Excel export failed");
            Assert(File.Exists(tmpHtml) && File.ReadAllText(tmpHtml).Contains("SM-02"), "DFM HTML export failed");
        }
        finally
        {
            if (File.Exists(tmpXlsx)) File.Delete(tmpXlsx);
            if (File.Exists(tmpHtml)) File.Delete(tmpHtml);
        }
    }

    private static void TestPropertiesManager()
    {
        var items = new List<ScannedComponent>
        {
            new() { PartName = "Cover", Category = ComponentCategory.SheetMetal, PartNumber = "OLD" },
            new() { PartName = "Bolt_M6", Category = ComponentCategory.HardwareFastener, PartNumber = "ISO4762-M6" },
            new() { PartName = "FrameLeg", Category = ComponentCategory.TubeOrFrame, PartNumber = "OLD" }
        };

        var dupsBefore = PropertiesManagerService.FindDuplicatePartNumbers(items);
        Assert(dupsBefore.Contains("OLD"), "Should detect duplicate OLD part number");

        PropertiesManagerService.AutoNumberPartNumbers(items, "CAB", startNumber: 101, padDigits: 3, skipHardware: true);
        Assert(items[0].PartNumber == "CAB-101", $"Expected CAB-101, got {items[0].PartNumber}");
        Assert(items[1].PartNumber == "ISO4762-M6", "Hardware P/N should be skipped");
        Assert(items[2].PartNumber == "CAB-102", $"Expected CAB-102, got {items[2].PartNumber}");
        Assert(PropertiesManagerService.FindDuplicatePartNumbers(items).Count == 0, "Duplicates should be resolved");
    }

    private static void TestProductionBom()
    {
        var settings = new SuiteSettings
        {
            DefaultSteelPricePerKg = 2.0,
            ScrapOverheadPercent = 20.0,
            LaserCutRatePerMeter = 1.0,
            LaserPierceCost = 0.10,
            BendCostPerBend = 0.50,
            PowderCoatCostPerSqM = 10.0
        };

        var comps = new List<ScannedComponent>
        {
            new()
            {
                PartName = "Panel_A",
                PartNumber = "P-01",
                Category = ComponentCategory.SheetMetal,
                Material = "Mild Steel",
                ThicknessMm = 2.0,
                BlankLengthMm = 1000,
                BlankWidthMm = 500,
                CutPerimeterMm = 3000, // 3m
                PierceCount = 5,
                BendCount = 4,
                MassKg = 5.0,
                SurfaceAreaSqM = 1.0,
                Finish = "Powder Coat RAL 7035",
                Quantity = 2
            }
        };

        ProductionBomReport report = ProductionBomCalculator.BuildReport("Enclosure", comps, settings, batchMultiplier: 3);
        Assert(report.TotalPartInstances == 6, "2 * 3 batch = 6 pcs");
        Assert(Math.Abs(report.TotalMassKg - 30.0) < 0.01, "Total mass should be 30 kg");
        Assert(report.TotalBends == 24, "Total bends should be 24");
        Assert(Math.Abs(report.TotalMaterialCost - 72.0) < 0.01, $"Expected mat cost 72 (30kg*2*1.2), got {report.TotalMaterialCost}");
        Assert(Math.Abs(report.TotalLaserCost - 21.0) < 0.01, $"Expected laser cost 21 (18m*1 + 30*0.1), got {report.TotalLaserCost}");
        Assert(Math.Abs(report.TotalBendCost - 12.0) < 0.01, $"Expected bend cost 12, got {report.TotalBendCost}");
        Assert(Math.Abs(report.TotalFinishCost - 60.0) < 0.01, $"Expected finish cost 60, got {report.TotalFinishCost}");

        string tmpXlsx = Path.Combine(Path.GetTempPath(), $"bom_{Guid.NewGuid():N}.xlsx");
        try
        {
            ProductionBomCalculator.ExportToExcel(report, tmpXlsx);
            Assert(File.Exists(tmpXlsx), "BOM Excel export failed");
        }
        finally
        {
            if (File.Exists(tmpXlsx)) File.Delete(tmpXlsx);
        }
    }

    private static void TestSheetNesting()
    {
        var reqs = new List<NestingPartRequest>
        {
            new() { PartName = "SidePanel", Material = "Mild Steel", ThicknessMm = 2.0, WidthMm = 1100, HeightMm = 550, Quantity = 5 },
            new() { PartName = "Bracket", Material = "Mild Steel", ThicknessMm = 2.0, WidthMm = 300, HeightMm = 180, Quantity = 12 },
            new() { PartName = "TooBigPanel", Material = "Mild Steel", ThicknessMm = 2.0, WidthMm = 3200, HeightMm = 800, Quantity = 1 }
        };

        NestingReport report = SheetNestingEngine.RunNesting("TestNest", reqs, 2500, 1250, 15, 8, allowRotation: true);
        Assert(report.Groups.Count == 1, "Expected 1 material/thickness group");
        Assert(report.TotalPartsPlaced == 17, $"Expected 17 placed parts, got {report.TotalPartsPlaced}");
        Assert(report.Groups[0].OversizedParts.Count == 1, "Expected 1 oversized part flagged");
        Assert(report.TotalSheetsRequired >= 2, "5 big panels + 12 brackets need at least 2 sheets");

        // Verify zero overlap and within sheet margins on every sheet
        foreach (NestedSheetLayout sh in report.Groups[0].Sheets)
        {
            for (int i = 0; i < sh.Placements.Count; i++)
            {
                PlacedBlank a = sh.Placements[i];
                Assert(a.X >= sh.EdgeMarginMm - 0.1 && a.Y >= sh.EdgeMarginMm - 0.1, "Part violated min margin");
                Assert(a.X + a.WidthMm <= sh.SheetWidthMm - sh.EdgeMarginMm + 0.1, "Part exceeded right margin");
                Assert(a.Y + a.HeightMm <= sh.SheetHeightMm - sh.EdgeMarginMm + 0.1, "Part exceeded bottom margin");

                for (int j = i + 1; j < sh.Placements.Count; j++)
                {
                    PlacedBlank b = sh.Placements[j];
                    bool overlap = a.X < b.X + b.WidthMm - 0.1 && a.X + a.WidthMm > b.X + 0.1 &&
                                   a.Y < b.Y + b.HeightMm - 0.1 && a.Y + a.HeightMm > b.Y + 0.1;
                    Assert(!overlap, $"Overlap detected between {a.PartName} and {b.PartName} on Sheet #{sh.SheetNumber}");
                }
            }
        }
    }

    private static void TestWeldmentKitting()
    {
        var comps = new List<ScannedComponent>
        {
            new() { PartName = "Post", PartNumber = "T-01", Category = ComponentCategory.TubeOrFrame, FrameProfile = "RHS 50x50x3", Material = "Mild Steel", FrameCutLengthMm = 2100, Quantity = 4, MassKg = 9.0 },
            new() { PartName = "CrossBar", PartNumber = "T-02", Category = ComponentCategory.TubeOrFrame, FrameProfile = "RHS 50x50x3", Material = "Mild Steel", FrameCutLengthMm = 1400, Quantity = 3, MassKg = 6.0 },
            new() { PartName = "M8_Bolt", PartNumber = "DIN912-M8x25", Category = ComponentCategory.HardwareFastener, Description = "SHCS M8x25", Quantity = 16, MassKg = 0.02 }
        };

        WeldmentKittingReport report = WeldmentKittingEngine.BuildReport("FrameAsm", comps, 6000, sawKerfMm: 3.0, barEndTrimMm: 20.0, batchMultiplier: 1);
        // Total cut length = 4*2100 + 3*1400 = 8400 + 4200 = 12600mm -> fits in 3 stock bars of 6000mm (usable 5960mm)
        Assert(report.TotalStockBarsRequired == 3, $"Expected 3 stock bars, got {report.TotalStockBarsRequired}");
        Assert(report.TotalHardwarePieces == 16, "Expected 16 bolts");
        Assert(report.BarPlans.All(b => b.UsedLengthMm <= b.StockLengthMm), "No bar may exceed stock length");
    }

    private static void TestIntegratedBendPredictor()
    {
        var analysis = new PartBendAnalysis
        {
            PartName = "UChannel",
            ThicknessMm = 2.0,
            MaterialName = "Mild Steel",
            FlatMinXMm = 0,
            FlatMaxXMm = 300,
            FlatMinYMm = 0,
            FlatMaxYMm = 100
        };
        analysis.Plates.Add(new PlateNode { Id = 0, AreaMm2 = 5000, MinX = 0, MaxX = 50, MinY = 0, MaxY = 100, Centroid = new Point2D(25, 50) });
        analysis.Plates.Add(new PlateNode { Id = 1, AreaMm2 = 20000, MinX = 50, MaxX = 250, MinY = 0, MaxY = 100, Centroid = new Point2D(150, 50), IsInventorBaseFace = true });
        analysis.Plates.Add(new PlateNode { Id = 2, AreaMm2 = 5000, MinX = 250, MaxX = 300, MinY = 0, MaxY = 100, Centroid = new Point2D(275, 50) });
        analysis.Bends.Add(new BendFeatureData { Index = 0, StartMm = new Point2D(50, 0), EndMm = new Point2D(50, 100), AngleDeg = 90, InnerRadiusMm = 2.0, Direction = BendDirection.Up, PlateAId = 1, PlateBId = 0 });
        analysis.Bends.Add(new BendFeatureData { Index = 1, StartMm = new Point2D(250, 0), EndMm = new Point2D(250, 100), AngleDeg = 90, InnerRadiusMm = 2.0, Direction = BendDirection.Up, PlateAId = 1, PlateBId = 2 });

        BendSequencePlan plan = BendSequencePredictor.Predict(analysis, new BendSequenceSettings());
        Assert(plan.Steps.Count == 2, "Expected 2 bend steps predicted");
        Assert(plan.RecommendedPrimaryVDieMm > 0, "Expected valid V-Die recommendation");
    }

    private static void TestDxfEtchMarker()
    {
        string sampleDxf = string.Join("\r\n", new[]
        {
            "0","SECTION","2","HEADER","9","$HANDSEED","5","100","0","ENDSEC",
            "0","SECTION","2","ENTITIES",
            "0","LINE","5","50","8","IV_OUTER_PROFILE","10","0","20","0","11","200","21","0",
            "0","LINE","5","51","8","IV_OUTER_PROFILE","10","200","20","0","11","200","21","100",
            "0","LINE","5","52","8","IV_OUTER_PROFILE","10","200","20","100","11","0","21","100",
            "0","LINE","5","53","8","IV_OUTER_PROFILE","10","0","20","100","11","0","21","0",
            "0","ENDSEC","0","EOF"
        });

        string label = DxfPartEtchMarker.FormatEtchText("{PartNumber} {Rev}", "BRK-104", "Bracket", "REV B", 2.0, 4);
        Assert(label == "BRK-104 REV B", $"Unexpected etch label: {label}");

        var (updated, res) = DxfPartEtchMarker.ApplyEtchToContent(sampleDxf, label, new DxfEtchOptions
        {
            LayerName = "ETCH_MARK",
            AciColor = 3,
            PreferredTextHeightMm = 8.0,
            IncludeUpSideMarker = true
        });

        Assert(res.Success, res.Message);
        Assert(res.StrokeLinesAdded > 20, "Expected >20 vector stroke lines");
        Assert(updated.Contains("ETCH_MARK"), "Expected ETCH_MARK layer in DXF");
        Assert(!updated.Contains("$HANDSEED\r\n5\r\n100\r\n"), "Expected $HANDSEED to be incremented above 100");
    }

    private static void TestEcoComparator()
    {
        var baseSnap = new EcoSnapshot
        {
            DocumentName = "Cabinet",
            RevisionTag = "REV A",
            Parts = new List<EcoPartFingerprint>
            {
                new() { PartNumber = "P-01", PartName = "Side", Material = "Mild Steel", ThicknessMm = 2.0, BlankLengthMm = 500, BlankWidthMm = 300, BendCount = 2, Quantity = 2, MassKg = 2.5 },
                new() { PartNumber = "P-02", PartName = "Door", Material = "Mild Steel", ThicknessMm = 2.0, BlankLengthMm = 600, BlankWidthMm = 400, BendCount = 4, Quantity = 1, MassKg = 3.8 },
                new() { PartNumber = "P-03", PartName = "OldClip", Material = "Mild Steel", ThicknessMm = 1.5, BlankLengthMm = 80, BlankWidthMm = 40, BendCount = 1, Quantity = 4, MassKg = 0.1 },
                new() { PartNumber = "P-04", PartName = "Base", Material = "Mild Steel", ThicknessMm = 3.0, BlankLengthMm = 600, BlankWidthMm = 500, BendCount = 2, Quantity = 1, MassKg = 7.0 }
            }
        };

        var currSnap = new EcoSnapshot
        {
            DocumentName = "Cabinet",
            RevisionTag = "REV B",
            Parts = new List<EcoPartFingerprint>
            {
                new() { PartNumber = "P-01", PartName = "Side", Material = "Mild Steel", ThicknessMm = 2.0, BlankLengthMm = 500, BlankWidthMm = 300, BendCount = 2, Quantity = 2, MassKg = 2.5 }, // Unchanged
                new() { PartNumber = "P-02", PartName = "Door", Material = "Mild Steel", ThicknessMm = 2.0, BlankLengthMm = 620, BlankWidthMm = 400, BendCount = 4, Quantity = 1, MassKg = 3.9 }, // GeometryModified
                new() { PartNumber = "P-04", PartName = "Base", Material = "Mild Steel", ThicknessMm = 3.0, BlankLengthMm = 600, BlankWidthMm = 500, BendCount = 2, Quantity = 2, MassKg = 7.0 }, // QtyChanged
                new() { PartNumber = "P-05", PartName = "NewGusset", Material = "Mild Steel", ThicknessMm = 3.0, BlankLengthMm = 120, BlankWidthMm = 120, BendCount = 1, Quantity = 4, MassKg = 0.3 } // Added
            }
        };

        EcoDiffReport diff = EcoComparatorEngine.Compare(baseSnap, currSnap);
        Assert(diff.AddedCount == 1, $"Expected 1 added, got {diff.AddedCount}");
        Assert(diff.RemovedCount == 1, $"Expected 1 removed, got {diff.RemovedCount}");
        Assert(diff.GeometryChangedCount == 1, $"Expected 1 geo modified, got {diff.GeometryChangedCount}");
        Assert(diff.QtyChangedCount == 1, $"Expected 1 qty changed, got {diff.QtyChangedCount}");
        Assert(diff.UnchangedCount == 1, $"Expected 1 unchanged, got {diff.UnchangedCount}");

        string tmpJson = Path.Combine(Path.GetTempPath(), $"eco_{Guid.NewGuid():N}.eco.json");
        try
        {
            EcoComparatorEngine.SaveSnapshot(baseSnap, tmpJson);
            EcoSnapshot loaded = EcoComparatorEngine.LoadSnapshot(tmpJson);
            Assert(loaded.Parts.Count == 4 && loaded.RevisionTag == "REV A", "ECO snapshot roundtrip failed");
        }
        finally { if (File.Exists(tmpJson)) File.Delete(tmpJson); }
    }

    private static void TestShopTraveler()
    {
        string svg = Code128SvgGenerator.RenderSvg("WO-2026-P01");
        Assert(svg.StartsWith("<svg") && svg.Contains("<rect") && svg.Contains("WO-2026-P01"), "Invalid Code-128 SVG");

        string tmpHtml = Path.Combine(Path.GetTempPath(), $"trav_{Guid.NewGuid():N}.html");
        try
        {
            var comps = new List<ScannedComponent>
            {
                new() { PartNumber = "P-01", PartName = "Panel", Category = ComponentCategory.SheetMetal, Material = "SS304", ThicknessMm = 2.0, BlankLengthMm = 400, BlankWidthMm = 250, BendCount = 3, Quantity = 2, ProcessRoute = "Laser -> Bend -> Weld" }
            };
            ShopTravelerGenerator.ExportTravelerHtml("Enclosure", comps, new TravelerOptions { WorkOrderNumber = "WO-999", BatchMultiplier = 2 }, tmpHtml);
            string html = File.ReadAllText(tmpHtml);
            Assert(html.Contains("WO-999-P-01") && html.Contains("4 pcs"), "Traveler HTML missing expected barcode or qty");
        }
        finally { if (File.Exists(tmpHtml)) File.Delete(tmpHtml); }
    }

    private static void TestPressBrakePlanner()
    {
        var settings = new SuiteSettings();
        var jobs = new List<BrakeJobInput>
        {
            new() { PartName = "SmallClip", PartNumber = "B1", Material = "Mild Steel", ThicknessMm = 1.5, BendCount = 2, Quantity = 20, MaxBendLineLengthMm = 200, RequiredTonnageTons = 5, IdealVDieMm = 12 },
            new() { PartName = "LongCover", PartNumber = "B2", Material = "Mild Steel", ThicknessMm = 3.0, BendCount = 4, Quantity = 4, MaxBendLineLengthMm = 2400, RequiredTonnageTons = 78, IdealVDieMm = 24 },
            new() { PartName = "MonsterPlate", PartNumber = "B3", Material = "Stainless", ThicknessMm = 12.0, BendCount = 1, Quantity = 1, MaxBendLineLengthMm = 4500, RequiredTonnageTons = 320, IdealVDieMm = 80 }
        };

        PressBrakePlanReport plan = PressBrakePlannerEngine.PlanSchedule("Frame", jobs, settings.PressBrakes, "$", 1);
        Assert(plan.OverCapacityCount == 1, $"Expected 1 over-capacity job, got {plan.OverCapacityCount}");
        Assert(plan.Assignments.Any(a => a.Job.PartName == "SmallClip" && a.AssignedMachine.Contains("Small")), "SmallClip should assign to Small press brake");
        Assert(plan.Assignments.Any(a => a.Job.PartName == "LongCover" && a.AssignedMachine.Contains("Main")), "LongCover should assign to Main 135T brake");
        Assert(plan.TotalShopHours > 0, "Expected positive shop hours");
    }

    private static void TestPemHoleValidator()
    {
        var analysis = new PartBendAnalysis { PartName = "Chassis", ThicknessMm = 1.5 };
        analysis.Bends.Add(new BendFeatureData { StartMm = new Point2D(0, 0), EndMm = new Point2D(0, 200), AngleDeg = 90, InnerRadiusMm = 1.5 });
        analysis.FlatHoles.Add(new Circle2D(new Point2D(40, 50), 8.75 / 2.0)); // Exact PEM S/CLS-M6, plenty clearance -> OK
        analysis.FlatHoles.Add(new Circle2D(new Point2D(4.0, 80), 5.41 / 2.0)); // PEM S/CLS-M4 too close to bend (4mm < 5.6mm) -> WARN
        analysis.FlatHoles.Add(new Circle2D(new Point2D(80, 50), 8.20 / 2.0)); // Non-standard near M6 PEM/M10 tap -> NON-STANDARD

        var report = new PemHoleReport { DocumentName = "Chassis" };
        PemHoleValidatorEngine.EvaluatePartHoles(analysis, "CH-01", report);

        Assert(report.Findings.Any(f => f.MatchedStandard.Contains("PEM S/CLS-M6") && f.Status == "OK"), "Expected OK match for PEM M6");
        Assert(report.Findings.Any(f => f.MatchedStandard.Contains("PEM S/CLS-M4") && f.Status == "WARN"), "Expected WARN for tight PEM M4 bend clearance");
        Assert(report.Findings.Any(f => f.Status == "NON-STANDARD"), "Expected NON-STANDARD flag for Ø8.20 hole");
    }

    private static void TestPackingCg()
    {
        var settings = new SuiteSettings();
        PackingCgReport r = PackingCgEngine.ComputePacking("PowerPanel", 1000, 1800, 600, netMassKg: 250, cgOffsetXMm: 220, cgOffsetYMm: -100, cgOffsetZMm: 20, settings);
        Assert(r.CrateLengthMm == 1120 && r.CrateWidthMm == 720, $"Unexpected crate footprint {r.CrateLengthMm}x{r.CrateWidthMm}");
        Assert(r.FitsEuroPallet, "1120x720 crate at ~280kg should fit Euro pallet");
        Assert(r.IsCgUnbalanced, "220mm offset on 1000mm length (22%) should flag unbalanced CG (>15%)");
        Assert(r.GrossShippingWeightKg > r.NetMassKg, "Gross weight must exceed net weight");
    }

    private static void TestDrawingAuditExports()
    {
        var rep = new DrawingAuditReport { ScopeName = "TestDwg", DrawingsAudited = 1, SheetsAudited = 2 };
        rep.Findings.Add(new DrawingAuditFinding { RuleCode = "DWG-01", Severity = AuditSeverity.Error, DrawingName = "TestDwg", SheetName = "Sheet:1", Title = "Sick Dim", Details = "1 detached dim", FixAction = "Reattach" });
        string tmpXlsx = Path.Combine(Path.GetTempPath(), $"dwga_{Guid.NewGuid():N}.xlsx");
        string tmpHtml = Path.Combine(Path.GetTempPath(), $"dwga_{Guid.NewGuid():N}.html");
        try
        {
            DrawingAuditorEngine.ExportToExcel(rep, tmpXlsx);
            DrawingAuditorEngine.ExportToHtml(rep, tmpHtml);
            Assert(File.Exists(tmpXlsx) && File.Exists(tmpHtml), "Drawing audit exports failed");
        }
        finally
        {
            if (File.Exists(tmpXlsx)) File.Delete(tmpXlsx);
            if (File.Exists(tmpHtml)) File.Delete(tmpHtml);
        }
    }

    private static void TestSwShortcuts()
    {
        // Center deadzone returns -1 (cancel)
        Assert(ShortcutProfile.ComputeSectorIndex(5, -5, 12, 24) == -1, "Inside deadzone must return -1");

        // 12-direction clock face: 0=12:00 (Up), 3=3:00 (Right), 6=6:00 (Down), 9=9:00 (Left)
        Assert(ShortcutProfile.ComputeSectorIndex(0, -100, 12, 24) == 0, "Up must be 12:00 (sector 0)");
        Assert(ShortcutProfile.ComputeSectorIndex(50, -86.6, 12, 24) == 1, "30 deg CW must be 1:00 (sector 1)");
        Assert(ShortcutProfile.ComputeSectorIndex(86.6, -50, 12, 24) == 2, "60 deg CW must be 2:00 (sector 2)");
        Assert(ShortcutProfile.ComputeSectorIndex(100, 0, 12, 24) == 3, "Right must be 3:00 (sector 3)");
        Assert(ShortcutProfile.ComputeSectorIndex(0, 100, 12, 24) == 6, "Down must be 6:00 (sector 6)");
        Assert(ShortcutProfile.ComputeSectorIndex(-100, 0, 12, 24) == 9, "Left must be 9:00 (sector 9)");
        Assert(ShortcutProfile.ComputeSectorIndex(-50, -86.6, 12, 24) == 11, "330 deg CW must be 11:00 (sector 11)");

        // 4-direction & 8-direction checks
        Assert(ShortcutProfile.ComputeSectorIndex(100, 0, 4, 24) == 1, "4-dir Right must be sector 1");
        Assert(ShortcutProfile.ComputeSectorIndex(-100, 0, 4, 24) == 3, "4-dir Left must be sector 3");
        Assert(ShortcutProfile.ComputeSectorIndex(70, -70, 8, 24) == 1, "8-dir NE must be sector 1");

        // Key combo formatter
        Assert(MouseKeyboardHookService.BuildKeyComboString(System.Windows.Forms.Keys.D, true, true, false) == "Ctrl+Shift+D", "Key combo format mismatch");
        Assert(MouseKeyboardHookService.BuildKeyComboString(System.Windows.Forms.Keys.S, false, false, false) == "S", "Single key format mismatch");

        // Profile defaults & JSON export/import roundtrip
        ShortcutProfile def = ShortcutProfile.CreateSolidWorksDefaults();
        Assert(def.DirectionCount == 12, "Default wheel should be 12 directions");
        Assert(def.Gestures[GestureContext.Sketch].Count == 12, "Sketch should have 12 slots");
        Assert(def.Gestures[GestureContext.Part].Count == 12, "Part should have 12 slots");
        Assert(def.Gestures[GestureContext.Assembly].Count == 12, "Assembly should have 12 slots");
        Assert(def.Gestures[GestureContext.Drawing].Count == 12, "Drawing should have 12 slots");

        string tmp = Path.Combine(Path.GetTempPath(), $"sw_prof_{Guid.NewGuid():N}.json");
        try
        {
            def.Save(tmp);
            ShortcutProfile loaded = ShortcutProfile.LoadFromFile(tmp);
            Assert(loaded.DirectionCount == 12 && loaded.SBarKey == "S", "JSON roundtrip mismatch");
            Assert(loaded.GetSlotForActiveSector(GestureContext.Sketch, 0)?.DisplayLabel == "Circle", "12:00 Sketch slot should be Circle");
            Assert(loaded.GetSlotForActiveSector(GestureContext.Sketch, 2)?.DisplayLabel == "Line", "2:00 Sketch slot should be Line");
            Assert(loaded.GetSlotForActiveSector(GestureContext.Sketch, 9)?.DisplayLabel == "Measure", "9:00 Sketch slot should be Measure");
            Assert(loaded.GetSlotForActiveSector(GestureContext.Part, 0)?.DisplayLabel == "Flange", "12:00 Part slot should be Flange");
            Assert(loaded.GetSlotForActiveSector(GestureContext.Assembly, 3)?.DisplayLabel == "Mate", "3:00 Assembly slot should be Mate");
            Assert(loaded.GetSlotForActiveSector(GestureContext.Drawing, 0)?.DisplayLabel == "Centermark", "12:00 Drawing slot should be Centermark");
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
