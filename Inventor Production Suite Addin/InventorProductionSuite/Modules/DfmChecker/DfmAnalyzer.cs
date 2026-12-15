using System.Globalization;
using System.Net;
using System.Text;
using Inventor;
using InventorProductionSuite.Core;
using SheetMetalBendSequenceAddin;

namespace InventorProductionSuite.Modules.DfmChecker;

public enum DfmSeverity
{
    Pass,
    Info,
    Warning,
    Error
}

public sealed class DfmIssue
{
    public string RuleCode { get; init; } = "";
    public string Category { get; init; } = "";
    public DfmSeverity Severity { get; init; }
    public string PartName { get; init; } = "";
    public string PartNumber { get; init; } = "";
    public string FilePath { get; init; } = "";
    public string Title { get; init; } = "";
    public string Details { get; init; } = "";
    public string Recommendation { get; init; } = "";
    public double? MeasuredValue { get; init; }
    public double? LimitValue { get; init; }
}

public sealed class DfmReport
{
    public string DocumentName { get; init; } = "";
    public DateTime GeneratedAt { get; init; } = DateTime.Now;
    public int TotalComponentsChecked { get; set; }
    public int SheetMetalPartsChecked { get; set; }
    public List<DfmIssue> Issues { get; } = new();

    public int ErrorCount => Issues.Count(i => i.Severity == DfmSeverity.Error);
    public int WarningCount => Issues.Count(i => i.Severity == DfmSeverity.Warning);
    public int InfoCount => Issues.Count(i => i.Severity == DfmSeverity.Info);
    public bool IsReleaseReady => ErrorCount == 0;
}

/// <summary>
/// Design-for-Manufacturability (DFM) and Pre-Release quality validator for Sheet Metal &amp; Assemblies.
/// </summary>
public static class DfmAnalyzer
{
    public static DfmReport AnalyzeDocument(
        Document rootDoc,
        SuiteSettings settings,
        List<ScannedComponent>? preScanned = null,
        Action<int, int, string>? progress = null)
    {
        var report = new DfmReport
        {
            DocumentName = InventorHelper.GetCleanDocumentName(rootDoc)
        };

        List<ScannedComponent> components = preScanned ?? InventorHelper.ScanDocument(rootDoc, includeDeepSheetMetalMetrics: true, progress: progress);
        report.TotalComponentsChecked = components.Count;

        // 1. Engineering metadata checks across assembly
        if (settings.CheckDuplicatePartNumbers)
        {
            CheckDuplicatePartNumbers(components, report);
        }

        // 2. Per-part checks
        int idx = 0;
        foreach (ScannedComponent comp in components)
        {
            idx++;
            progress?.Invoke(idx, components.Count, $"DFM: {comp.PartName}");

            // Generic or missing material check
            if (string.IsNullOrWhiteSpace(comp.Material) ||
                comp.Material.Equals("Generic", StringComparison.OrdinalIgnoreCase))
            {
                report.Issues.Add(new DfmIssue
                {
                    RuleCode = "ENG-02",
                    Category = "Engineering Data",
                    Severity = DfmSeverity.Warning,
                    PartName = comp.PartName,
                    PartNumber = comp.PartNumber,
                    FilePath = comp.FilePath,
                    Title = "Generic or Missing Material",
                    Details = $"Material is '{comp.Material}'. Mass, K-factor, and costing will be inaccurate.",
                    Recommendation = "Assign an actual production material (e.g., Mild Steel, SS304, AL5052)."
                });
            }

            // Out-of-date drawing check
            if (settings.CheckOutOfDateDrawings && comp.DrawingOutOfDate)
            {
                report.Issues.Add(new DfmIssue
                {
                    RuleCode = "ENG-03",
                    Category = "Documentation",
                    Severity = DfmSeverity.Warning,
                    PartName = comp.PartName,
                    PartNumber = comp.PartNumber,
                    FilePath = comp.FilePath,
                    Title = "Associated Drawing May Be Out-of-Date",
                    Details = $"Model file was modified after '{System.IO.Path.GetFileName(comp.AssociatedDrawingPath)}'.",
                    Recommendation = "Open the drawing, verify dimensions/views updated, and re-save before release."
                });
            }

            // Sheet metal specific checks
            if (comp.Category == ComponentCategory.SheetMetal && comp.PartDocument is PartDocument partDoc)
            {
                report.SheetMetalPartsChecked++;

                if (settings.CheckMissingFlatPatterns && !comp.HasFlatPattern)
                {
                    report.Issues.Add(new DfmIssue
                    {
                        RuleCode = "SM-01",
                        Category = "Sheet Metal",
                        Severity = DfmSeverity.Error,
                        PartName = comp.PartName,
                        PartNumber = comp.PartNumber,
                        FilePath = comp.FilePath,
                        Title = "Missing / Unfoldable Flat Pattern",
                        Details = "Part could not be unfolded into a valid Flat Pattern.",
                        Recommendation = "Inspect lofted/invalid bends, rips, or solid extrusions and ensure Create Flat Pattern succeeds."
                    });
                    continue;
                }

                // Deep geometric DFM via SheetMetalBendAnalyzer
                try
                {
                    PartBendAnalysis analysis = SheetMetalBendAnalyzer.AnalyzePart(partDoc);
                    EvaluateSheetMetalGeometry(analysis, comp.PartNumber, comp.FilePath, settings, report);
                }
                catch (Exception ex)
                {
                    SuiteLogger.Warn($"DFM deep analysis skipped for '{comp.PartName}': {ex.Message}");
                }
            }
        }

        // 3. Optional Assembly Interference Check
        if (settings.CheckInterference && rootDoc is AssemblyDocument asmDoc)
        {
            RunAssemblyInterferenceCheck(asmDoc, report);
        }

        return report;
    }

