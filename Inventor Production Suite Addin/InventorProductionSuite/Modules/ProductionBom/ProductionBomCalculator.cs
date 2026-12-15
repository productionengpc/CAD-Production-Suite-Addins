using System.Globalization;
using System.Net;
using System.Text;
using InventorProductionSuite.Core;

namespace InventorProductionSuite.Modules.ProductionBom;

public sealed class BomLineItem
{
    public int ItemNo { get; set; }
    public ScannedComponent Component { get; init; } = null!;
    public int UnitQty { get; init; }
    public int TotalQty { get; init; }
    public double UnitMassKg { get; init; }
    public double TotalMassKg { get; init; }
    public double UnitSurfaceAreaSqM { get; init; }
    public double TotalSurfaceAreaSqM { get; init; }
    public double BlankAreaSqM { get; init; }
    public double LaserCutMeters { get; init; }
    public int TotalPierces { get; init; }
    public int TotalBends { get; init; }

    // Costing
    public double MaterialCost { get; init; }
    public double LaserCost { get; init; }
    public double BendCost { get; init; }
    public double FinishCost { get; init; }
    public double UnitTotalCost { get; init; }
    public double ExtendedTotalCost { get; init; }
}

public sealed class MaterialRollupRow
{
    public string Material { get; init; } = "";
    public string ThicknessLabel { get; init; } = "";
    public int UniqueParts { get; init; }
    public int TotalPieceCount { get; init; }
    public double TotalNetMassKg { get; init; }
    public double TotalGrossBlankSqM { get; init; }
    public double EstimatedMaterialCost { get; init; }
}

public sealed class ProductionBomReport
{
    public string DocumentName { get; init; } = "";
    public DateTime GeneratedAt { get; init; } = DateTime.Now;
    public int BatchMultiplier { get; init; } = 1;
    public string Currency { get; init; } = "$";
    public List<BomLineItem> Lines { get; } = new();
    public List<MaterialRollupRow> MaterialRollup { get; } = new();

    public int TotalUniqueParts => Lines.Count;
    public int TotalPartInstances => Lines.Sum(l => l.TotalQty);
    public double TotalMassKg => Math.Round(Lines.Sum(l => l.TotalMassKg), 2);
    public double TotalPaintAreaSqM => Math.Round(Lines.Sum(l => l.TotalSurfaceAreaSqM), 2);
    public double TotalLaserCutMeters => Math.Round(Lines.Sum(l => l.LaserCutMeters), 2);
    public int TotalBends => Lines.Sum(l => l.TotalBends);
    public double TotalMaterialCost => Math.Round(Lines.Sum(l => l.MaterialCost), 2);
    public double TotalLaserCost => Math.Round(Lines.Sum(l => l.LaserCost), 2);
    public double TotalBendCost => Math.Round(Lines.Sum(l => l.BendCost), 2);
    public double TotalFinishCost => Math.Round(Lines.Sum(l => l.FinishCost), 2);
    public double GrandTotalCost => Math.Round(Lines.Sum(l => l.ExtendedTotalCost), 2);
}

