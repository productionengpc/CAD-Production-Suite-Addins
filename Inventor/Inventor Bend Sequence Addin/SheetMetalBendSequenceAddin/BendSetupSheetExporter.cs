using System.Globalization;
using System.Net;
using System.Text;

namespace SheetMetalBendSequenceAddin;

/// <summary>
/// Exports a self-contained, print-ready Barlow-font HTML Press-Brake Setup Sheet (with embedded SVG
/// 2D Flat Pattern + SVG Step-by-Step 3D Fold Diagrams) as well as a CSV bend sequence table.
/// </summary>
public static class BendSetupSheetExporter
{
    public static string ExportHtmlSetupSheet(
        BendSequencePlan plan,
        BendSequenceSettings settings,
        string outputHtmlPath)
    {
        string? dir = Path.GetDirectoryName(outputHtmlPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        string html = BuildHtmlContent(plan, settings);
        File.WriteAllText(outputHtmlPath, html, Encoding.UTF8);
        return outputHtmlPath;
    }

    public static string ExportCsvBendTable(BendSequencePlan plan, string outputCsvPath)
    {
        string? dir = Path.GetDirectoryName(outputCsvPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var sb = new StringBuilder();
        sb.AppendLine("Step,BendID,Direction,Angle_deg,InnerRadius_mm,BendLength_mm,FlangeLength_mm,VDie_mm,MinSafeFlange_mm,Force_Tons,RequiresFlip,ClearanceRisk,OperatorNote");
        foreach (PredictedBendStep s in plan.Steps)
        {
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "{0},{1},{2},{3:0.#},{4:0.##},{5:0.#},{6:0.#},{7:0.#},{8:0.#},{9:0.##},{10},{11},\"{12}\"",
                s.StepNumber,
                s.BendId,
                s.Bend.Direction == BendDirection.Up ? "UP" : "DOWN",
                s.Bend.AngleDeg,
                s.Bend.InnerRadiusMm,
                s.Bend.LengthMm,
                s.FlangeLengthMm,
                s.RecommendedVDieMm,
                s.MinSafeFlangeMm,
                s.EstimatedTonnageMetricTons,
                s.RequiresPartFlip ? "YES" : "NO",
                s.HasClearanceRisk ? "YES" : "NO",
                s.OperatorNote.Replace("\"", "\"\"")));
        }

        File.WriteAllText(outputCsvPath, sb.ToString(), Encoding.UTF8);
        return outputCsvPath;
    }

