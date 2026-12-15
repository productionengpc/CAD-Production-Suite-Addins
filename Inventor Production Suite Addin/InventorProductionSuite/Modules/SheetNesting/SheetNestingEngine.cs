using System.Globalization;
using System.Net;
using System.Text;
using InventorProductionSuite.Core;

namespace InventorProductionSuite.Modules.SheetNesting;

public sealed class NestingPartRequest
{
    public string PartName { get; init; } = "";
    public string PartNumber { get; init; } = "";
    public string Material { get; init; } = "";
    public double ThicknessMm { get; init; }
    public double WidthMm { get; init; }
    public double HeightMm { get; init; }
    public int Quantity { get; init; }
}

public sealed class PlacedBlank
{
    public string PartName { get; init; } = "";
    public string PartNumber { get; init; } = "";
    public double X { get; init; }
    public double Y { get; init; }
    public double WidthMm { get; init; }
    public double HeightMm { get; init; }
    public bool Rotated90 { get; init; }
    public int ColorIndex { get; init; }
}

public sealed class NestedSheetLayout
{
    public int SheetNumber { get; init; }
    public string Material { get; init; } = "";
    public double ThicknessMm { get; init; }
    public double SheetWidthMm { get; init; }
    public double SheetHeightMm { get; init; }
    public double EdgeMarginMm { get; init; }
    public List<PlacedBlank> Placements { get; } = new();

    public double UsedAreaMm2 => Placements.Sum(p => p.WidthMm * p.HeightMm);
    public double TotalSheetAreaMm2 => SheetWidthMm * SheetHeightMm;
    public double UtilizationPercent => TotalSheetAreaMm2 > 0 ? Math.Round(100.0 * UsedAreaMm2 / TotalSheetAreaMm2, 1) : 0;
    public double ScrapPercent => Math.Round(Math.Max(0, 100.0 - UtilizationPercent), 1);
}

public sealed class MaterialNestingGroup
{
    public string Material { get; init; } = "";
    public double ThicknessMm { get; init; }
    public List<NestedSheetLayout> Sheets { get; } = new();
    public List<string> OversizedParts { get; } = new();

    public int TotalSheets => Sheets.Count;
    public int TotalPlacedParts => Sheets.Sum(s => s.Placements.Count);
    public double AverageUtilizationPercent =>
        Sheets.Count > 0
            ? Math.Round(100.0 * Sheets.Sum(s => s.UsedAreaMm2) / Sheets.Sum(s => s.TotalSheetAreaMm2), 1)
            : 0;
    public double EstimatedRawSheetWeightKg =>
        Math.Round(Sheets.Sum(s => (s.SheetWidthMm / 1000.0) * (s.SheetHeightMm / 1000.0) * (ThicknessMm / 1000.0) * EstimateDensityKgPerM3(Material)), 2);

    private static double EstimateDensityKgPerM3(string mat)
    {
        string m = (mat ?? "").ToLowerInvariant();
        if (m.Contains("alum") || m.Contains("5052") || m.Contains("6061")) return 2700.0;
        if (m.Contains("stainless") || m.Contains("304") || m.Contains("316")) return 8000.0;
        if (m.Contains("copper")) return 8960.0;
        if (m.Contains("brass")) return 8500.0;
        return 7850.0; // Mild / galvanized steel
    }
}

public sealed class NestingReport
{
    public string DocumentName { get; init; } = "";
    public double SheetWidthMm { get; init; }
    public double SheetHeightMm { get; init; }
    public double EdgeMarginMm { get; init; }
    public double KerfMm { get; init; }
    public int BatchMultiplier { get; init; }
    public List<MaterialNestingGroup> Groups { get; } = new();

    public int TotalSheetsRequired => Groups.Sum(g => g.TotalSheets);
    public int TotalPartsPlaced => Groups.Sum(g => g.TotalPlacedParts);
    public double OverallUtilizationPercent
    {
        get
        {
            double totalArea = Groups.SelectMany(g => g.Sheets).Sum(s => s.TotalSheetAreaMm2);
            double usedArea = Groups.SelectMany(g => g.Sheets).Sum(s => s.UsedAreaMm2);
            return totalArea > 0 ? Math.Round(100.0 * usedArea / totalArea, 1) : 0;
        }
    }
    public double TotalRawMaterialKg => Math.Round(Groups.Sum(g => g.EstimatedRawSheetWeightKg), 2);
}