/// <summary>
/// Pure production BOM, sheet-metal fabrication metrics, powder-coat surface area, and costing calculator.
/// </summary>
public static class ProductionBomCalculator
{
    public static ProductionBomReport BuildReport(
        string documentName,
        IEnumerable<ScannedComponent> components,
        SuiteSettings settings,
        int batchMultiplier = 1)
    {
        int batch = Math.Max(1, batchMultiplier);
        var report = new ProductionBomReport
        {
            DocumentName = documentName,
            BatchMultiplier = batch,
            Currency = string.IsNullOrWhiteSpace(settings.CurrencySymbol) ? "$" : settings.CurrencySymbol
        };

        int itemNo = 1;
        foreach (ScannedComponent c in components)
        {
            int totalQty = c.Quantity * batch;
            double unitMass = Math.Max(0, c.MassKg);
            double totalMass = Math.Round(unitMass * totalQty, 3);
            double unitArea = Math.Max(0, c.SurfaceAreaSqM);
            double totalArea = Math.Round(unitArea * totalQty, 3);
            double blankSqM = (c.BlankLengthMm * c.BlankWidthMm) / 1_000_000.0;
            double cutMetersTotal = Math.Round((c.CutPerimeterMm / 1000.0) * totalQty, 2);
            int piercesTotal = c.PierceCount * totalQty;
            int bendsTotal = c.BendCount * totalQty;

            double matCost = 0;
            double laserCost = 0;
            double bendCost = 0;
            double finishCost = 0;

            bool isFabPart = c.Category is ComponentCategory.SheetMetal or ComponentCategory.TubeOrFrame or ComponentCategory.MachinedOrSolid;
            if (isFabPart)
            {
                double ratePerKg = settings.GetMaterialPricePerKg(c.Material);
                double scrapFactor = c.Category == ComponentCategory.SheetMetal
                    ? 1.0 + Math.Max(0, settings.ScrapOverheadPercent) / 100.0
                    : 1.08;
                matCost = Math.Round(totalMass * ratePerKg * scrapFactor, 2);

                if (c.Category == ComponentCategory.SheetMetal)
                {
                    laserCost = Math.Round(cutMetersTotal * settings.LaserCutRatePerMeter + piercesTotal * settings.LaserPierceCost, 2);
                    bendCost = Math.Round(bendsTotal * settings.BendCostPerBend, 2);
                }

                // Powder coating / surface treatment cost if finish is specified or sheet metal/frame
                bool needsFinish = !string.IsNullOrWhiteSpace(c.Finish) &&
                                   !c.Finish.Contains("none", StringComparison.OrdinalIgnoreCase) &&
                                   !c.Finish.Contains("raw", StringComparison.OrdinalIgnoreCase);
                if (needsFinish)
                {
                    finishCost = Math.Round(totalArea * settings.PowderCoatCostPerSqM, 2);
                }
            }

            double extTotal = Math.Round(matCost + laserCost + bendCost + finishCost, 2);
            double unitTotal = totalQty > 0 ? Math.Round(extTotal / totalQty, 2) : 0;

            report.Lines.Add(new BomLineItem
            {
                ItemNo = itemNo++,
                Component = c,
                UnitQty = c.Quantity,
                TotalQty = totalQty,
                UnitMassKg = Math.Round(unitMass, 3),
                TotalMassKg = totalMass,
                UnitSurfaceAreaSqM = Math.Round(unitArea, 4),
                TotalSurfaceAreaSqM = totalArea,
                BlankAreaSqM = Math.Round(blankSqM * totalQty, 3),
                LaserCutMeters = cutMetersTotal,
                TotalPierces = piercesTotal,
                TotalBends = bendsTotal,
                MaterialCost = matCost,
                LaserCost = laserCost,
                BendCost = bendCost,
                FinishCost = finishCost,
                UnitTotalCost = unitTotal,
                ExtendedTotalCost = extTotal
            });
        }

        // Material + Thickness Rollup for Purchasing
        var matGroups = report.Lines
            .Where(l => l.Component.Category is ComponentCategory.SheetMetal or ComponentCategory.TubeOrFrame or ComponentCategory.MachinedOrSolid)
            .GroupBy(l => (
                Mat: string.IsNullOrWhiteSpace(l.Component.Material) ? "Unspecified" : l.Component.Material.Trim(),
                Thk: l.Component.Category == ComponentCategory.SheetMetal
                    ? $"{l.Component.ThicknessMm:0.##} mm"
                    : (l.Component.Category == ComponentCategory.TubeOrFrame ? l.Component.FrameProfile : "Solid / Bar")))
            .OrderBy(g => g.Key.Mat, StringComparer.OrdinalIgnoreCase)
            .ThenBy(g => g.Key.Thk, StringComparer.OrdinalIgnoreCase);

        foreach (var g in matGroups)
        {
            report.MaterialRollup.Add(new MaterialRollupRow
            {
                Material = g.Key.Mat,
                ThicknessLabel = g.Key.Thk,
                UniqueParts = g.Count(),
                TotalPieceCount = g.Sum(x => x.TotalQty),
                TotalNetMassKg = Math.Round(g.Sum(x => x.TotalMassKg), 2),
                TotalGrossBlankSqM = Math.Round(g.Sum(x => x.BlankAreaSqM), 3),
                EstimatedMaterialCost = Math.Round(g.Sum(x => x.MaterialCost), 2)
            });
        }

        return report;
    }