    /// <summary>
    /// Pure geometric DFM rule evaluator (unit-testable without Inventor COM).
    /// </summary>
    public static void EvaluateSheetMetalGeometry(
        PartBendAnalysis analysis,
        string partNumber,
        string filePath,
        SuiteSettings settings,
        DfmReport report)
    {
        double t = analysis.ThicknessMm;
        if (t <= 0) return;

        // SM-06: Blank exceeds standard stock sheet usable area
        double usableW = Math.Max(100, settings.SheetWidthMm - 2 * settings.SheetEdgeMarginMm);
        double usableH = Math.Max(100, settings.SheetHeightMm - 2 * settings.SheetEdgeMarginMm);
        double maxFlat = Math.Max(analysis.FlatWidthMm, analysis.FlatHeightMm);
        double minFlat = Math.Min(analysis.FlatWidthMm, analysis.FlatHeightMm);
        double maxSheet = Math.Max(usableW, usableH);
        double minSheet = Math.Min(usableW, usableH);

        if (maxFlat > maxSheet || minFlat > minSheet)
        {
            report.Issues.Add(new DfmIssue
            {
                RuleCode = "SM-06",
                Category = "Laser / Stock Sheet",
                Severity = DfmSeverity.Warning,
                PartName = analysis.PartName,
                PartNumber = partNumber,
                FilePath = filePath,
                Title = "Flat Blank Exceeds Standard Stock Sheet",
                Details = $"Flat blank is {analysis.FlatWidthMm:0.#} x {analysis.FlatHeightMm:0.#} mm; usable sheet is {usableW:0.#} x {usableH:0.#} mm.",
                Recommendation = "Split part into weldable sub-panels or order oversized sheet stock.",
                MeasuredValue = maxFlat,
                LimitValue = maxSheet
            });
        }

        // SM-02: Minimum laser hole diameter vs thickness
        double minHoleDia = t * settings.MinHoleToThicknessRatio;
        int tinyHoleCount = 0;
        double smallestHoleDia = double.MaxValue;
        foreach (Circle2D hole in analysis.FlatHoles)
        {
            double dia = hole.Radius * 2.0;
            if (dia > 0.05 && dia < minHoleDia)
            {
                tinyHoleCount++;
                if (dia < smallestHoleDia) smallestHoleDia = dia;
            }
        }

        if (tinyHoleCount > 0)
        {
            bool severe = smallestHoleDia < (t * 0.75);
            report.Issues.Add(new DfmIssue
            {
                RuleCode = "SM-02",
                Category = "Laser Cutting",
                Severity = severe ? DfmSeverity.Error : DfmSeverity.Warning,
                PartName = analysis.PartName,
                PartNumber = partNumber,
                FilePath = filePath,
                Title = $"{tinyHoleCount} Hole(s) Smaller Than Material Thickness Ratio",
                Details = $"Smallest hole is Ø{smallestHoleDia:0.##} mm in {t:0.##} mm sheet (min recommended Ø{minHoleDia:0.##} mm = {settings.MinHoleToThicknessRatio:0.##}×t).",
                Recommendation = "Increase hole diameter >= 1×t for clean laser piercing, or mark for secondary drilling/punching.",
                MeasuredValue = Math.Round(smallestHoleDia, 2),
                LimitValue = Math.Round(minHoleDia, 2)
            });
        }

        // SM-05: Bend radius ratio check
        double minR = t * settings.MinBendRadiusToThicknessRatio;
        double maxR = t * settings.MaxBendRadiusToThicknessRatio;
        var badRadiusBends = analysis.Bends
            .Where(b => b.InnerRadiusMm < minR - 0.02 || b.InnerRadiusMm > maxR + 0.05)
            .ToList();
        if (badRadiusBends.Count > 0)
        {
            double minFound = badRadiusBends.Min(b => b.InnerRadiusMm);
            double maxFound = badRadiusBends.Max(b => b.InnerRadiusMm);
            bool tooTight = minFound < minR - 0.02;
            report.Issues.Add(new DfmIssue
            {
                RuleCode = "SM-05",
                Category = "Press Brake",
                Severity = tooTight ? DfmSeverity.Error : DfmSeverity.Warning,
                PartName = analysis.PartName,
                PartNumber = partNumber,
                FilePath = filePath,
                Title = tooTight ? "Bend Radius Too Tight (Crack Risk)" : "Non-Standard Large Bend Radius",
                Details = $"{badRadiusBends.Count} bend(s) outside [{minR:0.##}..{maxR:0.##}] mm range (found R{minFound:0.##}..R{maxFound:0.##} mm for {t:0.##} mm sheet).",
                Recommendation = "Standardize inner bend radius to 1.0×t – 1.5×t to match shop air-bending tooling.",
                MeasuredValue = tooTight ? minFound : maxFound,
                LimitValue = tooTight ? minR : maxR
            });
        }

        // SM-04: Minimum flange length vs V-die opening (using integrated BendSequencePredictor)
        double vDie = Math.Max(6.0, t * settings.DefaultVDieMultiplier);
        double minFlangeMm = Math.Max(t * settings.MinFlangeToThicknessRatio, 0.67 * vDie);

        if (analysis.Bends.Count > 0)
        {
            BendSequencePlan plan = BendSequencePredictor.Predict(analysis, new BendSequenceSettings());
            var shortFlanges = plan.Steps
                .Where(s => s.FlangeLengthMm > 0.1 && s.FlangeLengthMm < minFlangeMm)
                .ToList();

            if (shortFlanges.Count > 0)
            {
                double shortest = shortFlanges.Min(s => s.FlangeLengthMm);
                report.Issues.Add(new DfmIssue
                {
                    RuleCode = "SM-04",
                    Category = "Press Brake",
                    Severity = shortest < (0.52 * vDie) ? DfmSeverity.Error : DfmSeverity.Warning,
                    PartName = analysis.PartName,
                    PartNumber = partNumber,
                    FilePath = filePath,
                    Title = $"{shortFlanges.Count} Short Flange(s) Below V-Die Minimum",
                    Details = $"Shortest flange is {shortest:0.##} mm; standard V{vDie:0.#} die requires >= {minFlangeMm:0.##} mm to avoid slipping into die.",
                    Recommendation = "Extend flange length, use a narrower V-die (higher tonnage), or add temporary sacrificial tab.",
                    MeasuredValue = Math.Round(shortest, 2),
                    LimitValue = Math.Round(minFlangeMm, 2)
                });
            }

            int clearanceRisks = plan.Steps.Count(s => s.HasClearanceRisk);
            if (clearanceRisks > 0)
            {
                report.Issues.Add(new DfmIssue
                {
                    RuleCode = "SM-07",
                    Category = "Press Brake",
                    Severity = DfmSeverity.Warning,
                    PartName = analysis.PartName,
                    PartNumber = partNumber,
                    FilePath = filePath,
                    Title = $"{clearanceRisks} Bend(s) Have Tight Punch/Box Clearance Risk",
                    Details = $"Kinematic bend sequence check flagged potential punch or return-flange collision on {clearanceRisks} bend step(s).",
                    Recommendation = "Review part in Bend Sequence & Drawing tool; consider gooseneck punch or split flanges."
                });
            }
        }

        // SM-03: Hole-to-bend edge distance (prevents ovalized/distorted holes during bending)
        int distortedHoleCount = 0;
        double closestEdgeDist = double.MaxValue;
        double requiredEdgeDist = 0;

        foreach (Circle2D hole in analysis.FlatHoles)
        {
            foreach (BendFeatureData bend in analysis.Bends)
            {
                double centerToSeg = DistancePointToSegment(hole.Center, bend.StartMm, bend.EndMm);
                double edgeDist = centerToSeg - hole.Radius;
                double minDist = (settings.MinHoleToBendDistanceMultiplier * t) + bend.InnerRadiusMm;

                if (edgeDist < minDist && centerToSeg < (minDist + hole.Radius + 50.0))
                {
                    distortedHoleCount++;
                    if (edgeDist < closestEdgeDist)
                    {
                        closestEdgeDist = edgeDist;
                        requiredEdgeDist = minDist;
                    }
                    break; // count each hole once
                }
            }
        }

        if (distortedHoleCount > 0)
        {
            report.Issues.Add(new DfmIssue
            {
                RuleCode = "SM-03",
                Category = "Press Brake",
                Severity = closestEdgeDist < (1.5 * t) ? DfmSeverity.Error : DfmSeverity.Warning,
                PartName = analysis.PartName,
                PartNumber = partNumber,
                FilePath = filePath,
                Title = $"{distortedHoleCount} Hole(s) Too Close to Bend Line",
                Details = $"Closest hole edge is {Math.Max(0, closestEdgeDist):0.##} mm from bend line (min recommended {requiredEdgeDist:0.##} mm = {settings.MinHoleToBendDistanceMultiplier:0.#}×t + R).",
                Recommendation = "Move hole away from bend line, add a relief slot, or drill post-bending.",
                MeasuredValue = Math.Round(Math.Max(0, closestEdgeDist), 2),
                LimitValue = Math.Round(requiredEdgeDist, 2)
            });
        }
    }

