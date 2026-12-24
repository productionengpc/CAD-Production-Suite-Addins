using System.Net;
using System.Text;
using Inventor;
using InventorProductionSuite.Core;
using InventorProductionSuite.Modules.DfmChecker;
using SheetMetalBendSequenceAddin;

namespace InventorProductionSuite.Modules.PemHoleValidator;

public sealed record StandardHoleSpec(
    string Category,
    string Designation,
    double NominalDiaMm,
    double TolerancePlusMinusMm,
    double MinCenterToEdgeMm,
    string Notes);

public sealed class HoleValidationFinding
{
    public string PartName { get; init; } = "";
    public string PartNumber { get; init; } = "";
    public double ThicknessMm { get; init; }
    public double HoleDiameterMm { get; init; }
    public int HoleCount { get; init; }
    public string MatchedStandard { get; init; } = "";
    public string Status { get; init; } = "OK"; // OK, WARN, NON-STANDARD
    public double MinBendClearanceMm { get; init; }
    public string Recommendation { get; init; } = "";
}

public sealed class PemHoleReport
{
    public string DocumentName { get; init; } = "";
    public int PartsScanned { get; set; }
    public int TotalHolesScanned { get; set; }
    public List<HoleValidationFinding> Findings { get; } = new();
    public int WarningOrNonStandardCount => Findings.Count(f => f.Status != "OK");
}

/// <summary>
/// Built-in PEM Clinch Hardware, Rivet-Nut, ISO Metric Tap Drill, and ISO Clearance Hole validator &amp; chart.
/// </summary>
public static class PemHoleValidatorEngine
{
    public static readonly List<StandardHoleSpec> StandardChart = new()
    {
        // PEM Self-Clinching Nuts (S / CLS)
        new("PEM Clinch Nut", "PEM S/CLS-M3", 4.22, 0.08, 4.8, "Min sheet 0.8mm; punch Ø4.22 (+0.08/-0)"),
        new("PEM Clinch Nut", "PEM S/CLS-M4", 5.41, 0.08, 5.6, "Min sheet 0.8mm; punch Ø5.41 (+0.08/-0)"),
        new("PEM Clinch Nut", "PEM S/CLS-M5", 6.35, 0.08, 6.4, "Min sheet 0.8mm; punch Ø6.35 (+0.08/-0)"),
        new("PEM Clinch Nut", "PEM S/CLS-M6", 8.75, 0.08, 7.9, "Min sheet 1.0mm; punch Ø8.75 (+0.08/-0)"),
        new("PEM Clinch Nut", "PEM S/CLS-M8", 10.50, 0.08, 9.7, "Min sheet 1.4mm; punch Ø10.50 (+0.08/-0)"),
        new("PEM Clinch Nut", "PEM S/CLS-M10", 14.00, 0.08, 13.5, "Min sheet 1.8mm; punch Ø14.00 (+0.08/-0)"),

        // PEM Self-Clinching Studs (FH / FHS)
        new("PEM Clinch Stud", "PEM FH-M3", 3.00, 0.08, 5.6, "Flush-head stud Ø3.00mm"),
        new("PEM Clinch Stud", "PEM FH-M4", 4.00, 0.08, 7.2, "Flush-head stud Ø4.00mm"),
        new("PEM Clinch Stud", "PEM FH-M5", 5.00, 0.08, 7.2, "Flush-head stud Ø5.00mm"),
        new("PEM Clinch Stud", "PEM FH-M6", 6.00, 0.08, 7.9, "Flush-head stud Ø6.00mm"),
        new("PEM Clinch Stud", "PEM FH-M8", 8.00, 0.08, 9.6, "Flush-head stud Ø8.00mm"),

        // Rivet Nuts (Blind Threaded Inserts)
        new("Rivet Nut", "RivNut M4", 6.00, 0.10, 6.5, "Knurled round M4 rivnut"),
        new("Rivet Nut", "RivNut M5", 7.00, 0.10, 7.5, "Knurled round M5 rivnut"),
        new("Rivet Nut", "RivNut M6", 9.00, 0.10, 9.0, "Knurled round M6 rivnut"),
        new("Rivet Nut", "RivNut M8", 11.00, 0.10, 11.0, "Knurled round M8 rivnut"),
        new("Rivet Nut", "RivNut M10", 13.00, 0.10, 13.0, "Knurled round M10 rivnut"),

        // ISO Metric Tap Drills (Coarse Pitch)
        new("ISO Tap Drill", "M3 × 0.5 Tap", 2.50, 0.06, 4.0, "Standard 75% thread tap drill"),
        new("ISO Tap Drill", "M4 × 0.7 Tap", 3.30, 0.06, 5.0, "Standard 75% thread tap drill"),
        new("ISO Tap Drill", "M5 × 0.8 Tap", 4.20, 0.06, 6.0, "Standard 75% thread tap drill"),
        new("ISO Tap Drill", "M6 × 1.0 Tap", 5.00, 0.06, 7.0, "Standard 75% thread tap drill"),
        new("ISO Tap Drill", "M8 × 1.25 Tap", 6.80, 0.08, 9.0, "Standard 75% thread tap drill"),
        new("ISO Tap Drill", "M10 × 1.5 Tap", 8.50, 0.08, 11.0, "Standard 75% thread tap drill"),
        new("ISO Tap Drill", "M12 × 1.75 Tap", 10.20, 0.08, 13.0, "Standard 75% thread tap drill"),

        // ISO 273 Metric Clearance Holes (Medium Fit)
        new("ISO Clearance", "M3 Clearance", 3.40, 0.12, 4.5, "ISO 273 medium clearance"),
        new("ISO Clearance", "M4 Clearance", 4.50, 0.12, 5.5, "ISO 273 medium clearance"),
        new("ISO Clearance", "M5 Clearance", 5.50, 0.12, 6.5, "ISO 273 medium clearance"),
        new("ISO Clearance", "M6 Clearance", 6.60, 0.15, 7.5, "ISO 273 medium clearance"),
        new("ISO Clearance", "M8 Clearance", 9.00, 0.15, 10.0, "ISO 273 medium clearance"),
        new("ISO Clearance", "M10 Clearance", 11.00, 0.18, 12.0, "ISO 273 medium clearance"),
        new("ISO Clearance", "M12 Clearance", 13.50, 0.20, 14.5, "ISO 273 medium clearance"),
        new("ISO Clearance", "M16 Clearance", 17.50, 0.25, 18.0, "ISO 273 medium clearance"),

        // Pop Rivets
        new("Blind Rivet", "Ø3.2 Pop Rivet", 3.30, 0.08, 4.5, "DIN 7337 Ø3.2mm rivet"),
        new("Blind Rivet", "Ø4.0 Pop Rivet", 4.10, 0.08, 5.5, "DIN 7337 Ø4.0mm rivet"),
        new("Blind Rivet", "Ø4.8 Pop Rivet", 4.90, 0.08, 6.5, "DIN 7337 Ø4.8mm rivet")
    };

