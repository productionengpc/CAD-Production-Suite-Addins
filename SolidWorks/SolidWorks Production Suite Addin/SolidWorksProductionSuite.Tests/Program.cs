using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using SolidWorksProductionSuite;
using SolidWorksProductionSuite.Core;
using SolidWorksProductionSuite.Modules;

namespace SolidWorksProductionSuite.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static int _failed;

        private static void Main()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "SwProductionSuiteTests_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempRoot);
            try
            {
                RunTest("COM ISwAddin IID & SwProductionSuiteAddin registration attributes", TestComContract);
                RunTest("SuiteHelper classifier (sheet metal, weldment, CNC, hardware, purchased, no substring false positives)", TestClassifier);
                RunTest("SuiteHelper V-die & air-bending tonnage formulas", TestBendingMath);
                RunTest("SimpleXlsxWriter produces valid OpenXML .xlsx with Barlow font", () => TestXlsxWriter(tempRoot));
                RunTest("SuiteIcons generates valid 20/32/40/64/96/128px CommandManager BMP strips & main icons", TestSuiteIcons);
                RunTest("DxfEtchModule injects ETCH_MARK single-stroke lines & updates $HANDSEED", () => TestDxfEtch(tempRoot));
                RunTest("DxfVNotchProcessor cuts Triangle/Circle/USlot/Rect notches, deduplicates, rotates & AssemblyOrganizer naming", TestVNotchAndOrganizer);
                RunTest("BendSetupModule predicts short-flange-first sequence & exports Barlow HTML + XLSX", () => TestBendSetup(tempRoot));
                RunTest("DfmPemDrawingModule catches DFM errors/warnings and PEM exact + near-miss holes", () => TestDfmAndPem(tempRoot));
                RunTest("PropertiesEcoModule snapshot roundtrip & ECO diff classification", () => TestEcoDiff(tempRoot));
                RunTest("BomNestingKittingModule Production BOM, 2D Nesting (non-overlapping), 1D Bar Kit & Brake Plan", () => TestBomNestingKitBrake(tempRoot));
                RunTest("ShopFloorReleaseModule Code-128B SVG, Job Travelers, Packing CG & One-Click Release Pack", () => TestShopFloorAndRelease(tempRoot));
            }
            finally
            {
                try { Directory.Delete(tempRoot, true); } catch { }
            }

            Console.WriteLine();
            Console.WriteLine($"SOLIDWORKS Production Suite Tests: {_passed} passed, {_failed} failed.");
            if (_failed > 0) Environment.Exit(1);
        }

        private static void RunTest(string name, Action body)
        {
            try
            {
                body();
                _passed++;
                Console.WriteLine("[PASS] " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("[FAIL] " + name + " -> " + ex.Message);
            }
        }

        private static void Assert(bool cond, string message)
        {
            if (!cond) throw new Exception("Assertion failed: " + message);
        }

        private static void TestComContract()
        {
            var iface = typeof(ISwAddin);
            var guidAttr = (GuidAttribute)Attribute.GetCustomAttribute(iface, typeof(GuidAttribute));
            Assert(guidAttr != null, "ISwAddin missing GuidAttribute");
            Assert(string.Equals(guidAttr.Value, "DA306A0D-EAC5-4406-8610-B1DA805D9270", StringComparison.OrdinalIgnoreCase),
                "ISwAddin GUID must match SOLIDWORKS official IID DA306A0D-EAC5-4406-8610-B1DA805D9270");

            var ifaceType = (InterfaceTypeAttribute)Attribute.GetCustomAttribute(iface, typeof(InterfaceTypeAttribute));
            Assert(ifaceType != null && ifaceType.Value == ComInterfaceType.InterfaceIsIUnknown,
                "ISwAddin must use ComInterfaceType.InterfaceIsIUnknown to match SOLIDWORKS swpublished vtable layout");
            foreach (var m in iface.GetMethods())
            {
                Assert(m.GetCustomAttribute<DispIdAttribute>() == null,
                    $"ISwAddin.{m.Name} must not have [DispId] (IUnknown-only vtable interface)");
            }

            Assert(SwConst.swCommandTabButton_TextBelow == 2, "swCommandTabButton_TextBelow must be 2");
            Assert(SwConst.swCommandTabButton_TextHorizontal == 4, "swCommandTabButton_TextHorizontal must be 4");
            Assert(SwConst.swCommandTabButton_NoFlyout == 8, "swCommandTabButton_NoFlyout must be 8");
            Assert(SwConst.swMbStop == 4, "swMbStop must be 4");
            Assert(SolidWorksScanner.GetSwDocType(null) == SwConst.swDocNONE, "GetSwDocType(null) must return swDocNONE");
            Assert(SolidWorksScanner.GetSwDocType(new object()) == SwConst.swDocNONE, "GetSwDocType on plain object must not throw");

            // Verify SwCom late-binding works on a real Windows COM IDispatch object without C# dynamic
            Type dictType = Type.GetTypeFromProgID("Scripting.Dictionary");
            if (dictType != null)
            {
                object dict = Activator.CreateInstance(dictType);
                try
                {
                    SwCom.Set(dict, "CompareMode", 1);
                    Assert(Convert.ToInt32(SwCom.Get(dict, "CompareMode")) == 1, "SwCom.Set(CompareMode) failed on COM object");
                    SwCom.Call(dict, "Add", "k1", 42);
                    Assert(Convert.ToInt32(SwCom.Get(dict, "Count")) == 1, "SwCom.Get(Count) failed on COM object");
                    Assert(Convert.ToInt32(SwCom.GetIndexed(dict, "Item", "k1")) == 42, "SwCom.GetIndexed(Item) failed on COM object");
                }
                finally
                {
                    Marshal.ReleaseComObject(dict);
                }
            }

            var addin = typeof(SwProductionSuiteAddin);
            var comVis = (ComVisibleAttribute)Attribute.GetCustomAttribute(addin, typeof(ComVisibleAttribute));
            Assert(comVis != null && comVis.Value, "SwProductionSuiteAddin must be ComVisible(true)");
            var addinGuid = (GuidAttribute)Attribute.GetCustomAttribute(addin, typeof(GuidAttribute));
            Assert(addinGuid != null && !string.IsNullOrWhiteSpace(addinGuid.Value), "SwProductionSuiteAddin missing Guid");
            Assert(typeof(ISwAddin).IsAssignableFrom(addin), "SwProductionSuiteAddin must implement ISwAddin");

            var methods = addin.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            bool hasReg = methods.Any(m => m.GetCustomAttribute<ComRegisterFunctionAttribute>() != null);
            bool hasUnreg = methods.Any(m => m.GetCustomAttribute<ComUnregisterFunctionAttribute>() != null);
            Assert(hasReg && hasUnreg, "Missing ComRegisterFunction / ComUnregisterFunction");
        }

        private static void TestClassifier()
        {
            var sm = new SwComponentRecord { PartNumber = "PN-1001", IsSheetMetal = true, HasFlatPattern = true, ThicknessMm = 2.0 };
            var tube = new SwComponentRecord { PartNumber = "FRM-01", Description = "RHS 50x50x3 Frame Rail", WeldmentProfile = "RHS 50x50x3", WeldmentLengthMm = 1400 };
            var hw = new SwComponentRecord { PartNumber = "ISO 4762 M6x20", Description = "Socket Head Cap Screw" };
            var purch = new SwComponentRecord { PartNumber = "MTR-24V", Description = "24V Stepper Motor" };
            var cnc = new SwComponentRecord { PartNumber = "SPN-01", Description = "SpindleBlock 6061 Machined" };

            Assert(SuiteHelper.ClassifyPart(sm) == PartCategory.SheetMetal, "Expected SheetMetal");
            Assert(SuiteHelper.ClassifyPart(tube) == PartCategory.TubeOrStructural, "Expected TubeOrStructural");
            Assert(SuiteHelper.ClassifyPart(hw) == PartCategory.HardwareOrFastener, "Expected HardwareOrFastener");
            Assert(SuiteHelper.ClassifyPart(purch) == PartCategory.PurchasedOrStandard, "Expected PurchasedOrStandard");
            Assert(SuiteHelper.ClassifyPart(cnc) == PartCategory.MachinedOrCnc, "Expected MachinedOrCnc (no substring false positive on 'pin' inside 'SpindleBlock')");
        }

        private static void TestBendingMath()
        {
            Assert(Math.Abs(SuiteHelper.RecommendVDieMm(2.0) - 16.0) < 0.01, "2mm plate should recommend V16 die");
            Assert(Math.Abs(SuiteHelper.RecommendVDieMm(3.0) - 25.0) < 0.01, "3mm plate should recommend V25 die");
            double tons = SuiteHelper.CalculateAirBendingTonnage(2.0, 1000.0, 16.0, "Mild Steel");
            Assert(tons > 10.0 && tons < 20.0, $"Expected ~14t for 2mm x 1000mm Mild Steel on V16, got {tons:0.2}");
            double ssTons = SuiteHelper.CalculateAirBendingTonnage(2.0, 1000.0, 16.0, "Stainless 304");
            Assert(ssTons > tons * 1.3, "Stainless 304 should require higher tonnage than Mild Steel");
        }

        private static void TestXlsxWriter(string tempRoot)
        {
            string xlsxPath = Path.Combine(tempRoot, "barlow_test.xlsx");
            var writer = new SimpleXlsxWriter();
            var ws = writer.AddSheet("Test Sheet", new[] { "Part", "Qty", "Cost" }, new double[] { 20, 10, 12 });
            ws.Rows.Add(new List<object> { "PN-001", 4, 12.50 });
            writer.Save(xlsxPath);

            Assert(File.Exists(xlsxPath), "XLSX file was not created");
            using (var zip = ZipFile.OpenRead(xlsxPath))
            {
                var stylesEntry = zip.GetEntry("xl/styles.xml");
                Assert(stylesEntry != null, "Missing xl/styles.xml");
                using (var sr = new StreamReader(stylesEntry.Open(), Encoding.UTF8))
                {
                    string stylesXml = sr.ReadToEnd();
                    Assert(stylesXml.Contains("Barlow"), "xl/styles.xml must specify Barlow font");
                }
                Assert(zip.GetEntry("xl/worksheets/sheet1.xml") != null, "Missing sheet1.xml");
            }
        }

        private static void TestSuiteIcons()
        {
            string[] strips = SuiteIcons.EnsureCommandManagerIconStrips();
            int[] expected = { 20, 32, 40, 64, 96, 128 };
            Assert(strips.Length == expected.Length, "Expected 6 CommandManager icon strips (20/32/40/64/96/128)");
            for (int i = 0; i < expected.Length; i++)
            {
                Assert(File.Exists(strips[i]), "Missing icon strip: " + strips[i]);
                using (var bmp = new Bitmap(strips[i]))
                {
                    Assert(bmp.Height == expected[i], $"Strip height mismatch for {expected[i]}px");
                    Assert(bmp.Width == expected[i] * 20, $"Strip width should be 20 * {expected[i]}px, got {bmp.Width}");
                }
            }
            string[] mains = SuiteIcons.EnsureMainIcons();
            Assert(mains.Length == expected.Length, "Expected 6 main icons (20/32/40/64/96/128)");
            for (int i = 0; i < expected.Length; i++)
            {
                Assert(File.Exists(mains[i]), "Missing main icon: " + mains[i]);
                using (var mb = new Bitmap(mains[i]))
                {
                    Assert(mb.Width == expected[i] && mb.Height == expected[i], $"Main icon must be {expected[i]}x{expected[i]}");
                }
            }
        }

        private static void TestDxfEtch(string tempRoot)
        {
            string dxfPath = Path.Combine(tempRoot, "bracket.dxf");
            string sampleDxf = string.Join(Environment.NewLine, new[]
            {
                "0", "SECTION", "2", "HEADER", "9", "$HANDSEED", "5", "600", "0", "ENDSEC",
                "0", "SECTION", "2", "ENTITIES",
                "0", "LINE", "5", "501", "8", "0", "10", "0.0", "20", "0.0", "30", "0.0", "11", "200.0", "21", "100.0", "31", "0.0",
                "0", "ENDSEC", "0", "EOF"
            });
            File.WriteAllText(dxfPath, sampleDxf, Encoding.ASCII);

            bool ok = DxfEtchModule.StampSingleStrokeEtch(dxfPath, "PN-101 REV A", "ETCH_MARK", 6.0, true);
            Assert(ok, "StampSingleStrokeEtch returned false");
            string stamped = File.ReadAllText(dxfPath, Encoding.ASCII);
            Assert(stamped.Contains("ETCH_MARK"), "Stamped DXF missing ETCH_MARK layer");
            Assert(!stamped.Contains("9" + Environment.NewLine + "$HANDSEED" + Environment.NewLine + "5" + Environment.NewLine + "600"),
                "$HANDSEED should have been incremented beyond 600");
        }

        private static void TestVNotchAndOrganizer()
        {
            Assert(SuiteHelper.BuildThicknessFolderName(2.0) == "2mm Bracket", "Expected '2mm Bracket'");
            Assert(SuiteHelper.BuildThicknessFolderName(1.5) == "1.5mm Bracket", "Expected '1.5mm Bracket'");
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "2mm Bracket" };
            Assert(AssemblyOrganizerModule.MakeUniqueFolderName("2mm Bracket", existing) == "2mm Bracket (2)", "Unique folder naming failed");

            // Tall 100x240 blank with 1 duplicate edge and 1 horizontal bend line across Y=120
            string dxf = string.Join(Environment.NewLine, new[]
            {
                "0","SECTION","2","HEADER","9","$HANDSEED","5","600","0","ENDSEC",
                "0","SECTION","2","ENTITIES",
                "0","LINE","5","501","8","0","10","0","20","0","30","0","11","100","21","0","31","0",
                "0","LINE","5","502","8","0","10","100","20","0","30","0","11","100","21","240","31","0",
                "0","LINE","5","503","8","0","10","100","20","240","30","0","11","0","21","240","31","0",
                "0","LINE","5","504","8","0","10","0","20","240","30","0","11","0","21","0","31","0",
                "0","LINE","5","505","8","0","10","0","20","0","30","0","11","100","21","0","31","0", // duplicate edge
                "0","LINE","5","506","8","BEND_LINES","62","3","10","0","20","120","30","0","11","100","21","120","31","0",
                "0","ENDSEC","0","EOF"
            });

            foreach (NotchShape shape in Enum.GetValues(typeof(NotchShape)))
            {
                var st = new SuiteSettings
                {
                    EnableNotches = true,
                    NotchShape = shape,
                    AutoNotchSizeByThickness = true,
                    IncludeBendLines = false,
                    OrientLongestSideHorizontal = true,
                    RemoveDuplicateEdges = true
                };
                string outDxf = DxfVNotchProcessor.ProcessDxfContent(dxf, 2.0, st, out DxfNotchResult res);
                Assert(res.NotchesInserted == 2, $"Expected 2 notches for shape {shape}, got {res.NotchesInserted}");
                Assert(res.DuplicatesRemoved == 1, $"Expected 1 duplicate removed for {shape}");
                Assert(res.RotatedHorizontal, $"Expected 100x240 blank to rotate horizontal for {shape}");
                Assert(!outDxf.Contains("BEND_LINES"), "Bend lines should be stripped when IncludeBendLines=false");
            }
        }

        private static List<SwComponentRecord> BuildSampleAssembly()
        {
            return new List<SwComponentRecord>
            {
                new SwComponentRecord
                {
                    FilePath = @"C:\CAD\CHASSIS-01.SLDPRT",
                    PartNumber = "CHASSIS-01",
                    Description = "Main Enclosure Base",
                    Material = "Mild Steel",
                    Finish = "RAL 7035 Powder Coat",
                    Revision = "REV B",
                    Quantity = 2,
                    Category = PartCategory.SheetMetal,
                    IsSheetMetal = true,
                    HasFlatPattern = true,
                    ThicknessMm = 2.0,
                    FlatLengthMm = 820,
                    FlatWidthMm = 480,
                    BoxLengthMm = 600,
                    BoxWidthMm = 400,
                    BoxHeightMm = 180,
                    MassKg = 6.2,
                    SurfaceAreaSqm = 0.78,
                    CutLengthMm = 2900,
                    ProcessRoute = "LASER -> DEBURR -> BEND -> FINISH -> QC",
                    Bends = new List<BendFeatureInfo>
                    {
                        new BendFeatureInfo { Index = 1, Name = "Edge-Flange1", AngleDeg = 90, RadiusMm = 2.0, BendLengthMm = 600, FlangeLengthMm = 80, Direction = "UP" },
                        new BendFeatureInfo { Index = 2, Name = "Edge-Flange2", AngleDeg = 90, RadiusMm = 2.0, BendLengthMm = 220, FlangeLengthMm = 25, Direction = "UP" },
                        new BendFeatureInfo { Index = 3, Name = "Edge-Flange3", AngleDeg = 90, RadiusMm = 2.0, BendLengthMm = 400, FlangeLengthMm = 45, Direction = "DOWN" }
                    },
                    Holes = new List<HoleFeatureInfo>
                    {
                        new HoleFeatureInfo { Name = "PEM-M6", DiameterMm = 8.75, DistanceToNearestBendMm = 22 },
                        new HoleFeatureInfo { Name = "NearMiss-M5", DiameterMm = 6.20, DistanceToNearestBendMm = 18 }
                    }
                },
                new SwComponentRecord
                {
                    FilePath = @"C:\CAD\FRAME-RAIL.SLDPRT",
                    PartNumber = "FRAME-RAIL",
                    Description = "RHS 50x50x3 Main Rail",
                    Material = "Mild Steel",
                    Quantity = 4,
                    Category = PartCategory.TubeOrStructural,
                    WeldmentProfile = "RHS 50x50x3",
                    WeldmentLengthMm = 1850,
                    BoxLengthMm = 1850,
                    BoxWidthMm = 50,
                    BoxHeightMm = 50,
                    MassKg = 7.9,
                    SurfaceAreaSqm = 0.37,
                    ProcessRoute = "SAW CUT -> FIT-UP -> WELD -> PAINT -> QC"
                },
                new SwComponentRecord
                {
                    FilePath = @"C:\CAD\ISO4762-M6X20.SLDPRT",
                    PartNumber = "ISO-4762-M6x20",
                    Description = "M6x20 Socket Head Bolt",
                    Material = "Stainless 304",
                    Quantity = 16,
                    Category = PartCategory.HardwareOrFastener,
                    MassKg = 0.008,
                    ProcessRoute = "STORE PICK -> KIT -> ASSEMBLY"
                }
            };
        }

        private static void TestBendSetup(string tempRoot)
        {
            var records = BuildSampleAssembly();
            var plan = BendSetupModule.BuildPartBendPlan(records[0]);
            Assert(plan.Steps.Count == 3, "Expected 3 bend steps");
            Assert(plan.Steps[0].BendName == "Edge-Flange2", "Shortest flange (25mm) must be scheduled first");
            Assert(plan.PrimaryVDieMm == 16.0, "Expected V16 die for 2mm sheet");

            string html = Path.Combine(tempRoot, "bend.html");
            string xlsx = Path.Combine(tempRoot, "bend.xlsx");
            int cnt = BendSetupModule.ExportBendSetupSheets("TestAsm", records, html, xlsx);
            Assert(cnt == 1 && File.Exists(html) && File.Exists(xlsx), "Bend export failed");
            Assert(File.ReadAllText(html).Contains("Barlow"), "Bend HTML report must use Barlow font");
        }

        private static void TestDfmAndPem(string tempRoot)
        {
            var settings = new SuiteSettings();
            var badPart = new SwComponentRecord
            {
                FilePath = @"C:\CAD\BAD.SLDPRT",
                PartNumber = "BAD-01",
                Category = PartCategory.SheetMetal,
                IsSheetMetal = true,
                HasFlatPattern = false,
                ThicknessMm = 3.0,
                FlatLengthMm = 3400, // > 3000mm laser bed
                FlatWidthMm = 800,
                Bends = new List<BendFeatureInfo>
                {
                    new BendFeatureInfo { Name = "TightShortBend", RadiusMm = 1.0, FlangeLengthMm = 8.0, BendLengthMm = 200 }
                },
                Holes = new List<HoleFeatureInfo>
                {
                    new HoleFeatureInfo { Name = "TinyHole", DiameterMm = 2.0, DistanceToNearestBendMm = 4.0 }
                }
            };
            var dupPart = new SwComponentRecord
            {
                FilePath = @"C:\CAD\BAD_COPY.SLDPRT",
                PartNumber = "BAD-01",
                Category = PartCategory.MachinedOrCnc
            };

            var findings = DfmPemDrawingModule.RunDfmAudit(new List<SwComponentRecord> { badPart, dupPart }, settings);
            Assert(findings.Any(f => f.Rule == "Duplicate Part Number"), "Should flag duplicate part number");
            Assert(findings.Any(f => f.Rule == "Missing Flat Pattern"), "Should flag missing flat pattern");
            Assert(findings.Any(f => f.Rule == "Oversized Laser Blank"), "Should flag oversized laser blank");
            Assert(findings.Any(f => f.Rule == "Tight Bend Radius"), "Should flag tight bend radius");
            Assert(findings.Any(f => f.Rule == "Short V-Die Flange"), "Should flag short V-die flange");
            Assert(findings.Any(f => f.Rule == "Laser Hole/t Ratio"), "Should flag tiny hole < 1*t");
            Assert(findings.Any(f => f.Rule == "Hole-to-Bend Distortion"), "Should flag hole too close to bend");

            var pem = DfmPemDrawingModule.RunPemHoleAudit(BuildSampleAssembly());
            Assert(pem.Any(f => f.Rule == "PEM / ISO Match" && f.Severity == "PASS"), "Should match PEM M6 Ø8.75");
            Assert(pem.Any(f => f.Rule == "Near-Miss PEM/ISO Hole" && f.Severity == "WARNING"), "Should warn near-miss Ø6.20 vs PEM M5 Ø6.35");

            string html = Path.Combine(tempRoot, "dfm.html");
            string xlsx = Path.Combine(tempRoot, "dfm.xlsx");
            DfmPemDrawingModule.ExportAuditReport("DFM", findings, html, xlsx);
            Assert(File.Exists(html) && File.Exists(xlsx), "DFM export failed");
        }

        private static void TestEcoDiff(string tempRoot)
        {
            var baseRecs = BuildSampleAssembly();
            var snapA = PropertiesEcoModule.CaptureSnapshot("CabinetAsm", "REV A", baseRecs);
            string snapPath = Path.Combine(tempRoot, "revA.eco.json");
            PropertiesEcoModule.SaveSnapshot(snapA, snapPath);
            var reloaded = PropertiesEcoModule.LoadSnapshot(snapPath);
            Assert(reloaded != null && reloaded.Parts.Count == 3, "ECO snapshot JSON roundtrip failed");

            var curRecs = BuildSampleAssembly();
            curRecs[0].FlatLengthMm = 860; // GeometryModified
            curRecs[1].Quantity = 6;       // QtyChanged
            curRecs.RemoveAt(2);           // Removed ISO-4762-M6x20
            curRecs.Add(new SwComponentRecord { PartNumber = "NEW-BRKT", Quantity = 2, MassKg = 0.5 }); // Added

            var snapB = PropertiesEcoModule.CaptureSnapshot("CabinetAsm", "REV B", curRecs);
            var diff = PropertiesEcoModule.CompareSnapshots(reloaded, snapB);
            Assert(diff.Any(d => d.PartNumber == "CHASSIS-01" && d.Status == "GeometryModified"), "Expected GeometryModified");
            Assert(diff.Any(d => d.PartNumber == "FRAME-RAIL" && d.Status == "QtyChanged"), "Expected QtyChanged");
            Assert(diff.Any(d => d.PartNumber == "ISO-4762-M6x20" && d.Status == "Removed"), "Expected Removed");
            Assert(diff.Any(d => d.PartNumber == "NEW-BRKT" && d.Status == "Added"), "Expected Added");

            string html = Path.Combine(tempRoot, "eco.html");
            string xlsx = Path.Combine(tempRoot, "eco.xlsx");
            PropertiesEcoModule.ExportEcoDiffReport(reloaded, snapB, diff, html, xlsx);
            Assert(File.Exists(html) && File.Exists(xlsx), "ECO diff report export failed");
        }

        private static void TestBomNestingKitBrake(string tempRoot)
        {
            var settings = new SuiteSettings();
            var recs = BuildSampleAssembly();
            recs.Add(new SwComponentRecord
            {
                PartNumber = "OVERSIZE-PANEL",
                Category = PartCategory.SheetMetal,
                IsSheetMetal = true,
                HasFlatPattern = true,
                Material = "Mild Steel",
                ThicknessMm = 2.0,
                FlatLengthMm = 2800, // Exceeds 2440x1220 stock sheet
                FlatWidthMm = 1400,
                Quantity = 1,
                Bends = new List<BendFeatureInfo>
                {
                    new BendFeatureInfo { Name = "MegaBend", BendLengthMm = 4500, FlangeLengthMm = 100, RadiusMm = 2.0 } // Exceeds 4000mm fleet
                }
            });

            var bom = BomNestingKittingModule.BuildAndExportProductionBom("TestAsm", recs, settings, 3,
                Path.Combine(tempRoot, "bom.xlsx"), Path.Combine(tempRoot, "bom.csv"), Path.Combine(tempRoot, "bom.html"));
            Assert(bom.TotalComponents == 4 && bom.TotalMassKg > 0 && bom.GrandTotalCost > 0, "BOM summary invalid");

            var nest = BomNestingKittingModule.Run2DSheetNesting("TestAsm", recs, settings, 3,
                Path.Combine(tempRoot, "nest.xlsx"), Path.Combine(tempRoot, "nest.html"));
            Assert(nest.TotalSheets >= 1 && nest.TotalPartsNested == 6, "Expected 6 nested CHASSIS-01 parts across sheets");
            Assert(nest.OversizedParts == 3, "Expected 3 oversized OVERSIZE-PANEL pieces");
            // Verify zero rectangle overlaps on every sheet
            foreach (var sh in nest.Sheets)
            {
                for (int i = 0; i < sh.Placements.Count; i++)
                {
                    var a = sh.Placements[i];
                    Assert(a.X >= 0 && a.Y >= 0 && a.X + a.W <= sh.SheetL + 0.01 && a.Y + a.H <= sh.SheetW + 0.01, "Placement out of sheet bounds");
                    for (int j = i + 1; j < sh.Placements.Count; j++)
                    {
                        var b = sh.Placements[j];
                        bool overlap = a.X < b.X + b.W - 0.01 && a.X + a.W > b.X + 0.01 && a.Y < b.Y + b.H - 0.01 && a.Y + a.H > b.Y + 0.01;
                        Assert(!overlap, "Overlapping 2D sheet nesting placements detected");
                    }
                }
            }

            var kit = BomNestingKittingModule.BuildWeldmentAndHardwareKit("TestAsm", recs, settings, 2,
                Path.Combine(tempRoot, "kit.xlsx"), Path.Combine(tempRoot, "kit.html"));
            // 4 rails * 2 batch = 8 cuts of 1850mm -> 3 per 6000mm bar -> 3 bars
            Assert(kit.Item1 == 3, $"Expected 3 stock bars (6000mm) for 8x1850mm cuts, got {kit.Item1}");
            Assert(kit.Item2 == 32, $"Expected 32 hardware pieces (16x2), got {kit.Item2}");

            var brake = BomNestingKittingModule.BuildPressBrakeCapacityPlan("TestAsm", recs, 2,
                Path.Combine(tempRoot, "brake.xlsx"), Path.Combine(tempRoot, "brake.html"));
            Assert(brake.Item1 == 2 && brake.Item2 > 0 && brake.Item3 == 1, "Expected 2 bent parts and 1 over-capacity alert");
        }

        private static void TestShopFloorAndRelease(string tempRoot)
        {
            var settings = new SuiteSettings();
            var recs = BuildSampleAssembly();

            string svg = ShopFloorReleaseModule.GenerateCode128Svg("WO-1001-CHASSIS-01");
            Assert(svg.StartsWith("<svg") && svg.Contains("<rect") && svg.Contains("Barlow"), "Code-128B SVG invalid");

            string travPath = Path.Combine(tempRoot, "travelers.html");
            int cards = ShopFloorReleaseModule.ExportShopJobTravelers("TestAsm", recs, "WO-2026-01", travPath);
            Assert(cards == 2 && File.Exists(travPath), "Expected 2 fabricated job traveler cards (sheet metal + tube)");

            var pack = ShopFloorReleaseModule.CalculateAndExportPackingCg("TestAsm", recs, settings,
                Path.Combine(tempRoot, "pack.xlsx"), Path.Combine(tempRoot, "pack.html"));
            Assert(pack.CbmVolume > 0 && pack.GrossMassKg > pack.NetMassKg, "Packing CG metrics invalid");

            var rel = ShopFloorReleaseModule.RunOneClickReleasePack(null, "TestAsm", recs, tempRoot, "REV B", 2, settings);
            Assert(Directory.Exists(rel.ReleaseFolder), "Release folder missing");
            Assert(File.Exists(rel.ManifestHtmlPath), "Release manifest missing");
            Assert(File.ReadAllText(rel.ManifestHtmlPath).Contains("Barlow"), "Manifest must use Barlow font");
            Assert(rel.Components == 3 && rel.SheetsNeeded >= 1 && rel.StockBarsNeeded >= 1, "Release metrics invalid");
        }
    }
}