    public static void ExportToExcel(ProductionBomReport report, string xlsxPath)
    {
        var wb = new SimpleXlsxWorkbook();

        // Sheet 1: Executive Summary
        SimpleXlsxSheet sum = wb.AddSheet("Executive Summary");
        sum.SetHeaders("Production Metric", "Value");
        sum.AddRow("Assembly / Document", report.DocumentName);
        sum.AddRow("Generated", report.GeneratedAt.ToString("yyyy-MM-dd HH:mm"));
        sum.AddRow("Production Batch Multiplier", report.BatchMultiplier);
        sum.AddRow("Unique Parts", report.TotalUniqueParts);
        sum.AddRow("Total Part Instances", report.TotalPartInstances);
        sum.AddRow("Total Net Mass (kg)", report.TotalMassKg);
        sum.AddRow("Total Paint / Coating Area (m²)", report.TotalPaintAreaSqM);
        sum.AddRow("Total Laser Cut Length (m)", report.TotalLaserCutMeters);
        sum.AddRow("Total Press-Brake Bends", report.TotalBends);
        sum.AddRow($"Est. Raw Material Cost ({report.Currency})", report.TotalMaterialCost);
        sum.AddRow($"Est. Laser Cutting Cost ({report.Currency})", report.TotalLaserCost);
        sum.AddRow($"Est. Bending Cost ({report.Currency})", report.TotalBendCost);
        sum.AddRow($"Est. Surface Finish / Paint Cost ({report.Currency})", report.TotalFinishCost);
        sum.AddTotalRow($"ESTIMATED TOTAL FABRICATION COST ({report.Currency})", report.GrandTotalCost);

        // Sheet 2: Full Production BOM
        SimpleXlsxSheet full = wb.AddSheet("Production BOM");
        full.SetHeaders("Item", "Part Number", "Part Name", "Category", "Description", "Material", "Thk (mm)",
            "Blank L×W (mm)", "Unit Qty", "Total Qty", "Unit Mass (kg)", "Total Mass (kg)", "Paint Area (m²)",
            "Bends", "Cut Len (m)", "Finish", "Process Route", "Rev", $"Unit Cost ({report.Currency})", $"Total Cost ({report.Currency})");

        foreach (BomLineItem l in report.Lines)
        {
            ScannedComponent c = l.Component;
            string blank = c.Category == ComponentCategory.SheetMetal && c.BlankLengthMm > 0
                ? $"{c.BlankLengthMm:0.#} x {c.BlankWidthMm:0.#}"
                : (c.Category == ComponentCategory.TubeOrFrame ? $"L={c.FrameCutLengthMm:0.#}" : "");

            full.AddRow(l.ItemNo, c.PartNumber, c.PartName, c.Category.ToString(), c.Description, c.Material,
                c.ThicknessMm > 0 ? c.ThicknessMm : null, blank, l.UnitQty, l.TotalQty, l.UnitMassKg, l.TotalMassKg,
                l.TotalSurfaceAreaSqM, l.TotalBends, l.LaserCutMeters, c.Finish, c.ProcessRoute, c.Revision,
                l.UnitTotalCost, l.ExtendedTotalCost);
        }
        full.AddTotalRow("", "TOTAL", $"{report.TotalUniqueParts} items", "", "", "", "", "", "",
            report.TotalPartInstances, "", report.TotalMassKg, report.TotalPaintAreaSqM,
            report.TotalBends, report.TotalLaserCutMeters, "", "", "", "", report.GrandTotalCost);

        // Sheet 3: Sheet Metal Laser & Bend Cut-List
        var smLines = report.Lines.Where(l => l.Component.Category == ComponentCategory.SheetMetal).ToList();
        if (smLines.Count > 0)
        {
            SimpleXlsxSheet sm = wb.AddSheet("Sheet Metal Cut-List");
            sm.SetHeaders("Part Number", "Part Name", "Material", "Thk (mm)", "Qty", "Blank L (mm)", "Blank W (mm)",
                "Blank Area (m²)", "Cut Length (m)", "Pierces", "Bends", "Mass (kg)", "Finish", "Route");
            foreach (BomLineItem l in smLines)
            {
                ScannedComponent c = l.Component;
                sm.AddRow(c.PartNumber, c.PartName, c.Material, c.ThicknessMm, l.TotalQty, c.BlankLengthMm, c.BlankWidthMm,
                    l.BlankAreaSqM, l.LaserCutMeters, l.TotalPierces, l.TotalBends, l.TotalMassKg, c.Finish, c.ProcessRoute);
            }
            sm.AddTotalRow("TOTAL", $"{smLines.Count} SM parts", "", "", smLines.Sum(x => x.TotalQty), "", "",
                Math.Round(smLines.Sum(x => x.BlankAreaSqM), 3), Math.Round(smLines.Sum(x => x.LaserCutMeters), 2),
                smLines.Sum(x => x.TotalPierces), smLines.Sum(x => x.TotalBends), Math.Round(smLines.Sum(x => x.TotalMassKg), 2), "", "");
        }

        // Sheet 4: Material Purchasing Rollup
        SimpleXlsxSheet mat = wb.AddSheet("Material Rollup");
        mat.SetHeaders("Material", "Thickness / Profile", "Unique Parts", "Total Pieces", "Net Mass (kg)", "Gross Blank Area (m²)", $"Est. Material Cost ({report.Currency})");
        foreach (MaterialRollupRow r in report.MaterialRollup)
        {
            mat.AddRow(r.Material, r.ThicknessLabel, r.UniqueParts, r.TotalPieceCount, r.TotalNetMassKg, r.TotalGrossBlankSqM, r.EstimatedMaterialCost);
        }
        mat.AddTotalRow("TOTAL", "", report.MaterialRollup.Sum(r => r.UniqueParts), report.MaterialRollup.Sum(r => r.TotalPieceCount),
            Math.Round(report.MaterialRollup.Sum(r => r.TotalNetMassKg), 2),
            Math.Round(report.MaterialRollup.Sum(r => r.TotalGrossBlankSqM), 3),
            Math.Round(report.MaterialRollup.Sum(r => r.EstimatedMaterialCost), 2));

        wb.Save(xlsxPath);
    }

