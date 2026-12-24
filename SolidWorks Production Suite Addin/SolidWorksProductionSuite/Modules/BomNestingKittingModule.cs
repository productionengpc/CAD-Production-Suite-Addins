using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SolidWorksProductionSuite.Core;

namespace SolidWorksProductionSuite.Modules
{
    public sealed class BomReportSummary
    {
        public int TotalComponents { get; set; }
        public double TotalMassKg { get; set; }
        public double TotalPaintSqm { get; set; }
        public double GrandTotalCost { get; set; }
    }

    public sealed class NestedPlacement
    {
        public string PartNumber { get; set; } = "";
        public double X { get; set; }
        public double Y { get; set; }
        public double W { get; set; }
        public double H { get; set; }
        public bool Rotated { get; set; }
    }

    public sealed class NestedSheet
    {
        public string Material { get; set; } = "";
        public double ThicknessMm { get; set; }
        public double SheetL { get; set; }
        public double SheetW { get; set; }
        public int SheetIndex { get; set; }
        public List<NestedPlacement> Placements { get; set; } = new List<NestedPlacement>();
        public double UtilizationPct => SheetL * SheetW > 0 ? 100.0 * Placements.Sum(p => p.W * p.H) / (SheetL * SheetW) : 0.0;
    }

    public sealed class NestingSummary
    {
        public int TotalSheets { get; set; }
        public int TotalPartsNested { get; set; }
        public int OversizedParts { get; set; }
        public double OverallUtilPct { get; set; }
        public List<NestedSheet> Sheets { get; set; } = new List<NestedSheet>();
    }

    public sealed class StockBarPlan
    {
        public string Profile { get; set; } = "";
        public int BarNumber { get; set; }
        public double StockLengthMm { get; set; }
        public List<Tuple<string, double>> Cuts { get; set; } = new List<Tuple<string, double>>();
        public double OffcutMm { get; set; }
    }

