using System.Globalization;
using System.Net;
using System.Text;
using Inventor;
using InventorProductionSuite.Core;
using InventorProductionSuite.Modules.DfmChecker;
using InventorProductionSuite.Modules.DxfEtchMarker;
using InventorProductionSuite.Modules.EcoComparator;
using InventorProductionSuite.Modules.PackingCg;
using InventorProductionSuite.Modules.PressBrakePlanner;
using InventorProductionSuite.Modules.ProductionBom;
using InventorProductionSuite.Modules.SheetNesting;
using InventorProductionSuite.Modules.ShopTraveler;
using InventorProductionSuite.Modules.WeldmentKitting;
using SheetMetalBendSequenceAddin;
using SheetMetalDxfAddin;

namespace InventorProductionSuite.Modules.ReleasePackager;

public sealed class ReleasePackOptions
{
    public string OutputRootFolder { get; set; } = "";
    public string RevisionTag { get; set; } = "REV_A";
    public int BatchMultiplier { get; set; } = 1;
    public bool IncludeDfmAudit { get; set; } = true;
    public bool IncludeLaserDxf { get; set; } = true;
    public bool ApplyLaserEtchToDxf { get; set; } = true;
    public bool GroupDxfByThickness { get; set; } = true;
    public bool IncludeBendDrawingsAndPdf { get; set; } = false; // Optional since heavier/slower
    public bool IncludeCncAndTubeStep { get; set; } = true;
    public bool IncludeProductionBom { get; set; } = true;
    public bool Include2DSheetNesting { get; set; } = true;
    public bool IncludeWeldmentAndHardwareKit { get; set; } = true;
    public bool IncludeShopTravelersAndBrakePlan { get; set; } = true;
    public bool IncludePackingCgSheet { get; set; } = true;
    public bool SaveEcoBaselineSnapshot { get; set; } = true;
    public bool OpenManifestWhenDone { get; set; } = true;
}

