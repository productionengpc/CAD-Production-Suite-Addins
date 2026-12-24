using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SolidWorksProductionSuite.Core;

namespace SolidWorksProductionSuite.Modules
{
    public sealed class PackingCgResult
    {
        public double CrateLengthMm { get; set; }
        public double CrateWidthMm { get; set; }
        public double CrateHeightMm { get; set; }
        public double CbmVolume { get; set; }
        public double NetMassKg { get; set; }
        public double TareMassKg { get; set; }
        public double GrossMassKg { get; set; }
        public string LiftingAdvisory { get; set; } = "";
    }

    public sealed class ReleasePackResult
    {
        public string ReleaseFolder { get; set; } = "";
        public string ManifestHtmlPath { get; set; } = "";
        public int Components { get; set; }
        public int DxfsExported { get; set; }
        public int StepsExported { get; set; }
        public int SheetsNeeded { get; set; }
        public int StockBarsNeeded { get; set; }
        public int DfmErrors { get; set; }
        public int DfmWarnings { get; set; }
        public double TotalMassKg { get; set; }
        public double EstimatedCost { get; set; }
    }

    /// <summary>
    /// Shop-floor & release deliverables:
    /// 1) Code-128B SVG Barcode Shop Job Travelers (printable A4 Barlow cards)
    /// 2) Packing, Crating & Lifting CG Calculator
    /// 3) One-Click Revision-Stamped Production Release Packager
    /// </summary>
    public static class ShopFloorReleaseModule
    {
        private static readonly string[] Code128Patterns =
        {
            "212222","222122","222221","121223","121322","131222","122213","122312","132212","221213",
            "221312","231212","112232","122132","122231","113222","123122","123221","223211","221132",
            "221231","213212","223112","312131","311222","321122","321221","312212","322112","322211",
            "212123","212321","232121","111323","131123","131321","112313","132113","132311","211313",
            "231113","231311","112133","112331","132131","113123","113321","133121","313121","211331",
            "231131","213113","213311","213131","311123","311321","331121","312113","312311","332111",
            "314111","221411","431111","111224","111422","121124","121421","141122","141221","112214",
            "112412","122114","122411","142112","142211","241211","221114","413111","241112","134111",
            "111242","121142","121241","114212","124112","124211","411212","421112","421211","212141",
            "214121","412121","111143","111341","131141","114113","114311","411113","411311","113141",
            "114131","311141","411131","211412","211214","211232","2331112"
        };

        public static string GenerateCode128Svg(string text, int heightPx = 42)
        {
            string clean = new string((text ?? "PART").Where(c => c >= 32 && c <= 126).ToArray());
            if (string.IsNullOrEmpty(clean)) clean = "PART";

            var codes = new List<int> { 104 }; // Start Code B
            int checksum = 104;
            for (int i = 0; i < clean.Length; i++)
            {
                int val = clean[i] - 32;
                codes.Add(val);
                checksum += val * (i + 1);
            }
            codes.Add(checksum % 103);
            codes.Add(106); // Stop

            var bars = new StringBuilder();
            int x = 8;
            foreach (int code in codes)
            {
                string pat = Code128Patterns[code];
                for (int i = 0; i < pat.Length; i++)
                {
                    int w = (pat[i] - '0') * 2;
                    if (i % 2 == 0) bars.Append($"<rect x='{x}' y='2' width='{w}' height='{heightPx}' fill='#0f172a'/>");
                    x += w;
                }
            }
            int totalW = x + 8;
            return $"<svg xmlns='http://www.w3.org/2000/svg' width='{totalW}' height='{heightPx + 18}' style='font-family:Barlow,sans-serif;'><rect width='100%' height='100%' fill='#fff'/>{bars}<text x='{totalW / 2}' y='{heightPx + 14}' font-size='11' font-weight='700' text-anchor='middle' fill='#0f172a'>{SuiteHelper.HtmlEscape(clean)}</text></svg>";
        }