    public static void CheckDuplicatePartNumbers(List<ScannedComponent> components, DfmReport report)
    {
        var dupGroups = components
            .Where(c => !string.IsNullOrWhiteSpace(c.PartNumber))
            .GroupBy(c => c.PartNumber.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1);

        foreach (var g in dupGroups)
        {
            string files = string.Join(", ", g.Select(x => x.PartName));
            report.Issues.Add(new DfmIssue
            {
                RuleCode = "ENG-01",
                Category = "Engineering Data",
                Severity = DfmSeverity.Error,
                PartName = files,
                PartNumber = g.Key,
                FilePath = g.First().FilePath,
                Title = $"Duplicate Part Number '{g.Key}' ({g.Count()} files)",
                Details = $"Multiple distinct parts share Part Number '{g.Key}': {files}.",
                Recommendation = "Assign unique Part Numbers using the Bulk iProperties & Routing Manager before BOM release."
            });
        }
    }

    private static void RunAssemblyInterferenceCheck(AssemblyDocument asmDoc, DfmReport report)
    {
        try
        {
            AssemblyComponentDefinition asmDef = asmDoc.ComponentDefinition;
            ObjectCollection set1 = asmDoc.Parent is Inventor.Application app
                ? app.TransientObjects.CreateObjectCollection()
                : throw new InvalidOperationException();

            foreach (ComponentOccurrence occ in asmDef.Occurrences)
            {
                if (!occ.Suppressed) set1.Add(occ);
            }

            if (set1.Count < 2) return;

            InterferenceResults results = asmDef.AnalyzeInterference(set1);
            if (results.Count > 0)
            {
                int shown = Math.Min(results.Count, 25);
                for (int i = 1; i <= shown; i++)
                {
                    InterferenceResult r = results[i];
                    double volMm3 = Math.Round(r.Volume * 1000.0, 2); // cm^3 -> mm^3
                    if (volMm3 < 0.05) continue;

                    report.Issues.Add(new DfmIssue
                    {
                        RuleCode = "ASM-01",
                        Category = "Assembly Interference",
                        Severity = volMm3 > 10.0 ? DfmSeverity.Error : DfmSeverity.Warning,
                        PartName = $"{r.OccurrenceOne.Name} <-> {r.OccurrenceTwo.Name}",
                        PartNumber = "INTERFERENCE",
                        Title = $"Component Interference ({volMm3:0.##} mm³)",
                        Details = $"Occurrences '{r.OccurrenceOne.Name}' and '{r.OccurrenceTwo.Name}' intersect with volume {volMm3:0.##} mm³.",
                        Recommendation = "Check mating constraints, fastener clearance holes, or flange overlaps.",
                        MeasuredValue = volMm3,
                        LimitValue = 0
                    });
                }
            }
        }
        catch (Exception ex)
        {
            SuiteLogger.Warn($"Assembly interference check skipped: {ex.Message}");
        }
    }