    /// <summary>
    /// Four core planning & costing engines:
    /// 1) Production BOM & Costing (.xlsx / .csv / Barlow .html)
    /// 2) 2D Sheet Nesting (Shelf/MaxRects heuristic + visual SVG Barlow HTML + Excel)
    /// 3) Weldment 1D Stock-Bar Saw Nesting + Hardware Pick-List
    /// 4) Press-Brake Capacity & V-Die Batching Planner
    /// </summary>
    public static class BomNestingKittingModule
    {
        public static BomReportSummary BuildAndExportProductionBom(
            string docName, List<SwComponentRecord> records, SuiteSettings settings, int batchQty,
            string xlsxPath, string csvPath, string htmlPath)
        {
            batchQty = Math.Max(1, batchQty);
            var summary = new BomReportSummary { TotalComponents = records.Count };
            var xlsx = new SimpleXlsxWriter();
            var ws = xlsx.AddSheet("Production BOM",
                new[] { "Part Number", "Description", "Category", "Material", "Thk (mm)", "Qty/Asm", "Batch Qty", "Mass (kg)", "Paint (m2)", "Mat Cost", "Fab Cost", "Line Total", "Route" },
                new double[] { 20, 26, 16, 16, 9, 9, 10, 10, 10, 11, 11, 12, 28 });

            var csv = new StringBuilder();
            csv.AppendLine("PartNumber,Description,Category,Material,ThicknessMm,BatchQty,TotalMassKg,PaintSqm,LineTotalCost,ProcessRoute");
            var htmlRows = new StringBuilder();

            foreach (var r in records)
            {
                int q = r.Quantity * batchQty;
                double mass = r.MassKg * q;
                double paint = r.SurfaceAreaSqm * q;
                double matCost = mass * SuiteHelper.EstimateMaterialRatePerKg(r.Material);
                double laserMins = r.Category == PartCategory.SheetMetal ? (r.CutLengthMm * q) / Math.Max(100.0, settings.LaserCutSpeedMmPerMin) : 0.0;
                double bendCost = r.Bends.Count * q * settings.BrakeRatePerBend;
                double paintCost = (r.Category == PartCategory.SheetMetal || r.Category == PartCategory.TubeOrStructural) ? paint * settings.PaintRatePerSqm : 0.0;
                double fabCost = laserMins * settings.LaserRatePerMin + bendCost + paintCost;
                double lineTotal = matCost + fabCost;

                summary.TotalMassKg += mass;
                summary.TotalPaintSqm += paint;
                summary.GrandTotalCost += lineTotal;

                ws.Rows.Add(new List<object>
                {
                    r.PartNumber, r.Description, r.Category.ToString(), r.Material, Math.Round(r.ThicknessMm, 2),
                    r.Quantity, q, Math.Round(mass, 3), Math.Round(paint, 3),
                    Math.Round(matCost, 2), Math.Round(fabCost, 2), Math.Round(lineTotal, 2), r.ProcessRoute
                });
                csv.AppendLine($"\"{r.PartNumber}\",\"{r.Description}\",{r.Category},\"{r.Material}\",{r.ThicknessMm:0.##},{q},{mass:0.###},{paint:0.###},{lineTotal:0.00},\"{r.ProcessRoute}\"");
                htmlRows.Append($"<tr><td><b>{SuiteHelper.HtmlEscape(r.PartNumber)}</b></td><td>{SuiteHelper.HtmlEscape(r.Description)}</td><td>{r.Category}</td><td>{SuiteHelper.HtmlEscape(r.Material)}</td><td>{q}</td><td>{mass:0.##} kg</td><td>{paint:0.##} m&sup2;</td><td><b>{settings.CurrencySymbol}{lineTotal:N2}</b></td><td>{SuiteHelper.HtmlEscape(r.ProcessRoute)}</td></tr>");
            }

            // Material purchasing rollup sheet
            var wsMat = xlsx.AddSheet("Material Rollup", new[] { "Material", "Thickness (mm)", "Parts Count", "Total Mass (kg)", "Est. Material Cost" }, new double[] { 22, 14, 12, 16, 18 });
            foreach (var g in records.GroupBy(r => $"{r.Material}|{Math.Round(r.ThicknessMm, 2)}"))
            {
                var first = g.First();
                double mKg = g.Sum(x => x.MassKg * x.Quantity * batchQty);
                double mCost = mKg * SuiteHelper.EstimateMaterialRatePerKg(first.Material);
                wsMat.Rows.Add(new List<object> { first.Material, Math.Round(first.ThicknessMm, 2), g.Sum(x => x.Quantity * batchQty), Math.Round(mKg, 2), Math.Round(mCost, 2) });
            }

            xlsx.Save(xlsxPath);
            File.WriteAllText(csvPath, csv.ToString(), Encoding.UTF8);

            string body = $"<div class='kpi-grid'>" +
                          $"<div class='kpi'><div class='v'>{summary.TotalComponents}</div><div class='l'>Unique Parts (Batch x{batchQty})</div></div>" +
                          $"<div class='kpi'><div class='v'>{summary.TotalMassKg:0.##} kg</div><div class='l'>Total Mass</div></div>" +
                          $"<div class='kpi'><div class='v'>{summary.TotalPaintSqm:0.##} m&sup2;</div><div class='l'>Paint Surface Area</div></div>" +
                          $"<div class='kpi'><div class='v'>{settings.CurrencySymbol}{summary.GrandTotalCost:N2}</div><div class='l'>Estimated Total Cost</div></div></div>" +
                          "<table><tr><th>Part Number</th><th>Description</th><th>Category</th><th>Material</th><th>Batch Qty</th><th>Mass</th><th>Paint</th><th>Est. Cost</th><th>Route</th></tr>" +
                          htmlRows + "</table>";
            File.WriteAllText(htmlPath, SwReportUi.WrapBarlowHtml($"Production BOM & Costing — {docName}", "SOLIDWORKS Design & Production Suite (Barlow)", body));
            return summary;
        }

