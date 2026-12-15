using System.Net;
using System.Text;
using InventorProductionSuite.Core;

namespace InventorProductionSuite.Modules.WeldmentKitting;

public sealed class TubeCutLine
{
    public string Profile { get; init; } = "";
    public string Material { get; init; } = "";
    public string PartName { get; init; } = "";
    public string PartNumber { get; init; } = "";
    public double CutLengthMm { get; init; }
    public double MiterStartDeg { get; init; }
    public double MiterEndDeg { get; init; }
    public int TotalQty { get; init; }
    public double TotalMassKg { get; init; }
    public ScannedComponent? SourceComponent { get; init; }
}

public sealed class StockBarPlan
{
    public int BarNumber { get; init; }
    public string Profile { get; init; } = "";
    public string Material { get; init; } = "";
    public double StockLengthMm { get; init; }
    public List<(string PartName, double LengthMm)> Cuts { get; } = new();
    public double UsedLengthMm { get; set; }
    public double RemainingDropMm => Math.Round(Math.Max(0, StockLengthMm - UsedLengthMm), 1);
    public double UtilizationPercent => StockLengthMm > 0 ? Math.Round(100.0 * UsedLengthMm / StockLengthMm, 1) : 0;
}

public sealed class HardwareKitLine
{
    public string PartNumber { get; init; } = "";
    public string PartName { get; init; } = "";
    public string Description { get; init; } = "";
    public string Category { get; init; } = "";
    public string Vendor { get; init; } = "";
    public int UnitQty { get; init; }
    public int TotalQty { get; init; }
    public double TotalMassKg { get; init; }
}

public sealed class WeldmentKittingReport
{
    public string DocumentName { get; init; } = "";
    public int BatchMultiplier { get; init; } = 1;
    public double StandardBarLengthMm { get; init; } = 6000.0;
    public double SawKerfMm { get; init; } = 3.0;
    public List<TubeCutLine> TubeCuts { get; } = new();
    public List<StockBarPlan> BarPlans { get; } = new();
    public List<HardwareKitLine> HardwareKit { get; } = new();

    public int TotalStockBarsRequired => BarPlans.Count;
    public int TotalTubePieces => TubeCuts.Sum(t => t.TotalQty);
    public int TotalHardwarePieces => HardwareKit.Sum(h => h.TotalQty);
}