    public static string BuildHtmlContent(BendSequencePlan plan, BendSequenceSettings settings)
    {
        PartBendAnalysis p = plan.Part;
        string font = string.IsNullOrWhiteSpace(settings.FontFamilyName) ? "Barlow" : settings.FontFamilyName;
        string flatSvg = BuildFlatPatternSvg(plan, 640, 340);

        var sb = new StringBuilder(16384);
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"en\">");
        sb.AppendLine("<head>");
        sb.AppendLine("<meta charset=\"utf-8\" />");
        sb.AppendLine($"<title>{Esc(p.PartName)} — Press-Brake Bend Setup Sheet</title>");
        sb.AppendLine("<style>");
        sb.AppendLine($"  * {{ box-sizing: border-box; font-family: '{Esc(font)}', 'Segoe UI', sans-serif; }}");
        sb.AppendLine("  body { margin: 0; padding: 20px; background: #f4f6f9; color: #1a2230; }");
        sb.AppendLine("  .sheet { max-width: 1120px; margin: 0 auto; background: #ffffff; border: 1.5px solid #cbd5e1; border-radius: 6px; padding: 22px 26px; }");
        sb.AppendLine("  .header { display: flex; justify-content: space-between; align-items: flex-end; border-bottom: 2.5px solid #1e3a5f; padding-bottom: 10px; margin-bottom: 16px; }");
        sb.AppendLine("  .header h1 { margin: 0; font-size: 22px; letter-spacing: 0.4px; color: #142a46; }");
        sb.AppendLine("  .header .sub { font-size: 13px; color: #475569; margin-top: 3px; }");
        sb.AppendLine("  .badge-bar { display: grid; grid-template-columns: repeat(6, 1fr); gap: 10px; margin-bottom: 16px; }");
        sb.AppendLine("  .kpi { background: #f8fafc; border: 1px solid #dbe2ea; border-radius: 5px; padding: 8px 10px; }");
        sb.AppendLine("  .kpi .k { font-size: 11px; text-transform: uppercase; color: #64748b; font-weight: 600; }");
        sb.AppendLine("  .kpi .v { font-size: 16px; font-weight: 700; color: #0f172a; margin-top: 2px; }");
        sb.AppendLine("  .two-col { display: grid; grid-template-columns: 1.25fr 1fr; gap: 18px; margin-bottom: 18px; align-items: start; }");
        sb.AppendLine("  .card { border: 1px solid #d5dde7; border-radius: 5px; padding: 12px; background: #fff; }");
        sb.AppendLine("  .card h2 { margin: 0 0 8px 0; font-size: 14px; text-transform: uppercase; letter-spacing: 0.5px; color: #1e3a5f; border-bottom: 1px solid #e2e8f0; padding-bottom: 5px; }");
        sb.AppendLine("  table { width: 100%; border-collapse: collapse; font-size: 12.5px; }");
        sb.AppendLine("  th { background: #1e3a5f; color: #fff; padding: 7px 6px; text-align: left; font-weight: 600; }");
        sb.AppendLine("  td { padding: 6px; border-bottom: 1px solid #e2e8f0; }");
        sb.AppendLine("  tr:nth-child(even) td { background: #f8fafc; }");
        sb.AppendLine("  .dir-up { color: #1262bc; font-weight: 700; }");
        sb.AppendLine("  .dir-dn { color: #c43030; font-weight: 700; }");
        sb.AppendLine("  .warn-row td { background: #fff7e6 !important; }");
        sb.AppendLine("  .warn-box { background: #fff7ed; border-left: 4px solid #ea580c; padding: 8px 12px; margin-bottom: 14px; font-size: 12.5px; }");
        sb.AppendLine("  .warn-crit { background: #fef2f2; border-left-color: #dc2626; }");
        sb.AppendLine("  .stages-grid { display: grid; grid-template-columns: repeat(4, 1fr); gap: 10px; margin-top: 10px; }");
        sb.AppendLine("  .stage-card { border: 1px solid #cbd5e1; border-radius: 5px; padding: 6px; text-align: center; background: #fbfdff; page-break-inside: avoid; }");
        sb.AppendLine("  .stage-title { font-size: 11px; font-weight: 700; color: #1e3a5f; margin-bottom: 4px; }");
        sb.AppendLine("  .footer { display: grid; grid-template-columns: 2fr 1fr 1fr; gap: 14px; margin-top: 18px; border-top: 1.5px solid #cbd5e1; padding-top: 10px; font-size: 12px; color: #475569; }");
        sb.AppendLine("  .sign-box { border: 1px dashed #94a3b8; border-radius: 4px; padding: 8px; height: 48px; font-size: 11px; }");
        sb.AppendLine("  @media print { body { background: #fff; padding: 0; } .sheet { border: none; padding: 6px; } }");
        sb.AppendLine("</style>");
        sb.AppendLine("</head>");
        sb.AppendLine("<body>");
        sb.AppendLine("<div class=\"sheet\">");

        // Header
        sb.AppendLine("<div class=\"header\">");
        sb.AppendLine("  <div>");
        sb.AppendLine($"    <h1>PRESS-BRAKE BEND SETUP SHEET — {Esc(p.PartName)}</h1>");
        sb.AppendLine($"    <div class=\"sub\">Part No: <b>{Esc(p.PartNumber)}</b> &nbsp;|&nbsp; Material: <b>{Esc(p.MaterialName)}</b> ({plan.MaterialUtsMpa:0} MPa) &nbsp;|&nbsp; Tolerance: <b>{Esc(settings.GeneralToleranceStandard)}</b> &nbsp;|&nbsp; Finish: <b>{Esc(settings.SurfaceFinish)}</b></div>");
        sb.AppendLine("  </div>");
        sb.AppendLine($"  <div style=\"text-align:right;font-size:12px;color:#475569;\">Generated: {DateTime.Now:yyyy-MM-dd HH:mm}<br/>SheetMetalBendSequenceAddin</div>");
        sb.AppendLine("</div>");

