using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SolidWorksProductionSuite.Core;

namespace SolidWorksProductionSuite.Modules
{
    public sealed class BendStepPlan
    {
        public int SequenceNo { get; set; }
        public string BendName { get; set; } = "";
        public string Direction { get; set; } = "UP";
        public double AngleDeg { get; set; }
        public double RadiusMm { get; set; }
        public double BendLengthMm { get; set; }
        public double VDieMm { get; set; }
        public double TonnageTons { get; set; }
        public string OperatorNote { get; set; } = "";
    }

    public sealed class PartBendSetup
    {
        public string PartNumber { get; set; } = "";
        public string Material { get; set; } = "";
        public double ThicknessMm { get; set; }
        public double PrimaryVDieMm { get; set; }
        public double MaxTonnageTons { get; set; }
        public List<BendStepPlan> Steps { get; set; } = new List<BendStepPlan>();
    }

    /// <summary>
    /// Press-Brake Bend Sequence Predictor & Barlow Setup Sheet Exporter (HTML + Excel).
    /// </summary>
    public static class BendSetupModule
    {
        public static PartBendSetup BuildPartBendPlan(SwComponentRecord rec)
        {
            double vDie = SuiteHelper.RecommendVDieMm(rec.ThicknessMm > 0 ? rec.ThicknessMm : 2.0);
            var ordered = rec.Bends
                .OrderBy(b => b.FlangeLengthMm)       // Short/inner flanges first to prevent die collision
                .ThenBy(b => b.BendLengthMm)
                .ThenBy(b => b.Direction == "UP" ? 0 : 1)
                .ToList();

            var plan = new PartBendSetup
            {
                PartNumber = rec.PartNumber,
                Material = rec.Material,
                ThicknessMm = rec.ThicknessMm,
                PrimaryVDieMm = vDie
            };

            int seq = 1;
            foreach (var b in ordered)
            {
                double tons = SuiteHelper.CalculateAirBendingTonnage(rec.ThicknessMm, b.BendLengthMm, vDie, rec.Material);
                plan.Steps.Add(new BendStepPlan
                {
                    SequenceNo = seq++,
                    BendName = string.IsNullOrWhiteSpace(b.Name) ? $"Bend {seq - 1}" : b.Name,
                    Direction = b.Direction,
                    AngleDeg = b.AngleDeg,
                    RadiusMm = b.RadiusMm,
                    BendLengthMm = b.BendLengthMm,
                    VDieMm = vDie,
                    TonnageTons = tons,
                    OperatorNote = b.Direction == "DOWN" ? "Flip part (DOWN bend)" : "Standard UP bend"
                });
            }

            plan.MaxTonnageTons = plan.Steps.Count > 0 ? plan.Steps.Max(s => s.TonnageTons) : 0.0;
            return plan;
        }

        public static int ExportBendSetupSheets(string docName, List<SwComponentRecord> records, string htmlPath, string xlsxPath)
        {
            var bentParts = records.Where(r => r.Category == PartCategory.SheetMetal && r.Bends.Count > 0).ToList();
            var sb = new StringBuilder();
            var xlsx = new SimpleXlsxWriter();
            var ws = xlsx.AddSheet("Bend Setup Plan",
                new[] { "Part Number", "Material", "Thk (mm)", "Step #", "Bend Feature", "Dir", "Angle (deg)", "Radius (mm)", "Length (mm)", "V-Die (mm)", "Force (t)", "Operator Note" },
                new double[] { 20, 18, 10, 8, 18, 8, 12, 12, 12, 11, 10, 26 });

            double totalMaxT = 0;
            int totalBends = 0;
            foreach (var part in bentParts)
            {
                PartBendSetup plan = BuildPartBendPlan(part);
                if (plan.MaxTonnageTons > totalMaxT) totalMaxT = plan.MaxTonnageTons;
                totalBends += plan.Steps.Count;

                sb.Append($"<h2>{SuiteHelper.HtmlEscape(plan.PartNumber)} &mdash; {SuiteHelper.HtmlEscape(plan.Material)} {plan.ThicknessMm:0.##} mm (V{plan.PrimaryVDieMm:0.#} Die, Max {plan.MaxTonnageTons:0.1}t)</h2>");
                sb.Append("<table><tr><th>Step</th><th>Bend</th><th>Dir</th><th>Angle</th><th>Radius</th><th>Bend Length</th><th>V-Die</th><th>Tonnage</th><th>Note</th></tr>");
                foreach (var st in plan.Steps)
                {
                    sb.Append($"<tr><td><b>{st.SequenceNo}</b></td><td>{SuiteHelper.HtmlEscape(st.BendName)}</td><td>{st.Direction}</td><td>{st.AngleDeg:0.#}&deg;</td><td>R{st.RadiusMm:0.##}</td><td>{st.BendLengthMm:0.#} mm</td><td>V{st.VDieMm:0.#}</td><td>{st.TonnageTons:0.1} t</td><td>{SuiteHelper.HtmlEscape(st.OperatorNote)}</td></tr>");
                    ws.Rows.Add(new List<object> { plan.PartNumber, plan.Material, Math.Round(plan.ThicknessMm, 2), st.SequenceNo, st.BendName, st.Direction, Math.Round(st.AngleDeg, 1), Math.Round(st.RadiusMm, 2), Math.Round(st.BendLengthMm, 1), st.VDieMm, Math.Round(st.TonnageTons, 2), st.OperatorNote });
                }
                sb.Append("</table>");
            }

            if (bentParts.Count == 0)
                sb.Append("<p>No bent sheet-metal parts detected in active SOLIDWORKS document.</p>");

            string kpis = $"<div class='kpi-grid'>" +
                          $"<div class='kpi'><div class='v'>{bentParts.Count}</div><div class='l'>Bent Sheet-Metal Parts</div></div>" +
                          $"<div class='kpi'><div class='v'>{totalBends}</div><div class='l'>Total Bend Steps</div></div>" +
                          $"<div class='kpi'><div class='v'>{totalMaxT:0.1} t</div><div class='l'>Peak Air-Bending Force</div></div></div>";

            File.WriteAllText(htmlPath, SwReportUi.WrapBarlowHtml($"Press-Brake Bend Setup Sheets — {docName}", "SOLIDWORKS Design & Production Suite (Barlow)", kpis + sb));
            xlsx.Save(xlsxPath);
            return bentParts.Count;
        }
    }
}
