using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using InventorProductionSuite.Core;
using InventorProductionSuite.Modules.DxfEtchMarker;
using SheetMetalDxfAddin;

namespace InventorProductionSuite.Modules.EcoComparator;

public sealed class EcoPartFingerprint
{
    public string PartNumber { get; set; } = "";
    public string PartName { get; set; } = "";
    public string Category { get; set; } = "";
    public string Material { get; set; } = "";
    public double ThicknessMm { get; set; }
    public double BlankLengthMm { get; set; }
    public double BlankWidthMm { get; set; }
    public double CutPerimeterMm { get; set; }
    public int BendCount { get; set; }
    public double MassKg { get; set; }
    public int Quantity { get; set; }
    public string Finish { get; set; } = "";
    public string ProcessRoute { get; set; } = "";
    public string Revision { get; set; } = "";
}

public sealed class EcoSnapshot
{
    public string DocumentName { get; set; } = "";
    public string RevisionTag { get; set; } = "";
    public DateTime CapturedAt { get; set; } = DateTime.Now;
    public List<EcoPartFingerprint> Parts { get; set; } = new();
}

public enum EcoChangeKind
{
    Unchanged,
    Added,
    Removed,
    GeometryModified,
    QuantityChanged,
    MetadataChanged
}

public sealed class EcoDiffRow
{
    public EcoChangeKind ChangeKind { get; init; }
    public string PartNumber { get; init; } = "";
    public string PartName { get; init; } = "";
    public string Category { get; init; } = "";
    public int OldQty { get; init; }
    public int NewQty { get; init; }
    public int DeltaQty => NewQty - OldQty;
    public string ChangeSummary { get; init; } = "";
    public string ShopAction { get; init; } = "";
    public bool RequiresRecut => ChangeKind is EcoChangeKind.Added or EcoChangeKind.GeometryModified;
}

public sealed class EcoDiffReport
{
    public string DocumentName { get; init; } = "";
    public string BaselineRev { get; init; } = "";
    public string CurrentRev { get; init; } = "";
    public DateTime ComparedAt { get; init; } = DateTime.Now;
    public List<EcoDiffRow> Rows { get; } = new();

    public int AddedCount => Rows.Count(r => r.ChangeKind == EcoChangeKind.Added);
    public int RemovedCount => Rows.Count(r => r.ChangeKind == EcoChangeKind.Removed);
    public int GeometryChangedCount => Rows.Count(r => r.ChangeKind == EcoChangeKind.GeometryModified);
    public int QtyChangedCount => Rows.Count(r => r.ChangeKind == EcoChangeKind.QuantityChanged);
    public int MetaChangedCount => Rows.Count(r => r.ChangeKind == EcoChangeKind.MetadataChanged);
    public int UnchangedCount => Rows.Count(r => r.ChangeKind == EcoChangeKind.Unchanged);
}