/// <summary>
/// Fast, zero-dependency 2D MaxRects (Best-Short-Side-Fit) sheet-metal blank nesting engine for rapid purchasing &amp; scrap estimation.
/// </summary>
public static class SheetNestingEngine
{
    private readonly record struct Rect(double X, double Y, double W, double H);

    public static List<NestingPartRequest> FromComponents(IEnumerable<ScannedComponent> components, int batchMultiplier)
    {
        int mult = Math.Max(1, batchMultiplier);
        return components
            .Where(c => c.Category == ComponentCategory.SheetMetal && c.BlankLengthMm > 0.5 && c.BlankWidthMm > 0.5)
            .Select(c => new NestingPartRequest
            {
                PartName = c.PartName,
                PartNumber = c.PartNumber,
                Material = string.IsNullOrWhiteSpace(c.Material) ? "Mild Steel" : c.Material.Trim(),
                ThicknessMm = Math.Round(c.ThicknessMm, 2),
                WidthMm = Math.Max(c.BlankLengthMm, c.BlankWidthMm),
                HeightMm = Math.Min(c.BlankLengthMm, c.BlankWidthMm),
                Quantity = Math.Max(1, c.Quantity) * mult
            })
            .ToList();
    }

    public static NestingReport RunNesting(
        string documentName,
        IEnumerable<NestingPartRequest> requests,
        double sheetWidthMm,
        double sheetHeightMm,
        double edgeMarginMm,
        double kerfMm,
        bool allowRotation,
        int batchMultiplier = 1)
    {
        double usableW = Math.Max(10, sheetWidthMm - 2 * edgeMarginMm);
        double usableH = Math.Max(10, sheetHeightMm - 2 * edgeMarginMm);
        double gap = Math.Max(0, kerfMm);

        var report = new NestingReport
        {
            DocumentName = documentName,
            SheetWidthMm = sheetWidthMm,
            SheetHeightMm = sheetHeightMm,
            EdgeMarginMm = edgeMarginMm,
            KerfMm = gap,
            BatchMultiplier = Math.Max(1, batchMultiplier)
        };

        var grouped = requests
            .GroupBy(r => (Mat: r.Material, Thk: Math.Round(r.ThicknessMm, 2)))
            .OrderBy(g => g.Key.Mat, StringComparer.OrdinalIgnoreCase)
            .ThenBy(g => g.Key.Thk);

        foreach (var g in grouped)
        {
            var matGroup = new MaterialNestingGroup
            {
                Material = g.Key.Mat,
                ThicknessMm = g.Key.Thk
            };

            // Assign consistent color per unique part name
            var colorMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var instances = new List<(NestingPartRequest Req, int ColorIdx)>();
            foreach (NestingPartRequest req in g)
            {
                if (!colorMap.TryGetValue(req.PartName, out int colorIdx))
                {
                    colorIdx = colorMap.Count;
                    colorMap[req.PartName] = colorIdx;
                }

                bool fitsNormal = req.WidthMm <= usableW + 0.01 && req.HeightMm <= usableH + 0.01;
                bool fitsRotated = allowRotation && req.HeightMm <= usableW + 0.01 && req.WidthMm <= usableH + 0.01;
                if (!fitsNormal && !fitsRotated)
                {
                    matGroup.OversizedParts.Add($"{req.PartName} ({req.WidthMm:0.#}×{req.HeightMm:0.#} mm, Qty {req.Quantity})");
                    continue;
                }

                for (int q = 0; q < req.Quantity; q++)
                {
                    instances.Add((req, colorIdx));
                }
            }

            // Sort largest area / longest side first for optimal bin packing
            instances.Sort((a, b) =>
            {
                int areaCmp = (b.Req.WidthMm * b.Req.HeightMm).CompareTo(a.Req.WidthMm * a.Req.HeightMm);
                if (areaCmp != 0) return areaCmp;
                return Math.Max(b.Req.WidthMm, b.Req.HeightMm).CompareTo(Math.Max(a.Req.WidthMm, a.Req.HeightMm));
            });

            var bins = new List<(NestedSheetLayout Sheet, List<Rect> FreeRects)>();

            foreach (var (req, colorIdx) in instances)
            {
                bool placed = false;

                // Try existing sheets first
                foreach (var bin in bins)
                {
                    if (TryPlaceInBin(bin.FreeRects, req.WidthMm, req.HeightMm, gap, allowRotation, out Rect chosen, out bool rotated))
                    {
                        bin.Sheet.Placements.Add(new PlacedBlank
                        {
                            PartName = req.PartName,
                            PartNumber = req.PartNumber,
                            X = edgeMarginMm + chosen.X,
                            Y = edgeMarginMm + chosen.Y,
                            WidthMm = rotated ? req.HeightMm : req.WidthMm,
                            HeightMm = rotated ? req.WidthMm : req.HeightMm,
                            Rotated90 = rotated,
                            ColorIndex = colorIdx
                        });
                        placed = true;
                        break;
                    }
                }

                if (!placed)
                {
                    var newSheet = new NestedSheetLayout
                    {
                        SheetNumber = bins.Count + 1,
                        Material = g.Key.Mat,
                        ThicknessMm = g.Key.Thk,
                        SheetWidthMm = sheetWidthMm,
                        SheetHeightMm = sheetHeightMm,
                        EdgeMarginMm = edgeMarginMm
                    };
                    var freeRects = new List<Rect> { new(0, 0, usableW, usableH) };
                    bins.Add((newSheet, freeRects));

                    if (TryPlaceInBin(freeRects, req.WidthMm, req.HeightMm, gap, allowRotation, out Rect chosen, out bool rotated))
                    {
                        newSheet.Placements.Add(new PlacedBlank
                        {
                            PartName = req.PartName,
                            PartNumber = req.PartNumber,
                            X = edgeMarginMm + chosen.X,
                            Y = edgeMarginMm + chosen.Y,
                            WidthMm = rotated ? req.HeightMm : req.WidthMm,
                            HeightMm = rotated ? req.WidthMm : req.HeightMm,
                            Rotated90 = rotated,
                            ColorIndex = colorIdx
                        });
                    }
                }
            }

            foreach (var bin in bins)
            {
                matGroup.Sheets.Add(bin.Sheet);
            }

            report.Groups.Add(matGroup);
        }

        return report;
    }