public sealed class ReleasePackResult
{
    public string ReleaseFolder { get; set; } = "";
    public string ManifestHtmlPath { get; set; } = "";
    public int ComponentsScanned { get; set; }
    public int DfmErrors { get; set; }
    public int DfmWarnings { get; set; }
    public int DxfsExported { get; set; }
    public int BendDrawingsGenerated { get; set; }
    public int StepsExported { get; set; }
    public int SheetsRequired { get; set; }
    public int StockBarsRequired { get; set; }
    public double TotalMassKg { get; set; }
    public double GrandTotalCost { get; set; }
    public string Currency { get; set; } = "$";
    public List<string> GeneratedArtifacts { get; } = new();
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// Orchestrates all Design &amp; Production Suite engines into a single revision-stamped shop-floor release package.
/// </summary>
public static class ReleasePackagerEngine
{
    public static ReleasePackResult Execute(
        Inventor.Application app,
        Document rootDoc,
        ReleasePackOptions options,
        SuiteSettings suiteSettings,
        Action<int, string>? progress = null)
    {
        string docName = InventorHelper.GetCleanDocumentName(rootDoc);
        string safeRev = InventorHelper.SanitizeFileName(string.IsNullOrWhiteSpace(options.RevisionTag) ? "REV_A" : options.RevisionTag);
        string releaseFolder = System.IO.Path.Combine(options.OutputRootFolder, $"{docName}_{safeRev}_{DateTime.Now:yyyyMMdd}");
        Directory.CreateDirectory(releaseFolder);

        var result = new ReleasePackResult
        {
            ReleaseFolder = releaseFolder,
            Currency = suiteSettings.CurrencySymbol
        };

        progress?.Invoke(5, "Scanning assembly structure and physical properties...");
        List<ScannedComponent> components = InventorHelper.ScanDocument(rootDoc, includeDeepSheetMetalMetrics: true);
        result.ComponentsScanned = components.Count;

        // 1. DFM Audit
        DfmReport? dfmReport = null;
        if (options.IncludeDfmAudit)
        {
            progress?.Invoke(15, "Running DFM & Pre-Release Audit...");
            dfmReport = DfmAnalyzer.AnalyzeDocument(rootDoc, suiteSettings, components);
            result.DfmErrors = dfmReport.ErrorCount;
            result.DfmWarnings = dfmReport.WarningCount;

            string dfmDir = System.IO.Path.Combine(releaseFolder, "00_DFM_Audit");
            string dfmXlsx = System.IO.Path.Combine(dfmDir, $"{docName}_DFM_Audit.xlsx");
            string dfmHtml = System.IO.Path.Combine(dfmDir, $"{docName}_DFM_Audit.html");
            DfmAnalyzer.ExportToExcel(dfmReport, dfmXlsx);
            DfmAnalyzer.ExportToHtml(dfmReport, dfmHtml);
            result.GeneratedArtifacts.Add(dfmXlsx);
            result.GeneratedArtifacts.Add(dfmHtml);
        }

        // 2. Laser-Ready Sheet Metal DXF Export (reusing SheetMetalDxfAddin with V-notches)
        if (options.IncludeLaserDxf)
        {
            progress?.Invoke(30, "Exporting laser-ready Sheet Metal flat pattern DXFs...");
            ExportSettings dxfSettings = ExportSettings.Load();
            string dxfRoot = System.IO.Path.Combine(releaseFolder, "01_Laser_DXF");
            Directory.CreateDirectory(dxfRoot);

            var smParts = components.Where(c => c.Category == ComponentCategory.SheetMetal && c.PartDocument is not null).ToList();
            for (int i = 0; i < smParts.Count; i++)
            {
                ScannedComponent sm = smParts[i];
                progress?.Invoke(30 + (int)(20.0 * i / Math.Max(1, smParts.Count)), $"DXF: {sm.PartName}");
                try
                {
                    string thkTag = string.Format(CultureInfo.InvariantCulture, "{0:0.##}mm", Math.Round(sm.ThicknessMm, 2));
                    string matTag = InventorHelper.SanitizeFileName(string.IsNullOrWhiteSpace(sm.Material) ? "Steel" : sm.Material);
                    string targetDir = options.GroupDxfByThickness
                        ? System.IO.Path.Combine(dxfRoot, $"{matTag}_{thkTag}")
                        : dxfRoot;
                    Directory.CreateDirectory(targetDir);

                    int totalQty = sm.Quantity * Math.Max(1, options.BatchMultiplier);
                    string fileName = $"{InventorHelper.SanitizeFileName(sm.PartName)}_{thkTag}_Qty{totalQty}.dxf";
                    string dxfPath = System.IO.Path.Combine(targetDir, fileName);

                    FlatPatternDxfExporter.Export(sm.PartDocument!, dxfPath, dxfSettings, flipBaseFace: false);
                    if (options.ApplyLaserEtchToDxf)
                    {
                        string etchLabel = DxfPartEtchMarker.FormatEtchText(
                            suiteSettings.DxfEtchTemplate, sm.PartNumber, sm.PartName, safeRev, sm.ThicknessMm, totalQty);
                        DxfPartEtchMarker.ApplyEtchToFile(dxfPath, etchLabel, new DxfEtchOptions
                        {
                            LayerName = suiteSettings.DxfEtchLayerName,
                            AciColor = suiteSettings.DxfEtchAciColor,
                            PreferredTextHeightMm = suiteSettings.DxfEtchTextHeightMm,
                            IncludeUpSideMarker = suiteSettings.DxfEtchIncludeSideUpArrow
                        });
                    }
                    result.DxfsExported++;
                }
                catch (Exception ex)
                {
                    result.Warnings.Add($"DXF failed for {sm.PartName}: {ex.Message}");
                }
            }
        }

        // 3. Optional Press-Brake Bend Drawings & PDFs (reusing SheetMetalBendSequenceAddin)
        if (options.IncludeBendDrawingsAndPdf)
        {
            progress?.Invoke(52, "Generating press-brake Bend Sequence drawings & PDFs...");
            try
            {
                BendSequenceSettings bendSettings = BendSequenceSettings.Load();
                bendSettings.SaveDrawingAutomatically = true;
                bendSettings.ExportPdfAlongsideDrawing = true;
                bendSettings.KeepDrawingOpenInInventor = false;

                string bendDir = System.IO.Path.Combine(releaseFolder, "02_Bend_Drawings_PDF");
                Directory.CreateDirectory(bendDir);

                var bendItems = components
                    .Where(c => c.Category == ComponentCategory.SheetMetal && c.PartDocument is not null)
                    .Select(c => new AssemblyBendPartItem
                    {
                        UniqueKey = c.UniqueKey,
                        PartName = c.PartName,
                        ThicknessMm = c.ThicknessMm,
                        Material = c.Material,
                        Quantity = c.Quantity * Math.Max(1, options.BatchMultiplier),
                        PartDocument = c.PartDocument!
                    })
                    .ToList();

                if (bendItems.Count > 0)
                {
                    List<BatchDrawingItemResult> batchRes = AssemblyBendBatchProcessor.RunBatch(app, docName, bendItems, bendDir, bendSettings);
                    result.BendDrawingsGenerated = batchRes.Count(r => r.Success);
                    foreach (BatchDrawingItemResult failed in batchRes.Where(r => !r.Success))
                    {
                        result.Warnings.Add($"Bend drawing failed for {failed.Item.PartName}: {failed.Status}");
                    }
                }
            }
            catch (Exception ex)
            {
                result.Warnings.Add($"Bend drawings batch error: {ex.Message}");
            }
        }

        // 4. CNC & Tube-Laser 3D STEP Export
        if (options.IncludeCncAndTubeStep)
        {
            progress?.Invoke(68, "Exporting 3D STEP files for CNC & Tube Laser...");
            string stepDir = System.IO.Path.Combine(releaseFolder, "03_CNC_Tube_STEP");
            var stepTargets = components
                .Where(c => c.Category is ComponentCategory.TubeOrFrame or ComponentCategory.MachinedOrSolid && c.PartDocument is not null)
                .ToList();

            foreach (ScannedComponent c in stepTargets)
            {
                string sub = c.Category == ComponentCategory.TubeOrFrame ? "TubeLaser" : "CNC_Machined";
                string stpPath = System.IO.Path.Combine(stepDir, sub, $"{InventorHelper.SanitizeFileName(c.PartName)}_Qty{c.Quantity * Math.Max(1, options.BatchMultiplier)}.stp");
                if (InventorHelper.TryExportStep(app, c.Document, stpPath, out string? err))
                {
                    result.StepsExported++;
                }
                else if (!string.IsNullOrEmpty(err))
                {
                    result.Warnings.Add($"STEP failed for {c.PartName}: {err}");
                }
            }
        }

        // 5. Production BOM & Costing
        ProductionBomReport? bomReport = null;
        if (options.IncludeProductionBom)
        {
            progress?.Invoke(80, "Generating Production BOM, Cut-List & Costing workbook...");
            bomReport = ProductionBomCalculator.BuildReport(docName, components, suiteSettings, options.BatchMultiplier);
            result.TotalMassKg = bomReport.TotalMassKg;
            result.GrandTotalCost = bomReport.GrandTotalCost;

            string bomDir = System.IO.Path.Combine(releaseFolder, "04_BOM_Costing_Nesting");
            string bomXlsx = System.IO.Path.Combine(bomDir, $"{docName}_Production_BOM.xlsx");
            string bomCsv = System.IO.Path.Combine(bomDir, $"{docName}_Production_BOM.csv");
            string bomHtml = System.IO.Path.Combine(bomDir, $"{docName}_Cost_Sheet.html");
            ProductionBomCalculator.ExportToExcel(bomReport, bomXlsx);
            ProductionBomCalculator.ExportToCsv(bomReport, bomCsv);
            ProductionBomCalculator.ExportToHtml(bomReport, bomHtml);
            result.GeneratedArtifacts.Add(bomXlsx);
            result.GeneratedArtifacts.Add(bomHtml);
        }

        // 6. 2D Sheet Nesting Purchasing Estimate
        NestingReport? nestReport = null;
        if (options.Include2DSheetNesting)
        {
            progress?.Invoke(88, "Running 2D Sheet Nesting purchasing estimator...");
            List<NestingPartRequest> reqs = SheetNestingEngine.FromComponents(components, options.BatchMultiplier);
            nestReport = SheetNestingEngine.RunNesting(
                docName, reqs,
                suiteSettings.SheetWidthMm, suiteSettings.SheetHeightMm,
                suiteSettings.SheetEdgeMarginMm, suiteSettings.PartSpacingKerfMm,
                suiteSettings.Allow90DegRotation, options.BatchMultiplier);
            result.SheetsRequired = nestReport.TotalSheetsRequired;

            string nestDir = System.IO.Path.Combine(releaseFolder, "04_BOM_Costing_Nesting");
            string nestXlsx = System.IO.Path.Combine(nestDir, $"{docName}_Sheet_Nesting.xlsx");
            string nestHtml = System.IO.Path.Combine(nestDir, $"{docName}_Sheet_Nesting.html");
            SheetNestingEngine.ExportToExcel(nestReport, nestXlsx);
            SheetNestingEngine.ExportVisualHtml(nestReport, nestHtml);
            result.GeneratedArtifacts.Add(nestXlsx);
            result.GeneratedArtifacts.Add(nestHtml);
        }

        // 7. Weldment Cut-List & Hardware Kitting
        WeldmentKittingReport? kitReport = null;
        if (options.IncludeWeldmentAndHardwareKit)
        {
            progress?.Invoke(94, "Generating Weldment 1D Bar Nesting & Hardware Pick-List...");
            kitReport = WeldmentKittingEngine.BuildReport(
                docName, components,
                suiteSettings.StandardBarLengthMm, suiteSettings.SawKerfMm, suiteSettings.BarEndTrimMm,
                options.BatchMultiplier);
            result.StockBarsRequired = kitReport.TotalStockBarsRequired;

            string kitDir = System.IO.Path.Combine(releaseFolder, "05_Weldment_Kitting");
            string kitXlsx = System.IO.Path.Combine(kitDir, $"{docName}_Weldment_Hardware_Kit.xlsx");
            string kitHtml = System.IO.Path.Combine(kitDir, $"{docName}_Shop_Saw_Kit.html");
            WeldmentKittingEngine.ExportToExcel(kitReport, kitXlsx);
            WeldmentKittingEngine.ExportShopHtml(kitReport, kitHtml);
            result.GeneratedArtifacts.Add(kitXlsx);
            result.GeneratedArtifacts.Add(kitHtml);
        }

        // 7b. Shop-Floor Job Travelers (Barcodes) + Press-Brake Capacity Plan
        if (options.IncludeShopTravelersAndBrakePlan)
        {
            progress?.Invoke(95, "Generating Shop-Floor Job Travelers & Press-Brake Capacity Plan...");
            string shopDir = System.IO.Path.Combine(releaseFolder, "06_Shop_Travelers_And_BrakePlan");
            string travHtml = System.IO.Path.Combine(shopDir, $"{docName}_{safeRev}_Job_Travelers.html");
            ShopTravelerGenerator.ExportTravelerHtml(docName, components, new TravelerOptions
            {
                WorkOrderNumber = $"WO-{DateTime.Now:yyyyMMdd}",
                ProjectOrCustomer = docName,
                Revision = safeRev,
                BatchMultiplier = options.BatchMultiplier
            }, travHtml);
            result.GeneratedArtifacts.Add(travHtml);

            List<BrakeJobInput> brakeJobs = PressBrakePlannerEngine.ExtractJobsFromComponents(components, options.BatchMultiplier);
            if (brakeJobs.Count > 0)
            {
                PressBrakePlanReport brakePlan = PressBrakePlannerEngine.PlanSchedule(docName, brakeJobs, suiteSettings.PressBrakes, suiteSettings.CurrencySymbol, options.BatchMultiplier);
                string brakeXlsx = System.IO.Path.Combine(shopDir, $"{docName}_PressBrake_Plan.xlsx");
                string brakeHtml = System.IO.Path.Combine(shopDir, $"{docName}_PressBrake_Plan.html");
                PressBrakePlannerEngine.ExportToExcel(brakePlan, brakeXlsx);
                PressBrakePlannerEngine.ExportToHtml(brakePlan, brakeHtml);
                result.GeneratedArtifacts.Add(brakeXlsx);
                result.GeneratedArtifacts.Add(brakeHtml);
            }
        }

        // 7c. Packing, Crating & Center-of-Gravity Dispatch Sheet
        if (options.IncludePackingCgSheet)
        {
            progress?.Invoke(96, "Generating Packing, Crating & Lifting CG Sheet...");
            PackingCgReport pack = PackingCgEngine.AnalyzeDocument(rootDoc, suiteSettings);
            string packDir = System.IO.Path.Combine(releaseFolder, "07_Packing_Shipping_CG");
            string packXlsx = System.IO.Path.Combine(packDir, $"{docName}_Packing_CG.xlsx");
            string packHtml = System.IO.Path.Combine(packDir, $"{docName}_Packing_CG.html");
            PackingCgEngine.ExportToExcel(pack, packXlsx);
            PackingCgEngine.ExportToHtml(pack, packHtml);
            result.GeneratedArtifacts.Add(packXlsx);
            result.GeneratedArtifacts.Add(packHtml);
        }

        // 7d. Auto-Save ECO Revision Baseline Snapshot for Future Revision Diffing
        if (options.SaveEcoBaselineSnapshot)
        {
            EcoSnapshot snap = EcoComparatorEngine.CaptureSnapshot(docName, safeRev, components);
            string ecoPath = System.IO.Path.Combine(releaseFolder, $"00_ECO_Baseline_{docName}_{safeRev}.eco.json");
            EcoComparatorEngine.SaveSnapshot(snap, ecoPath);
            result.GeneratedArtifacts.Add(ecoPath);
        }

        // 8. Master Release Manifest HTML
        progress?.Invoke(98, "Writing Production Release Manifest...");
        string manifestPath = System.IO.Path.Combine(releaseFolder, "00_RELEASE_MANIFEST.html");
        WriteManifestHtml(manifestPath, docName, safeRev, options, result, dfmReport, bomReport, nestReport, kitReport);
        result.ManifestHtmlPath = manifestPath;

        progress?.Invoke(100, "Release package complete!");
        return result;
    }

