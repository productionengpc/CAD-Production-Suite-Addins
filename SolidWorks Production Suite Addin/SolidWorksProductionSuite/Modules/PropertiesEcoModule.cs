using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using SolidWorksProductionSuite.Core;

namespace SolidWorksProductionSuite.Modules
{
    public sealed class EcoPartSnapshot
    {
        public string PartNumber { get; set; } = "";
        public string Description { get; set; } = "";
        public string Material { get; set; } = "";
        public int Quantity { get; set; }
        public double ThicknessMm { get; set; }
        public double FlatLengthMm { get; set; }
        public double FlatWidthMm { get; set; }
        public double MassKg { get; set; }
        public int BendCount { get; set; }
    }

    public sealed class EcoSnapshot
    {
        public string AssemblyName { get; set; } = "";
        public string Revision { get; set; } = "REV A";
        public string Timestamp { get; set; } = "";
        public List<EcoPartSnapshot> Parts { get; set; } = new List<EcoPartSnapshot>();
    }

    public sealed class EcoDiffRow
    {
        public string PartNumber { get; set; } = "";
        public string Status { get; set; } = "Unchanged"; // Added, Removed, GeometryModified, QtyChanged, Unchanged
        public string Details { get; set; } = "";
        public int OldQty { get; set; }
        public int NewQty { get; set; }
    }

    /// <summary>
    /// Bulk Custom Property write-back + ECO Revision Baseline Snapshot, Diff, and Delta DXF exporter.
    /// </summary>
    public static class PropertiesEcoModule
    {
        public static int WritePropertiesBackToSolidWorks(object swAppObj, List<SwComponentRecord> records)
        {
            dynamic swApp = swAppObj;
            if (swApp == null) return 0;
            int updated = 0;
            foreach (var rec in records)
            {
                if (string.IsNullOrWhiteSpace(rec.FilePath)) continue;
                try
                {
                    dynamic doc = swApp.GetOpenDocumentByName(rec.FilePath);
                    if (doc == null) continue;
                    SolidWorksScanner.WriteProp(doc, rec.Configuration, "PartNo", rec.PartNumber);
                    SolidWorksScanner.WriteProp(doc, rec.Configuration, "Description", rec.Description);
                    SolidWorksScanner.WriteProp(doc, rec.Configuration, "Finish", rec.Finish);
                    SolidWorksScanner.WriteProp(doc, rec.Configuration, "Revision", rec.Revision);
                    SolidWorksScanner.WriteProp(doc, rec.Configuration, "ProcessRoute", rec.ProcessRoute);
                    updated++;
                }
                catch { }
            }
            return updated;
        }

        public static EcoSnapshot CaptureSnapshot(string assemblyName, string revision, List<SwComponentRecord> records)
        {
            return new EcoSnapshot
            {
                AssemblyName = assemblyName,
                Revision = revision,
                Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                Parts = records.Select(r => new EcoPartSnapshot
                {
                    PartNumber = r.PartNumber,
                    Description = r.Description,
                    Material = r.Material,
                    Quantity = r.Quantity,
                    ThicknessMm = Math.Round(r.ThicknessMm, 3),
                    FlatLengthMm = Math.Round(r.FlatLengthMm, 2),
                    FlatWidthMm = Math.Round(r.FlatWidthMm, 2),
                    MassKg = Math.Round(r.MassKg, 4),
                    BendCount = r.Bends.Count
                }).ToList()
            };
        }

        public static void SaveSnapshot(EcoSnapshot snap, string path)
        {
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            File.WriteAllText(path, js.Serialize(snap));
        }

        public static EcoSnapshot LoadSnapshot(string path)
        {
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            return js.Deserialize<EcoSnapshot>(File.ReadAllText(path));
        }