    public static void ExportToCsv(ProductionBomReport report, string csvPath)
    {
        string? dir = System.IO.Path.GetDirectoryName(csvPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var sb = new StringBuilder();
        sb.AppendLine("Item,PartNumber,PartName,Category,Material,ThicknessMm,BlankLengthMm,BlankWidthMm,UnitQty,TotalQty,TotalMassKg,PaintAreaSqM,LaserCutMeters,TotalPierces,TotalBends,Finish,ProcessRoute,Revision,ExtendedCost");
        foreach (BomLineItem l in report.Lines)
        {
            ScannedComponent c = l.Component;
            sb.AppendLine(string.Join(",",
                l.ItemNo,
                Csv(c.PartNumber),
                Csv(c.PartName),
                Csv(c.Category.ToString()),
                Csv(c.Material),
                c.ThicknessMm.ToString("0.##", CultureInfo.InvariantCulture),
                c.BlankLengthMm.ToString("0.#", CultureInfo.InvariantCulture),
                c.BlankWidthMm.ToString("0.#", CultureInfo.InvariantCulture),
                l.UnitQty,
                l.TotalQty,
                l.TotalMassKg.ToString("0.###", CultureInfo.InvariantCulture),
                l.TotalSurfaceAreaSqM.ToString("0.###", CultureInfo.InvariantCulture),
                l.LaserCutMeters.ToString("0.##", CultureInfo.InvariantCulture),
                l.TotalPierces,
                l.TotalBends,
                Csv(c.Finish),
                Csv(c.ProcessRoute),
                Csv(c.Revision),
                l.ExtendedTotalCost.ToString("0.00", CultureInfo.InvariantCulture)));
        }
        System.IO.File.WriteAllText(csvPath, sb.ToString(), Encoding.UTF8);
    }

    public static void ExportToHtml(ProductionBomReport report, string htmlPath)
    {
        string? dir = System.IO.Path.GetDirectoryName(htmlPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html><head><meta charset='utf-8'><title>Production BOM &amp; Cost - " + WebUtility.HtmlEncode(report.DocumentName) + "</title>");
        sb.AppendLine("<style>body{font-family:'Barlow',sans-serif;background:#f8fafc;color:#0f172a;margin:24px;}h1,h2{color:#1b365d;}.cards{display:flex;gap:14px;flex-wrap:wrap;margin:16px 0 22px;}.card{background:#fff;border:1px solid #cbd5e1;border-left:5px solid #1b365d;border-radius:8px;padding:12px 18px;min-width:155px;}.card .v{font-size:22px;font-weight:700;color:#0f172a;}table{width:100%;border-collapse:collapse;background:#fff;margin-bottom:24px;font-size:12.5px;}th{background:#1b365d;color:#fff;padding:8px 10px;text-align:left;}td{padding:7px 10px;border-bottom:1px solid #e2e8f0;}tr:nth-child(even){background:#f8fafc;}tfoot td{background:#e2e8f0;font-weight:700;}</style></head><body>");
        sb.AppendLine($"<h1>Production BOM &amp; Costing Sheet: {WebUtility.HtmlEncode(report.DocumentName)}</h1>");
        sb.AppendLine($"<div>Generated: {report.GeneratedAt:yyyy-MM-dd HH:mm} | Batch Multiplier: <strong>×{report.BatchMultiplier}</strong></div>");
        sb.AppendLine("<div class='cards'>");
        sb.AppendLine($"<div class='card'><div>Total Mass</div><div class='v'>{report.TotalMassKg:0.##} kg</div></div>");
        sb.AppendLine($"<div class='card'><div>Paint Area</div><div class='v'>{report.TotalPaintAreaSqM:0.##} m²</div></div>");
        sb.AppendLine($"<div class='card'><div>Laser Cut</div><div class='v'>{report.TotalLaserCutMeters:0.#} m</div></div>");
        sb.AppendLine($"<div class='card'><div>Total Bends</div><div class='v'>{report.TotalBends}</div></div>");
        sb.AppendLine($"<div class='card'><div>Est. Fab Cost</div><div class='v'>{WebUtility.HtmlEncode(report.Currency)}{report.GrandTotalCost:N2}</div></div>");
        sb.AppendLine("</div>");

        sb.AppendLine("<h2>Material Purchasing Rollup</h2><table><thead><tr><th>Material</th><th>Thickness / Profile</th><th>Unique Parts</th><th>Pieces</th><th>Net Mass (kg)</th><th>Blank Area (m²)</th><th>Est. Material Cost</th></tr></thead><tbody>");
        foreach (MaterialRollupRow r in report.MaterialRollup)
        {
            sb.AppendLine($"<tr><td>{WebUtility.HtmlEncode(r.Material)}</td><td>{WebUtility.HtmlEncode(r.ThicknessLabel)}</td><td>{r.UniqueParts}</td><td>{r.TotalPieceCount}</td><td>{r.TotalNetMassKg:0.##}</td><td>{r.TotalGrossBlankSqM:0.###}</td><td>{WebUtility.HtmlEncode(report.Currency)}{r.EstimatedMaterialCost:N2}</td></tr>");
        }
        sb.AppendLine("</tbody></table>");

        sb.AppendLine("<h2>Detailed Production BOM</h2><table><thead><tr><th>#</th><th>Part Number</th><th>Part Name</th><th>Category</th><th>Material</th><th>Thk</th><th>Blank (mm)</th><th>Qty</th><th>Mass (kg)</th><th>Bends</th><th>Route</th><th>Est. Cost</th></tr></thead><tbody>");
        foreach (BomLineItem l in report.Lines)
        {
            ScannedComponent c = l.Component;
            string blank = c.Category == ComponentCategory.SheetMetal && c.BlankLengthMm > 0 ? $"{c.BlankLengthMm:0.#}×{c.BlankWidthMm:0.#}" : "";
            sb.AppendLine($"<tr><td>{l.ItemNo}</td><td>{WebUtility.HtmlEncode(c.PartNumber)}</td><td>{WebUtility.HtmlEncode(c.PartName)}</td><td>{c.Category}</td><td>{WebUtility.HtmlEncode(c.Material)}</td><td>{(c.ThicknessMm > 0 ? $"{c.ThicknessMm:0.##}mm" : "")}</td><td>{blank}</td><td>{l.TotalQty}</td><td>{l.TotalMassKg:0.##}</td><td>{l.TotalBends}</td><td>{WebUtility.HtmlEncode(c.ProcessRoute)}</td><td>{WebUtility.HtmlEncode(report.Currency)}{l.ExtendedTotalCost:N2}</td></tr>");
        }
        sb.AppendLine($"</tbody><tfoot><tr><td colspan='7'>TOTAL</td><td>{report.TotalPartInstances}</td><td>{report.TotalMassKg:0.##}</td><td>{report.TotalBends}</td><td></td><td>{WebUtility.HtmlEncode(report.Currency)}{report.GrandTotalCost:N2}</td></tr></tfoot></table></body></html>");
        System.IO.File.WriteAllText(htmlPath, sb.ToString(), Encoding.UTF8);
    }

    private static string Csv(string? val)
    {
        string s = val ?? "";
        return s.Contains(',') || s.Contains('"') || s.Contains('\n') ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
    }
}