    private static bool TryPlaceInBin(
        List<Rect> freeRects,
        double partW,
        double partH,
        double kerf,
        bool allowRotation,
        out Rect placement,
        out bool rotated)
    {
        placement = default;
        rotated = false;

        double bestShortSide = double.MaxValue;
        double bestLongSide = double.MaxValue;
        bool found = false;

        foreach (Rect free in freeRects)
        {
            // Normal orientation
            if (partW <= free.W + 1e-4 && partH <= free.H + 1e-4)
            {
                double remX = Math.Abs(free.W - partW);
                double remY = Math.Abs(free.H - partH);
                double shortSide = Math.Min(remX, remY);
                double longSide = Math.Max(remX, remY);
                if (shortSide < bestShortSide || (Math.Abs(shortSide - bestShortSide) < 1e-4 && longSide < bestLongSide))
                {
                    bestShortSide = shortSide;
                    bestLongSide = longSide;
                    placement = new Rect(free.X, free.Y, partW, partH);
                    rotated = false;
                    found = true;
                }
            }

            // Rotated 90 deg
            if (allowRotation && Math.Abs(partW - partH) > 1e-3 && partH <= free.W + 1e-4 && partW <= free.H + 1e-4)
            {
                double remX = Math.Abs(free.W - partH);
                double remY = Math.Abs(free.H - partW);
                double shortSide = Math.Min(remX, remY);
                double longSide = Math.Max(remX, remY);
                if (shortSide < bestShortSide || (Math.Abs(shortSide - bestShortSide) < 1e-4 && longSide < bestLongSide))
                {
                    bestShortSide = shortSide;
                    bestLongSide = longSide;
                    placement = new Rect(free.X, free.Y, partH, partW);
                    rotated = true;
                    found = true;
                }
            }
        }

        if (!found) return false;

        // Reserve part + kerf spacing in the MaxRects split
        var used = new Rect(placement.X, placement.Y, placement.WidthPlus(kerf), placement.HeightPlus(kerf));

        int count = freeRects.Count;
        for (int i = 0; i < count; i++)
        {
            if (SplitFreeNode(freeRects[i], used, out List<Rect> pieces))
            {
                freeRects.RemoveAt(i);
                freeRects.AddRange(pieces);
                i--;
                count--;
            }
        }

        PruneFreeList(freeRects);
        return true;
    }

    private static double WidthPlus(this Rect r, double extra) => r.W + extra;
    private static double HeightPlus(this Rect r, double extra) => r.H + extra;