    public static double DistancePointToSegment(Point2D p, Point2D a, Point2D b)
    {
        double vx = b.X - a.X;
        double vy = b.Y - a.Y;
        double lenSq = vx * vx + vy * vy;
        if (lenSq < 1e-9)
        {
            return Math.Sqrt((p.X - a.X) * (p.X - a.X) + (p.Y - a.Y) * (p.Y - a.Y));
        }

        double t = Math.Clamp(((p.X - a.X) * vx + (p.Y - a.Y) * vy) / lenSq, 0.0, 1.0);
        double projX = a.X + t * vx;
        double projY = a.Y + t * vy;
        return Math.Sqrt((p.X - projX) * (p.X - projX) + (p.Y - projY) * (p.Y - projY));
    }

    public static void ExportToExcel(DfmReport report, string xlsxPath)
    {
        var wb = new SimpleXlsxWorkbook();

        SimpleXlsxSheet summary = wb.AddSheet("DFM Summary");
        summary.SetHeaders("Metric", "Value");
        summary.AddRow("Document", report.DocumentName);
        summary.AddRow("Checked At", report.GeneratedAt.ToString("yyyy-MM-dd HH:mm"));
        summary.AddRow("Total Components Checked", report.TotalComponentsChecked);
        summary.AddRow("Sheet Metal Parts Checked", report.SheetMetalPartsChecked);
        summary.AddStyledRow(report.ErrorCount > 0 ? XlsxRowKind.Error : XlsxRowKind.Success, "Errors (Must Fix)", report.ErrorCount);
        summary.AddStyledRow(report.WarningCount > 0 ? XlsxRowKind.Warning : XlsxRowKind.Success, "Warnings (Review)", report.WarningCount);
        summary.AddStyledRow(report.IsReleaseReady ? XlsxRowKind.Success : XlsxRowKind.Error, "Release Status", report.IsReleaseReady ? "READY FOR PRODUCTION" : "HOLD - FIX ERRORS");

        SimpleXlsxSheet issues = wb.AddSheet("DFM Findings");
        issues.SetHeaders("Severity", "Rule", "Category", "Part Name", "Part Number", "Finding", "Details", "Measured", "Limit", "Recommendation");
        foreach (DfmIssue i in report.Issues.OrderByDescending(x => x.Severity))
        {
            XlsxRowKind kind = i.Severity switch
            {
                DfmSeverity.Error => XlsxRowKind.Error,
                DfmSeverity.Warning => XlsxRowKind.Warning,
                DfmSeverity.Pass => XlsxRowKind.Success,
                _ => XlsxRowKind.Normal
            };
            issues.AddStyledRow(kind,
                i.Severity.ToString().ToUpperInvariant(),
                i.RuleCode,
                i.Category,
                i.PartName,
                i.PartNumber,
                i.Title,
                i.Details,
                i.MeasuredValue,
                i.LimitValue,
                i.Recommendation);
        }

        wb.Save(xlsxPath);
    }