    private static void WriteManifestHtml(
        string path,
        string docName,
        string rev,
        ReleasePackOptions opt,
        ReleasePackResult res,
        DfmReport? dfm,
        ProductionBomReport? bom,
        NestingReport? nest,
        WeldmentKittingReport? kit)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html><head><meta charset='utf-8'><title>Production Release Manifest - " + WebUtility.HtmlEncode(docName) + "</title>");
        sb.AppendLine("<style>body{font-family:'Barlow',sans-serif;background:#f8fafc;color:#0f172a;margin:28px;max-width:1100px;}h1{color:#1b365d;margin-bottom:4px;}.sub{color:#475569;margin-bottom:22px;}.grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(175px,1fr));gap:14px;margin-bottom:24px;}.card{background:#fff;border:1px solid #cbd5e1;border-top:4px solid #1b365d;border-radius:8px;padding:14px 16px;}.card .v{font-size:24px;font-weight:700;margin-top:4px;}.ok{border-top-color:#16a34a;}.warn{border-top-color:#f59e0b;}.err{border-top-color:#dc2626;}ul.links{list-style:none;padding:0;}ul.links li{background:#fff;border:1px solid #e2e8f0;border-radius:6px;padding:10px 14px;margin-bottom:8px;}a{color:#1d4ed8;text-decoration:none;font-weight:600;}a:hover{text-decoration:underline;}</style></head><body>");
        sb.AppendLine($"<h1>Production Release Package: {WebUtility.HtmlEncode(docName)} ({WebUtility.HtmlEncode(rev)})</h1>");
        sb.AppendLine($"<div class='sub'>Released: {DateTime.Now:yyyy-MM-dd HH:mm} | Batch Qty: <strong>×{opt.BatchMultiplier}</strong> | Unique Components: <strong>{res.ComponentsScanned}</strong></div>");