/// <summary>
/// Engineering Change Order (ECO) revision snapshot &amp; geometry/BOM diff engine.
/// Identifies exact Added, Removed, Geometry-Modified, and Quantity-Changed parts between revisions
/// and produces Delta DXF release packages containing only changed laser parts.
/// </summary>
public static class EcoComparatorEngine
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static EcoSnapshot CaptureSnapshot(string documentName, string revisionTag, IEnumerable<ScannedComponent> components)
    {
        var snap = new EcoSnapshot
        {
            DocumentName = documentName,
            RevisionTag = string.IsNullOrWhiteSpace(revisionTag) ? "REV_A" : revisionTag.Trim(),
            CapturedAt = DateTime.Now
        };

        foreach (ScannedComponent c in components)
        {
            snap.Parts.Add(new EcoPartFingerprint
            {
                PartNumber = string.IsNullOrWhiteSpace(c.PartNumber) ? c.PartName : c.PartNumber.Trim(),
                PartName = c.PartName,
                Category = c.Category.ToString(),
                Material = c.Material,
                ThicknessMm = Math.Round(c.ThicknessMm, 2),
                BlankLengthMm = Math.Round(c.BlankLengthMm, 1),
                BlankWidthMm = Math.Round(c.BlankWidthMm, 1),
                CutPerimeterMm = Math.Round(c.CutPerimeterMm, 1),
                BendCount = c.BendCount,
                MassKg = Math.Round(c.MassKg, 4),
                Quantity = c.Quantity,
                Finish = c.Finish,
                ProcessRoute = c.ProcessRoute,
                Revision = c.Revision
            });
        }
        return snap;
    }

    public static void SaveSnapshot(EcoSnapshot snapshot, string jsonPath)
    {
        string? dir = Path.GetDirectoryName(jsonPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(snapshot, JsonOpts), Encoding.UTF8);
    }

    public static EcoSnapshot LoadSnapshot(string jsonPath)
    {
        string json = File.ReadAllText(jsonPath, Encoding.UTF8);
        return JsonSerializer.Deserialize<EcoSnapshot>(json)
               ?? throw new InvalidDataException("Invalid ECO snapshot JSON file.");
    }

    public static EcoDiffReport Compare(EcoSnapshot baseline, EcoSnapshot current)
    {
        var report = new EcoDiffReport
        {
            DocumentName = string.IsNullOrWhiteSpace(current.DocumentName) ? baseline.DocumentName : current.DocumentName,
            BaselineRev = baseline.RevisionTag,
            CurrentRev = current.RevisionTag
        };

        var oldMap = new Dictionary<string, EcoPartFingerprint>(StringComparer.OrdinalIgnoreCase);
        foreach (EcoPartFingerprint p in baseline.Parts)
        {
            string k = GetKey(p);
            oldMap[k] = p;
        }

        var newMap = new Dictionary<string, EcoPartFingerprint>(StringComparer.OrdinalIgnoreCase);
        foreach (EcoPartFingerprint p in current.Parts)
        {
            string k = GetKey(p);
            newMap[k] = p;
        }

        // Check Added & Modified
        foreach (var kv in newMap)
        {
            EcoPartFingerprint curr = kv.Value;
            if (!oldMap.TryGetValue(kv.Key, out EcoPartFingerprint? prev))
            {
                report.Rows.Add(new EcoDiffRow
                {
                    ChangeKind = EcoChangeKind.Added,
                    PartNumber = curr.PartNumber,
                    PartName = curr.PartName,
                    Category = curr.Category,
                    OldQty = 0,
                    NewQty = curr.Quantity,
                    ChangeSummary = $"NEW PART ({curr.Material}{(curr.ThicknessMm > 0 ? $" {curr.ThicknessMm:0.##}mm" : "")})",
                    ShopAction = "RELEASE TO LASER / FABRICATION"
                });
                continue;
            }

            var geoChanges = new List<string>();
            if (!string.Equals(prev.Material, curr.Material, StringComparison.OrdinalIgnoreCase))
                geoChanges.Add($"Material: {prev.Material} -> {curr.Material}");
            if (Math.Abs(prev.ThicknessMm - curr.ThicknessMm) > 0.05)
                geoChanges.Add($"Thk: {prev.ThicknessMm:0.##} -> {curr.ThicknessMm:0.##}mm");
            if (Math.Abs(prev.BlankLengthMm - curr.BlankLengthMm) > 0.5 || Math.Abs(prev.BlankWidthMm - curr.BlankWidthMm) > 0.5)
                geoChanges.Add($"Blank: {prev.BlankLengthMm:0.#}×{prev.BlankWidthMm:0.#} -> {curr.BlankLengthMm:0.#}×{curr.BlankWidthMm:0.#}");
            if (prev.BendCount != curr.BendCount)
                geoChanges.Add($"Bends: {prev.BendCount} -> {curr.BendCount}");
            if (Math.Abs(prev.CutPerimeterMm - curr.CutPerimeterMm) > 1.5)
                geoChanges.Add($"CutLen: {prev.CutPerimeterMm:0.#} -> {curr.CutPerimeterMm:0.#}mm");
            if (Math.Abs(prev.MassKg - curr.MassKg) > Math.Max(0.015, prev.MassKg * 0.015))
                geoChanges.Add($"Mass: {prev.MassKg:0.###} -> {curr.MassKg:0.###}kg");

            var metaChanges = new List<string>();
            if (prev.Quantity != curr.Quantity)
                metaChanges.Add($"Qty: {prev.Quantity} -> {curr.Quantity}");
            if (!string.Equals(prev.Finish, curr.Finish, StringComparison.OrdinalIgnoreCase))
                metaChanges.Add($"Finish: '{prev.Finish}' -> '{curr.Finish}'");
            if (!string.Equals(prev.ProcessRoute, curr.ProcessRoute, StringComparison.OrdinalIgnoreCase))
                metaChanges.Add($"Route: '{prev.ProcessRoute}' -> '{curr.ProcessRoute}'");
            if (!string.Equals(prev.Revision, curr.Revision, StringComparison.OrdinalIgnoreCase))
                metaChanges.Add($"Rev: '{prev.Revision}' -> '{curr.Revision}'");

            if (geoChanges.Count > 0)
            {
                geoChanges.AddRange(metaChanges);
                report.Rows.Add(new EcoDiffRow
                {
                    ChangeKind = EcoChangeKind.GeometryModified,
                    PartNumber = curr.PartNumber,
                    PartName = curr.PartName,
                    Category = curr.Category,
                    OldQty = prev.Quantity,
                    NewQty = curr.Quantity,
                    ChangeSummary = string.Join("; ", geoChanges),
                    ShopAction = "SCRAP OLD STOCK / RE-CUT & RE-BEND"
                });
            }
            else if (prev.Quantity != curr.Quantity)
            {
                report.Rows.Add(new EcoDiffRow
                {
                    ChangeKind = EcoChangeKind.QuantityChanged,
                    PartNumber = curr.PartNumber,
                    PartName = curr.PartName,
                    Category = curr.Category,
                    OldQty = prev.Quantity,
                    NewQty = curr.Quantity,
                    ChangeSummary = string.Join("; ", metaChanges),
                    ShopAction = curr.Quantity > prev.Quantity
                        ? $"CUT {curr.Quantity - prev.Quantity} ADDITIONAL PCS"
                        : $"REDUCE ORDER BY {prev.Quantity - curr.Quantity} PCS"
                });
            }
            else if (metaChanges.Count > 0)
            {
                report.Rows.Add(new EcoDiffRow
                {
                    ChangeKind = EcoChangeKind.MetadataChanged,
                    PartNumber = curr.PartNumber,
                    PartName = curr.PartName,
                    Category = curr.Category,
                    OldQty = prev.Quantity,
                    NewQty = curr.Quantity,
                    ChangeSummary = string.Join("; ", metaChanges),
                    ShopAction = "UPDATE ROUTING / FINISH ONLY"
                });
            }
            else
            {
                report.Rows.Add(new EcoDiffRow
                {
                    ChangeKind = EcoChangeKind.Unchanged,
                    PartNumber = curr.PartNumber,
                    PartName = curr.PartName,
                    Category = curr.Category,
                    OldQty = prev.Quantity,
                    NewQty = curr.Quantity,
                    ChangeSummary = "No change",
                    ShopAction = "Use existing stock"
                });
            }
        }

        // Check Removed
        foreach (var kv in oldMap)
        {
            if (!newMap.ContainsKey(kv.Key))
            {
                EcoPartFingerprint oldP = kv.Value;
                report.Rows.Add(new EcoDiffRow
                {
                    ChangeKind = EcoChangeKind.Removed,
                    PartNumber = oldP.PartNumber,
                    PartName = oldP.PartName,
                    Category = oldP.Category,
                    OldQty = oldP.Quantity,
                    NewQty = 0,
                    ChangeSummary = "REMOVED FROM ASSEMBLY",
                    ShopAction = "CANCEL / REMOVE FROM NESTING"
                });
            }
        }

        return report;
    }

    public static (int Exported, List<string> Warnings) ExportDeltaDxfs(
        EcoDiffReport diff,
        IEnumerable<ScannedComponent> currentComponents,
        string outputFolder,
        SuiteSettings suiteSettings)
    {
        Directory.CreateDirectory(outputFolder);
        ExportSettings dxfSettings = ExportSettings.Load();
        var recutNames = diff.Rows
            .Where(r => r.RequiresRecut || (r.ChangeKind == EcoChangeKind.QuantityChanged && r.DeltaQty > 0))
            .ToDictionary(r => $"{r.PartNumber}|{r.PartName}", r => r, StringComparer.OrdinalIgnoreCase);

        int count = 0;
        var warnings = new List<string>();

        foreach (ScannedComponent c in currentComponents.Where(x => x.Category == ComponentCategory.SheetMetal && x.PartDocument is not null))
        {
            string key = $"{(string.IsNullOrWhiteSpace(c.PartNumber) ? c.PartName : c.PartNumber.Trim())}|{c.PartName}";
            if (!recutNames.TryGetValue(key, out EcoDiffRow? diffRow)) continue;

            try
            {
                int cutQty = diffRow.ChangeKind == EcoChangeKind.QuantityChanged ? diffRow.DeltaQty : diffRow.NewQty;
                string thkTag = string.Format(CultureInfo.InvariantCulture, "{0:0.##}mm", Math.Round(c.ThicknessMm, 2));
                string tag = diffRow.ChangeKind == EcoChangeKind.Added ? "NEW" : (diffRow.ChangeKind == EcoChangeKind.GeometryModified ? "MOD" : "ADDQTY");
                string subDir = Path.Combine(outputFolder, $"{InventorHelper.SanitizeFileName(c.Material)}_{thkTag}");
                Directory.CreateDirectory(subDir);

                string outPath = Path.Combine(subDir, $"{tag}_{InventorHelper.SanitizeFileName(c.PartName)}_{thkTag}_Qty{cutQty}.dxf");
                FlatPatternDxfExporter.Export(c.PartDocument!, outPath, dxfSettings, flipBaseFace: false);

                if (suiteSettings.EnableAutoDxfEtchMark)
                {
                    string etchText = DxfPartEtchMarker.FormatEtchText(suiteSettings.DxfEtchTemplate, c.PartNumber, c.PartName, diff.CurrentRev, c.ThicknessMm, cutQty);
                    DxfPartEtchMarker.ApplyEtchToFile(outPath, etchText, new DxfEtchOptions
                    {
                        LayerName = suiteSettings.DxfEtchLayerName,
                        AciColor = suiteSettings.DxfEtchAciColor,
                        PreferredTextHeightMm = suiteSettings.DxfEtchTextHeightMm,
                        IncludeUpSideMarker = suiteSettings.DxfEtchIncludeSideUpArrow
                    });
                }
                count++;
            }
            catch (Exception ex)
            {
                warnings.Add($"{c.PartName}: {ex.Message}");
            }
        }

        return (count, warnings);
    }

    public static void ExportToExcel(EcoDiffReport report, string xlsxPath)
    {
        var wb = new SimpleXlsxWorkbook();

        SimpleXlsxSheet s1 = wb.AddSheet("ECO Summary");
        s1.SetHeaders("Metric", "Count / Value");
        s1.AddRow("Assembly", report.DocumentName);
        s1.AddRow("Baseline Revision", report.BaselineRev);
        s1.AddRow("Current Revision", report.CurrentRev);
        s1.AddRow("Compared At", report.ComparedAt.ToString("yyyy-MM-dd HH:mm"));
        s1.AddStyledRow(XlsxRowKind.Success, "Added Parts (New)", report.AddedCount);
        s1.AddStyledRow(XlsxRowKind.Warning, "Geometry Modified (Must Re-Cut)", report.GeometryChangedCount);
        s1.AddStyledRow(XlsxRowKind.Error, "Removed Parts", report.RemovedCount);
        s1.AddRow("Quantity Changed", report.QtyChangedCount);
        s1.AddRow("Metadata / Finish Changed", report.MetaChangedCount);
        s1.AddRow("Unchanged Parts", report.UnchangedCount);

        SimpleXlsxSheet s2 = wb.AddSheet("ECO Detailed Diff");
        s2.SetHeaders("Status", "Part Number", "Part Name", "Category", "Old Qty", "New Qty", "Delta Qty", "What Changed", "Shop Floor Action");
        foreach (EcoDiffRow r in report.Rows.OrderBy(x => x.ChangeKind == EcoChangeKind.Unchanged ? 9 : (int)x.ChangeKind))
        {
            XlsxRowKind kind = r.ChangeKind switch
            {
                EcoChangeKind.Added => XlsxRowKind.Success,
                EcoChangeKind.Removed => XlsxRowKind.Error,
                EcoChangeKind.GeometryModified => XlsxRowKind.Warning,
                EcoChangeKind.QuantityChanged => XlsxRowKind.Warning,
                _ => XlsxRowKind.Normal
            };
            s2.AddStyledRow(kind, r.ChangeKind.ToString().ToUpperInvariant(), r.PartNumber, r.PartName, r.Category, r.OldQty, r.NewQty, r.DeltaQty, r.ChangeSummary, r.ShopAction);
        }

        wb.Save(xlsxPath);
    }

    public static void ExportToHtml(EcoDiffReport report, string htmlPath)
    {
        string? dir = Path.GetDirectoryName(htmlPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html><head><meta charset='utf-8'><title>ECO Revision Diff - " + WebUtility.HtmlEncode(report.DocumentName) + "</title>");
        sb.AppendLine("<style>body{font-family:'Barlow',sans-serif;background:#f8fafc;color:#0f172a;margin:24px;}h1{color:#1b365d;}.cards{display:flex;gap:12px;flex-wrap:wrap;margin:14px 0 20px;}.card{background:#fff;border:1px solid #cbd5e1;border-left:5px solid #1b365d;border-radius:8px;padding:12px 18px;min-width:130px;}.card .n{font-size:24px;font-weight:700;}.add{border-left-color:#16a34a;color:#15803d;}.mod{border-left-color:#ea580c;color:#c2410c;}.rem{border-left-color:#dc2626;color:#b91c1c;}table{width:100%;border-collapse:collapse;background:#fff;font-size:13px;}th{background:#1b365d;color:#fff;padding:9px 10px;text-align:left;}td{padding:8px 10px;border-bottom:1px solid #e2e8f0;}.r-add{background:#f0fdf4;}.r-rem{background:#fef2f2;}.r-mod{background:#fff7ed;}.r-qty{background:#fefce8;}</style></head><body>");
        sb.AppendLine($"<h1>ECO Revision Diff: {WebUtility.HtmlEncode(report.DocumentName)} ({WebUtility.HtmlEncode(report.BaselineRev)} &rarr; {WebUtility.HtmlEncode(report.CurrentRev)})</h1>");
        sb.AppendLine("<div class='cards'>");
        sb.AppendLine($"<div class='card add'><div>Added</div><div class='n'>{report.AddedCount}</div></div>");
        sb.AppendLine($"<div class='card mod'><div>Geometry Modified</div><div class='n'>{report.GeometryChangedCount}</div></div>");
        sb.AppendLine($"<div class='card rem'><div>Removed</div><div class='n'>{report.RemovedCount}</div></div>");
        sb.AppendLine($"<div class='card'><div>Qty Changed</div><div class='n'>{report.QtyChangedCount}</div></div>");
        sb.AppendLine($"<div class='card'><div>Unchanged</div><div class='n'>{report.UnchangedCount}</div></div>");
        sb.AppendLine("</div>");

        sb.AppendLine("<table><thead><tr><th>Change</th><th>Part Number</th><th>Part Name</th><th>Category</th><th>Old Qty</th><th>New Qty</th><th>Details</th><th>Shop Action</th></tr></thead><tbody>");
        foreach (EcoDiffRow r in report.Rows.Where(x => x.ChangeKind != EcoChangeKind.Unchanged))
        {
            string cls = r.ChangeKind switch
            {
                EcoChangeKind.Added => "r-add",
                EcoChangeKind.Removed => "r-rem",
                EcoChangeKind.GeometryModified => "r-mod",
                _ => "r-qty"
            };
            sb.AppendLine($"<tr class='{cls}'><td><strong>{r.ChangeKind}</strong></td><td>{WebUtility.HtmlEncode(r.PartNumber)}</td><td>{WebUtility.HtmlEncode(r.PartName)}</td><td>{WebUtility.HtmlEncode(r.Category)}</td><td>{r.OldQty}</td><td>{r.NewQty}</td><td>{WebUtility.HtmlEncode(r.ChangeSummary)}</td><td><strong>{WebUtility.HtmlEncode(r.ShopAction)}</strong></td></tr>");
        }
        sb.AppendLine("</tbody></table></body></html>");
        File.WriteAllText(htmlPath, sb.ToString(), Encoding.UTF8);
    }

    private static string GetKey(EcoPartFingerprint p) => $"{p.PartNumber.Trim()}|{p.PartName.Trim()}";
}
