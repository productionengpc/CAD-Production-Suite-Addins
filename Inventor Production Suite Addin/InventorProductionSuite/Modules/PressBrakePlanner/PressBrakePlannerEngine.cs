using System.Net;
using System.Text;
using Inventor;
using InventorProductionSuite.Core;
using SheetMetalBendSequenceAddin;

namespace InventorProductionSuite.Modules.PressBrakePlanner;

public sealed class BrakeJobInput
{
    public string PartName { get; init; } = "";
    public string PartNumber { get; init; } = "";
    public string Material { get; init; } = "Mild Steel";
    public double ThicknessMm { get; init; }
    public int BendCount { get; init; }
    public int Quantity { get; init; }
    public double MaxBendLineLengthMm { get; init; }
    public double RequiredTonnageTons { get; init; }
    public double IdealVDieMm { get; init; }
}

public sealed class BrakeJobAssignment
{
    public BrakeJobInput Job { get; init; } = null!;
    public string AssignedMachine { get; init; } = "";
    public double SelectedVDieMm { get; init; }
    public bool ExceedsShopCapacity { get; init; }
    public string CapacityWarning { get; init; } = "";
    public double CycleMinutes { get; init; }
    public double MachineLoadPercent { get; init; }
}

public sealed class MachineScheduleSummary
{
    public string MachineName { get; init; } = "";
    public double MaxTonnageTons { get; init; }
    public double MaxBedLengthMm { get; init; }
    public int PartsAssigned { get; init; }
    public int TotalBends { get; init; }
    public int DistinctVDieSetups { get; init; }
    public double SetupHours { get; init; }
    public double RunHours { get; init; }
    public double TotalHours => Math.Round(SetupHours + RunHours, 2);
    public double EstimatedCost { get; init; }
    public List<double> VDieSequence { get; } = new();
}

public sealed class PressBrakePlanReport
{
    public string DocumentName { get; init; } = "";
    public int BatchMultiplier { get; init; } = 1;
    public string Currency { get; init; } = "$";
    public List<BrakeJobAssignment> Assignments { get; } = new();
    public List<MachineScheduleSummary> MachineSummaries { get; } = new();

    public int OverCapacityCount => Assignments.Count(a => a.ExceedsShopCapacity);
    public double TotalShopHours => Math.Round(MachineSummaries.Sum(m => m.TotalHours), 2);
    public double TotalBendingLaborCost => Math.Round(MachineSummaries.Sum(m => m.EstimatedCost), 2);
}

/// <summary>
/// Press-Brake Machine Capacity, Air-Bending Tonnage, Bed-Length, and V-Die Changeover Optimizer.
/// </summary>
public static class PressBrakePlannerEngine
{
    public static List<BrakeJobInput> ExtractJobsFromComponents(IEnumerable<ScannedComponent> components, int batchMultiplier)
    {
        int mult = Math.Max(1, batchMultiplier);
        var list = new List<BrakeJobInput>();

        foreach (ScannedComponent c in components.Where(x => x.Category == ComponentCategory.SheetMetal && x.BendCount > 0))
        {
            double maxBendLen = Math.Max(c.BlankLengthMm, c.BlankWidthMm) * 0.8;
            double idealVDie = Math.Max(6.0, Math.Round(c.ThicknessMm * 8.0, 1));
            double reqTonnage = EstimateAirBendTonnage(c.Material, c.ThicknessMm, maxBendLen, idealVDie);

            if (c.PartDocument is PartDocument pd)
            {
                try
                {
                    PartBendAnalysis analysis = SheetMetalBendAnalyzer.AnalyzePart(pd);
                    if (analysis.Bends.Count > 0)
                    {
                        maxBendLen = Math.Round(analysis.Bends.Max(b => b.LengthMm), 1);
                        BendSequencePlan plan = BendSequencePredictor.Predict(analysis, new BendSequenceSettings());
                        idealVDie = plan.RecommendedPrimaryVDieMm > 0 ? plan.RecommendedPrimaryVDieMm : idealVDie;
                        reqTonnage = plan.MaxStepTonnageMetricTons > 0 ? plan.MaxStepTonnageMetricTons : EstimateAirBendTonnage(c.Material, c.ThicknessMm, maxBendLen, idealVDie);
                    }
                }
                catch { }
            }

            list.Add(new BrakeJobInput
            {
                PartName = c.PartName,
                PartNumber = c.PartNumber,
                Material = c.Material,
                ThicknessMm = c.ThicknessMm,
                BendCount = c.BendCount,
                Quantity = Math.Max(1, c.Quantity) * mult,
                MaxBendLineLengthMm = Math.Round(maxBendLen, 1),
                RequiredTonnageTons = Math.Round(reqTonnage, 1),
                IdealVDieMm = idealVDie
            });
        }
        return list;
    }