/// <summary>
/// Structural Weldment / Frame Cut-List, 1D First-Fit-Decreasing Stock Bar Saw Nesting, and Fastener/Hardware Shop Kitting Engine.
/// </summary>
public static class WeldmentKittingEngine
{
    public static WeldmentKittingReport BuildReport(
        string documentName,
        IEnumerable<ScannedComponent> components,
        double standardBarLengthMm,
        double sawKerfMm,
        double barEndTrimMm,
        int batchMultiplier = 1)
    {
        int mult = Math.Max(1, batchMultiplier);
        double barLen = Math.Max(500, standardBarLengthMm);
        double usableLen = Math.Max(100, barLen - 2 * Math.Max(0, barEndTrimMm));
        double kerf = Math.Max(0, sawKerfMm);

        var report = new WeldmentKittingReport
        {
            DocumentName = documentName,
            BatchMultiplier = mult,
            StandardBarLengthMm = barLen,
            SawKerfMm = kerf
        };

        List<ScannedComponent> all = components.ToList();

        // 1. Structural Tubes & Frame Members
        foreach (ScannedComponent c in all.Where(x => x.Category == ComponentCategory.TubeOrFrame))
        {
            int qty = Math.Max(1, c.Quantity) * mult;
            report.TubeCuts.Add(new TubeCutLine
            {
                Profile = string.IsNullOrWhiteSpace(c.FrameProfile) ? c.PartName : c.FrameProfile,
                Material = string.IsNullOrWhiteSpace(c.Material) ? "Mild Steel" : c.Material,
                PartName = c.PartName,
                PartNumber = c.PartNumber,
                CutLengthMm = Math.Round(c.FrameCutLengthMm, 1),
                MiterStartDeg = c.MiterAngleStartDeg,
                MiterEndDeg = c.MiterAngleEndDeg,
                TotalQty = qty,
                TotalMassKg = Math.Round(c.MassKg * qty, 2),
                SourceComponent = c
            });
        }

        // 2. 1D First-Fit Decreasing (FFD) Stock Bar Nesting grouped by Profile + Material
        var groups = report.TubeCuts
            .GroupBy(t => (t.Profile, t.Material))
            .OrderBy(g => g.Key.Profile, StringComparer.OrdinalIgnoreCase);

        foreach (var g in groups)
        {
            var expandedCuts = new List<(string PartName, double Len)>();
            foreach (TubeCutLine line in g)
            {
                if (line.CutLengthMm <= 0) continue;
                for (int q = 0; q < line.TotalQty; q++)
                {
                    expandedCuts.Add((line.PartName, line.CutLengthMm));
                }
            }

            // Longest cuts first (FFD)
            expandedCuts.Sort((a, b) => b.Len.CompareTo(a.Len));

            var localBars = new List<StockBarPlan>();
            foreach (var (partName, cutLen) in expandedCuts)
            {
                StockBarPlan? fit = null;
                foreach (StockBarPlan bar in localBars)
                {
                    double needed = bar.Cuts.Count == 0 ? cutLen : (cutLen + kerf);
                    if (bar.UsedLengthMm + needed <= usableLen + 0.01)
                    {
                        fit = bar;
                        break;
                    }
                }

                if (fit is null)
                {
                    fit = new StockBarPlan
                    {
                        BarNumber = localBars.Count + 1,
                        Profile = g.Key.Profile,
                        Material = g.Key.Material,
                        StockLengthMm = barLen,
                        UsedLengthMm = 2 * Math.Max(0, barEndTrimMm)
                    };
                    localBars.Add(fit);
                }

                double addLen = fit.Cuts.Count == 0 ? cutLen : (cutLen + kerf);
                fit.Cuts.Add((partName, cutLen));
                fit.UsedLengthMm = Math.Round(fit.UsedLengthMm + addLen, 1);
            }

            report.BarPlans.AddRange(localBars);
        }

        // 3. Hardware, Fasteners & Bought-Out Kitting Pick-List
        foreach (ScannedComponent c in all
            .Where(x => x.Category is ComponentCategory.HardwareFastener or ComponentCategory.PurchasedComponent)
            .OrderBy(x => x.Category)
            .ThenBy(x => x.PartName, StringComparer.OrdinalIgnoreCase))
        {
            int qty = Math.Max(1, c.Quantity) * mult;
            report.HardwareKit.Add(new HardwareKitLine
            {
                PartNumber = c.PartNumber,
                PartName = c.PartName,
                Description = c.Description,
                Category = c.Category == ComponentCategory.HardwareFastener ? "Fastener / PEM" : "Purchased",
                Vendor = c.Vendor,
                UnitQty = c.Quantity,
                TotalQty = qty,
                TotalMassKg = Math.Round(c.MassKg * qty, 3)
            });
        }

        return report;
    }

    public static void ExportToExcel(WeldmentKittingReport report, string xlsxPath)
    {
        var wb = new SimpleXlsxWorkbook();

        SimpleXlsxSheet s1 = wb.AddSheet("Tube & Frame Cut-List");
        s1.SetHeaders("Profile", "Material", "Part Number", "Part Name", "Cut Length (mm)", "Start Angle (°)", "End Angle (°)", "Total Qty", "Total Mass (kg)");
        foreach (TubeCutLine t in report.TubeCuts)
        {
            s1.AddRow(t.Profile, t.Material, t.PartNumber, t.PartName, t.CutLengthMm, t.MiterStartDeg, t.MiterEndDeg, t.TotalQty, t.TotalMassKg);
        }
        if (report.TubeCuts.Count > 0)
        {
            s1.AddTotalRow("TOTAL", "", "", $"{report.TubeCuts.Count} items", "", "", "", report.TotalTubePieces, Math.Round(report.TubeCuts.Sum(x => x.TotalMassKg), 2));
        }

        SimpleXlsxSheet s2 = wb.AddSheet("1D Bar Saw Nesting");
        s2.SetHeaders("Profile", "Material", "Bar #", "Stock Bar (mm)", "Used (mm)", "Offcut Drop (mm)", "Utilization (%)", "Cut Sequence on Bar");
        foreach (StockBarPlan b in report.BarPlans)
        {
            string seq = string.Join(" + ", b.Cuts.Select(c => $"{c.LengthMm:0.#} ({c.PartName})"));
            s2.AddRow(b.Profile, b.Material, b.BarNumber, b.StockLengthMm, b.UsedLengthMm, b.RemainingDropMm, b.UtilizationPercent, seq);
        }

        SimpleXlsxSheet s3 = wb.AddSheet("Hardware Pick-List");
        s3.SetHeaders("Picked [ ]", "Category", "Part Number", "Part Name", "Description", "Vendor", "Unit Qty", "Total Pick Qty", "Total Mass (kg)");
        foreach (HardwareKitLine h in report.HardwareKit)
        {
            s3.AddRow("[   ]", h.Category, h.PartNumber, h.PartName, h.Description, h.Vendor, h.UnitQty, h.TotalQty, h.TotalMassKg);
        }
        if (report.HardwareKit.Count > 0)
        {
            s3.AddTotalRow("", "TOTAL", "", $"{report.HardwareKit.Count} SKUs", "", "", "", report.TotalHardwarePieces, Math.Round(report.HardwareKit.Sum(x => x.TotalMassKg), 2));
        }

        wb.Save(xlsxPath);
    }

