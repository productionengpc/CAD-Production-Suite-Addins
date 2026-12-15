using System.Net;
using System.Text;
using Inventor;
using InventorProductionSuite.Core;

namespace InventorProductionSuite.Modules.PackingCg;

public sealed class PackingCgReport
{
    public string DocumentName { get; init; } = "";
    public DateTime GeneratedAt { get; init; } = DateTime.Now;

    // Product Net Envelope & CG (mm)
    public double ProductLengthMm { get; set; }
    public double ProductWidthMm { get; set; }
    public double ProductHeightMm { get; set; }
    public double NetMassKg { get; set; }

    // CG offset from geometric bounding-box center (mm and %)
    public double CgOffsetXMm { get; set; }
    public double CgOffsetYMm { get; set; }
    public double CgOffsetZMm { get; set; }
    public double CgOffsetXPct { get; set; }
    public double CgOffsetYPct { get; set; }
    public double CgOffsetZPct { get; set; }
    public bool IsCgUnbalanced { get; set; }
    public string LiftingAdvisory { get; set; } = "";

    // Crate / Shipping Envelope
    public double CrateLengthMm { get; set; }
    public double CrateWidthMm { get; set; }
    public double CrateHeightMm { get; set; }
    public double CrateTareWeightKg { get; set; }
    public double GrossShippingWeightKg { get; set; }
    public double ShippingVolumeCbm { get; set; }

    // Logistics fit checks
    public bool FitsEuroPallet { get; set; }
    public bool FitsIsoPallet { get; set; }
    public bool Fits20FtContainer { get; set; }
    public bool Fits40FtHighCube { get; set; }
    public string RecommendedCarrier { get; set; } = "";
}

/// <summary>
/// Packing, Crating, Shipping Volume (CBM), and Center-of-Gravity (CG) Rigging Balance Calculator.
/// </summary>
public static class PackingCgEngine
{
    public static PackingCgReport AnalyzeDocument(Document doc, SuiteSettings settings)
    {
        double minX = 0, minY = 0, minZ = 0, maxX = 0, maxY = 0, maxZ = 0;
        double cgX = 0, cgY = 0, cgZ = 0, massKg = 0;

        if (doc is AssemblyDocument asmDoc)
        {
            AssemblyComponentDefinition def = asmDoc.ComponentDefinition;
            Box b = def.RangeBox;
            minX = b.MinPoint.X * 10; minY = b.MinPoint.Y * 10; minZ = b.MinPoint.Z * 10;
            maxX = b.MaxPoint.X * 10; maxY = b.MaxPoint.Y * 10; maxZ = b.MaxPoint.Z * 10;
            try
            {
                MassProperties mp = def.MassProperties;
                massKg = mp.Mass;
                Inventor.Point com = mp.CenterOfMass;
                cgX = com.X * 10; cgY = com.Y * 10; cgZ = com.Z * 10;
            }
            catch { }
        }
        else if (doc is PartDocument partDoc)
        {
            PartComponentDefinition def = partDoc.ComponentDefinition;
            Box b = def.RangeBox;
            minX = b.MinPoint.X * 10; minY = b.MinPoint.Y * 10; minZ = b.MinPoint.Z * 10;
            maxX = b.MaxPoint.X * 10; maxY = b.MaxPoint.Y * 10; maxZ = b.MaxPoint.Z * 10;
            try
            {
                MassProperties mp = def.MassProperties;
                massKg = mp.Mass;
                Inventor.Point com = mp.CenterOfMass;
                cgX = com.X * 10; cgY = com.Y * 10; cgZ = com.Z * 10;
            }
            catch { }
        }

        double lenX = Math.Abs(maxX - minX);
        double lenY = Math.Abs(maxY - minY);
        double lenZ = Math.Abs(maxZ - minZ);
        double midX = (minX + maxX) * 0.5;
        double midY = (minY + maxY) * 0.5;
        double midZ = (minZ + maxZ) * 0.5;

        return ComputePacking(
            InventorHelper.GetCleanDocumentName(doc),
            lenX, lenY, lenZ, massKg,
            cgX - midX, cgY - midY, cgZ - midZ,
            settings);
    }