        public static List<EcoDiffRow> CompareSnapshots(EcoSnapshot baseline, EcoSnapshot current)
        {
            var rows = new List<EcoDiffRow>();
            var oldMap = baseline.Parts.GroupBy(p => p.PartNumber, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var newMap = current.Parts.GroupBy(p => p.PartNumber, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            foreach (var kv in newMap)
            {
                if (!oldMap.TryGetValue(kv.Key, out var oldP))
                {
                    rows.Add(new EcoDiffRow { PartNumber = kv.Key, Status = "Added", OldQty = 0, NewQty = kv.Value.Quantity, Details = "New part added in " + current.Revision });
                }
                else
                {
                    var p = kv.Value;
                    bool geoChanged = Math.Abs(p.ThicknessMm - oldP.ThicknessMm) > 0.05 ||
                                      Math.Abs(p.FlatLengthMm - oldP.FlatLengthMm) > 0.25 ||
                                      Math.Abs(p.FlatWidthMm - oldP.FlatWidthMm) > 0.25 ||
                                      Math.Abs(p.MassKg - oldP.MassKg) > 0.005 ||
                                      p.BendCount != oldP.BendCount ||
                                      !string.Equals(p.Material, oldP.Material, StringComparison.OrdinalIgnoreCase);
                    if (geoChanged)
                        rows.Add(new EcoDiffRow { PartNumber = kv.Key, Status = "GeometryModified", OldQty = oldP.Quantity, NewQty = p.Quantity, Details = $"Mass {oldP.MassKg:0.###}->{p.MassKg:0.###} kg | Blank {oldP.FlatLengthMm:0.#}x{oldP.FlatWidthMm:0.#}->{p.FlatLengthMm:0.#}x{p.FlatWidthMm:0.#} | Bends {oldP.BendCount}->{p.BendCount}" });
                    else if (p.Quantity != oldP.Quantity)
                        rows.Add(new EcoDiffRow { PartNumber = kv.Key, Status = "QtyChanged", OldQty = oldP.Quantity, NewQty = p.Quantity, Details = $"Qty {oldP.Quantity} -> {p.Quantity}" });
                    else
                        rows.Add(new EcoDiffRow { PartNumber = kv.Key, Status = "Unchanged", OldQty = oldP.Quantity, NewQty = p.Quantity, Details = "No geometry or qty change" });
                }
            }

            foreach (var kv in oldMap)
            {
                if (!newMap.ContainsKey(kv.Key))
                    rows.Add(new EcoDiffRow { PartNumber = kv.Key, Status = "Removed", OldQty = kv.Value.Quantity, NewQty = 0, Details = "Removed since " + baseline.Revision });
            }

            return rows.OrderBy(r => r.Status == "Unchanged" ? 1 : 0).ThenBy(r => r.PartNumber).ToList();
        }

        public static void ExportEcoDiffReport(EcoSnapshot baseline, EcoSnapshot current, List<EcoDiffRow> rows, string htmlPath, string xlsxPath)
        {
            var sb = new StringBuilder();
            sb.Append("<table><tr><th>Status</th><th>Part Number</th><th>Old Qty</th><th>New Qty</th><th>Details</th></tr>");
            var xlsx = new SimpleXlsxWriter();
            var ws = xlsx.AddSheet("ECO Diff", new[] { "Status", "Part Number", "Old Qty", "New Qty", "Details" }, new double[] { 18, 22, 10, 10, 48 });

            foreach (var r in rows)
            {
                string cls = r.Status == "Removed" || r.Status == "GeometryModified" ? "err" : (r.Status == "Added" || r.Status == "QtyChanged" ? "warn" : "ok");
                sb.Append($"<tr><td class='{cls}'>{r.Status}</td><td>{SuiteHelper.HtmlEscape(r.PartNumber)}</td><td>{r.OldQty}</td><td>{r.NewQty}</td><td>{SuiteHelper.HtmlEscape(r.Details)}</td></tr>");
                ws.Rows.Add(new List<object> { r.Status, r.PartNumber, r.OldQty, r.NewQty, r.Details });
            }
            sb.Append("</table>");
            File.WriteAllText(htmlPath, SwReportUi.WrapBarlowHtml($"ECO Revision Diff: {baseline.Revision} -> {current.Revision}", current.AssemblyName, sb.ToString()));
            xlsx.Save(xlsxPath);
        }
    }
}