        public static NestingSummary Run2DSheetNesting(
            string docName, List<SwComponentRecord> records, SuiteSettings settings, int batchQty,
            string xlsxPath, string htmlPath)
        {
            batchQty = Math.Max(1, batchQty);
            var sum = new NestingSummary();
            double sL = settings.StockSheetLengthMm;
            double sW = settings.StockSheetWidthMm;
            double m = settings.NestMarginMm;
            double gap = settings.NestGapMm;
            double usableL = Math.Max(100, sL - 2 * m);
            double usableW = Math.Max(100, sW - 2 * m);

            var smGroups = records
                .Where(r => r.Category == PartCategory.SheetMetal && r.FlatLengthMm > 1 && r.FlatWidthMm > 1)
                .GroupBy(r => $"{r.Material}|{Math.Round(r.ThicknessMm, 2)}");

            foreach (var grp in smGroups)
            {
                var first = grp.First();
                var pieces = new List<Tuple<string, double, double>>();
                foreach (var r in grp)
                {
                    int q = r.Quantity * batchQty;
                    double l = Math.Max(r.FlatLengthMm, r.FlatWidthMm);
                    double w = Math.Min(r.FlatLengthMm, r.FlatWidthMm);
                    for (int k = 0; k < q; k++) pieces.Add(Tuple.Create(r.PartNumber, l, w));
                }
                pieces = pieces.OrderByDescending(p => p.Item2 * p.Item3).ToList();

                var sheets = new List<NestedSheet>();
                // Shelf packing per sheet with 90-degree rotation check
                var sheetShelves = new List<List<double[]>>(); // [curX, y, shelfH]

                foreach (var p in pieces)
                {
                    double pl = p.Item2, pw = p.Item3;
                    bool fitsNormal = pl <= usableL && pw <= usableW;
                    bool fitsRot = pw <= usableL && pl <= usableW;
                    if (!fitsNormal && !fitsRot)
                    {
                        sum.OversizedParts++;
                        continue;
                    }

                    bool placed = false;
                    for (int si = 0; si < sheets.Count && !placed; si++)
                    {
                        var shelves = sheetShelves[si];
                        for (int sh = 0; sh < shelves.Count && !placed; sh++)
                        {
                            double[] shelf = shelves[sh];
                            if (shelf[0] + pl <= sL - m && pl <= usableL && pw <= shelf[2])
                            {
                                sheets[si].Placements.Add(new NestedPlacement { PartNumber = p.Item1, X = shelf[0], Y = shelf[1], W = pl, H = pw, Rotated = false });
                                shelf[0] += pl + gap;
                                placed = true;
                            }
                            else if (shelf[0] + pw <= sL - m && pw <= usableL && pl <= shelf[2])
                            {
                                sheets[si].Placements.Add(new NestedPlacement { PartNumber = p.Item1, X = shelf[0], Y = shelf[1], W = pw, H = pl, Rotated = true });
                                shelf[0] += pw + gap;
                                placed = true;
                            }
                        }
                        if (!placed)
                        {
                            double nextY = shelves.Count == 0 ? m : shelves[shelves.Count - 1][1] + shelves[shelves.Count - 1][2] + gap;
                            double useW = fitsNormal ? pl : pw;
                            double useH = fitsNormal ? pw : pl;
                            if (nextY + useH <= sW - m)
                            {
                                shelves.Add(new[] { m + useW + gap, nextY, useH });
                                sheets[si].Placements.Add(new NestedPlacement { PartNumber = p.Item1, X = m, Y = nextY, W = useW, H = useH, Rotated = !fitsNormal });
                                placed = true;
                            }
                        }
                    }

                    if (!placed)
                    {
                        var ns = new NestedSheet { Material = first.Material, ThicknessMm = first.ThicknessMm, SheetL = sL, SheetW = sW, SheetIndex = sheets.Count + 1 };
                        double useW = fitsNormal ? pl : pw;
                        double useH = fitsNormal ? pw : pl;
                        ns.Placements.Add(new NestedPlacement { PartNumber = p.Item1, X = m, Y = m, W = useW, H = useH, Rotated = !fitsNormal });
                        sheets.Add(ns);
                        sheetShelves.Add(new List<double[]> { new[] { m + useW + gap, m, useH } });
                    }
                    sum.TotalPartsNested++;
                }

                sum.Sheets.AddRange(sheets);
            }

            sum.TotalSheets = sum.Sheets.Count;
            sum.OverallUtilPct = sum.Sheets.Count > 0 ? sum.Sheets.Average(s => s.UtilizationPct) : 0.0;

            var xlsx = new SimpleXlsxWriter();
            var ws = xlsx.AddSheet("2D Sheet Nesting", new[] { "Sheet #", "Material", "Thickness (mm)", "Stock Size (mm)", "Parts Nested", "Utilization %" }, new double[] { 10, 20, 14, 18, 14, 14 });
            var sb = new StringBuilder();
            sb.Append($"<div class='kpi-grid'><div class='kpi'><div class='v'>{sum.TotalSheets}</div><div class='l'>Raw Stock Sheets ({sL:0}x{sW:0})</div></div><div class='kpi'><div class='v'>{sum.TotalPartsNested}</div><div class='l'>Parts Nested</div></div><div class='kpi'><div class='v'>{sum.OverallUtilPct:0.1}%</div><div class='l'>Average Utilization</div></div><div class='kpi'><div class='v {(sum.OversizedParts > 0 ? "err" : "ok")}'>{sum.OversizedParts}</div><div class='l'>Oversized Parts</div></div></div>");

            int gIdx = 1;
            foreach (var sh in sum.Sheets)
            {
                ws.Rows.Add(new List<object> { gIdx, sh.Material, Math.Round(sh.ThicknessMm, 2), $"{sh.SheetL:0}x{sh.SheetW:0}", sh.Placements.Count, Math.Round(sh.UtilizationPct, 1) });
                sb.Append($"<h3>Sheet #{gIdx++}: {SuiteHelper.HtmlEscape(sh.Material)} {sh.ThicknessMm:0.##}mm &mdash; {sh.Placements.Count} parts ({sh.UtilizationPct:0.1}% util)</h3>");
                double scale = 760.0 / Math.Max(1.0, sh.SheetL);
                double svgH = sh.SheetW * scale;
                sb.Append($"<svg width='760' height='{svgH.ToString("0.#", CultureInfo.InvariantCulture)}' style='border:1px solid #64748b;background:#e2e8f0;margin-bottom:14px;font-family:Barlow,sans-serif;'>");
                foreach (var pl in sh.Placements)
                {
                    string rx = (pl.X * scale).ToString("0.#", CultureInfo.InvariantCulture);
                    string ry = (pl.Y * scale).ToString("0.#", CultureInfo.InvariantCulture);
                    string rw = (pl.W * scale).ToString("0.#", CultureInfo.InvariantCulture);
                    string rh = (pl.H * scale).ToString("0.#", CultureInfo.InvariantCulture);
                    string tx = ((pl.X + pl.W * 0.5) * scale).ToString("0.#", CultureInfo.InvariantCulture);
                    string ty = ((pl.Y + pl.H * 0.5) * scale).ToString("0.#", CultureInfo.InvariantCulture);
                    sb.Append($"<rect x='{rx}' y='{ry}' width='{rw}' height='{rh}' fill='#0284c7' fill-opacity='0.82' stroke='#0f172a' stroke-width='0.8'/>");
                    sb.Append($"<text x='{tx}' y='{ty}' fill='#ffffff' font-size='9' text-anchor='middle' dominant-baseline='middle'>{SuiteHelper.HtmlEscape(pl.PartNumber)}</text>");
                }
                sb.Append("</svg>");
            }

            xlsx.Save(xlsxPath);
            File.WriteAllText(htmlPath, SwReportUi.WrapBarlowHtml($"2D Sheet Nesting Plan — {docName}", "SOLIDWORKS Design & Production Suite (Barlow)", sb.ToString()));
            return sum;
        }

        public static Tuple<int, int> BuildWeldmentAndHardwareKit(
            string docName, List<SwComponentRecord> records, SuiteSettings settings, int batchQty,
            string xlsxPath, string htmlPath)
        {
            batchQty = Math.Max(1, batchQty);
            var bars = new List<StockBarPlan>();
            double usable = settings.StockBarLengthMm - settings.BarTrimAllowanceMm;

            foreach (var grp in records.Where(r => r.Category == PartCategory.TubeOrStructural).GroupBy(r => string.IsNullOrWhiteSpace(r.WeldmentProfile) ? r.Description : r.WeldmentProfile))
            {
                var cuts = new List<Tuple<string, double>>();
                foreach (var r in grp)
                {
                    double len = r.WeldmentLengthMm > 1 ? r.WeldmentLengthMm : r.BoxLengthMm;
                    if (len <= 1) continue;
                    for (int k = 0; k < r.Quantity * batchQty; k++) cuts.Add(Tuple.Create(r.PartNumber, len));
                }
                cuts = cuts.OrderByDescending(c => c.Item2).ToList();

                var profileBars = new List<StockBarPlan>();
                foreach (var cut in cuts)
                {
                    StockBarPlan target = profileBars.FirstOrDefault(b => b.OffcutMm >= cut.Item2 + settings.SawKerfMm);
                    if (target == null)
                    {
                        target = new StockBarPlan { Profile = grp.Key, BarNumber = profileBars.Count + 1, StockLengthMm = settings.StockBarLengthMm, OffcutMm = usable };
                        profileBars.Add(target);
                    }
                    target.Cuts.Add(cut);
                    target.OffcutMm -= (cut.Item2 + settings.SawKerfMm);
                }
                bars.AddRange(profileBars);
            }

            var hardware = records.Where(r => r.Category == PartCategory.HardwareOrFastener || r.Category == PartCategory.PurchasedOrStandard).ToList();
            int hwPcs = hardware.Sum(h => h.Quantity * batchQty);

            var xlsx = new SimpleXlsxWriter();
            var wsBars = xlsx.AddSheet("1D Saw Bar Nesting", new[] { "Profile", "Bar #", "Stock (mm)", "Cuts", "Offcut (mm)" }, new double[] { 24, 8, 12, 48, 12 });
            var wsHw = xlsx.AddSheet("Hardware Pick-List", new[] { "Part Number", "Description", "Category", "Pick Qty" }, new double[] { 22, 30, 18, 12 });

            var sb = new StringBuilder();
            sb.Append($"<div class='kpi-grid'><div class='kpi'><div class='v'>{bars.Count}</div><div class='l'>6000mm Stock Bars Needed</div></div><div class='kpi'><div class='v'>{hwPcs}</div><div class='l'>Hardware / Purchased Pieces</div></div></div>");
            sb.Append("<h2>1D Structural Saw-Cut Plan</h2><table><tr><th>Profile</th><th>Bar #</th><th>Cuts (mm)</th><th>Offcut</th></tr>");
            foreach (var b in bars)
            {
                string cutStr = string.Join(", ", b.Cuts.Select(c => $"{c.Item1} ({c.Item2:0.#})"));
                wsBars.Rows.Add(new List<object> { b.Profile, b.BarNumber, b.StockLengthMm, cutStr, Math.Round(Math.Max(0, b.OffcutMm), 1) });
                sb.Append($"<tr><td>{SuiteHelper.HtmlEscape(b.Profile)}</td><td>#{b.BarNumber}</td><td>{SuiteHelper.HtmlEscape(cutStr)}</td><td>{Math.Max(0, b.OffcutMm):0.#} mm</td></tr>");
            }
            sb.Append("</table><h2>Hardware &amp; Fastener Pick-List</h2><table><tr><th>Part Number</th><th>Description</th><th>Category</th><th>Pick Qty</th></tr>");
            foreach (var h in hardware)
            {
                int q = h.Quantity * batchQty;
                wsHw.Rows.Add(new List<object> { h.PartNumber, h.Description, h.Category.ToString(), q });
                sb.Append($"<tr><td><b>{SuiteHelper.HtmlEscape(h.PartNumber)}</b></td><td>{SuiteHelper.HtmlEscape(h.Description)}</td><td>{h.Category}</td><td><b>{q}</b></td></tr>");
            }
            sb.Append("</table>");

            xlsx.Save(xlsxPath);
            File.WriteAllText(htmlPath, SwReportUi.WrapBarlowHtml($"Weldment 1D Saw Nesting & Hardware Kit — {docName}", "SOLIDWORKS Design & Production Suite (Barlow)", sb.ToString()));
            return Tuple.Create(bars.Count, hwPcs);
        }

        public static Tuple<int, double, int> BuildPressBrakeCapacityPlan(
            string docName, List<SwComponentRecord> records, int batchQty, string xlsxPath, string htmlPath)
        {
            batchQty = Math.Max(1, batchQty);
            var fleet = new[]
            {
                Tuple.Create("Brake-1 (50t / 1250mm)", 50.0, 1250.0),
                Tuple.Create("Brake-2 (130t / 3000mm)", 130.0, 3000.0),
                Tuple.Create("Brake-3 (220t / 4000mm)", 220.0, 4000.0)
            };

            var bent = records.Where(r => r.Category == PartCategory.SheetMetal && r.Bends.Count > 0).ToList();
            var xlsx = new SimpleXlsxWriter();
            var ws = xlsx.AddSheet("Press-Brake Plan", new[] { "Part Number", "V-Die (mm)", "Max Bend L (mm)", "Peak Tons", "Assigned Machine", "Batch Bends", "Est. Mins", "Status" }, new double[] { 20, 11, 15, 11, 24, 12, 11, 16 });
            var sb = new StringBuilder();
            double totalMins = 0;
            int overCap = 0;

            sb.Append("<table><tr><th>Part</th><th>V-Die</th><th>Max Length</th><th>Peak Force</th><th>Machine</th><th>Total Bends</th><th>Shop Mins</th><th>Status</th></tr>");
            foreach (var p in bent.OrderBy(x => SuiteHelper.RecommendVDieMm(x.ThicknessMm)))
            {
                double v = SuiteHelper.RecommendVDieMm(p.ThicknessMm);
                double maxL = p.Bends.Max(b => b.BendLengthMm);
                double peakT = p.Bends.Max(b => SuiteHelper.CalculateAirBendingTonnage(p.ThicknessMm, b.BendLengthMm, v, p.Material));
                var machine = fleet.FirstOrDefault(m => m.Item2 >= peakT && m.Item3 >= maxL);
                string mName = machine != null ? machine.Item1 : "OVER CAPACITY";
                string st = machine != null ? "OK" : "EXCEEDS FLEET";
                if (machine == null) overCap++;

                int bCnt = p.Bends.Count * p.Quantity * batchQty;
                double mins = 8.0 + bCnt * 0.45;
                totalMins += mins;

                ws.Rows.Add(new List<object> { p.PartNumber, v, Math.Round(maxL, 1), Math.Round(peakT, 1), mName, bCnt, Math.Round(mins, 1), st });
                sb.Append($"<tr><td><b>{SuiteHelper.HtmlEscape(p.PartNumber)}</b></td><td>V{v:0.#}</td><td>{maxL:0.#} mm</td><td>{peakT:0.1} t</td><td>{SuiteHelper.HtmlEscape(mName)}</td><td>{bCnt}</td><td>{mins:0.1}</td><td class='{(machine == null ? "err" : "ok")}'>{st}</td></tr>");
            }
            sb.Append("</table>");

            double hrs = totalMins / 60.0;
            string kpis = $"<div class='kpi-grid'><div class='kpi'><div class='v'>{bent.Count}</div><div class='l'>Bent Parts</div></div><div class='kpi'><div class='v'>{hrs:0.2} hrs</div><div class='l'>Total Press-Brake Load</div></div><div class='kpi'><div class='v {(overCap > 0 ? "err" : "ok")}'>{overCap}</div><div class='l'>Over-Capacity Alerts</div></div></div>";
            xlsx.Save(xlsxPath);
            File.WriteAllText(htmlPath, SwReportUi.WrapBarlowHtml($"Press-Brake Capacity & V-Die Schedule — {docName}", "SOLIDWORKS Design & Production Suite (Barlow)", kpis + sb));
            return Tuple.Create(bent.Count, hrs, overCap);
        }
    }
}