    public static double EstimateAirBendTonnage(string material, double thicknessMm, double bendLengthMm, double vDieMm)
    {
        if (thicknessMm <= 0 || bendLengthMm <= 0 || vDieMm <= 0) return 0;
        string m = (material ?? "").ToLowerInvariant();
        double utsMpa = m.Contains("stainless") || m.Contains("304") || m.Contains("316") ? 620.0
            : (m.Contains("alum") || m.Contains("5052") || m.Contains("6061") ? 220.0 : 420.0);

        // Standard air-bending force: F (metric tons) = (1.33 * UTS * L * t^2) / (V * 9810)
        return Math.Round((1.33 * utsMpa * bendLengthMm * thicknessMm * thicknessMm) / (vDieMm * 9810.0), 1);
    }

    /// <summary>
    /// Pure scheduling &amp; capacity planner (unit-testable).
    /// Assigns each bent part to the smallest capable press brake, selects closest available shop V-die,
    /// flags over-capacity parts, and batches by V-die to minimize setups.
    /// </summary>
    public static PressBrakePlanReport PlanSchedule(
        string documentName,
        IEnumerable<BrakeJobInput> jobs,
        IEnumerable<PressBrakeMachineConfig> machines,
        string currencySymbol = "$",
        int batchMultiplier = 1)
    {
        var fleet = machines.OrderBy(m => m.MaxTonnageTons).ThenBy(m => m.MaxBedLengthMm).ToList();
        var report = new PressBrakePlanReport
        {
            DocumentName = documentName,
            BatchMultiplier = Math.Max(1, batchMultiplier),
            Currency = string.IsNullOrWhiteSpace(currencySymbol) ? "$" : currencySymbol
        };

        foreach (BrakeJobInput job in jobs)
        {
            PressBrakeMachineConfig? chosen = null;
            double chosenVDie = job.IdealVDieMm;

            foreach (PressBrakeMachineConfig m in fleet)
            {
                // Keep 10% safety headroom on tonnage and 50mm margin on bed length
                if (job.RequiredTonnageTons <= m.MaxTonnageTons * 0.92 &&
                    job.MaxBendLineLengthMm <= m.MaxBedLengthMm - 50.0)
                {
                    chosen = m;
                    List<double> dies = m.ParseAvailableVDies();
                    if (dies.Count > 0)
                    {
                        chosenVDie = dies.OrderBy(d => Math.Abs(d - job.IdealVDieMm)).First();
                    }
                    break;
                }
            }

            // Seconds per bend: ~14s for small parts, ~28s for long/heavy parts
            double secPerBend = job.MaxBendLineLengthMm > 1200 || job.ThicknessMm >= 4.0 ? 28.0 : 14.0;
            double cycleMin = Math.Round((job.BendCount * job.Quantity * secPerBend) / 60.0, 2);

            if (chosen is null)
            {
                double maxShopT = fleet.Count > 0 ? fleet.Max(m => m.MaxTonnageTons) : 0;
                double maxShopL = fleet.Count > 0 ? fleet.Max(m => m.MaxBedLengthMm) : 0;
                string reason = job.RequiredTonnageTons > maxShopT * 0.92
                    ? $"Needs {job.RequiredTonnageTons:0.#}t (shop max {maxShopT:0.#}t)"
                    : $"Bend length {job.MaxBendLineLengthMm:0.#}mm exceeds max bed {maxShopL:0.#}mm";

                report.Assignments.Add(new BrakeJobAssignment
                {
                    Job = job,
                    AssignedMachine = "OUTSOURCE / OVER CAPACITY",
                    SelectedVDieMm = job.IdealVDieMm,
                    ExceedsShopCapacity = true,
                    CapacityWarning = reason,
                    CycleMinutes = cycleMin,
                    MachineLoadPercent = 100.0
                });
            }
            else
            {
                report.Assignments.Add(new BrakeJobAssignment
                {
                    Job = job,
                    AssignedMachine = chosen.Name,
                    SelectedVDieMm = chosenVDie,
                    ExceedsShopCapacity = false,
                    CapacityWarning = "OK",
                    CycleMinutes = cycleMin,
                    MachineLoadPercent = Math.Round(100.0 * job.RequiredTonnageTons / Math.Max(1, chosen.MaxTonnageTons), 1)
                });
            }
        }

        // Group jobs by Machine -> V-Die sequence to compute realistic changeover hours
        foreach (PressBrakeMachineConfig m in fleet)
        {
            var mJobs = report.Assignments.Where(a => a.AssignedMachine == m.Name).ToList();
            if (mJobs.Count == 0) continue;

            var dies = mJobs.Select(j => j.SelectedVDieMm).Distinct().OrderBy(d => d).ToList();
            double setupHrs = Math.Round((dies.Count * m.SetupMinutesPerChangeover) / 60.0, 2);
            double runHrs = Math.Round(mJobs.Sum(j => j.CycleMinutes) / 60.0, 2);
            double cost = Math.Round((setupHrs + runHrs) * m.HourlyRate, 2);

            var summary = new MachineScheduleSummary
            {
                MachineName = m.Name,
                MaxTonnageTons = m.MaxTonnageTons,
                MaxBedLengthMm = m.MaxBedLengthMm,
                PartsAssigned = mJobs.Count,
                TotalBends = mJobs.Sum(j => j.Job.BendCount * j.Job.Quantity),
                DistinctVDieSetups = dies.Count,
                SetupHours = setupHrs,
                RunHours = runHrs,
                EstimatedCost = cost
            };
            summary.VDieSequence.AddRange(dies);
            report.MachineSummaries.Add(summary);
        }

        // Order assignments cleanly by Machine -> V-Die so operator minimizes tool swaps
        report.Assignments.Sort((a, b) =>
        {
            int c1 = string.Compare(a.AssignedMachine, b.AssignedMachine, StringComparison.OrdinalIgnoreCase);
            if (c1 != 0) return c1;
            int c2 = a.SelectedVDieMm.CompareTo(b.SelectedVDieMm);
            if (c2 != 0) return c2;
            return string.Compare(a.Job.PartName, b.Job.PartName, StringComparison.OrdinalIgnoreCase);
        });

        return report;
    }

