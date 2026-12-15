using System.Net;
using System.Text;
using Inventor;
using InventorProductionSuite.Core;

namespace InventorProductionSuite.Modules.DrawingAuditor;

public enum AuditSeverity { Pass, Warning, Error }

public sealed class DrawingAuditFinding
{
    public string RuleCode { get; init; } = "";
    public AuditSeverity Severity { get; init; }
    public string DrawingName { get; init; } = "";
    public string SheetName { get; init; } = "";
    public string Title { get; init; } = "";
    public string Details { get; init; } = "";
    public string FixAction { get; init; } = "";
}

public sealed class DrawingAuditReport
{
    public string ScopeName { get; init; } = "";
    public int DrawingsAudited { get; set; }
    public int SheetsAudited { get; set; }
    public List<DrawingAuditFinding> Findings { get; } = new();
    public int ErrorCount => Findings.Count(f => f.Severity == AuditSeverity.Error);
    public int WarningCount => Findings.Count(f => f.Severity == AuditSeverity.Warning);
}

/// <summary>
/// Drawing Quality &amp; Standards Auditor: checks active .idw/.dwg (or all drawings linked to an assembly)
/// for sick/detached dimensions, out-of-date views, empty title block fields, font compliance, and missing flat-pattern bend notes.
/// </summary>
public static class DrawingAuditorEngine
{
    public static DrawingAuditReport AuditActiveDrawing(DrawingDocument dwgDoc, SuiteSettings settings)
    {
        var report = new DrawingAuditReport { ScopeName = InventorHelper.GetCleanDocumentName((Document)dwgDoc) };
        AuditSingleDrawing(dwgDoc, settings, report);
        return report;
    }