        // KPI Tooling Summary Strip
        sb.AppendLine("<div class=\"badge-bar\">");
        AppendKpi(sb, "Thickness", string.Format(CultureInfo.InvariantCulture, "{0:0.###} mm", p.ThicknessMm));
        AppendKpi(sb, "Flat Blank", string.Format(CultureInfo.InvariantCulture, "{0:0.#} × {1:0.#} mm", p.FlatWidthMm, p.FlatHeightMm));
        AppendKpi(sb, "Bends / Steps", $"{plan.Steps.Count} / {plan.TotalOperationSteps} ops");
        AppendKpi(sb, "Primary V-Die", string.Format(CultureInfo.InvariantCulture, "V{0:0.#} mm", plan.RecommendedPrimaryVDieMm));
        AppendKpi(sb, "Max Force", string.Format(CultureInfo.InvariantCulture, "{0:0.#} tons", plan.MaxStepTonnageMetricTons));
        AppendKpi(sb, "Min Machine", string.Format(CultureInfo.InvariantCulture, "{0:0} ton brake", plan.RecommendedPressBrakeCapacityTons));
        sb.AppendLine("</div>");

        // Warnings
        if (plan.Warnings.Count > 0)
        {
            bool hasCrit = plan.Warnings.Any(w => w.Severity == BendWarningSeverity.Critical);
            sb.AppendLine($"<div class=\"warn-box {(hasCrit ? "warn-crit" : "")}\"><b>Fabrication Advisories ({plan.Warnings.Count}):</b><ul style=\"margin:4px 0 0 18px;padding:0;\">");
            foreach (BendWarning w in plan.Warnings)
            {
                sb.AppendLine($"<li>[{w.Severity}] {Esc(w.Message)}</li>");
            }
            sb.AppendLine("</ul></div>");
        }

        // Flat Pattern SVG + Machine Specs
        sb.AppendLine("<div class=\"two-col\">");
        sb.AppendLine("  <div class=\"card\">");
        sb.AppendLine("    <h2>Flat Pattern Bend Map (Blue = UP, Red = DOWN)</h2>");
        sb.AppendLine(flatSvg);
        sb.AppendLine("  </div>");
        sb.AppendLine("  <div class=\"card\">");
        sb.AppendLine("    <h2>Press-Brake Tooling &amp; Process Summary</h2>");
        sb.AppendLine("    <table>");
        AppendSpecRow(sb, "Material / UTS", $"{p.MaterialName} ({plan.MaterialUtsMpa:0} MPa)");
        AppendSpecRow(sb, "Sheet Thickness", string.Format(CultureInfo.InvariantCulture, "{0:0.###} mm", p.ThicknessMm));
        AppendSpecRow(sb, "Unfold Rule / K-Factor", $"{p.SheetMetalRuleName} (K = {p.KFactor:0.###})");
        AppendSpecRow(sb, "Flat Blank Extents", string.Format(CultureInfo.InvariantCulture, "{0:0.#} × {1:0.#} mm", p.FlatWidthMm, p.FlatHeightMm));
        AppendSpecRow(sb, "Folded Box Extents", string.Format(CultureInfo.InvariantCulture, "{0:0.#} × {1:0.#} × {2:0.#} mm", p.FoldedLengthMm, p.FoldedWidthMm, p.FoldedHeightMm));
        AppendSpecRow(sb, "Estimated Mass", string.Format(CultureInfo.InvariantCulture, "{0:0.###} kg", p.MassKg));
        AppendSpecRow(sb, "Recommended V-Die", string.Format(CultureInfo.InvariantCulture, "V{0:0.#} mm (Min Flange ~{1:0.#} mm)", plan.RecommendedPrimaryVDieMm, BendSequencePredictor.ComputeMinSafeFlangeMm(plan.RecommendedPrimaryVDieMm, 90, p.ThicknessMm)));
        AppendSpecRow(sb, "Estimated Part Flips", plan.EstimatedPartFlips.ToString(CultureInfo.InvariantCulture));
        AppendSpecRow(sb, "Surface Finish", settings.SurfaceFinish);
        sb.AppendLine("    </table>");
        sb.AppendLine("  </div>");
        sb.AppendLine("</div>");