    public static PemHoleReport AnalyzeComponents(string docName, IEnumerable<ScannedComponent> components)
    {
        var report = new PemHoleReport { DocumentName = docName };

        foreach (ScannedComponent c in components.Where(x => x.Category == ComponentCategory.SheetMetal && x.PartDocument is not null))
        {
            try
            {
                PartBendAnalysis analysis = SheetMetalBendAnalyzer.AnalyzePart(c.PartDocument!);
                EvaluatePartHoles(analysis, c.PartNumber, report);
            }
            catch (Exception ex)
            {
                SuiteLogger.Warn($"PEM/Hole analysis skipped for {c.PartName}: {ex.Message}");
            }
        }
        return report;
    }

    /// <summary>Pure evaluator — unit testable without Inventor.</summary>
    public static void EvaluatePartHoles(PartBendAnalysis analysis, string partNumber, PemHoleReport report)
    {
        report.PartsScanned++;
        if (analysis.FlatHoles.Count == 0) return;

        // Group holes by diameter (rounded to 0.05 mm)
        var groups = analysis.FlatHoles
            .Where(h => h.Radius * 2.0 <= 22.0) // Only check fastener/hardware range (<= Ø22mm)
            .GroupBy(h => Math.Round(h.Radius * 2.0 * 20.0) / 20.0);

        foreach (var g in groups)
        {
            double dia = g.Key;
            var holes = g.ToList();
            report.TotalHolesScanned += holes.Count;

            // Find closest bend line center distance for this hole size
            double minBendDist = double.MaxValue;
            foreach (Circle2D h in holes)
            {
                foreach (BendFeatureData b in analysis.Bends)
                {
                    double d = DfmAnalyzer.DistancePointToSegment(h.Center, b.StartMm, b.EndMm);
                    if (d < minBendDist) minBendDist = d;
                }
            }
            if (minBendDist > 1e6) minBendDist = -1;

            var exactMatches = StandardChart
                .Where(s => Math.Abs(s.NominalDiaMm - dia) <= s.TolerancePlusMinusMm)
                .ToList();

            if (exactMatches.Count > 0)
            {
                string matchedNames = string.Join(" / ", exactMatches.Select(m => m.Designation).Distinct());
                double reqEdge = exactMatches.Max(m => m.MinCenterToEdgeMm);
                bool anvilTight = minBendDist >= 0 && minBendDist < reqEdge;

                report.Findings.Add(new HoleValidationFinding
                {
                    PartName = analysis.PartName,
                    PartNumber = partNumber,
                    ThicknessMm = analysis.ThicknessMm,
                    HoleDiameterMm = dia,
                    HoleCount = holes.Count,
                    MatchedStandard = matchedNames,
                    Status = anvilTight ? "WARN" : "OK",
                    MinBendClearanceMm = minBendDist >= 0 ? Math.Round(minBendDist, 1) : -1,
                    Recommendation = anvilTight
                        ? $"Hole center is {minBendDist:0.#}mm from bend (needs >= {reqEdge:0.#}mm for PEM/tool anvil clearance)."
                        : exactMatches[0].Notes
                });
            }
            else
            {
                StandardHoleSpec nearest = StandardChart.OrderBy(s => Math.Abs(s.NominalDiaMm - dia)).First();
                double diff = Math.Abs(nearest.NominalDiaMm - dia);
                report.Findings.Add(new HoleValidationFinding
                {
                    PartName = analysis.PartName,
                    PartNumber = partNumber,
                    ThicknessMm = analysis.ThicknessMm,
                    HoleDiameterMm = dia,
                    HoleCount = holes.Count,
                    MatchedStandard = diff <= 0.6 ? $"Near {nearest.Designation} (Ø{nearest.NominalDiaMm:0.##})" : "Custom / Non-Standard",
                    Status = diff <= 0.6 ? "NON-STANDARD" : "INFO",
                    MinBendClearanceMm = minBendDist >= 0 ? Math.Round(minBendDist, 1) : -1,
                    Recommendation = diff <= 0.6
                        ? $"Verify hole Ø{dia:0.##}mm — did you intend {nearest.Designation} (Ø{nearest.NominalDiaMm:0.##}mm)?"
                        : "Non-fastener feature / custom clearance hole."
                });
            }
        }
    }