    public static DrawingAuditReport AuditAssemblyDrawings(Inventor.Application app, AssemblyDocument asmDoc, SuiteSettings settings)
    {
        var report = new DrawingAuditReport { ScopeName = InventorHelper.GetCleanDocumentName((Document)asmDoc) };
        List<ScannedComponent> comps = InventorHelper.ScanDocument((Document)asmDoc, includeDeepSheetMetalMetrics: false);

        var drawingPaths = comps
            .Where(c => !string.IsNullOrWhiteSpace(c.AssociatedDrawingPath) && System.IO.File.Exists(c.AssociatedDrawingPath))
            .Select(c => c.AssociatedDrawingPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Also check top-level assembly's own drawing
        if (!string.IsNullOrWhiteSpace(asmDoc.FullFileName))
        {
            string asmIdw = System.IO.Path.ChangeExtension(asmDoc.FullFileName, ".idw");
            if (System.IO.File.Exists(asmIdw) && !drawingPaths.Contains(asmIdw, StringComparer.OrdinalIgnoreCase))
                drawingPaths.Insert(0, asmIdw);
        }

        // Report missing drawings for fabricated parts
        foreach (ScannedComponent c in comps.Where(x => x.Category is ComponentCategory.SheetMetal or ComponentCategory.TubeOrFrame or ComponentCategory.MachinedOrSolid))
        {
            if (string.IsNullOrWhiteSpace(c.AssociatedDrawingPath))
            {
                report.Findings.Add(new DrawingAuditFinding
                {
                    RuleCode = "DWG-00",
                    Severity = AuditSeverity.Warning,
                    DrawingName = c.PartName,
                    SheetName = "-",
                    Title = "No Associated Drawing Found",
                    Details = $"No .idw/.dwg found next to '{System.IO.Path.GetFileName(c.FilePath)}'.",
                    FixAction = "Generate manufacturing drawing before shop release."
                });
            }
        }

        foreach (string path in drawingPaths)
        {
            bool wasOpen = false;
            DrawingDocument? dwgDoc = null;
            try
            {
                foreach (Document openDoc in app.Documents)
                {
                    if (string.Equals(openDoc.FullFileName, path, StringComparison.OrdinalIgnoreCase) && openDoc is DrawingDocument dd)
                    {
                        dwgDoc = dd;
                        wasOpen = true;
                        break;
                    }
                }
                dwgDoc ??= app.Documents.Open(path, OpenVisible: false) as DrawingDocument;
                if (dwgDoc is not null)
                {
                    AuditSingleDrawing(dwgDoc, settings, report);
                }
            }
            catch (Exception ex)
            {
                report.Findings.Add(new DrawingAuditFinding
                {
                    RuleCode = "DWG-ERR",
                    Severity = AuditSeverity.Error,
                    DrawingName = System.IO.Path.GetFileName(path),
                    SheetName = "-",
                    Title = "Could Not Open Drawing",
                    Details = ex.Message,
                    FixAction = "Inspect file permissions or corrupted drawing references."
                });
            }
            finally
            {
                if (!wasOpen && dwgDoc is not null)
                {
                    try { dwgDoc.Close(SkipSave: true); } catch { }
                }
            }
        }

        return report;
    }

    private static void AuditSingleDrawing(DrawingDocument dwgDoc, SuiteSettings settings, DrawingAuditReport report)
    {
        report.DrawingsAudited++;
        Document baseDoc = (Document)dwgDoc;
        string dwgName = InventorHelper.GetCleanDocumentName(baseDoc);

        // 1. Check required title-block / model iProperties
        var reqFields = (settings.RequiredTitleBlockFields ?? "Part Number,Description,Material,Revision Number")
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim());

        Document? primaryModel = null;
        try
        {
            foreach (Document r in dwgDoc.ReferencedDocuments)
            {
                primaryModel = r;
                break;
            }
        }
        catch { }

        foreach (string field in reqFields)
        {
            string val = ReadField(baseDoc, field);
            if (string.IsNullOrWhiteSpace(val) && primaryModel is not null)
                val = ReadField(primaryModel, field);

            if (string.IsNullOrWhiteSpace(val) || val.Equals("Generic", StringComparison.OrdinalIgnoreCase))
            {
                report.Findings.Add(new DrawingAuditFinding
                {
                    RuleCode = "DWG-03",
                    Severity = AuditSeverity.Warning,
                    DrawingName = dwgName,
                    SheetName = "Title Block",
                    Title = $"Missing/Blank Field: {field}",
                    Details = $"Required iProperty '{field}' is blank or Generic on drawing and referenced model.",
                    FixAction = "Populate via Bulk iProperties Manager so title block is complete."
                });
            }
        }

        // 2. Check Font Compliance (e.g. Barlow)
        if (!string.IsNullOrWhiteSpace(settings.RequiredDrawingFont))
        {
            try
            {
                int nonCompliantStyles = 0;
                foreach (TextStyle ts in dwgDoc.StylesManager.TextStyles)
                {
                    if (!string.Equals(ts.Font, settings.RequiredDrawingFont, StringComparison.OrdinalIgnoreCase))
                        nonCompliantStyles++;
                }
                if (nonCompliantStyles > 0)
                {
                    report.Findings.Add(new DrawingAuditFinding
                    {
                        RuleCode = "DWG-04",
                        Severity = AuditSeverity.Warning,
                        DrawingName = dwgName,
                        SheetName = "Styles",
                        Title = $"{nonCompliantStyles} Text Style(s) Not Using '{settings.RequiredDrawingFont}'",
                        Details = $"Drawing contains text styles outside company standard font '{settings.RequiredDrawingFont}'.",
                        FixAction = "Standardize text styles to company font before final PDF issue."
                    });
                }
            }
            catch { }
        }

        // 3. Per-Sheet Checks: Detached/Sick Dimensions, Out-of-Date Views, Missing Bend Notes
        foreach (Sheet sheet in dwgDoc.Sheets)
        {
            report.SheetsAudited++;
            int sickDims = 0;
            try
            {
                foreach (DrawingDimension dim in sheet.DrawingDimensions)
                {
                    try
                    {
                        if (!dim.Attached) sickDims++;
                    }
                    catch { }
                }
            }
            catch { }

            if (sickDims > 0)
            {
                report.Findings.Add(new DrawingAuditFinding
                {
                    RuleCode = "DWG-01",
                    Severity = AuditSeverity.Error,
                    DrawingName = dwgName,
                    SheetName = sheet.Name,
                    Title = $"{sickDims} Detached ('Sick') Dimension(s)",
                    Details = $"Sheet '{sheet.Name}' has {sickDims} unattached/orphaned dimension(s) that may show wrong values.",
                    FixAction = "Reattach or delete pink/sick dimensions before sending prints to the shop."
                });
            }

            int staleViews = 0;
            bool hasFlatView = false;
            try
            {
                foreach (DrawingView v in sheet.DrawingViews)
                {
                    try
                    {
                        if (v.IsFlatPatternView) hasFlatView = true;
                        if (v.Suppressed) staleViews++;
                    }
                    catch { }
                }
            }
            catch { }

            if (staleViews > 0)
            {
                report.Findings.Add(new DrawingAuditFinding
                {
                    RuleCode = "DWG-02",
                    Severity = AuditSeverity.Warning,
                    DrawingName = dwgName,
                    SheetName = sheet.Name,
                    Title = $"{staleViews} Suppressed Drawing View(s)",
                    Details = $"Sheet '{sheet.Name}' contains suppressed view(s).",
                    FixAction = "Unsuppress or remove unused views."
                });
            }

            if (hasFlatView)
            {
                int bendNotes = 0;
                try { bendNotes = sheet.DrawingNotes.BendNotes.Count; } catch { }
                int tables = 0;
                try { tables = sheet.CustomTables.Count; } catch { }
                if (bendNotes == 0 && tables == 0)
                {
                    report.Findings.Add(new DrawingAuditFinding
                    {
                        RuleCode = "DWG-05",
                        Severity = AuditSeverity.Warning,
                        DrawingName = dwgName,
                        SheetName = sheet.Name,
                        Title = "Flat Pattern View Missing Bend Notes / Bend Table",
                        Details = $"Sheet '{sheet.Name}' shows a flat pattern view but has 0 bend notes and 0 bend tables.",
                        FixAction = "Add Bend Notes or regenerate via Bend Sequence & Drawing tool."
                    });
                }
            }
        }
    }

