using System.Net;
using System.Text;
using InventorProductionSuite.Core;

namespace InventorProductionSuite.Modules.ShopTraveler;

public sealed class TravelerOptions
{
    public string WorkOrderNumber { get; set; } = $"WO-{DateTime.Now:yyyyMMdd}";
    public string ProjectOrCustomer { get; set; } = "";
    public string DueDate { get; set; } = DateTime.Now.AddDays(10).ToString("yyyy-MM-dd");
    public string Revision { get; set; } = "REV A";
    public int BatchMultiplier { get; set; } = 1;
    public bool IncludeHardwareCards { get; set; } = false;
}

/// <summary>
/// Generates printable A4 Shop-Floor Job Traveler / Work Order Routing Cards with scannable Code-128 barcodes.
/// </summary>
public static class ShopTravelerGenerator
{
    public static void ExportTravelerHtml(
        string assemblyName,
        IEnumerable<ScannedComponent> components,
        TravelerOptions options,
        string htmlPath)
    {
        string? dir = Path.GetDirectoryName(htmlPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        int batch = Math.Max(1, options.BatchMultiplier);
        var filtered = components
            .Where(c => options.IncludeHardwareCards ||
                        c.Category is ComponentCategory.SheetMetal or ComponentCategory.TubeOrFrame or ComponentCategory.MachinedOrSolid)
            .ToList();

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html><head><meta charset='utf-8'><title>Shop Job Travelers - " + WebUtility.HtmlEncode(assemblyName) + "</title>");
        sb.AppendLine("<style>");
        sb.AppendLine("@page{size:A4 portrait;margin:10mm;}");
        sb.AppendLine("body{font-family:'Barlow',sans-serif;background:#e2e8f0;color:#0f172a;margin:16px;}");
        sb.AppendLine(".card{background:#fff;border:2px solid #1b365d;border-radius:6px;padding:14px 16px;margin-bottom:16px;page-break-inside:avoid;max-width:790px;margin-left:auto;margin-right:auto;}");
        sb.AppendLine(".top{display:flex;justify-content:space-between;align-items:center;border-bottom:2px solid #1b365d;padding-bottom:8px;margin-bottom:10px;}");
        sb.AppendLine(".title{font-size:16px;font-weight:800;color:#1b365d;} .sub{font-size:12px;color:#475569;}");
        sb.AppendLine(".specs{display:grid;grid-template-columns:repeat(4,1fr);gap:8px;margin-bottom:10px;font-size:12px;}");
        sb.AppendLine(".spec{background:#f8fafc;border:1px solid #cbd5e1;border-radius:4px;padding:6px 8px;} .spec b{display:block;font-size:10px;color:#64748b;text-transform:uppercase;}");
        sb.AppendLine("table{width:100%;border-collapse:collapse;font-size:12px;} th{background:#1b365d;color:#fff;padding:5px 8px;text-align:left;} td{border:1px solid #cbd5e1;padding:6px 8px;height:20px;}");
        sb.AppendLine(".notes{margin-top:8px;font-size:11.5px;color:#334155;}");
        sb.AppendLine("@media print{body{background:#fff;margin:0;} .no-print{display:none;} .card{box-shadow:none;margin-bottom:12px;}}");
        sb.AppendLine("</style></head><body>");
        sb.AppendLine($"<div class='no-print' style='max-width:790px;margin:0 auto 14px;padding:10px 14px;background:#1b365d;color:#fff;border-radius:6px;display:flex;justify-content:space-between;align-items:center;'><span><strong>Shop Floor Job Travelers ({filtered.Count} part cards + 1 Assembly Master)</strong> — Press Ctrl+P to Print or Save PDF</span><button onclick='window.print()' style='padding:6px 14px;font-weight:700;cursor:pointer;'>Print / Save PDF</button></div>");

        // Master Top-Level Assembly Job Card
        string masterCode = $"{options.WorkOrderNumber}-ASM";
        sb.AppendLine("<div class='card'>");
        sb.AppendLine("<div class='top'>");
        sb.AppendLine($"<div><div class='title'>MASTER ASSEMBLY TRAVELER: {WebUtility.HtmlEncode(assemblyName)}</div><div class='sub'>Work Order: <strong>{WebUtility.HtmlEncode(options.WorkOrderNumber)}</strong> | Rev: <strong>{WebUtility.HtmlEncode(options.Revision)}</strong> | Customer: {WebUtility.HtmlEncode(options.ProjectOrCustomer)} | Due: <strong>{WebUtility.HtmlEncode(options.DueDate)}</strong></div></div>");
        sb.AppendLine($"<div>{Code128SvgGenerator.RenderSvg(masterCode, 34, 1.3)}</div>");
        sb.AppendLine("</div>");
        sb.AppendLine("<div class='specs'>");
        sb.AppendLine($"<div class='spec'><b>Order Batch Qty</b>{batch} Assembly(s)</div>");
        sb.AppendLine($"<div class='spec'><b>Fabricated Parts</b>{filtered.Count} unique</div>");
        sb.AppendLine($"<div class='spec'><b>Total Mass</b>{Math.Round(components.Sum(c => c.MassKg * c.Quantity * batch), 2):0.##} kg</div>");
        sb.AppendLine($"<div class='spec'><b>Total Paint Area</b>{Math.Round(components.Sum(c => c.SurfaceAreaSqM * c.Quantity * batch), 2):0.##} m²</div>");
        sb.AppendLine("</div>");
        sb.AppendLine("<table><thead><tr><th>Step</th><th>Station / Department</th><th>Operator</th><th>Date</th><th>Qty Done</th><th>QC Sign-Off</th></tr></thead><tbody>");
        foreach (string st in new[] { "10 - Fabrication & Kitting Complete", "20 - Sub-Assembly & Welding", "30 - Grinding & Surface Prep", "40 - Powder Coat / Painting", "50 - Final Assembly & Hardware", "60 - Final QC Inspection & Dispatch" })
        {
            sb.AppendLine($"<tr><td>{st[..2]}</td><td>{st[5..]}</td><td></td><td></td><td></td><td></td></tr>");
        }
        sb.AppendLine("</tbody></table></div>");

        // Individual Part Travelers
        foreach (ScannedComponent c in filtered)
        {
            int totalQty = Math.Max(1, c.Quantity) * batch;
            string barcodePayload = $"{options.WorkOrderNumber}-{c.PartNumber}";
            string sizeSpec = c.Category == ComponentCategory.SheetMetal
                ? $"{c.BlankLengthMm:0.#} × {c.BlankWidthMm:0.#} mm (t={c.ThicknessMm:0.##}mm)"
                : (c.Category == ComponentCategory.TubeOrFrame
                    ? $"{c.FrameProfile}  L={c.FrameCutLengthMm:0.#}mm"
                    : $"{c.FoldedLengthMm:0.#} × {c.FoldedWidthMm:0.#} × {c.FoldedHeightMm:0.#} mm");

            sb.AppendLine("<div class='card'>");
            sb.AppendLine("<div class='top'>");
            sb.AppendLine($"<div><div class='title'>{WebUtility.HtmlEncode(c.PartNumber)} — {WebUtility.HtmlEncode(c.PartName)}</div><div class='sub'>WO: <strong>{WebUtility.HtmlEncode(options.WorkOrderNumber)}</strong> | Parent: {WebUtility.HtmlEncode(assemblyName)} | Rev: {WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(c.Revision) ? options.Revision : c.Revision)} | Due: <strong>{WebUtility.HtmlEncode(options.DueDate)}</strong></div></div>");
            sb.AppendLine($"<div>{Code128SvgGenerator.RenderSvg(barcodePayload, 34, 1.25)}</div>");
            sb.AppendLine("</div>");

            sb.AppendLine("<div class='specs'>");
            sb.AppendLine($"<div class='spec'><b>Order Qty</b><span style='font-size:15px;font-weight:800;'>{totalQty} pcs</span> ({c.Quantity}/unit)</div>");
            sb.AppendLine($"<div class='spec'><b>Material</b>{WebUtility.HtmlEncode(c.Material)}</div>");
            sb.AppendLine($"<div class='spec'><b>Blank / Stock Size</b>{WebUtility.HtmlEncode(sizeSpec)}</div>");
            sb.AppendLine($"<div class='spec'><b>Bends / Finish</b>{c.BendCount} bends | {WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(c.Finish) ? "As-Fabricated" : c.Finish)}</div>");
            sb.AppendLine("</div>");

            string[] steps = ParseRouteSteps(c.ProcessRoute, c.Category);
            sb.AppendLine("<table><thead><tr><th style='width:8%;'>Op</th><th style='width:34%;'>Operation</th><th style='width:18%;'>Operator</th><th style='width:14%;'>Date</th><th style='width:12%;'>Qty OK</th><th style='width:14%;'>QC Sign</th></tr></thead><tbody>");
            for (int i = 0; i < steps.Length; i++)
            {
                sb.AppendLine($"<tr><td>{(i + 1) * 10}</td><td><strong>{WebUtility.HtmlEncode(steps[i])}</strong></td><td></td><td></td><td></td><td></td></tr>");
            }
            sb.AppendLine("</tbody></table>");

            if (!string.IsNullOrWhiteSpace(c.Notes) || !string.IsNullOrWhiteSpace(c.Description))
            {
                sb.AppendLine($"<div class='notes'><strong>Notes / Desc:</strong> {WebUtility.HtmlEncode($"{c.Description} {c.Notes}".Trim())}</div>");
            }
            sb.AppendLine("</div>");
        }

        sb.AppendLine("</body></html>");
        File.WriteAllText(htmlPath, sb.ToString(), Encoding.UTF8);
    }

    private static string[] ParseRouteSteps(string? route, ComponentCategory cat)
    {
        if (!string.IsNullOrWhiteSpace(route))
        {
            string[] parts = route.Split(new[] { "->", "→", ">", "," }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => s.Length > 0)
                .ToArray();
            if (parts.Length > 0) return parts;
        }
        return InventorHelper.SuggestDefaultRoute(cat).Split("->").Select(s => s.Trim()).ToArray();
    }
}