    private static bool SplitFreeNode(Rect free, Rect used, out List<Rect> newRects)
    {
        newRects = new List<Rect>(4);
        if (used.X >= free.X + free.W || used.X + used.W <= free.X ||
            used.Y >= free.Y + free.H || used.Y + used.H <= free.Y)
        {
            return false;
        }

        if (used.X < free.X + free.W && used.X + used.W > free.X)
        {
            if (used.Y > free.Y && used.Y < free.Y + free.H)
                newRects.Add(new Rect(free.X, free.Y, free.W, used.Y - free.Y));
            if (used.Y + used.H < free.Y + free.H)
                newRects.Add(new Rect(free.X, used.Y + used.H, free.W, free.Y + free.H - (used.Y + used.H)));
        }

        if (used.Y < free.Y + free.H && used.Y + used.H > free.Y)
        {
            if (used.X > free.X && used.X < free.X + free.W)
                newRects.Add(new Rect(free.X, free.Y, used.X - free.X, free.H));
            if (used.X + used.W < free.X + free.W)
                newRects.Add(new Rect(used.X + used.W, free.Y, free.X + free.W - (used.X + used.W), free.H));
        }

        return true;
    }

    private static void PruneFreeList(List<Rect> freeRects)
    {
        for (int i = 0; i < freeRects.Count; i++)
        {
            for (int j = i + 1; j < freeRects.Count; j++)
            {
                if (IsContainedIn(freeRects[i], freeRects[j]))
                {
                    freeRects.RemoveAt(i);
                    i--;
                    break;
                }
                if (IsContainedIn(freeRects[j], freeRects[i]))
                {
                    freeRects.RemoveAt(j);
                    j--;
                }
            }
        }
    }

    private static bool IsContainedIn(Rect a, Rect b) =>
        a.X >= b.X - 1e-4 && a.Y >= b.Y - 1e-4 &&
        a.X + a.W <= b.X + b.W + 1e-4 && a.Y + a.H <= b.Y + b.H + 1e-4;

    public static void ExportToExcel(NestingReport report, string xlsxPath)
    {
        var wb = new SimpleXlsxWorkbook();
        SimpleXlsxSheet s1 = wb.AddSheet("Sheet Purchasing Plan");
        s1.SetHeaders("Material", "Thickness (mm)", "Stock Sheet (mm)", "Sheets Needed", "Parts Nested", "Utilization (%)", "Scrap (%)", "Est. Raw Sheet Weight (kg)", "Oversized / Unplaced");
        foreach (MaterialNestingGroup g in report.Groups)
        {
            s1.AddRow(g.Material, g.ThicknessMm, $"{report.SheetWidthMm:0} x {report.SheetHeightMm:0}",
                g.TotalSheets, g.TotalPlacedParts, g.AverageUtilizationPercent,
                Math.Round(100.0 - g.AverageUtilizationPercent, 1),
                g.EstimatedRawSheetWeightKg,
                g.OversizedParts.Count > 0 ? string.Join("; ", g.OversizedParts) : "None");
        }
        s1.AddTotalRow("TOTAL", "", $"{report.SheetWidthMm:0} x {report.SheetHeightMm:0}",
            report.TotalSheetsRequired, report.TotalPartsPlaced, report.OverallUtilizationPercent,
            Math.Round(100.0 - report.OverallUtilizationPercent, 1), report.TotalRawMaterialKg, "");

        SimpleXlsxSheet s2 = wb.AddSheet("Per-Sheet Breakdown");
        s2.SetHeaders("Material", "Thickness (mm)", "Sheet #", "Parts Count", "Utilization (%)", "Scrap (%)", "Parts on Sheet");
        foreach (MaterialNestingGroup g in report.Groups)
        {
            foreach (NestedSheetLayout sh in g.Sheets)
            {
                string partsSummary = string.Join(", ",
                    sh.Placements.GroupBy(p => p.PartName).Select(x => $"{x.Key} (×{x.Count()})"));
                s2.AddRow(g.Material, g.ThicknessMm, sh.SheetNumber, sh.Placements.Count, sh.UtilizationPercent, sh.ScrapPercent, partsSummary);
            }
        }

        wb.Save(xlsxPath);
    }