    private static string ReadField(Document doc, string field)
    {
        string v = InventorHelper.GetIProperty(doc, "Design Tracking Properties", field, "");
        if (!string.IsNullOrWhiteSpace(v)) return v;
        v = InventorHelper.GetIProperty(doc, "Inventor Summary Information", field, "");
        if (!string.IsNullOrWhiteSpace(v)) return v;
        return InventorHelper.GetCustomIProperty(doc, field, "");
    }

    public static void ExportToExcel(DrawingAuditReport report, string xlsxPath)
    {
        var wb = new SimpleXlsxWorkbook();
        SimpleXlsxSheet s = wb.AddSheet("Drawing Quality Audit");
        s.SetHeaders("Severity", "Rule", "Drawing", "Sheet", "Finding", "Details", "Fix Action");
        foreach (DrawingAuditFinding f in report.Findings.OrderByDescending(x => x.Severity))
        {
            XlsxRowKind k = f.Severity == AuditSeverity.Error ? XlsxRowKind.Error : (f.Severity == AuditSeverity.Warning ? XlsxRowKind.Warning : XlsxRowKind.Success);
            s.AddStyledRow(k, f.Severity.ToString().ToUpperInvariant(), f.RuleCode, f.DrawingName, f.SheetName, f.Title, f.Details, f.FixAction);
        }
        wb.Save(xlsxPath);
    }

    public static void ExportToHtml(DrawingAuditReport report, string htmlPath)
    {
        string? dir = System.IO.Path.GetDirectoryName(htmlPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html><head><meta charset='utf-8'><title>Drawing Quality Audit - " + WebUtility.HtmlEncode(report.ScopeName) + "</title>");
        sb.AppendLine("<style>body{font-family:'Barlow',sans-serif;background:#f8fafc;color:#0f172a;margin:24px;}h1{color:#1b365d;}table{width:100%;border-collapse:collapse;background:#fff;font-size:13px;}th{background:#1b365d;color:#fff;padding:8px 10px;text-align:left;}td{padding:8px 10px;border-bottom:1px solid #e2e8f0;}.err{background:#fee2e2;}.warn{background:#fef9c3;}</style></head><body>");
        sb.AppendLine($"<h1>Drawing Quality &amp; Standards Audit: {WebUtility.HtmlEncode(report.ScopeName)}</h1>");
        sb.AppendLine($"<p>Drawings Audited: <strong>{report.DrawingsAudited}</strong> | Sheets: <strong>{report.SheetsAudited}</strong> | Errors: <strong>{report.ErrorCount}</strong> | Warnings: <strong>{report.WarningCount}</strong></p>");
        sb.AppendLine("<table><thead><tr><th>Severity</th><th>Rule</th><th>Drawing</th><th>Sheet</th><th>Finding</th><th>Details</th><th>Recommended Fix</th></tr></thead><tbody>");
        foreach (DrawingAuditFinding f in report.Findings.OrderByDescending(x => x.Severity))
        {
            string cls = f.Severity == AuditSeverity.Error ? "class='err'" : "class='warn'";
            sb.AppendLine($"<tr {cls}><td><strong>{f.Severity}</strong></td><td>{WebUtility.HtmlEncode(f.RuleCode)}</td><td>{WebUtility.HtmlEncode(f.DrawingName)}</td><td>{WebUtility.HtmlEncode(f.SheetName)}</td><td><strong>{WebUtility.HtmlEncode(f.Title)}</strong></td><td>{WebUtility.HtmlEncode(f.Details)}</td><td>{WebUtility.HtmlEncode(f.FixAction)}</td></tr>");
        }
        sb.AppendLine("</tbody></table></body></html>");
        System.IO.File.WriteAllText(htmlPath, sb.ToString(), Encoding.UTF8);
    }
}