    public static void ExportToExcel(PemHoleReport report, string xlsxPath)
    {
        var wb = new SimpleXlsxWorkbook();

        SimpleXlsxSheet s1 = wb.AddSheet("Hole Audit & PEM Map");
        s1.SetHeaders("Status", "Part Number", "Part Name", "Thk (mm)", "Hole Ø (mm)", "Qty", "Matched Hardware / Standard", "Min Bend C/L (mm)", "Notes / Action");
        foreach (HoleValidationFinding f in report.Findings.OrderBy(x => x.Status == "OK" ? 2 : 0).ThenBy(x => x.PartName))
        {
            XlsxRowKind kind = f.Status switch
            {
                "NON-STANDARD" => XlsxRowKind.Error,
                "WARN" => XlsxRowKind.Warning,
                "OK" => XlsxRowKind.Success,
                _ => XlsxRowKind.Normal
            };
            s1.AddStyledRow(kind, f.Status, f.PartNumber, f.PartName, f.ThicknessMm, f.HoleDiameterMm, f.HoleCount,
                f.MatchedStandard, f.MinBendClearanceMm >= 0 ? f.MinBendClearanceMm : null, f.Recommendation);
        }

        SimpleXlsxSheet s2 = wb.AddSheet("PEM & ISO Hole Chart");
        s2.SetHeaders("Category", "Hardware / Size", "Hole Ø (mm)", "Tol (±mm)", "Min C/L to Edge (mm)", "Shop Notes");
        foreach (StandardHoleSpec sp in StandardChart)
        {
            s2.AddRow(sp.Category, sp.Designation, sp.NominalDiaMm, sp.TolerancePlusMinusMm, sp.MinCenterToEdgeMm, sp.Notes);
        }

        wb.Save(xlsxPath);
    }
}