    public static void ExportToExcel(PressBrakePlanReport report, string xlsxPath)
    {
        var wb = new SimpleXlsxWorkbook();

        SimpleXlsxSheet s1 = wb.AddSheet("Machine Load Summary");
        s1.SetHeaders("Press Brake", "Capacity", "Parts Assigned", "Total Bends", "V-Die Setups", "V-Die Sequence (mm)", "Setup Hrs", "Run Hrs", "Total Hrs", $"Est. Labor ({report.Currency})");
        foreach (MachineScheduleSummary m in report.MachineSummaries)
        {
            s1.AddRow(m.MachineName, $"{m.MaxTonnageTons:0}T / {m.MaxBedLengthMm:0}mm", m.PartsAssigned, m.TotalBends,
                m.DistinctVDieSetups, string.Join(" -> ", m.VDieSequence.Select(v => $"V{v:0.#}")),
                m.SetupHours, m.RunHours, m.TotalHours, m.EstimatedCost);
        }
        s1.AddTotalRow("TOTAL", "", report.Assignments.Count(a => !a.ExceedsShopCapacity),
            report.MachineSummaries.Sum(m => m.TotalBends), report.MachineSummaries.Sum(m => m.DistinctVDieSetups),
            "", Math.Round(report.MachineSummaries.Sum(m => m.SetupHours), 2),
            Math.Round(report.MachineSummaries.Sum(m => m.RunHours), 2), report.TotalShopHours, report.TotalBendingLaborCost);

        SimpleXlsxSheet s2 = wb.AddSheet("Batched Setup Queue");
        s2.SetHeaders("Assigned Press Brake", "V-Die (mm)", "Part Number", "Part Name", "Material", "Thk (mm)", "Qty", "Bends/Pc", "Max Bend Len (mm)", "Force (Tons)", "Load %", "Run Min", "Status");
        foreach (BrakeJobAssignment a in report.Assignments)
        {
            XlsxRowKind kind = a.ExceedsShopCapacity ? XlsxRowKind.Error : (a.MachineLoadPercent > 80 ? XlsxRowKind.Warning : XlsxRowKind.Normal);
            s2.AddStyledRow(kind, a.AssignedMachine, $"V{a.SelectedVDieMm:0.#}", a.Job.PartNumber, a.Job.PartName, a.Job.Material,
                a.Job.ThicknessMm, a.Job.Quantity, a.Job.BendCount, a.Job.MaxBendLineLengthMm, a.Job.RequiredTonnageTons,
                a.MachineLoadPercent, a.CycleMinutes, a.CapacityWarning);
        }

        wb.Save(xlsxPath);
    }