        // Bend Sequence Table
        sb.AppendLine("<div class=\"card\" style=\"margin-bottom:16px;\">");
        sb.AppendLine("  <h2>Bend Sequence Operation Table (Step 1 to N)</h2>");
        sb.AppendLine("  <table>");
        sb.AppendLine("    <thead><tr><th>Step</th><th>ID</th><th>Dir</th><th>Angle</th><th>Radius</th><th>Length (mm)</th><th>Flange (mm)</th><th>V-Die</th><th>Force (t)</th><th>Operator Note</th></tr></thead>");
        sb.AppendLine("    <tbody>");
        foreach (PredictedBendStep s in plan.Steps)
        {
            string rowCls = (s.HasShortFlangeWarning || s.HasClearanceRisk || s.HasGeometricPunchCollision) ? " class=\"warn-row\"" : "";
            string dirCls = s.Bend.Direction == BendDirection.Up ? "dir-up" : "dir-dn";
            string dirTxt = s.Bend.Direction == BendDirection.Up ? "UP" : "DOWN";
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "      <tr{0}><td><b>{1}</b></td><td>{2}</td><td class=\"{3}\">{4}</td><td>{5:0.#}°</td><td>R{6:0.##}</td><td>{7:0.#}</td><td>{8:0.#}</td><td>V{9:0.#}</td><td>{10:0.#}</td><td>{11}</td></tr>",
                rowCls, s.StepNumber, Esc(s.BendId), dirCls, dirTxt,
                s.Bend.AngleDeg, s.Bend.InnerRadiusMm, s.Bend.LengthMm, s.FlangeLengthMm,
                s.RecommendedVDieMm, s.EstimatedTonnageMetricTons, Esc(s.OperatorNote)));
        }
        sb.AppendLine("    </tbody>");
        sb.AppendLine("  </table>");
        sb.AppendLine("</div>");

        // Step-by-Step 3D Fold Progression Diagrams
        if (plan.SimulationStages.Count > 0)
        {
            sb.AppendLine("<div class=\"card\">");
            sb.AppendLine("  <h2>Step-by-Step Visual Fold Sequence (Stage 0 = Flat to Final Formed Part)</h2>");
            sb.AppendLine("  <div class=\"stages-grid\">");
            foreach (FoldStage3D st in plan.SimulationStages)
            {
                sb.AppendLine("    <div class=\"stage-card\">");
                sb.AppendLine($"      <div class=\"stage-title\">{Esc(st.StageTitle)}</div>");
                sb.AppendLine(BuildStage3DSvg(st, plan.BasePlateId, 240, 155));
                sb.AppendLine("    </div>");
            }
            sb.AppendLine("  </div>");
            sb.AppendLine("</div>");
        }

        // Footer + Operator Sign-off
        sb.AppendLine("<div class=\"footer\">");
        sb.AppendLine($"  <div><b>General Notes:</b> All dimensions in mm. Linear tolerances {Esc(settings.GeneralToleranceStandard)}, bend angles ±1.0°. Deburr all laser edges prior to forming. Verify first-article angle and flange dimensions after Step 1.</div>");
        sb.AppendLine("  <div class=\"sign-box\"><b>Press-Brake Operator:</b><br/>Sign / Date:</div>");
        sb.AppendLine("  <div class=\"sign-box\"><b>First-Article QC Check:</b><br/>Pass / Sign:</div>");
        sb.AppendLine("</div>");

        sb.AppendLine("</div>");
        sb.AppendLine("</body>");
        sb.AppendLine("</html>");
        return sb.ToString();
    }

    private static void AppendKpi(StringBuilder sb, string label, string value)
    {
        sb.AppendLine($"  <div class=\"kpi\"><div class=\"k\">{Esc(label)}</div><div class=\"v\">{Esc(value)}</div></div>");
    }

    private static void AppendSpecRow(StringBuilder sb, string k, string v)
    {
        sb.AppendLine($"      <tr><td style=\"color:#475569;font-weight:600;width:44%;\">{Esc(k)}</td><td>{Esc(v)}</td></tr>");
    }

    private static string BuildFlatPatternSvg(BendSequencePlan plan, int width, int height)
    {
        PartBendAnalysis p = plan.Part;
        double spanW = Math.Max(10.0, p.FlatWidthMm);
        double spanH = Math.Max(10.0, p.FlatHeightMm);
        double pad = 28.0;
        double scale = Math.Min((width - pad * 2) / spanW, (height - pad * 2) / spanH);
        double midX = (p.FlatMinXMm + p.FlatMaxXMm) * 0.5;
        double midY = (p.FlatMinYMm + p.FlatMaxYMm) * 0.5;
        double cx = width * 0.5;
        double cy = height * 0.5;

        double SX(double x) => cx + (x - midX) * scale;
        double SY(double y) => cy - (y - midY) * scale;

        var svg = new StringBuilder();
        svg.AppendLine(string.Format(CultureInfo.InvariantCulture,
            "<svg viewBox=\"0 0 {0} {1}\" width=\"100%\" style=\"background:#0f172a;border-radius:4px;display:block;\">", width, height));

        // Plates
        if (plan.SimulationStages.Count > 0)
        {
            foreach (var kvp in plan.SimulationStages[0].PlatePolygons3D)
            {
                if (kvp.Value.Count < 3) continue;
                string pts = string.Join(" ", kvp.Value.Select(pt =>
                    string.Format(CultureInfo.InvariantCulture, "{0:0.#},{1:0.#}", SX(pt.X), SY(pt.Y))));
                string fill = kvp.Key == plan.BasePlateId ? "rgba(56,139,220,0.38)" : "rgba(148,163,184,0.22)";
                svg.AppendLine($"  <polygon points=\"{pts}\" fill=\"{fill}\" stroke=\"#cbd5e1\" stroke-width=\"1.2\" />");
            }
        }

        // Outer edges
        foreach (Segment2D seg in p.FlatOuterEdges)
        {
            svg.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  <line x1=\"{0:0.#}\" y1=\"{1:0.#}\" x2=\"{2:0.#}\" y2=\"{3:0.#}\" stroke=\"#f1f5f9\" stroke-width=\"1.6\" />",
                SX(seg.Start.X), SY(seg.Start.Y), SX(seg.End.X), SY(seg.End.Y)));
        }

        // Holes
        foreach (Circle2D h in p.FlatHoles)
        {
            svg.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  <circle cx=\"{0:0.#}\" cy=\"{1:0.#}\" r=\"{2:0.#}\" fill=\"#0f172a\" stroke=\"#94a3b8\" stroke-width=\"1.1\" />",
                SX(h.Center.X), SY(h.Center.Y), Math.Max(2.0, h.Radius * scale)));
        }

        // Bend lines & numbered step pills
        foreach (PredictedBendStep step in plan.Steps)
        {
            double x1 = SX(step.Bend.StartMm.X), y1 = SY(step.Bend.StartMm.Y);
            double x2 = SX(step.Bend.EndMm.X), y2 = SY(step.Bend.EndMm.Y);
            double mx = (x1 + x2) * 0.5, my = (y1 + y2) * 0.5;
            string col = step.Bend.Direction == BendDirection.Up ? "#38bdf8" : "#f87171";

            svg.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  <line x1=\"{0:0.#}\" y1=\"{1:0.#}\" x2=\"{2:0.#}\" y2=\"{3:0.#}\" stroke=\"{4}\" stroke-width=\"2.2\" stroke-dasharray=\"6,4\" />",
                x1, y1, x2, y2, col));
            svg.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  <circle cx=\"{0:0.#}\" cy=\"{1:0.#}\" r=\"10\" fill=\"{2}\" stroke=\"#0f172a\" stroke-width=\"1.5\" />",
                mx, my, col));
            svg.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  <text x=\"{0:0.#}\" y=\"{1:0.#}\" text-anchor=\"middle\" dominant-baseline=\"central\" font-size=\"11\" font-weight=\"700\" fill=\"#0f172a\">{2}</text>",
                mx, my, step.StepNumber));
        }

        svg.AppendLine("</svg>");
        return svg.ToString();
    }

    private static string BuildStage3DSvg(FoldStage3D stage, int basePlateId, int width, int height)
    {
        var allPts = stage.PlatePolygons3D.Values.SelectMany(v => v).ToList();
        if (allPts.Count == 0) return "";

        double minX = allPts.Min(p => p.X), maxX = allPts.Max(p => p.X);
        double minY = allPts.Min(p => p.Y), maxY = allPts.Max(p => p.Y);
        double minZ = allPts.Min(p => p.Z), maxZ = allPts.Max(p => p.Z);

        var center = new Point3D((minX + maxX) * 0.5, (minY + maxY) * 0.5, (minZ + maxZ) * 0.5);
        double radius = Math.Max(15.0, Math.Sqrt(
            Math.Pow(maxX - minX, 2) + Math.Pow(maxY - minY, 2) + Math.Pow(maxZ - minZ, 2)) * 0.55);

        double scale = Math.Min(width, height) * 0.42 / radius;
        double cx = width * 0.5;
        double cy = height * 0.54;

        const double yaw = 0.65;
        const double pitch = 0.58;
        double cyaw = Math.Cos(yaw), syaw = Math.Sin(yaw);
        double cpitch = Math.Cos(pitch), spitch = Math.Sin(pitch);

        Point3D ToCam(Point3D p)
        {
            Point3D d = p - center;
            double x1 = d.X * cyaw - d.Y * syaw;
            double y1 = d.X * syaw + d.Y * cyaw;
            double z1 = d.Z;
            return new Point3D(x1, y1 * cpitch - z1 * spitch, y1 * spitch + z1 * cpitch);
        }

        (double X, double Y) Proj(Point3D cam) => (cx + cam.X * scale, cy - cam.Z * scale);

        var light = new Point3D(0.4, -0.5, 0.77).Normalized();
        var sorted = new List<(int Id, double Depth, string Pts, string Fill)>();

        foreach (var kvp in stage.PlatePolygons3D)
        {
            if (kvp.Value.Count < 3) continue;
            var camPts = kvp.Value.Select(ToCam).ToList();
            double avgDepth = camPts.Average(p => p.Y);
            Point3D n = Point3D.Cross(camPts[1] - camPts[0], camPts[2] - camPts[0]).Normalized();
            double shade = 0.52 + 0.48 * Math.Abs(Point3D.Dot(n, light));
            bool isBase = kvp.Key == basePlateId;
            int r = (int)Math.Clamp((isBase ? 72 : 148) * shade, 30, 235);
            int g = (int)Math.Clamp((isBase ? 138 : 176) * shade, 40, 240);
            int b = (int)Math.Clamp((isBase ? 212 : 208) * shade, 55, 245);

            string pts = string.Join(" ", camPts.Select(cp =>
            {
                var pr = Proj(cp);
                return string.Format(CultureInfo.InvariantCulture, "{0:0.#},{1:0.#}", pr.X, pr.Y);
            }));
            sorted.Add((kvp.Key, avgDepth, pts, $"rgb({r},{g},{b})"));
        }

        var svg = new StringBuilder();
        svg.AppendLine(string.Format(CultureInfo.InvariantCulture,
            "<svg viewBox=\"0 0 {0} {1}\" width=\"100%\" style=\"background:#131a26;border-radius:4px;display:block;\">", width, height));

        foreach (var poly in sorted.OrderByDescending(x => x.Depth))
        {
            svg.AppendLine($"  <polygon points=\"{poly.Pts}\" fill=\"{poly.Fill}\" stroke=\"#1e293b\" stroke-width=\"1.1\" />");
        }

        var active = new HashSet<int>(stage.ActiveStepIndices);
        foreach (var kvp in stage.BendLines3D)
        {
            var p1 = Proj(ToCam(kvp.Value.Start));
            var p2 = Proj(ToCam(kvp.Value.End));
            bool isAct = active.Contains(kvp.Key);
            svg.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  <line x1=\"{0:0.#}\" y1=\"{1:0.#}\" x2=\"{2:0.#}\" y2=\"{3:0.#}\" stroke=\"{4}\" stroke-width=\"{5}\" />",
                p1.X, p1.Y, p2.X, p2.Y, isAct ? "#fbbf24" : "rgba(255,255,255,0.45)", isAct ? "2.6" : "0.9"));
        }

        svg.AppendLine("</svg>");
        return svg.ToString();
    }

    private static string Esc(string s) => WebUtility.HtmlEncode(s ?? "");
}