    public static void ExportToHtml(DfmReport report, string htmlPath)
    {
        string? dir = System.IO.Path.GetDirectoryName(htmlPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html><head><meta charset='utf-8'><title>DFM Report - " + WebUtility.HtmlEncode(report.DocumentName) + "</title>");
        sb.AppendLine("<style>");
        sb.AppendLine("body{font-family:'Barlow',sans-serif;background:#f8fafc;color:#0f172a;margin:24px;}");
        sb.AppendLine("h1{margin:0 0 6px 0;color:#1b365d;} .meta{color:#475569;margin-bottom:20px;}");
        sb.AppendLine(".cards{display:flex;gap:14px;margin-bottom:22px;flex-wrap:wrap;}");
        sb.AppendLine(".card{background:#fff;border:1px solid #cbd5e1;border-radius:8px;padding:14px 20px;min-width:150px;box-shadow:0 1px 2px rgba(0,0,0,.04);}");
        sb.AppendLine(".card .num{font-size:26px;font-weight:700;} .err{color:#b91c1c;border-left:5px solid #dc2626;} .warn{color:#b45309;border-left:5px solid #f59e0b;} .ok{color:#15803d;border-left:5px solid #16a34a;}");
        sb.AppendLine("table{width:100%;border-collapse:collapse;background:#fff;border-radius:8px;overflow:hidden;box-shadow:0 1px 3px rgba(0,0,0,.06);}");
        sb.AppendLine("th{background:#1b365d;color:#fff;padding:10px 12px;text-align:left;font-size:13px;} td{padding:9px 12px;border-bottom:1px solid #e2e8f0;font-size:13px;vertical-align:top;}");
        sb.AppendLine(".badge{padding:3px 8px;border-radius:4px;font-weight:700;font-size:11px;display:inline-block;}");
        sb.AppendLine(".b-err{background:#fee2e2;color:#991b1b;} .b-warn{background:#fef3c7;color:#92400e;} .b-info{background:#dbeafe;color:#1e40af;}");
        sb.AppendLine("</style></head><body>");
        sb.AppendLine($"<h1>DFM &amp; Pre-Release Audit: {WebUtility.HtmlEncode(report.DocumentName)}</h1>");
        sb.AppendLine($"<div class='meta'>Generated: {report.GeneratedAt:yyyy-MM-dd HH:mm} | Components Checked: {report.TotalComponentsChecked} | Sheet Metal Parts: {report.SheetMetalPartsChecked}</div>");
        sb.AppendLine("<div class='cards'>");
        sb.AppendLine($"<div class='card err'><div>Errors</div><div class='num'>{report.ErrorCount}</div></div>");
        sb.AppendLine($"<div class='card warn'><div>Warnings</div><div class='num'>{report.WarningCount}</div></div>");
        sb.AppendLine($"<div class='card ok'><div>Status</div><div class='num'>{(report.IsReleaseReady ? "PASS" : "HOLD")}</div></div>");
        sb.AppendLine("</div>");

        if (report.Issues.Count == 0)
        {
            sb.AppendLine("<div class='card ok'><strong>All DFM and Pre-Release checks passed with 0 errors and 0 warnings!</strong></div>");
        }
        else
        {
            sb.AppendLine("<table><thead><tr><th>Severity</th><th>Rule</th><th>Part</th><th>Finding</th><th>Details</th><th>Recommendation</th></tr></thead><tbody>");
            foreach (DfmIssue i in report.Issues.OrderByDescending(x => x.Severity))
            {
                string cls = i.Severity == DfmSeverity.Error ? "b-err" : (i.Severity == DfmSeverity.Warning ? "b-warn" : "b-info");
                sb.AppendLine("<tr>");
                sb.AppendLine($"<td><span class='badge {cls}'>{i.Severity.ToString().ToUpperInvariant()}</span></td>");
                sb.AppendLine($"<td><strong>{WebUtility.HtmlEncode(i.RuleCode)}</strong><br><small>{WebUtility.HtmlEncode(i.Category)}</small></td>");
                sb.AppendLine($"<td>{WebUtility.HtmlEncode(i.PartName)}<br><small>{WebUtility.HtmlEncode(i.PartNumber)}</small></td>");
                sb.AppendLine($"<td><strong>{WebUtility.HtmlEncode(i.Title)}</strong></td>");
                sb.AppendLine($"<td>{WebUtility.HtmlEncode(i.Details)}</td>");
                sb.AppendLine($"<td>{WebUtility.HtmlEncode(i.Recommendation)}</td>");
                sb.AppendLine("</tr>");
            }
            sb.AppendLine("</tbody></table>");
        }
        sb.AppendLine("</body></html>");
        System.IO.File.WriteAllText(htmlPath, sb.ToString(), Encoding.UTF8);
    }
}