    public static void ExportShopHtml(WeldmentKittingReport report, string htmlPath)
    {
        string? dir = System.IO.Path.GetDirectoryName(htmlPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html><head><meta charset='utf-8'><title>Weldment &amp; Hardware Kit - " + WebUtility.HtmlEncode(report.DocumentName) + "</title>");
        sb.AppendLine("<style>body{font-family:'Barlow',sans-serif;margin:24px;color:#0f172a;background:#f8fafc;}h1,h2{color:#1b365d;}table{width:100%;border-collapse:collapse;background:#fff;margin-bottom:24px;font-size:13px;}th{background:#1b365d;color:#fff;padding:8px 10px;text-align:left;}td{padding:7px 10px;border-bottom:1px solid #e2e8f0;}.box{display:inline-block;width:14px;height:14px;border:1.5px solid #334155;}</style></head><body>");
        sb.AppendLine($"<h1>Shop Floor Saw Cut-List &amp; Hardware Kitting Sheet: {WebUtility.HtmlEncode(report.DocumentName)}</h1>");
        sb.AppendLine($"<p>Batch Multiplier: <strong>×{report.BatchMultiplier}</strong> | Stock Bar Length: <strong>{report.StandardBarLengthMm:0} mm</strong> | Stock Bars Required: <strong>{report.TotalStockBarsRequired}</strong> | Hardware Pick Pieces: <strong>{report.TotalHardwarePieces}</strong></p>");

        sb.AppendLine("<h2>1D Stock Bar Saw Nesting Plan</h2><table><thead><tr><th>Profile</th><th>Material</th><th>Bar #</th><th>Used / Stock (mm)</th><th>Drop (mm)</th><th>Util %</th><th>Cuts on Bar</th></tr></thead><tbody>");
        foreach (StockBarPlan b in report.BarPlans)
        {
            string cuts = string.Join(" + ", b.Cuts.Select(c => $"<strong>{c.LengthMm:0.#}</strong> ({WebUtility.HtmlEncode(c.PartName)})"));
            sb.AppendLine($"<tr><td>{WebUtility.HtmlEncode(b.Profile)}</td><td>{WebUtility.HtmlEncode(b.Material)}</td><td>#{b.BarNumber}</td><td>{b.UsedLengthMm:0.#} / {b.StockLengthMm:0}</td><td>{b.RemainingDropMm:0.#}</td><td>{b.UtilizationPercent:0.0}%</td><td>{cuts}</td></tr>");
        }
        sb.AppendLine("</tbody></table>");

        sb.AppendLine("<h2>Fastener, PEM &amp; Hardware Kitting Pick-List</h2><table><thead><tr><th>Pick</th><th>Category</th><th>Part Number</th><th>Part Name</th><th>Description</th><th>Vendor</th><th>Unit Qty</th><th>Total Pick Qty</th></tr></thead><tbody>");
        foreach (HardwareKitLine h in report.HardwareKit)
        {
            sb.AppendLine($"<tr><td><span class='box'></span></td><td>{WebUtility.HtmlEncode(h.Category)}</td><td>{WebUtility.HtmlEncode(h.PartNumber)}</td><td>{WebUtility.HtmlEncode(h.PartName)}</td><td>{WebUtility.HtmlEncode(h.Description)}</td><td>{WebUtility.HtmlEncode(h.Vendor)}</td><td>{h.UnitQty}</td><td><strong>{h.TotalQty}</strong></td></tr>");
        }
        sb.AppendLine("</tbody></table></body></html>");
        System.IO.File.WriteAllText(htmlPath, sb.ToString(), Encoding.UTF8);
    }
}