        public static int ExportShopJobTravelers(string docName, List<SwComponentRecord> records, string woNumber, string htmlPath)
        {
            var fabParts = records.Where(r => r.Category == PartCategory.SheetMetal || r.Category == PartCategory.TubeOrStructural || r.Category == PartCategory.MachinedOrCnc).ToList();
            var sb = new StringBuilder();
            foreach (var p in fabParts)
            {
                string barcode = GenerateCode128Svg($"{woNumber}-{p.PartNumber}");
                sb.Append("<div style='background:#fff;border:2px solid #1b365d;border-radius:10px;padding:16px;margin-bottom:18px;page-break-inside:avoid;'>");
                sb.Append($"<div style='display:flex;justify-content:space-between;align-items:center;border-bottom:1px solid #cbd5e1;padding-bottom:10px;margin-bottom:10px;'><div><div style='font-size:18px;font-weight:700;color:#1b365d;'>{SuiteHelper.HtmlEscape(p.PartNumber)} &mdash; {SuiteHelper.HtmlEscape(p.Description)}</div><div style='font-size:12px;color:#475569;'>WO: <b>{SuiteHelper.HtmlEscape(woNumber)}</b> | Rev: <b>{SuiteHelper.HtmlEscape(p.Revision)}</b> | Qty: <b>{p.Quantity}</b> | Material: <b>{SuiteHelper.HtmlEscape(p.Material)}</b> {(p.ThicknessMm > 0 ? $"({p.ThicknessMm:0.##}mm)" : "")} | Finish: <b>{SuiteHelper.HtmlEscape(p.Finish)}</b></div></div><div>{barcode}</div></div>");
                sb.Append("<table><tr><th>Op #</th><th>Work Center</th><th>Instructions</th><th>Operator Sign-Off</th><th>QC Sign-Off</th></tr>");
                string[] ops = (p.ProcessRoute ?? "FABRICATE -> QC").Split(new[] { "->" }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < ops.Length; i++)
                {
                    sb.Append($"<tr><td>{(i + 1) * 10}</td><td><b>{SuiteHelper.HtmlEscape(ops[i].Trim())}</b></td><td>{(p.IsSheetMetal && ops[i].Contains("BEND") ? $"{p.Bends.Count} bends, V{SuiteHelper.RecommendVDieMm(p.ThicknessMm):0.#} die" : "Verify drawing & dimensions")}</td><td>&nbsp;</td><td>&nbsp;</td></tr>");
                }
                sb.Append("</table></div>");
            }
            if (fabParts.Count == 0) sb.Append("<p>No fabricated parts found for Job Travelers.</p>");

            File.WriteAllText(htmlPath, SwReportUi.WrapBarlowHtml($"Shop-Floor Job Travelers — {docName} ({woNumber})", "SOLIDWORKS Design & Production Suite (Barlow)", sb.ToString()));
            return fabParts.Count;
        }

        public static PackingCgResult CalculateAndExportPackingCg(
            string docName, List<SwComponentRecord> records, SuiteSettings settings, string xlsxPath, string htmlPath)
        {
            double maxL = records.Count > 0 ? Math.Max(300.0, records.Max(r => r.BoxLengthMm)) : 600.0;
            double maxW = records.Count > 0 ? Math.Max(250.0, records.Max(r => r.BoxWidthMm)) : 400.0;
            double maxH = records.Count > 0 ? Math.Max(200.0, records.Max(r => r.BoxHeightMm)) : 350.0;
            double netKg = records.Sum(r => r.MassKg * r.Quantity);

            double cL = maxL + settings.CrateWallAllowanceMm;
            double cW = maxW + settings.CrateWallAllowanceMm;
            double cH = maxH + settings.CrateWallAllowanceMm;
            double cbm = (cL * cW * cH) / 1e9;
            double areaSqm = 2.0 * (cL * cW + cL * cH + cW * cH) / 1e6;
            double tare = Math.Max(8.0, areaSqm * settings.CrateTarePerSqmKg);
            double gross = netKg + tare;

            string advisory = gross > 500.0
                ? "HEAVY LIFT (>500 kg): Requires 2T+ overhead crane or forklift with balanced spreader bar."
                : (gross > 50.0 ? "FORKLIFT / PALLET JACK LIFT: Mark CG sling points on crate exterior." : "MANUAL / LIGHT LIFT: Standard Euro/ISPM-15 pallet shipping.");

            var res = new PackingCgResult
            {
                CrateLengthMm = cL, CrateWidthMm = cW, CrateHeightMm = cH,
                CbmVolume = cbm, NetMassKg = netKg, TareMassKg = tare, GrossMassKg = gross,
                LiftingAdvisory = advisory
            };

            var xlsx = new SimpleXlsxWriter();
            var ws = xlsx.AddSheet("Packing & Lifting CG", new[] { "Metric", "Value", "Unit" }, new double[] { 28, 22, 14 });
            ws.Rows.Add(new List<object> { "Assembly / Part", docName, "" });
            ws.Rows.Add(new List<object> { "Crate Length", Math.Round(cL, 0), "mm" });
            ws.Rows.Add(new List<object> { "Crate Width", Math.Round(cW, 0), "mm" });
            ws.Rows.Add(new List<object> { "Crate Height", Math.Round(cH, 0), "mm" });
            ws.Rows.Add(new List<object> { "Shipping Volume", Math.Round(cbm, 3), "m3 (CBM)" });
            ws.Rows.Add(new List<object> { "Net Product Mass", Math.Round(netKg, 2), "kg" });
            ws.Rows.Add(new List<object> { "Wooden Crate Tare", Math.Round(tare, 2), "kg" });
            ws.Rows.Add(new List<object> { "Gross Shipping Weight", Math.Round(gross, 2), "kg" });
            ws.Rows.Add(new List<object> { "Lifting Advisory", advisory, "" });
            xlsx.Save(xlsxPath);

            string html = $"<div class='kpi-grid'>" +
                          $"<div class='kpi'><div class='v'>{cL:0} x {cW:0} x {cH:0} mm</div><div class='l'>Crate Outer Size</div></div>" +
                          $"<div class='kpi'><div class='v'>{cbm:0.3} m&sup3;</div><div class='l'>CBM Volume</div></div>" +
                          $"<div class='kpi'><div class='v'>{gross:0.1} kg</div><div class='l'>Gross Weight (Net {netKg:0.1} kg)</div></div></div>" +
                          $"<p><b>Lifting &amp; Shipping Advisory:</b> {SuiteHelper.HtmlEscape(advisory)}</p>";
            File.WriteAllText(htmlPath, SwReportUi.WrapBarlowHtml($"Packing, Crating & Lifting CG — {docName}", "SOLIDWORKS Design & Production Suite (Barlow)", html));
            return res;
        }

        public static ReleasePackResult RunOneClickReleasePack(
            object swAppObj, string docName, List<SwComponentRecord> records, string rootDir, string revision, int batchQty, SuiteSettings settings)
        {
            string stamp = $"{SuiteHelper.SanitizeFileName(docName)}_{SuiteHelper.SanitizeFileName(revision)}_{DateTime.Now:yyyyMMdd_HHmm}";
            string relDir = Path.Combine(rootDir, stamp);
            string dxfDir = Path.Combine(relDir, "01_Laser_DXFs");
            string bendDir = Path.Combine(relDir, "02_Bend_Setup");
            string qcDir = Path.Combine(relDir, "03_DFM_PEM_Quality");
            string bomDir = Path.Combine(relDir, "04_BOM_Nesting_Kitting");
            string shopDir = Path.Combine(relDir, "05_Shop_Travelers_Packing");
            string stepDir = Path.Combine(relDir, "06_CNC_Tube_STEPs");
            foreach (string d in new[] { relDir, dxfDir, bendDir, qcDir, bomDir, shopDir, stepDir }) Directory.CreateDirectory(d);

            int dxfs = swAppObj != null ? DxfEtchModule.BatchExportSheetMetalDxfs(swAppObj, records, dxfDir, settings, out _) : 0;
            int steps = swAppObj != null ? StepAndDrawingModule.ExportBatchSteps(swAppObj, records, stepDir, batchQty, out _) : 0;
            BendSetupModule.ExportBendSetupSheets(docName, records, Path.Combine(bendDir, $"{docName}_Bend_Setup.html"), Path.Combine(bendDir, $"{docName}_Bend_Setup.xlsx"));

            var dfm = DfmPemDrawingModule.RunDfmAudit(records, settings);
            DfmPemDrawingModule.ExportAuditReport($"DFM Audit — {docName}", dfm, Path.Combine(qcDir, $"{docName}_DFM.html"), Path.Combine(qcDir, $"{docName}_DFM.xlsx"));
            var pem = DfmPemDrawingModule.RunPemHoleAudit(records);
            DfmPemDrawingModule.ExportAuditReport($"PEM & ISO Hole Audit — {docName}", pem, Path.Combine(qcDir, $"{docName}_PEM.html"), Path.Combine(qcDir, $"{docName}_PEM.xlsx"));

            var bom = BomNestingKittingModule.BuildAndExportProductionBom(docName, records, settings, batchQty, Path.Combine(bomDir, $"{docName}_BOM.xlsx"), Path.Combine(bomDir, $"{docName}_BOM.csv"), Path.Combine(bomDir, $"{docName}_Cost_Sheet.html"));
            var nest = BomNestingKittingModule.Run2DSheetNesting(docName, records, settings, batchQty, Path.Combine(bomDir, $"{docName}_Nesting.xlsx"), Path.Combine(bomDir, $"{docName}_Nesting.html"));
            var kit = BomNestingKittingModule.BuildWeldmentAndHardwareKit(docName, records, settings, batchQty, Path.Combine(bomDir, $"{docName}_Weldment_Kit.xlsx"), Path.Combine(bomDir, $"{docName}_Weldment_Kit.html"));
            BomNestingKittingModule.BuildPressBrakeCapacityPlan(docName, records, batchQty, Path.Combine(bomDir, $"{docName}_Brake_Plan.xlsx"), Path.Combine(bomDir, $"{docName}_Brake_Plan.html"));

            ExportShopJobTravelers(docName, records, $"WO-{SuiteHelper.SanitizeFileName(revision)}", Path.Combine(shopDir, $"{docName}_Job_Travelers.html"));
            CalculateAndExportPackingCg(docName, records, settings, Path.Combine(shopDir, $"{docName}_Packing_CG.xlsx"), Path.Combine(shopDir, $"{docName}_Packing_CG.html"));

            PropertiesEcoModule.SaveSnapshot(PropertiesEcoModule.CaptureSnapshot(docName, revision, records), Path.Combine(relDir, $"{docName}_{SuiteHelper.SanitizeFileName(revision)}.eco.json"));

            int errs = dfm.Count(f => f.Severity == "ERROR");
            int warns = dfm.Count(f => f.Severity == "WARNING");
            string manifest = Path.Combine(relDir, "00_Release_Manifest.html");
            string body = $"<div class='kpi-grid'>" +
                          $"<div class='kpi'><div class='v'>{records.Count}</div><div class='l'>Components</div></div>" +
                          $"<div class='kpi'><div class='v'>{dxfs}</div><div class='l'>Laser DXFs</div></div>" +
                          $"<div class='kpi'><div class='v'>{steps}</div><div class='l'>CNC/Tube STEPs</div></div>" +
                          $"<div class='kpi'><div class='v'>{nest.TotalSheets}</div><div class='l'>Stock Sheets</div></div>" +
                          $"<div class='kpi'><div class='v'>{kit.Item1}</div><div class='l'>6m Stock Bars</div></div>" +
                          $"<div class='kpi'><div class='v {(errs > 0 ? "err" : "ok")}'>{errs} Err / {warns} Warn</div><div class='l'>DFM Status</div></div>" +
                          $"<div class='kpi'><div class='v'>{settings.CurrencySymbol}{bom.GrandTotalCost:N2}</div><div class='l'>Est. Fab Cost</div></div></div>" +
                          "<ul><li><b>01_Laser_DXFs:</b> Thickness/material-grouped laser DXFs with bend-line V-notches &amp; ETCH_MARK layer</li>" +
                          "<li><b>02_Bend_Setup:</b> Press-brake sequence, V-die &amp; tonnage setup sheets</li>" +
                          "<li><b>03_DFM_PEM_Quality:</b> DFM &amp; PEM/ISO Hole audit reports (.html + .xlsx)</li>" +
                          "<li><b>04_BOM_Nesting_Kitting:</b> Production BOM, 2D Sheet Nesting, 1D Bar Saw Kit &amp; Brake Plan</li>" +
                          "<li><b>05_Shop_Travelers_Packing:</b> Code-128 Barcode Job Travelers &amp; Packing/Lifting CG Sheet</li>" +
                          "<li><b>06_CNC_Tube_STEPs:</b> Batch-exported STEP files for CNC Machined &amp; Tube/Structural parts</li></ul>";
            File.WriteAllText(manifest, SwReportUi.WrapBarlowHtml($"Production Release Package — {docName} ({revision})", $"Batch x{batchQty} • SOLIDWORKS Design & Production Suite (Barlow)", body));

            return new ReleasePackResult
            {
                ReleaseFolder = relDir,
                ManifestHtmlPath = manifest,
                Components = records.Count,
                DxfsExported = dxfs,
                StepsExported = steps,
                SheetsNeeded = nest.TotalSheets,
                StockBarsNeeded = kit.Item1,
                DfmErrors = errs,
                DfmWarnings = warns,
                TotalMassKg = bom.TotalMassKg,
                EstimatedCost = bom.GrandTotalCost
            };
        }
    }
}