    /// <summary>Pure calculation engine (unit-testable without Inventor).</summary>
    public static PackingCgReport ComputePacking(
        string docName,
        double dimXMm, double dimYMm, double dimZMm,
        double netMassKg,
        double cgOffsetXMm, double cgOffsetYMm, double cgOffsetZMm,
        SuiteSettings settings)
    {
        double l = Math.Round(Math.Max(1, dimXMm), 1);
        double w = Math.Round(Math.Max(1, dimZMm), 1);
        double h = Math.Round(Math.Max(1, dimYMm), 1); // Inventor default Y-up

        double crateL = Math.Round(l + 2 * settings.CrateClearanceSideMm, 0);
        double crateW = Math.Round(w + 2 * settings.CrateClearanceSideMm, 0);
        double crateH = Math.Round(h + settings.CrateClearanceTopMm + settings.PalletBaseHeightMm, 0);

        double tareKg = Math.Round(Math.Max(settings.MinCrateTareWeightKg, netMassKg * (settings.CrateTareWeightPercent / 100.0)), 1);
        double grossKg = Math.Round(netMassKg + tareKg, 1);
        double cbm = Math.Round((crateL / 1000.0) * (crateW / 1000.0) * (crateH / 1000.0), 3);

        double offXPct = Math.Round(100.0 * Math.Abs(cgOffsetXMm) / Math.Max(1, l), 1);
        double offYPct = Math.Round(100.0 * Math.Abs(cgOffsetYMm) / Math.Max(1, h), 1);
        double offZPct = Math.Round(100.0 * Math.Abs(cgOffsetZMm) / Math.Max(1, w), 1);

        double maxHorizPct = Math.Max(offXPct, offZPct);
        bool unbalanced = maxHorizPct > settings.MaxCgOffsetPercentWarning;

        double footMax = Math.Max(crateL, crateW);
        double footMin = Math.Min(crateL, crateW);
        bool fitsEuro = footMax <= 1200 && footMin <= 800 && grossKg <= 1500;
        bool fitsIso = footMax <= 1200 && footMin <= 1000 && grossKg <= 2000;
        bool fits20 = crateL <= 5890 && crateW <= 2340 && crateH <= 2280 && grossKg <= 28000;
        bool fits40Hc = crateL <= 12000 && crateW <= 2340 && crateH <= 2580 && grossKg <= 28000;

        string carrier = fitsEuro ? "Standard Euro Pallet (1200×800)"
            : fitsIso ? "ISO Industrial Pallet (1200×1000)"
            : fits20 ? "Custom Wooden Crate — Fits 20ft Container / Standard Truck"
            : fits40Hc ? "Oversized Crate — Requires 40ft High-Cube / Flatbed"
            : "OUT-OF-GAUGE (OOG) — Flat Rack / Special Heavy Transport";

        string advisory = unbalanced
            ? $"WARNING: Horizontal CG offset is {maxHorizPct:0.0}% from center (limit {settings.MaxCgOffsetPercentWarning:0}%). Mark asymmetric lifting points & forklift pockets on crate!"
            : $"Balanced load (max horizontal CG offset {maxHorizPct:0.0}%). Standard symmetric forklift/sling lifting OK.";

        return new PackingCgReport
        {
            DocumentName = docName,
            ProductLengthMm = l,
            ProductWidthMm = w,
            ProductHeightMm = h,
            NetMassKg = Math.Round(netMassKg, 2),
            CgOffsetXMm = Math.Round(cgOffsetXMm, 1),
            CgOffsetYMm = Math.Round(cgOffsetYMm, 1),
            CgOffsetZMm = Math.Round(cgOffsetZMm, 1),
            CgOffsetXPct = offXPct,
            CgOffsetYPct = offYPct,
            CgOffsetZPct = offZPct,
            IsCgUnbalanced = unbalanced,
            LiftingAdvisory = advisory,
            CrateLengthMm = crateL,
            CrateWidthMm = crateW,
            CrateHeightMm = crateH,
            CrateTareWeightKg = tareKg,
            GrossShippingWeightKg = grossKg,
            ShippingVolumeCbm = cbm,
            FitsEuroPallet = fitsEuro,
            FitsIsoPallet = fitsIso,
            Fits20FtContainer = fits20,
            Fits40FtHighCube = fits40Hc,
            RecommendedCarrier = carrier
        };
    }

    public static void ExportToExcel(PackingCgReport r, string xlsxPath)
    {
        var wb = new SimpleXlsxWorkbook();
        SimpleXlsxSheet s = wb.AddSheet("Packing & Lifting Sheet");
        s.SetHeaders("Shipping / Rigging Parameter", "Value");
        s.AddRow("Assembly / Product", r.DocumentName);
        s.AddRow("Generated", r.GeneratedAt.ToString("yyyy-MM-dd HH:mm"));
        s.AddRow("Product Net Dimensions L × W × H (mm)", $"{r.ProductLengthMm:0.#} × {r.ProductWidthMm:0.#} × {r.ProductHeightMm:0.#}");
        s.AddRow("Product Net Weight (kg)", r.NetMassKg);
        s.AddRow("Crate Outer Dimensions L × W × H (mm)", $"{r.CrateLengthMm:0} × {r.CrateWidthMm:0} × {r.CrateHeightMm:0}");
        s.AddRow("Crate / Pallet Tare Weight (kg)", r.CrateTareWeightKg);
        s.AddTotalRow("GROSS SHIPPING WEIGHT (kg)", r.GrossShippingWeightKg);
        s.AddRow("Shipping Volume (CBM / m³)", r.ShippingVolumeCbm);
        s.AddRow("CG Offset from Center X / Z / Y-Height (mm)", $"dX={r.CgOffsetXMm:0.#} ({r.CgOffsetXPct:0.0}%), dZ={r.CgOffsetZMm:0.#} ({r.CgOffsetZPct:0.0}%), dY={r.CgOffsetYMm:0.#} ({r.CgOffsetYPct:0.0}%)");
        s.AddStyledRow(r.IsCgUnbalanced ? XlsxRowKind.Warning : XlsxRowKind.Success, "Rigging / Lifting Status", r.LiftingAdvisory);
        s.AddRow("Recommended Packing / Carrier", r.RecommendedCarrier);
        wb.Save(xlsxPath);
    }