        sb.AppendLine("<div class='grid'>");
        string dfmCls = res.DfmErrors > 0 ? "err" : (res.DfmWarnings > 0 ? "warn" : "ok");
        sb.AppendLine($"<div class='card {dfmCls}'><div>DFM Audit</div><div class='v'>{res.DfmErrors} Err / {res.DfmWarnings} Warn</div></div>");
        sb.AppendLine($"<div class='card ok'><div>Laser DXFs</div><div class='v'>{res.DxfsExported}</div></div>");
        sb.AppendLine($"<div class='card'><div>Bend Drawings</div><div class='v'>{res.BendDrawingsGenerated}</div></div>");
        sb.AppendLine($"<div class='card'><div>CNC/Tube STEPs</div><div class='v'>{res.StepsExported}</div></div>");
        sb.AppendLine($"<div class='card'><div>Raw Sheets Needed</div><div class='v'>{res.SheetsRequired}</div></div>");
        sb.AppendLine($"<div class='card'><div>Total Mass</div><div class='v'>{res.TotalMassKg:0.##} kg</div></div>");
        sb.AppendLine($"<div class='card'><div>Est. Fab Cost</div><div class='v'>{WebUtility.HtmlEncode(res.Currency)}{res.GrandTotalCost:N2}</div></div>");
        sb.AppendLine("</div>");

        sb.AppendLine("<h2>Package Deliverables</h2><ul class='links'>");
        foreach (string art in res.GeneratedArtifacts)
        {
            string rel = System.IO.Path.GetRelativePath(res.ReleaseFolder, art).Replace('\\', '/');
            string href = string.Join("/", rel.Split('/').Select(Uri.EscapeDataString));
            sb.AppendLine($"<li><a href='{href}'>{WebUtility.HtmlEncode(rel)}</a></li>");
        }
        sb.AppendLine("</ul>");

        if (res.Warnings.Count > 0)
        {
            sb.AppendLine("<h2>Release Notes &amp; Skipped Items</h2><ul>");
            foreach (string w in res.Warnings)
                sb.AppendLine($"<li>{WebUtility.HtmlEncode(w)}</li>");
            sb.AppendLine("</ul>");
        }

        sb.AppendLine("</body></html>");
        System.IO.File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
    }
}