    public static void ExportVisualHtml(NestingReport report, string htmlPath)
    {
        string? dir = System.IO.Path.GetDirectoryName(htmlPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        string[] palette = { "#3b82f6", "#10b981", "#f59e0b", "#8b5cf6", "#ec4899", "#06b6d4", "#84cc16", "#f97316", "#6366f1", "#14b8a6" };
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html><head><meta charset='utf-8'><title>2D Sheet Nesting Report - " + WebUtility.HtmlEncode(report.DocumentName) + "</title>");
        sb.AppendLine("<style>body{font-family:'Barlow',sans-serif;background:#f8fafc;color:#0f172a;margin:24px;}h1,h2{color:#1b365d;}.sheet-card{background:#fff;border:1px solid #cbd5e1;border-radius:8px;padding:16px;margin-bottom:20px;box-shadow:0 1px 3px rgba(0,0,0,.05);}svg{max-width:100%;height:auto;border:1px solid #334155;background:#e2e8f0;}</style></head><body>");
        sb.AppendLine($"<h1>2D Sheet Nesting &amp; Purchasing Estimate: {WebUtility.HtmlEncode(report.DocumentName)}</h1>");
        sb.AppendLine($"<p>Stock Sheet: <strong>{report.SheetWidthMm:0} × {report.SheetHeightMm:0} mm</strong> | Margin: {report.EdgeMarginMm:0.#} mm | Kerf: {report.KerfMm:0.#} mm | Batch: ×{report.BatchMultiplier} | Total Sheets: <strong>{report.TotalSheetsRequired}</strong> | Overall Utilization: <strong>{report.OverallUtilizationPercent:0.0}%</strong> | Raw Weight: <strong>{report.TotalRawMaterialKg:0.##} kg</strong></p>");

        foreach (MaterialNestingGroup g in report.Groups)
        {
            sb.AppendLine($"<h2>{WebUtility.HtmlEncode(g.Material)} — {g.ThicknessMm:0.##} mm ({g.TotalSheets} sheet(s), Avg Util {g.AverageUtilizationPercent:0.0}%, Est. {g.EstimatedRawSheetWeightKg:0.##} kg)</h2>");
            foreach (NestedSheetLayout sh in g.Sheets)
            {
                sb.AppendLine($"<div class='sheet-card'><strong>Sheet #{sh.SheetNumber}</strong> — {sh.Placements.Count} parts | Utilization: <strong>{sh.UtilizationPercent:0.0}%</strong> | Scrap: {sh.ScrapPercent:0.0}%<br><br>");
                sb.AppendLine($"<svg viewBox='0 0 {sh.SheetWidthMm.ToString("0.#", CultureInfo.InvariantCulture)} {sh.SheetHeightMm.ToString("0.#", CultureInfo.InvariantCulture)}' width='860'>");
                sb.AppendLine($"<rect x='{sh.EdgeMarginMm.ToString("0.#", CultureInfo.InvariantCulture)}' y='{sh.EdgeMarginMm.ToString("0.#", CultureInfo.InvariantCulture)}' width='{(sh.SheetWidthMm - 2 * sh.EdgeMarginMm).ToString("0.#", CultureInfo.InvariantCulture)}' height='{(sh.SheetHeightMm - 2 * sh.EdgeMarginMm).ToString("0.#", CultureInfo.InvariantCulture)}' fill='#f8fafc' stroke='#94a3b8' stroke-dasharray='12,8' stroke-width='3'/>");
                foreach (PlacedBlank p in sh.Placements)
                {
                    string col = palette[p.ColorIndex % palette.Length];
                    double cx = p.X + p.WidthMm / 2.0;
                    double cy = p.Y + p.HeightMm / 2.0;
                    double fontSz = Math.Clamp(Math.Min(p.WidthMm, p.HeightMm) * 0.16, 18, 42);
                    sb.AppendLine($"<rect x='{p.X.ToString("0.#", CultureInfo.InvariantCulture)}' y='{p.Y.ToString("0.#", CultureInfo.InvariantCulture)}' width='{p.WidthMm.ToString("0.#", CultureInfo.InvariantCulture)}' height='{p.HeightMm.ToString("0.#", CultureInfo.InvariantCulture)}' fill='{col}' fill-opacity='0.82' stroke='#0f172a' stroke-width='2.5'/>");
                    sb.AppendLine($"<text x='{cx.ToString("0.#", CultureInfo.InvariantCulture)}' y='{cy.ToString("0.#", CultureInfo.InvariantCulture)}' fill='#fff' font-size='{fontSz.ToString("0.#", CultureInfo.InvariantCulture)}' font-weight='bold' text-anchor='middle' dominant-baseline='middle'>{WebUtility.HtmlEncode(p.PartName)}</text>");
                }
                sb.AppendLine("</svg></div>");
            }
        }

        sb.AppendLine("</body></html>");
        System.IO.File.WriteAllText(htmlPath, sb.ToString(), Encoding.UTF8);
    }
}