    public static void ExportToHtml(PackingCgReport r, string htmlPath)
    {
        string? dir = System.IO.Path.GetDirectoryName(htmlPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html><head><meta charset='utf-8'><title>Packing &amp; CG Sheet - " + WebUtility.HtmlEncode(r.DocumentName) + "</title>");
        sb.AppendLine("<style>body{font-family:'Barlow',sans-serif;background:#f8fafc;color:#0f172a;margin:24px;max-width:900px;}h1{color:#1b365d;}.cards{display:grid;grid-template-columns:repeat(3,1fr);gap:14px;margin:16px 0;}.card{background:#fff;border:1px solid #cbd5e1;border-top:4px solid #1b365d;border-radius:8px;padding:12px 16px;}.card .v{font-size:21px;font-weight:700;}.warn{background:#fef3c7;border:1px solid #f59e0b;padding:12px;border-radius:6px;margin:14px 0;}.ok{background:#dcfce7;border:1px solid #16a34a;padding:12px;border-radius:6px;margin:14px 0;}table{width:100%;border-collapse:collapse;background:#fff;}th{background:#1b365d;color:#fff;padding:8px 12px;text-align:left;}td{padding:8px 12px;border-bottom:1px solid #e2e8f0;}</style></head><body>");
        sb.AppendLine($"<h1>Packing, Crating &amp; Lifting CG Sheet: {WebUtility.HtmlEncode(r.DocumentName)}</h1>");
        sb.AppendLine("<div class='cards'>");
        sb.AppendLine($"<div class='card'><div>Crate Size (L×W×H)</div><div class='v'>{r.CrateLengthMm:0}×{r.CrateWidthMm:0}×{r.CrateHeightMm:0} mm</div></div>");
        sb.AppendLine($"<div class='card'><div>Gross Weight (Net + Tare)</div><div class='v'>{r.GrossShippingWeightKg:0.#} kg</div></div>");
        sb.AppendLine($"<div class='card'><div>Volume (CBM)</div><div class='v'>{r.ShippingVolumeCbm:0.###} m³</div></div>");
        sb.AppendLine("</div>");
        sb.AppendLine($"<div class='{(r.IsCgUnbalanced ? "warn" : "ok")}'><strong>Lifting &amp; CG Advisory:</strong> {WebUtility.HtmlEncode(r.LiftingAdvisory)}</div>");
        sb.AppendLine("<table><thead><tr><th>Specification</th><th>Value</th></tr></thead><tbody>");
        sb.AppendLine($"<tr><td>Net Product Envelope (L×W×H)</td><td>{r.ProductLengthMm:0.#} × {r.ProductWidthMm:0.#} × {r.ProductHeightMm:0.#} mm</td></tr>");
        sb.AppendLine($"<tr><td>Net Mass / Crate Tare</td><td>{r.NetMassKg:0.##} kg  /  {r.CrateTareWeightKg:0.#} kg</td></tr>");
        sb.AppendLine($"<tr><td>Center of Gravity Offset from Center</td><td>X: {r.CgOffsetXMm:+0.#;-0.#;0} mm ({r.CgOffsetXPct:0.0}%) | Z: {r.CgOffsetZMm:+0.#;-0.#;0} mm ({r.CgOffsetZPct:0.0}%) | Height Y: {r.CgOffsetYMm:+0.#;-0.#;0} mm</td></tr>");
        sb.AppendLine($"<tr><td>Recommended Packing / Transport</td><td><strong>{WebUtility.HtmlEncode(r.RecommendedCarrier)}</strong></td></tr>");
        sb.AppendLine($"<tr><td>Container Fit</td><td>Euro Pallet: {(r.FitsEuroPallet ? "YES" : "No")} | ISO Pallet: {(r.FitsIsoPallet ? "YES" : "No")} | 20ft Container: {(r.Fits20FtContainer ? "YES" : "No")} | 40ft HC: {(r.Fits40FtHighCube ? "YES" : "No")}</td></tr>");
        sb.AppendLine("</tbody></table></body></html>");
        System.IO.File.WriteAllText(htmlPath, sb.ToString(), Encoding.UTF8);
    }
}