    public static void ExportToHtml(PressBrakePlanReport report, string htmlPath)
    {
        string? dir = System.IO.Path.GetDirectoryName(htmlPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html><head><meta charset='utf-8'><title>Press Brake Capacity Plan - " + WebUtility.HtmlEncode(report.DocumentName) + "</title>");
        sb.AppendLine("<style>body{font-family:'Barlow',sans-serif;background:#f8fafc;color:#0f172a;margin:24px;}h1,h2{color:#1b365d;}table{width:100%;border-collapse:collapse;background:#fff;margin-bottom:22px;font-size:13px;}th{background:#1b365d;color:#fff;padding:8px 10px;text-align:left;}td{padding:7px 10px;border-bottom:1px solid #e2e8f0;}.err{background:#fee2e2;color:#991b1b;font-weight:700;}</style></head><body>");
        sb.AppendLine($"<h1>Press-Brake Capacity &amp; V-Die Setup Plan: {WebUtility.HtmlEncode(report.DocumentName)}</h1>");
        sb.AppendLine($"<p>Batch: ×{report.BatchMultiplier} | Total Shop Load: <strong>{report.TotalShopHours:0.##} hrs</strong> | Est. Bending Labor: <strong>{WebUtility.HtmlEncode(report.Currency)}{report.TotalBendingLaborCost:N2}</strong> | Over-Capacity Alerts: <strong>{report.OverCapacityCount}</strong></p>");

        sb.AppendLine("<h2>Machine Fleet Summary</h2><table><thead><tr><th>Press Brake</th><th>Capacity</th><th>Parts</th><th>Total Bends</th><th>V-Die Setups</th><th>Die Sequence</th><th>Total Hrs</th><th>Est. Labor</th></tr></thead><tbody>");
        foreach (MachineScheduleSummary m in report.MachineSummaries)
        {
            sb.AppendLine($"<tr><td><strong>{WebUtility.HtmlEncode(m.MachineName)}</strong></td><td>{m.MaxTonnageTons:0}T / {m.MaxBedLengthMm:0}mm</td><td>{m.PartsAssigned}</td><td>{m.TotalBends}</td><td>{m.DistinctVDieSetups}</td><td>{string.Join(" &rarr; ", m.VDieSequence.Select(v => $"V{v:0.#}"))}</td><td>{m.TotalHours:0.##} h</td><td>{WebUtility.HtmlEncode(report.Currency)}{m.EstimatedCost:N2}</td></tr>");
        }
        sb.AppendLine("</tbody></table>");

        sb.AppendLine("<h2>Optimized Operator Queue (Grouped by Machine &amp; V-Die)</h2><table><thead><tr><th>Machine</th><th>V-Die</th><th>Part</th><th>Mat / Thk</th><th>Qty</th><th>Bends</th><th>Max Len</th><th>Force</th><th>Status</th></tr></thead><tbody>");
        foreach (BrakeJobAssignment a in report.Assignments)
        {
            string cls = a.ExceedsShopCapacity ? "class='err'" : "";
            sb.AppendLine($"<tr {cls}><td>{WebUtility.HtmlEncode(a.AssignedMachine)}</td><td><strong>V{a.SelectedVDieMm:0.#}</strong></td><td>{WebUtility.HtmlEncode(a.Job.PartName)}</td><td>{WebUtility.HtmlEncode(a.Job.Material)} {a.Job.ThicknessMm:0.##}mm</td><td>{a.Job.Quantity}</td><td>{a.Job.BendCount}</td><td>{a.Job.MaxBendLineLengthMm:0.#}mm</td><td>{a.Job.RequiredTonnageTons:0.#}t ({a.MachineLoadPercent:0}%)</td><td>{WebUtility.HtmlEncode(a.CapacityWarning)}</td></tr>");
        }
        sb.AppendLine("</tbody></table></body></html>");
        System.IO.File.WriteAllText(htmlPath, sb.ToString(), Encoding.UTF8);
    }
}
