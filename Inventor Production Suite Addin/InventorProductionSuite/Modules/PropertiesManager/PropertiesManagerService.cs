using System.Globalization;
using Inventor;
using InventorProductionSuite.Core;

namespace InventorProductionSuite.Modules.PropertiesManager;

public sealed class PropertyEditResult
{
    public int UpdatedCount { get; set; }
    public int SkippedReadOnlyCount { get; set; }
    public List<string> Errors { get; } = new();
}

/// <summary>
/// Bulk iProperties, Process Routing, Part Auto-Numbering, and Sheet Metal Extents Synchronization service.
/// </summary>
public static class PropertiesManagerService
{
    public static readonly string[] StandardRoutes =
    {
        "Laser -> Bend -> Weld -> Paint",
        "Laser -> Bend -> PEM -> Powder Coat",
        "Laser -> Bend -> Deburr",
        "Laser Only -> Deburr",
        "Saw/Tube Laser -> Weld -> Paint",
        "CNC Machining -> Anodize",
        "CNC Machining -> Deburr",
        "Stock / Hardware Kit",
        "Purchase / Assembly"
    };

    /// <summary>
    /// Writes edited iProperties (and optionally synced sheet-metal manufacturing extents) back to each Inventor Document.
    /// </summary>
    public static PropertyEditResult ApplyChangesToInventor(
        IEnumerable<ScannedComponent> items,
        bool syncSheetMetalExtents,
        bool saveModifiedDocuments)
    {
        var result = new PropertyEditResult();

        foreach (ScannedComponent item in items)
        {
            Document doc = item.Document;
            if (doc is null) continue;

            try
            {
                if (!string.IsNullOrWhiteSpace(doc.FullFileName) &&
                    System.IO.File.Exists(doc.FullFileName) &&
                    System.IO.File.GetAttributes(doc.FullFileName).HasFlag(System.IO.FileAttributes.ReadOnly))
                {
                    result.SkippedReadOnlyCount++;
                    continue;
                }

                InventorHelper.SetIProperty(doc, "Design Tracking Properties", "Part Number", item.PartNumber ?? "");
                InventorHelper.SetIProperty(doc, "Design Tracking Properties", "Description", item.Description ?? "");
                InventorHelper.SetIProperty(doc, "Design Tracking Properties", "Stock Number", item.StockNumber ?? "");
                InventorHelper.SetIProperty(doc, "Design Tracking Properties", "Vendor", item.Vendor ?? "");
                InventorHelper.SetIProperty(doc, "Inventor Summary Information", "Revision Number", item.Revision ?? "");
                InventorHelper.SetIProperty(doc, "Inventor Summary Information", "Author", item.Author ?? "");

                InventorHelper.SetCustomIProperty(doc, "Finish", item.Finish ?? "");
                InventorHelper.SetCustomIProperty(doc, "ProcessRoute", item.ProcessRoute ?? "");
                InventorHelper.SetCustomIProperty(doc, "ProductionNotes", item.Notes ?? "");

                if (syncSheetMetalExtents)
                {
                    InventorHelper.SetCustomIProperty(doc, "MassKg", Math.Round(item.MassKg, 3).ToString("0.###", CultureInfo.InvariantCulture));
                    InventorHelper.SetCustomIProperty(doc, "SurfaceAreaSqM", Math.Round(item.SurfaceAreaSqM, 4).ToString("0.####", CultureInfo.InvariantCulture));

                    if (item.Category == ComponentCategory.SheetMetal)
                    {
                        InventorHelper.SetCustomIProperty(doc, "SheetThicknessMm", Math.Round(item.ThicknessMm, 2).ToString("0.##", CultureInfo.InvariantCulture));
                        InventorHelper.SetCustomIProperty(doc, "BlankLengthMm", Math.Round(item.BlankLengthMm, 1).ToString("0.#", CultureInfo.InvariantCulture));
                        InventorHelper.SetCustomIProperty(doc, "BlankWidthMm", Math.Round(item.BlankWidthMm, 1).ToString("0.#", CultureInfo.InvariantCulture));
                        InventorHelper.SetCustomIProperty(doc, "BlankSize", $"{item.BlankLengthMm:0.#} x {item.BlankWidthMm:0.#} mm");
                        InventorHelper.SetCustomIProperty(doc, "BendCount", item.BendCount);
                        InventorHelper.SetCustomIProperty(doc, "CutPerimeterMm", Math.Round(item.CutPerimeterMm, 1).ToString("0.#", CultureInfo.InvariantCulture));
                    }
                }

                if (saveModifiedDocuments && !string.IsNullOrWhiteSpace(doc.FullFileName))
                {
                    try { doc.Save2(SaveDependents: false); }
                    catch { /* Might be in-memory or locked by Vault */ }
                }

                result.UpdatedCount++;
            }
            catch (Exception ex)
            {
                result.Errors.Add($"{item.PartName}: {ex.Message}");
            }
        }

        return result;
    }

    /// <summary>
    /// Auto-assigns sequential Part Numbers to a list of components (e.g., "PRJ-001", "PRJ-002").
    /// Pure helper — unit testable.
    /// </summary>
    public static void AutoNumberPartNumbers(IList<ScannedComponent> items, string prefix, int startNumber, int padDigits = 3, bool skipHardware = true)
    {
        int seq = Math.Max(1, startNumber);
        string cleanPrefix = (prefix ?? "PART").Trim().TrimEnd('-');
        foreach (ScannedComponent item in items)
        {
            if (skipHardware && (item.Category == ComponentCategory.HardwareFastener || item.Category == ComponentCategory.PurchasedComponent))
                continue;

            item.PartNumber = $"{cleanPrefix}-{seq.ToString().PadLeft(Math.Max(2, padDigits), '0')}";
            seq++;
        }
    }

    public static HashSet<string> FindDuplicatePartNumbers(IEnumerable<ScannedComponent> items)
    {
        return items
            .Where(i => !string.IsNullOrWhiteSpace(i.PartNumber))
            .GroupBy(i => i.PartNumber.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public static void ExportTableToExcel(string docName, IEnumerable<ScannedComponent> items, string xlsxPath)
    {
        var wb = new SimpleXlsxWorkbook();
        SimpleXlsxSheet s = wb.AddSheet("Engineering Properties");
        s.SetHeaders("Part Name", "Category", "Qty", "Part Number", "Description", "Material", "Thickness (mm)", "Blank (mm)", "Finish / Coating", "Process Route", "Revision", "Author", "Vendor", "Mass (kg)", "Notes");
        foreach (ScannedComponent c in items)
        {
            string blank = c.Category == ComponentCategory.SheetMetal && c.BlankLengthMm > 0
                ? $"{c.BlankLengthMm:0.#} x {c.BlankWidthMm:0.#}"
                : "";
            s.AddRow(c.PartName, c.Category.ToString(), c.Quantity, c.PartNumber, c.Description, c.Material,
                c.ThicknessMm > 0 ? c.ThicknessMm : null, blank, c.Finish, c.ProcessRoute, c.Revision, c.Author, c.Vendor, c.MassKg, c.Notes);
        }
        wb.Save(xlsxPath);
    }
}
